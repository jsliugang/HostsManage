namespace HostsManage.Models;

/// <summary>
/// 由 HostsManage 扫描到、但尚未写入站点清单的外部 Nginx 配置文件。
/// 只读展示；导入后才会转换为受管站点。
/// </summary>
public sealed class NginxExternalConfig
{
    public string FileName { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Domains { get; init; } = string.Empty;
    public NginxSiteType SiteType { get; init; }
    public string RootPath { get; init; } = string.Empty;
    public string ProxyTarget { get; init; } = string.Empty;
    public int HttpPort { get; init; } = 80;
    public bool SslEnabled { get; init; }
    public int HttpsPort { get; init; } = 443;
    public string CertificatePath { get; init; } = string.Empty;
    public string CertificateKeyPath { get; init; } = string.Empty;
    public bool RedirectHttpToHttps { get; init; }
    public bool SpaFallback { get; init; }
    public string IndexFiles { get; init; } = "index.html index.htm";
    public bool AccessLogEnabled { get; init; } = true;
    public string AccessLogPath { get; init; } = string.Empty;
    public string ErrorLogPath { get; init; } = string.Empty;
    public string ErrorLogLevel { get; init; } = "warn";
    public DateTime LastWriteTime { get; init; }

    public string DomainsDisplay => string.IsNullOrWhiteSpace(Domains) ? "未解析到 server_name" : Domains;
    public string TypeText => SiteType == NginxSiteType.Static ? "静态站点" : "反向代理";
    public string ListenText => SslEnabled
        ? $"HTTP {HttpPort} · HTTPS {HttpsPort}"
        : $"HTTP {HttpPort}";
    public string ContentSourceText => SiteType == NginxSiteType.Static ? RootPath : ProxyTarget;
    public string LastWriteText => LastWriteTime.ToString("yyyy-MM-dd HH:mm");

    public NginxSite ToSiteDraft()
    {
        return new NginxSite
        {
            Id = Guid.NewGuid(),
            Name = Name,
            Domains = Domains,
            SiteType = SiteType,
            RootPath = RootPath,
            ProxyTarget = ProxyTarget,
            HttpPort = HttpPort,
            SslEnabled = SslEnabled,
            HttpsPort = HttpsPort,
            CertificatePath = CertificatePath,
            CertificateKeyPath = CertificateKeyPath,
            RedirectHttpToHttps = RedirectHttpToHttps,
            SpaFallback = SpaFallback,
            IndexFiles = string.IsNullOrWhiteSpace(IndexFiles) ? "index.html index.htm" : IndexFiles,
            AccessLogEnabled = AccessLogEnabled,
            AccessLogPath = AccessLogPath,
            ErrorLogPath = ErrorLogPath,
            ErrorLogLevel = ErrorLogLevel,
            State = NginxSiteState.Enabled,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };
    }
}
