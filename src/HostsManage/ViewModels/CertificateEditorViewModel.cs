using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;

namespace HostsManage.ViewModels;

public partial class CertificateEditorViewModel : ObservableObject
{
    public CertificateEditorViewModel(IReadOnlyList<NginxSite> sites)
    {
        ProviderOptions = new ObservableCollection<DnsProviderOption>
        {
            new(DnsProviderKind.Cloudflare, "Cloudflare", "API Token（Zone.DNS Edit 权限）"),
            new(DnsProviderKind.Aliyun, "阿里云 DNS", "AccessKey ID / AccessKey Secret"),
            new(DnsProviderKind.Tencent, "腾讯云 DNSPod", "SecretId / SecretKey"),
            new(DnsProviderKind.Huawei, "华为云 DNS", "AK / SK / Project ID（通过 DNS 脚本）"),
            new(DnsProviderKind.GoDaddy, "GoDaddy", "API Key / API Secret")
        };
        selectedProvider = ProviderOptions[0];

        SiteChoices = new ObservableCollection<NginxSiteChoice>
        {
            new(null, "不自动部署（只保存证书）")
        };
        foreach (var site in sites.Where(site => !site.IsRawConfig))
        {
            SiteChoices.Add(new NginxSiteChoice(site.Id, site.Name));
        }

        selectedSite = SiteChoices[0];
        Domains = string.Empty;
        Email = string.Empty;
        AutoRenew = true;
        UseStaging = false;
    }

    [ObservableProperty]
    private string domains = string.Empty;

    [ObservableProperty]
    private string email = string.Empty;

    [ObservableProperty]
    private DnsProviderOption selectedProvider;

    [ObservableProperty]
    private NginxSiteChoice selectedSite;

    [ObservableProperty]
    private bool useStaging;

    [ObservableProperty]
    private bool autoRenew = true;

    [ObservableProperty]
    private string cloudflareToken = string.Empty;

    [ObservableProperty]
    private string aliyunApiId = string.Empty;

    [ObservableProperty]
    private string aliyunApiSecret = string.Empty;

    [ObservableProperty]
    private string tencentApiId = string.Empty;

    [ObservableProperty]
    private string tencentApiKey = string.Empty;

    [ObservableProperty]
    private string huaweiAccessKey = string.Empty;

    [ObservableProperty]
    private string huaweiSecretKey = string.Empty;

    [ObservableProperty]
    private string huaweiRegion = "cn-north-4";

    [ObservableProperty]
    private string huaweiProjectId = string.Empty;

    [ObservableProperty]
    private string goDaddyApiKey = string.Empty;

    [ObservableProperty]
    private string goDaddyApiSecret = string.Empty;

    [ObservableProperty]
    private string validationMessage = string.Empty;

    public ObservableCollection<DnsProviderOption> ProviderOptions { get; }
    public ObservableCollection<NginxSiteChoice> SiteChoices { get; }
    public string Title => "申请 Let's Encrypt 证书";
    public CertificateEditorResult? Result { get; private set; }
    public event Action<bool>? CloseRequested;

    [RelayCommand]
    private void Save()
    {
        ValidationMessage = string.Empty;
        var domainList = Domains
            .Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim())
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (domainList.Count == 0)
        {
            ValidationMessage = "请至少填写一个域名。";
            return;
        }

        if (domainList.Any(domain => domain.Contains("://", StringComparison.Ordinal) || domain.Contains('/', StringComparison.Ordinal)))
        {
            ValidationMessage = "域名只填写主机名，不要包含 http:// 或路径。";
            return;
        }

        if (string.IsNullOrWhiteSpace(Email) || !Email.Contains('@'))
        {
            ValidationMessage = "请填写有效的 ACME 账户邮箱，用于接收证书到期通知。";
            return;
        }

        var credentials = new DnsCredentials
        {
            ApiToken = CloudflareToken.Trim(),
            ApiId = AliyunApiId.Trim(),
            ApiSecret = AliyunApiSecret.Trim(),
            ApiKey = TencentApiKey.Trim(),
            AccessKey = HuaweiAccessKey.Trim(),
            SecretKey = HuaweiSecretKey.Trim(),
            Region = string.IsNullOrWhiteSpace(HuaweiRegion) ? "cn-north-4" : HuaweiRegion.Trim(),
            ProjectId = HuaweiProjectId.Trim()
        };

        if (SelectedProvider.Kind == DnsProviderKind.Tencent)
        {
            credentials.ApiId = TencentApiId.Trim();
        }

        if (SelectedProvider.Kind == DnsProviderKind.GoDaddy)
        {
            credentials.ApiKey = GoDaddyApiKey.Trim();
            credentials.ApiSecret = GoDaddyApiSecret.Trim();
        }

        var missing = SelectedProvider.Kind switch
        {
            DnsProviderKind.Cloudflare when string.IsNullOrWhiteSpace(credentials.ApiToken) => "请填写 Cloudflare API Token。",
            DnsProviderKind.Aliyun when string.IsNullOrWhiteSpace(credentials.ApiId) || string.IsNullOrWhiteSpace(credentials.ApiSecret)
                => "请填写阿里云 AccessKey ID 和 Secret。",
            DnsProviderKind.Tencent when string.IsNullOrWhiteSpace(credentials.ApiId) || string.IsNullOrWhiteSpace(credentials.ApiKey)
                => "请填写腾讯云 SecretId 和 SecretKey。",
            DnsProviderKind.Huawei when string.IsNullOrWhiteSpace(credentials.AccessKey) ||
                                        string.IsNullOrWhiteSpace(credentials.SecretKey)
                => "请填写华为云 AK 和 SK。",
            DnsProviderKind.GoDaddy when string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.ApiSecret)
                => "请填写 GoDaddy API Key 和 Secret。",
            _ => string.Empty
        };
        if (missing.Length > 0)
        {
            ValidationMessage = missing;
            return;
        }

        var record = new SslCertificateRecord
        {
            Id = Guid.NewGuid(),
            Domains = string.Join(" ", domainList),
            Email = Email.Trim(),
            Provider = SelectedProvider.Kind,
            UseStaging = UseStaging,
            AutoRenew = AutoRenew,
            RenewBeforeDays = 30,
            DeploySiteId = SelectedSite.SiteId,
            DeploySiteName = SelectedSite.SiteId is null ? string.Empty : SelectedSite.Name
        };
        record.FriendlyName = $"hm-{record.Id:N}";

        Result = new CertificateEditorResult(record, credentials);
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}
