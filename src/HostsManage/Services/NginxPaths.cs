using HostsManage.Models;

namespace HostsManage.Services;

public sealed record NginxPaths(
    string RootPath,
    string ExecutablePath,
    string ConfigPath,
    string ManagedSitesDirectory,
    string LogsDirectory)
{
    public bool HasRoot => !string.IsNullOrWhiteSpace(RootPath);
    public bool IsConfigured => HasRoot && File.Exists(ExecutablePath) && File.Exists(ConfigPath);

    public string GetSiteConfigPath(NginxSite site) => Path.Combine(ManagedSitesDirectory, site.ConfigFileName);

    public static NginxPaths FromRoot(string rootPath)
    {
        var root = rootPath?.Trim().Trim('"') ?? string.Empty;
        if (root.Length > 0)
        {
            root = Path.GetFullPath(root);
        }

        return new NginxPaths(
            root,
            root.Length == 0 ? string.Empty : Path.Combine(root, "nginx.exe"),
            root.Length == 0 ? string.Empty : Path.Combine(root, "conf", "nginx.conf"),
            root.Length == 0 ? string.Empty : Path.Combine(root, "conf", "hostsmanage.d"),
            root.Length == 0 ? string.Empty : Path.Combine(root, "logs"));
    }
}

public sealed record NginxEnvironmentStatus(
    NginxPaths Paths,
    bool IsConfigured,
    bool IsRunning,
    bool IncludeConfigured,
    string Version,
    string Message);

public sealed record NginxOperationResult(bool Success, string Message, string Details = "", bool Warning = false)
{
    public static NginxOperationResult Ok(string message = "操作成功。", string details = "") => new(true, message, details);

    public static NginxOperationResult Warn(string message, string details = "") => new(true, message, details, true);

    public static NginxOperationResult Fail(string message, string details = "") => new(false, message, details);
}
