using System.Runtime.InteropServices;

namespace HostsManage.Services;

public sealed record DnsFlushResult(bool Success, string Message, string Details);

public sealed class DnsService
{
    private readonly ProcessRunner _processRunner;
    private readonly AppLogger _logger;

    public DnsService(ProcessRunner processRunner, AppLogger logger)
    {
        _processRunner = processRunner;
        _logger = logger;
    }

    public async Task<DnsFlushResult> FlushAsync(CancellationToken cancellationToken = default)
    {
        var ipconfig = await _processRunner.RunAsync(
            "ipconfig.exe",
            new[] { "/flushdns" },
            timeout: TimeSpan.FromSeconds(15),
            cancellationToken: cancellationToken);

        var apiResult = false;
        try
        {
            apiResult = DnsFlushResolverCache();
        }
        catch (Exception ex)
        {
            _logger.Warning($"直接刷新 DNS 缓存失败：{ex.Message}");
        }

        if (ipconfig.Success || apiResult)
        {
            _logger.Info("已刷新 Windows DNS 解析缓存。");
            return new DnsFlushResult(true, "DNS 缓存已刷新。", apiResult ? "DnsFlushResolverCache" : ipconfig.CombinedOutput);
        }

        _logger.Warning($"刷新 DNS 失败：{ipconfig.CombinedOutput}");
        return new DnsFlushResult(false, "刷新 DNS 缓存失败。", ipconfig.CombinedOutput);
    }

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DnsFlushResolverCache();
}
