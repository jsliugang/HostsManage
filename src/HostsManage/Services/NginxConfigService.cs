using System.Text;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class NginxConfigService
{
    private readonly BackupService _backups;
    private readonly NginxProcessService _process;
    private readonly AppLogger _logger;

    public NginxConfigService(BackupService backups, NginxProcessService process, AppLogger logger)
    {
        _backups = backups;
        _process = process;
        _logger = logger;
    }

    public NginxPaths GetPaths() => _process.GetPaths();

    public string GetSiteConfigPath(NginxSite site) => GetPaths().GetSiteConfigPath(site);

    public async Task<NginxOperationResult> EnsureIncludeAsync(CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Fail("Nginx 尚未配置。请先在“设置”中选择 Nginx 根目录。");
        }

        try
        {
            Directory.CreateDirectory(paths.ManagedSitesDirectory);
            var oldBytes = await File.ReadAllBytesAsync(paths.ConfigPath, cancellationToken);
            var (text, format) = TextFileCodec.ReadBytes(oldBytes);
            if (NginxConfigTextEditor.ContainsManagedInclude(text))
            {
                return NginxOperationResult.Ok("HostsManage include 已存在。", paths.ManagedSitesDirectory);
            }

            var edit = NginxConfigTextEditor.EnsureInclude(text, paths.ManagedSitesDirectory);
            if (!edit.Success)
            {
                return NginxOperationResult.Fail(edit.Message);
            }

            var backup = await _backups.CreateAsync(paths.ConfigPath, BackupKind.NginxConfig, cancellationToken);
            TextFileCodec.WriteBytesAtomic(paths.ConfigPath, format.Encode(edit.Text));

            var test = await _process.TestAsync(cancellationToken);
            if (!test.Success)
            {
                TextFileCodec.WriteBytesAtomic(paths.ConfigPath, oldBytes);
                return NginxOperationResult.Fail(
                    "添加 include 后 Nginx 配置检查失败，已自动还原 nginx.conf。",
                    test.Details);
            }

            _logger.Info($"已向 nginx.conf 添加 HostsManage include（备份：{backup?.FullPath}）。");
            return NginxOperationResult.Ok("已成功初始化 Nginx 集成。", test.Details);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("写入 nginx.conf 被拒绝。", ex);
            return NginxOperationResult.Fail("没有权限修改 nginx.conf。请以管理员身份运行，或调整 Nginx 目录权限。");
        }
        catch (Exception ex)
        {
            _logger.Error("初始化 Nginx 集成失败。", ex);
            return NginxOperationResult.Fail($"初始化 Nginx 集成失败：{ex.Message}");
        }
    }

    public async Task<NginxOperationResult> WriteSiteConfigAsync(NginxSite site, CancellationToken cancellationToken = default)
    {
        if (site.IsRawConfig)
        {
            await Task.CompletedTask;
            return NginxOperationResult.Ok("原样登记配置，不重写文件。");
        }

        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Warn("Nginx 尚未配置，站点定义已保存，但未生成配置文件。");
        }

        Directory.CreateDirectory(paths.ManagedSitesDirectory);
        var configPath = paths.GetSiteConfigPath(site);
        var content = NginxConfigGenerator.Build(site);
        var bytes = new UTF8Encoding(false).GetBytes(content);

        try
        {
            if (site.State == NginxSiteState.Disabled)
            {
                DeleteSiteConfig(site);
                return NginxOperationResult.Ok("已移除站点配置文件。");
            }

            TextFileCodec.WriteBytesAtomic(configPath, bytes);
            _logger.Info($"已生成 Nginx 站点配置：{configPath}");
            return NginxOperationResult.Ok("站点配置已生成。", configPath);
        }
        catch (Exception ex)
        {
            _logger.Error("写入 Nginx 站点配置失败。", ex);
            return NginxOperationResult.Fail($"写入站点配置失败：{ex.Message}");
        }
    }

    public void DeleteSiteConfig(NginxSite site)
    {
        var paths = GetPaths();
        if (!paths.HasRoot)
        {
            return;
        }

        var configPath = paths.GetSiteConfigPath(site);
        try
        {
            if (File.Exists(configPath))
            {
                File.Delete(configPath);
                _logger.Info($"已删除 Nginx 站点配置：{configPath}");
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"删除站点配置失败：{ex.Message}");
            throw;
        }
    }

    public string BuildPreview(NginxSite site) => NginxConfigGenerator.Build(site);

    public IReadOnlyList<NginxExternalConfig> ScanExternalConfigs(IEnumerable<NginxSite> sites)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return Array.Empty<NginxExternalConfig>();
        }

        return NginxExternalConfigScanner.Scan(
            paths.ManagedSitesDirectory,
            sites.Select(site => site.ConfigFileName));
    }

    public bool SiteConfigExists(NginxSite site)
    {
        var paths = GetPaths();
        return paths.IsConfigured && File.Exists(paths.GetSiteConfigPath(site));
    }

    public async Task<string?> ReadSiteConfigAsync(NginxSite site, CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return null;
        }

        var path = paths.GetSiteConfigPath(site);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, cancellationToken) : null;
    }
}
