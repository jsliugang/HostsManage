using System.Text.Json.Serialization;

namespace HostsManage.Models;

public enum DnsProviderKind
{
    Cloudflare,
    Aliyun,
    Tencent,
    Huawei,
    GoDaddy
}

public enum CertificateLifecycleStatus
{
    NotIssued,
    Valid,
    Expiring,
    Expired,
    Error
}

public sealed record DnsProviderOption(DnsProviderKind Kind, string Title, string Description);

public sealed record NginxSiteChoice(Guid? SiteId, string Name);

public sealed record CertificateEditorResult(SslCertificateRecord Record, DnsCredentials Credentials);

public sealed class DnsCredentials
{
    public string ApiToken { get; set; } = string.Empty;
    public string ApiId { get; set; } = string.Empty;
    public string ApiSecret { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public string Region { get; set; } = "cn-north-4";
    public string ProjectId { get; set; } = string.Empty;

    public Dictionary<string, string> ToDictionary() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["ApiToken"] = ApiToken,
        ["ApiId"] = ApiId,
        ["ApiSecret"] = ApiSecret,
        ["ApiKey"] = ApiKey,
        ["AccessKey"] = AccessKey,
        ["SecretKey"] = SecretKey,
        ["Region"] = Region,
        ["ProjectId"] = ProjectId
    };

    public static DnsCredentials FromDictionary(IReadOnlyDictionary<string, string> values)
    {
        string Get(string key) => values.TryGetValue(key, out var value) ? value : string.Empty;
        var region = Get("Region");
        return new DnsCredentials
        {
            ApiToken = Get("ApiToken"),
            ApiId = Get("ApiId"),
            ApiSecret = Get("ApiSecret"),
            ApiKey = Get("ApiKey"),
            AccessKey = Get("AccessKey"),
            SecretKey = Get("SecretKey"),
            Region = string.IsNullOrWhiteSpace(region) ? "cn-north-4" : region,
            ProjectId = Get("ProjectId")
        };
    }
}

public sealed class SslCertificateRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Domains { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public DnsProviderKind Provider { get; set; }
    public string ProtectedCredentials { get; set; } = string.Empty;
    public bool UseStaging { get; set; }
    public bool AutoRenew { get; set; } = true;
    public int RenewBeforeDays { get; set; } = 30;
    public Guid? DeploySiteId { get; set; }
    public string DeploySiteName { get; set; } = string.Empty;
    public string FriendlyName { get; set; } = string.Empty;
    public string CertificateDirectory { get; set; } = string.Empty;
    public string FullChainPath { get; set; } = string.Empty;
    public string PrivateKeyPath { get; set; } = string.Empty;
    public string CertificatePath { get; set; } = string.Empty;
    public string ChainPath { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public DateTime? NotBefore { get; set; }
    public DateTime? NotAfter { get; set; }
    public DateTime? LastIssuedAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public string LastMessage { get; set; } = string.Empty;
    public CertificateLifecycleStatus StoredStatus { get; set; } = CertificateLifecycleStatus.NotIssued;

    [JsonIgnore]
    public IReadOnlyList<string> DomainList => Domains
        .Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(value => value.Trim())
        .Where(value => value.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    [JsonIgnore]
    public string DomainsDisplay => DomainList.Count == 0 ? "未设置域名" : string.Join("  ·  ", DomainList);

    [JsonIgnore]
    public string PrimaryDomain => DomainList.FirstOrDefault() ?? "未设置域名";

    [JsonIgnore]
    public string ProviderText => Provider switch
    {
        DnsProviderKind.Cloudflare => "Cloudflare",
        DnsProviderKind.Aliyun => "阿里云 DNS",
        DnsProviderKind.Tencent => "腾讯云 DNSPod",
        DnsProviderKind.Huawei => "华为云 DNS",
        DnsProviderKind.GoDaddy => "GoDaddy",
        _ => "未知服务商"
    };

    [JsonIgnore]
    public int? DaysRemaining => NotAfter is null
        ? null
        : (int)Math.Ceiling((NotAfter.Value - DateTime.Now).TotalDays);

    [JsonIgnore]
    public CertificateLifecycleStatus Status
    {
        get
        {
            if (StoredStatus == CertificateLifecycleStatus.Error)
            {
                return CertificateLifecycleStatus.Error;
            }

            if (NotAfter is null)
            {
                return CertificateLifecycleStatus.NotIssued;
            }

            if (NotAfter.Value <= DateTime.Now)
            {
                return CertificateLifecycleStatus.Expired;
            }

            return NotAfter.Value <= DateTime.Now.AddDays(Math.Max(1, RenewBeforeDays))
                ? CertificateLifecycleStatus.Expiring
                : CertificateLifecycleStatus.Valid;
        }
    }

    [JsonIgnore]
    public string StatusText => Status switch
    {
        CertificateLifecycleStatus.Valid => "有效",
        CertificateLifecycleStatus.Expiring => "即将到期",
        CertificateLifecycleStatus.Expired => "已过期",
        CertificateLifecycleStatus.Error => "申请失败",
        _ => "未申请"
    };

    [JsonIgnore]
    public string DaysText => DaysRemaining switch
    {
        null => "—",
        < 0 => "已过期",
        0 => "今天到期",
        _ => $"剩余 {DaysRemaining} 天"
    };

    [JsonIgnore]
    public string ExpiryText => NotAfter?.ToString("yyyy-MM-dd HH:mm") ?? "—";

    [JsonIgnore]
    public string AutoRenewText => AutoRenew ? "自动续签已开启" : "自动续签已关闭";

    [JsonIgnore]
    public string DeployText => string.IsNullOrWhiteSpace(DeploySiteName)
        ? "未关联站点"
        : $"部署到 {DeploySiteName}";

    [JsonIgnore]
    public string LastMessageShort
    {
        get
        {
            if (string.IsNullOrWhiteSpace(LastMessage))
            {
                return "尚无操作记录";
            }

            var text = LastMessage.Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= 90 ? text : text[..90] + "…";
        }
    }

    [JsonIgnore]
    public string CredentialProviderText => UseStaging ? $"{ProviderText} · Staging" : ProviderText;
}
