using HostsManage.Models;

namespace HostsManage.Services;

/// <summary>
/// 无界面自动续签入口，供 Windows 计划任务调用：
/// HostsManage.exe --renew-certificates
/// </summary>
public static class CertificateRenewalCommand
{
    public static async Task<int> RunAsync()
    {
        AppPaths? paths = null;
        AppLogger? logger = null;
        try
        {
            paths = AppPaths.CreateDefault();
            paths.EnsureCreated();
            logger = new AppLogger(paths);
            var settings = new AppSettingsService(paths, logger);
            settings.Load();

            var processRunner = new ProcessRunner();
            var backups = new BackupService(paths, settings, logger);
            var siteStore = new NginxSiteStore(paths, logger);
            var nginxProcess = new NginxProcessService(settings, processRunner, logger);
            var nginxConfig = new NginxConfigService(backups, nginxProcess, logger);
            var nginxSites = new NginxSiteService(siteStore, nginxConfig, nginxProcess, settings, backups, logger);
            var sslStore = new SslCertificateStore(paths, logger);
            var winAcme = new WinAcmeService(paths, processRunner, logger);
            var sslService = new SslCertificateService(
                paths, sslStore, new SecretProtector(), winAcme, nginxSites, processRunner, logger);

            logger.Info("开始自动续签检查。");
            var results = await sslService.RenewDueAsync();
            foreach (var result in results)
            {
                if (result.Success)
                {
                    logger.Info($"自动续签成功：{result.Message}");
                }
                else
                {
                    logger.Warning($"自动续签失败：{result.Message} {result.Details}");
                }
            }

            logger.Info($"自动续签检查结束，处理 {results.Count} 张到期证书。");
            return results.Any(result => !result.Success) ? 1 : 0;
        }
        catch (Exception ex)
        {
            try
            {
                logger?.Error("自动续签命令执行失败。", ex);
            }
            catch
            {
                // ignored
            }

            return 2;
        }
    }
}
