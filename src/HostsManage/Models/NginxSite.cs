using System.Text.Json.Serialization;
using HostsManage.Services;
using PropertyChanged;

namespace HostsManage.Models;

[AddINotifyPropertyChangedInterface]
public sealed class NginxSite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Domains { get; set; } = string.Empty;
    public NginxSiteType SiteType { get; set; } = NginxSiteType.Static;
    public string RootPath { get; set; } = string.Empty;
    public string ProxyTarget { get; set; } = "http://127.0.0.1:3000";
    public int HttpPort { get; set; } = 80;
    public bool SslEnabled { get; set; }
    public int HttpsPort { get; set; } = 443;
    public string CertificatePath { get; set; } = string.Empty;
    public string CertificateKeyPath { get; set; } = string.Empty;
    public bool RedirectHttpToHttps { get; set; } = true;
    public bool SpaFallback { get; set; }
    public string IndexFiles { get; set; } = "index.html index.htm";
    public bool AccessLogEnabled { get; set; } = true;
    public string AccessLogPath { get; set; } = string.Empty;
    public string ErrorLogPath { get; set; } = string.Empty;
    public string ErrorLogLevel { get; set; } = "warn";
    public NginxSiteState State { get; set; } = NginxSiteState.Enabled;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    /// <summary>
    /// 非空表示这是一个原地登记的外部配置；应用不会重写它。
    /// </summary>
    public string ConfigFileNameOverride { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsRawConfig => !string.IsNullOrWhiteSpace(ConfigFileNameOverride);

    [JsonIgnore]
    public string ConfigFileName => IsRawConfig
        ? ConfigFileNameOverride
        : $"hm-{Id:N}.conf";

    [JsonIgnore]
    public string ManagementModeText => IsRawConfig ? "原样配置" : "受管配置";

    [JsonIgnore]
    public IReadOnlyList<string> DomainList => NginxDomainHelper.ParseUnchecked(Domains);

    [JsonIgnore]
    public string DomainsDisplay => DomainList.Count == 0 ? "未设置域名" : string.Join("  ·  ", DomainList);

    [JsonIgnore]
    public string PrimaryDomain => DomainList.FirstOrDefault() ?? "未设置域名";

    [JsonIgnore]
    public string StateText => State switch
    {
        NginxSiteState.Enabled => "已启用",
        NginxSiteState.Paused => "已暂停",
        _ => "已停用"
    };

    [JsonIgnore]
    public string TypeText => SiteType == NginxSiteType.Static ? "静态站点" : "反向代理";

    [JsonIgnore]
    public string ContentSourceText => SiteType == NginxSiteType.Static ? RootPath : ProxyTarget;

    [JsonIgnore]
    public string ListenText => SslEnabled
        ? $"HTTP {HttpPort}  ·  HTTPS {HttpsPort}"
        : $"HTTP {HttpPort}";

    [JsonIgnore]
    public string SslText => SslEnabled ? "SSL 已开启" : "未启用 SSL";

    [JsonIgnore]
    public string LogText => AccessLogEnabled
        ? string.IsNullOrWhiteSpace(AccessLogPath) ? "默认访问日志" : AccessLogPath
        : "访问日志已关闭";

    [JsonIgnore]
    public bool CanEnable => State != NginxSiteState.Enabled;
    [JsonIgnore]
    public bool CanPause => State != NginxSiteState.Paused;
    [JsonIgnore]
    public bool CanDisable => State != NginxSiteState.Disabled;

    public NginxSite Clone(bool keepIdentity = true)
    {
        return new NginxSite
        {
            Id = keepIdentity ? Id : Guid.NewGuid(),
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
            IndexFiles = IndexFiles,
            AccessLogEnabled = AccessLogEnabled,
            AccessLogPath = AccessLogPath,
            ErrorLogPath = ErrorLogPath,
            ErrorLogLevel = ErrorLogLevel,
            ConfigFileNameOverride = ConfigFileNameOverride,
            State = State,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt
        };
    }
}
