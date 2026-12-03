using HostsManage.Models;

namespace HostsManage.Services;

public sealed class NginxSiteService
{
    private readonly NginxSiteStore _store;
    private readonly NginxConfigService _config;
    private readonly NginxProcessService _process;
    private readonly AppSettingsService _settings;
    private readonly BackupService _backups;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public NginxSiteService(
        NginxSiteStore store,
        NginxConfigService config,
        NginxProcessService process,
        AppSettingsService settings,
        BackupService backups,
        AppLogger logger)
    {
        _store = store;
        _config = config;
        _process = process;
        _settings = settings;
        _backups = backups;
        _logger = logger;
    }

    public NginxPaths GetPaths() => _config.GetPaths();

    public Task<List<NginxSite>> GetSitesAsync(CancellationToken cancellationToken = default)
        => _store.LoadAsync(cancellationToken);

    public Task<NginxEnvironmentStatus> GetEnvironmentAsync(CancellationToken cancellationToken = default)
        => _process.GetStatusAsync(cancellationToken);

    public async Task<NginxOperationResult> SaveSiteAsync(NginxSite site, bool isNew, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (site.IsRawConfig)
            {
                return NginxOperationResult.Fail("原样登记的外部配置为只读模式，不支持在应用内编辑。请直接编辑原配置文件。");
            }

            var sites = await _store.LoadAsync(cancellationToken);
            var errors = NginxSiteValidator.Validate(site, sites, isNew);
            if (errors.Count > 0)
            {
                return NginxOperationResult.Fail(string.Join(Environment.NewLine, errors));
            }

            site.UpdatedAt = DateTime.Now;
            if (isNew)
            {
                site.CreatedAt = DateTime.Now;
            }

            var paths = _config.GetPaths();
            byte[]? previousConfig = null;
            var configPath = paths.IsConfigured ? paths.GetSiteConfigPath(site) : string.Empty;
            if (configPath.Length > 0 && File.Exists(configPath))
            {
                previousConfig = await File.ReadAllBytesAsync(configPath, cancellationToken);
            }

            if (paths.IsConfigured)
            {
                var include = await _config.EnsureIncludeAsync(cancellationToken);
                if (!include.Success)
                {
                    return include;
                }

                var write = await _config.WriteSiteConfigAsync(site, cancellationToken);
                if (!write.Success)
                {
                    return write;
                }

                if (site.State != NginxSiteState.Disabled)
                {
                    var test = await _process.TestAsync(cancellationToken);
                    if (!test.Success)
                    {
                        await RestoreSiteConfigAsync(site, previousConfig, cancellationToken);
                        return NginxOperationResult.Fail("站点配置未通过 Nginx 检查，已回滚配置文件。", test.Details);
                    }
                }
            }

            try
            {
                await _store.UpsertAsync(site, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.Error("保存站点元数据失败。", ex);
                await RestoreSiteConfigAsync(site, previousConfig, cancellationToken);
                return NginxOperationResult.Fail($"保存站点失败：{ex.Message}");
            }

            var baseMessage = isNew ? "站点已创建。" : "站点已更新。";
            return await FinishWithReloadAsync(baseMessage, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NginxOperationResult> ChangeStateAsync(Guid id, NginxSiteState targetState, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var sites = await _store.LoadAsync(cancellationToken);
            var site = sites.FirstOrDefault(item => item.Id == id);
            if (site is null)
            {
                return NginxOperationResult.Fail("站点不存在，可能已被删除。");
            }

            if (site.IsRawConfig)
            {
                return NginxOperationResult.Warn("原样登记的外部配置为只读模式，状态由原配置文件自行维护。");
            }

            if (site.State == targetState)
            {
                return NginxOperationResult.Ok($"站点已经是“{DescribeState(targetState)}”状态。");
            }

            if (targetState == NginxSiteState.Enabled)
            {
                var errors = NginxSiteValidator.Validate(site, sites, isNew: false);
                if (errors.Count > 0)
                {
                    return NginxOperationResult.Fail(string.Join(Environment.NewLine, errors));
                }
            }

            var paths = _config.GetPaths();
            var configPath = paths.IsConfigured ? paths.GetSiteConfigPath(site) : string.Empty;
            byte[]? previousConfig = null;
            if (configPath.Length > 0 && File.Exists(configPath))
            {
                previousConfig = await File.ReadAllBytesAsync(configPath, cancellationToken);
            }

            var oldState = site.State;
            if (paths.IsConfigured)
            {
                var include = await _config.EnsureIncludeAsync(cancellationToken);
                if (!include.Success)
                {
                    return include;
                }

                site.State = targetState;
                var write = await _config.WriteSiteConfigAsync(site, cancellationToken);
                if (!write.Success)
                {
                    site.State = oldState;
                    return write;
                }

                if (targetState != NginxSiteState.Disabled)
                {
                    var test = await _process.TestAsync(cancellationToken);
                    if (!test.Success)
                    {
                        site.State = oldState;
                        await RestoreSiteConfigAsync(site, previousConfig, cancellationToken);
                        return NginxOperationResult.Fail("新配置未通过 Nginx 检查，已回滚。", test.Details);
                    }
                }
            }
            else
            {
                site.State = targetState;
            }

            site.UpdatedAt = DateTime.Now;
            try
            {
                await _store.UpsertAsync(site, cancellationToken);
            }
            catch (Exception ex)
            {
                site.State = oldState;
                _logger.Error("保存站点状态失败。", ex);
                await RestoreSiteConfigAsync(site, previousConfig, cancellationToken);
                return NginxOperationResult.Fail($"保存站点状态失败：{ex.Message}");
            }

            var baseMessage = targetState switch
            {
                NginxSiteState.Enabled => "站点已启用。",
                NginxSiteState.Paused => "站点已暂停，配置已从 Nginx 中移除。",
                _ => "站点已停用，配置已从 Nginx 中移除。"
            };
            return await FinishWithReloadAsync(baseMessage, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NginxOperationResult> ImportSiteAsync(NginxSite site, string sourceConfigPath, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var paths = _config.GetPaths();
            if (!paths.IsConfigured)
            {
                return NginxOperationResult.Fail("Nginx 尚未配置，无法登记外部配置。");
            }

            var managedRoot = Path.GetFullPath(paths.ManagedSitesDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var sourcePath = Path.GetFullPath(sourceConfigPath);
            if (!sourcePath.StartsWith(managedRoot, StringComparison.OrdinalIgnoreCase) ||
                !sourcePath.EndsWith(".conf", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(sourcePath))
            {
                return NginxOperationResult.Fail("外部配置文件不存在或不在 hostsmanage.d 目录内。");
            }

            var fileName = Path.GetFileName(sourcePath);
            var sites = await _store.LoadAsync(cancellationToken);
            if (sites.Any(item => string.Equals(item.ConfigFileName, fileName, StringComparison.OrdinalIgnoreCase)))
            {
                return NginxOperationResult.Fail($"配置文件 {fileName} 已经被登记。");
            }

            // 只登记元数据，不复制、不移动、不改写配置文件。
            // 这样所有 location、缓存、http2 等自定义指令都保持原样。
            site.ConfigFileNameOverride = fileName;
            site.State = NginxSiteState.Enabled;
            site.UpdatedAt = DateTime.Now;
            if (site.CreatedAt == default)
            {
                site.CreatedAt = DateTime.Now;
            }

            try
            {
                await _store.UpsertAsync(site, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.Error("保存原样配置登记失败。", ex);
                return NginxOperationResult.Fail($"保存原样配置登记失败：{ex.Message}");
            }

            string? backupName = null;
            try
            {
                var backup = await _backups.CreateAsync(sourcePath, BackupKind.NginxConfig, cancellationToken);
                backupName = backup?.FileName;
            }
            catch (Exception ex)
            {
                _logger.Warning($"原样配置登记成功，但额外备份失败：{ex.Message}");
            }

            var message = $"已原样登记 {fileName}，配置文件未做任何修改。";
            if (!string.IsNullOrWhiteSpace(backupName))
            {
                message += $" 已额外备份：{backupName}。";
            }

            return NginxOperationResult.Ok(message);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NginxOperationResult> DeleteSiteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var sites = await _store.LoadAsync(cancellationToken);
            var site = sites.FirstOrDefault(item => item.Id == id);
            if (site is null)
            {
                return NginxOperationResult.Ok("站点已不存在。");
            }

            if (site.IsRawConfig)
            {
                await _store.RemoveAsync(id, cancellationToken);
                return NginxOperationResult.Ok("已取消原样配置登记，原配置文件保持不变。");
            }

            try
            {
                _config.DeleteSiteConfig(site);
            }
            catch (Exception ex)
            {
                _logger.Error("删除站点配置失败。", ex);
                return NginxOperationResult.Fail($"删除站点配置失败：{ex.Message}");
            }

            await _store.RemoveAsync(id, cancellationToken);
            return await FinishWithReloadAsync("站点已删除。", cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NginxOperationResult> ReloadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await _process.ReloadAsync(testFirst: true, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<NginxOperationResult> TestAsync(CancellationToken cancellationToken = default)
        => _process.TestAsync(cancellationToken);

    public Task<NginxOperationResult> StartNginxAsync(CancellationToken cancellationToken = default)
        => _process.StartAsync(cancellationToken);

    public Task<NginxOperationResult> StopNginxAsync(CancellationToken cancellationToken = default)
        => _process.StopAsync(cancellationToken);

    public async Task<NginxOperationResult> EnsureIntegrationAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var include = await _config.EnsureIncludeAsync(cancellationToken);
            if (!include.Success)
            {
                return include;
            }

            var sites = await _store.LoadAsync(cancellationToken);
            foreach (var site in sites.Where(item => !item.IsRawConfig))
            {
                var write = await _config.WriteSiteConfigAsync(site, cancellationToken);
                if (!write.Success)
                {
                    return write;
                }
            }

            return await FinishWithReloadAsync(
                $"Nginx 集成已就绪，已同步 {sites.Count} 个站点配置。",
                cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public string BuildPreview(NginxSite site) => _config.BuildPreview(site);

    public IReadOnlyList<NginxExternalConfig> ScanExternalConfigs(IReadOnlyList<NginxSite> sites)
        => _config.ScanExternalConfigs(sites);

    public string GetExpectedConfigPath(NginxSite site) => _config.GetSiteConfigPath(site);

    private async Task<NginxOperationResult> FinishWithReloadAsync(string baseMessage, CancellationToken cancellationToken)
    {
        var paths = _config.GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Warn(baseMessage + " Nginx 尚未配置，配置文件未写入。");
        }

        var test = await _process.TestAsync(cancellationToken);
        if (!test.Success)
        {
            return NginxOperationResult.Fail(baseMessage + " 但配置检查失败，Nginx 运行中的配置未更新。", test.Details);
        }

        if (!_settings.Current.AutoReloadNginx)
        {
            return NginxOperationResult.Warn(baseMessage + " 自动重载已关闭，请手动重载 Nginx。", test.Details);
        }

        if (!_process.IsRunning())
        {
            return NginxOperationResult.Warn(baseMessage + " Nginx 未运行，启动后生效。", test.Details);
        }

        var reload = await _process.ReloadAsync(testFirst: false, cancellationToken);
        if (!reload.Success)
        {
            return NginxOperationResult.Fail(baseMessage + " 但 Nginx 重载失败，运行中的配置未更新。", reload.Details);
        }

        return NginxOperationResult.Ok(baseMessage + " Nginx 已重载。", reload.Details);
    }

    private void RestoreExternalConfig(BackupFile backup, string targetPath)
    {
        try
        {
            File.Copy(backup.FullPath, targetPath, overwrite: true);
            _logger.Info($"已还原外部 Nginx 配置：{targetPath}");
        }
        catch (Exception ex)
        {
            _logger.Error($"还原外部 Nginx 配置失败，备份位于 {backup.FullPath}。", ex);
        }
    }

    private async Task RestoreSiteConfigAsync(NginxSite site, byte[]? previousConfig, CancellationToken cancellationToken)
    {
        var paths = _config.GetPaths();
        if (!paths.IsConfigured)
        {
            return;
        }

        var configPath = paths.GetSiteConfigPath(site);
        try
        {
            if (previousConfig is null)
            {
                if (File.Exists(configPath))
                {
                    File.Delete(configPath);
                }
            }
            else
            {
                TextFileCodec.WriteBytesAtomic(configPath, previousConfig);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("回滚 Nginx 站点配置失败。", ex);
        }

        await Task.CompletedTask;
    }

    private static string DescribeState(NginxSiteState state) => state switch
    {
        NginxSiteState.Enabled => "运行中",
        NginxSiteState.Paused => "已暂停",
        _ => "已停用"
    };
}
