using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class NginxSiteEditorViewModel : ObservableObject
{
    private readonly NginxSite? _existing;
    private readonly IReadOnlyList<NginxSite> _siblings;
    private readonly IUserDialogService _dialogs;
    private readonly CertificateService _certificates;

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private string domains = string.Empty;

    [ObservableProperty]
    private NginxSiteType siteType = NginxSiteType.Static;

    [ObservableProperty]
    private string rootPath = string.Empty;

    [ObservableProperty]
    private string proxyTarget = "http://127.0.0.1:3000";

    [ObservableProperty]
    private int httpPort = 80;

    [ObservableProperty]
    private bool sslEnabled;

    [ObservableProperty]
    private int httpsPort = 443;

    [ObservableProperty]
    private string certificatePath = string.Empty;

    [ObservableProperty]
    private string certificateKeyPath = string.Empty;

    [ObservableProperty]
    private bool redirectHttpToHttps = true;

    [ObservableProperty]
    private bool spaFallback;

    [ObservableProperty]
    private string indexFiles = "index.html index.htm";

    [ObservableProperty]
    private bool accessLogEnabled = true;

    [ObservableProperty]
    private string accessLogPath = string.Empty;

    [ObservableProperty]
    private string errorLogPath = string.Empty;

    [ObservableProperty]
    private string errorLogLevel = "warn";

    [ObservableProperty]
    private string validationMessage = string.Empty;

    [ObservableProperty]
    private bool hasValidationError;

    [ObservableProperty]
    private string certificateSummary = string.Empty;

    [ObservableProperty]
    private string certificateWarning = string.Empty;

    [ObservableProperty]
    private bool hasCertificateWarning;

    [ObservableProperty]
    private bool hasCertificateSummary;

    [ObservableProperty]
    private bool isCertificateValid;

    [ObservableProperty]
    private bool isGeneratingCertificate;

    [ObservableProperty]
    private bool isSaving;

    public NginxSiteEditorViewModel(
        NginxSite? existing,
        IReadOnlyList<NginxSite> siblings,
        IUserDialogService dialogs,
        CertificateService certificates)
    {
        _existing = existing;
        _siblings = siblings;
        _dialogs = dialogs;
        _certificates = certificates;
        IsNew = existing is null;

        if (existing is not null)
        {
            Name = existing.Name;
            Domains = existing.Domains;
            SiteType = existing.SiteType;
            RootPath = existing.RootPath;
            ProxyTarget = existing.ProxyTarget;
            HttpPort = existing.HttpPort;
            SslEnabled = existing.SslEnabled;
            HttpsPort = existing.HttpsPort;
            CertificatePath = existing.CertificatePath;
            CertificateKeyPath = existing.CertificateKeyPath;
            RedirectHttpToHttps = existing.RedirectHttpToHttps;
            SpaFallback = existing.SpaFallback;
            IndexFiles = existing.IndexFiles;
            AccessLogEnabled = existing.AccessLogEnabled;
            AccessLogPath = existing.AccessLogPath;
            ErrorLogPath = existing.ErrorLogPath;
            ErrorLogLevel = existing.ErrorLogLevel;
        }
    }

    public bool IsNew { get; }
    public string Title => IsNew ? "新增 Nginx 站点" : "编辑 Nginx 站点";
    public IReadOnlyList<string> ErrorLogLevels { get; } =
        new[] { "debug", "info", "notice", "warn", "error", "crit", "alert", "emerg" };
    public string Subtitle => "站点保存到 HostsManage 的独立清单，不会覆盖你现有的 nginx 配置。";
    public string SaveText => IsNew ? "创建站点" : "保存修改";
    public NginxSite? Result { get; private set; }

    public bool IsStaticSite
    {
        get => SiteType == NginxSiteType.Static;
        set
        {
            if (value)
            {
                SiteType = NginxSiteType.Static;
            }
        }
    }

    public bool IsReverseProxy
    {
        get => SiteType == NginxSiteType.ReverseProxy;
        set
        {
            if (value)
            {
                SiteType = NginxSiteType.ReverseProxy;
            }
        }
    }

    public event Action<bool>? CloseRequested;

    partial void OnSiteTypeChanged(NginxSiteType value)
    {
        OnPropertyChanged(nameof(IsStaticSite));
        OnPropertyChanged(nameof(IsReverseProxy));
    }

    partial void OnSslEnabledChanged(bool value)
    {
        if (!value)
        {
            CertificateWarning = string.Empty;
            HasCertificateWarning = false;
        }
    }

    partial void OnCertificatePathChanged(string value) => ResetCertificateState();

    partial void OnCertificateKeyPathChanged(string value) => ResetCertificateState();

    [RelayCommand]
    private void BrowseRoot()
    {
        var folder = _dialogs.PickFolder("选择网站根目录", RootPath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            RootPath = folder;
        }
    }

    [RelayCommand]
    private void BrowseCertificate()
    {
        var file = _dialogs.PickFile(
            "选择 SSL 证书（PEM/CRT）",
            "证书文件|*.crt;*.pem;*.cer|所有文件|*.*",
            Path.GetDirectoryName(CertificatePath));
        if (!string.IsNullOrWhiteSpace(file))
        {
            CertificatePath = file;
        }
    }

    [RelayCommand]
    private void BrowseCertificateKey()
    {
        var file = _dialogs.PickFile(
            "选择 SSL 私钥（PEM/KEY）",
            "私钥文件|*.key;*.pem|所有文件|*.*",
            Path.GetDirectoryName(CertificateKeyPath));
        if (!string.IsNullOrWhiteSpace(file))
        {
            CertificateKeyPath = file;
        }
    }

    [RelayCommand]
    private async Task ValidateCertificateAsync()
    {
        if (string.IsNullOrWhiteSpace(CertificatePath) || string.IsNullOrWhiteSpace(CertificateKeyPath))
        {
            SetError("请先选择证书和私钥文件。");
            return;
        }

        var domainsToCheck = NginxDomainHelper.ParseUnchecked(Domains);
        var result = await _certificates.ValidateAsync(CertificatePath, CertificateKeyPath, domainsToCheck);
        ApplyCertificateResult(result);
    }

    [RelayCommand]
    private async Task GenerateSelfSignedAsync()
    {
        if (IsGeneratingCertificate)
        {
            return;
        }

        if (!NginxDomainHelper.TryNormalize(Domains, out var normalized, out var domainList, out var error))
        {
            SetError(error);
            return;
        }

        IsGeneratingCertificate = true;
        try
        {
            Domains = normalized;
            var generated = await _certificates.GenerateSelfSignedAsync(domainList);
            CertificatePath = generated.CertificatePath;
            CertificateKeyPath = generated.KeyPath;
            CertificateSummary = BuildCertificateSummary(generated.Info);
            HasCertificateSummary = true;
            CertificateWarning = "已生成自签名证书，仅建议用于本地开发环境。";
            HasCertificateWarning = true;
            IsCertificateValid = true;
            ValidationMessage = string.Empty;
            HasValidationError = false;
        }
        catch (Exception ex)
        {
            SetError($"生成自签名证书失败：{ex.Message}");
        }
        finally
        {
            IsGeneratingCertificate = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving)
        {
            return;
        }

        ClearError();
        if (!int.TryParse(HttpPort.ToString(CultureInfo.InvariantCulture), out var httpPort) ||
            httpPort is < 1 or > 65535)
        {
            SetError("HTTP 端口必须是 1-65535 之间的数字。");
            return;
        }

        if (!int.TryParse(HttpsPort.ToString(CultureInfo.InvariantCulture), out var httpsPort) ||
            httpsPort is < 1 or > 65535)
        {
            SetError("HTTPS 端口必须是 1-65535 之间的数字。");
            return;
        }

        var draft = _existing?.Clone(keepIdentity: true) ?? new NginxSite
        {
            Id = Guid.NewGuid(),
            State = NginxSiteState.Enabled,
            CreatedAt = DateTime.Now
        };

        draft.Name = Name.Trim();
        draft.Domains = Domains.Trim();
        draft.SiteType = SiteType;
        draft.RootPath = RootPath.Trim().Trim('"');
        draft.ProxyTarget = ProxyTarget.Trim();
        draft.HttpPort = httpPort;
        draft.SslEnabled = SslEnabled;
        draft.HttpsPort = httpsPort;
        draft.CertificatePath = CertificatePath.Trim().Trim('"');
        draft.CertificateKeyPath = CertificateKeyPath.Trim().Trim('"');
        draft.RedirectHttpToHttps = RedirectHttpToHttps;
        draft.SpaFallback = SpaFallback;
        draft.IndexFiles = string.IsNullOrWhiteSpace(IndexFiles) ? "index.html index.htm" : IndexFiles.Trim();
        draft.AccessLogEnabled = AccessLogEnabled;
        draft.AccessLogPath = AccessLogPath.Trim().Trim('"');
        draft.ErrorLogPath = ErrorLogPath.Trim().Trim('"');
        draft.ErrorLogLevel = ErrorLogLevels.Contains(ErrorLogLevel) ? ErrorLogLevel : "warn";
        draft.UpdatedAt = DateTime.Now;

        var errors = NginxSiteValidator.Validate(draft, _siblings, IsNew);
        if (errors.Count > 0)
        {
            SetError(string.Join(Environment.NewLine, errors));
            return;
        }

        if (draft.SslEnabled)
        {
            IsSaving = true;
            try
            {
                var validation = await _certificates.ValidateAsync(
                    draft.CertificatePath,
                    draft.CertificateKeyPath,
                    draft.DomainList);
                ApplyCertificateResult(validation);
                if (!validation.IsValid)
                {
                    SetError(validation.Message);
                    return;
                }
            }
            finally
            {
                IsSaving = false;
            }
        }

        Result = draft;
        CloseRequested?.Invoke(true);
    }

    private void ApplyCertificateResult(CertificateValidationResult result)
    {
        if (result.Info is not null)
        {
            CertificateSummary = BuildCertificateSummary(result.Info);
            HasCertificateSummary = true;
            IsCertificateValid = result.IsValid;
        }
        else
        {
            CertificateSummary = string.Empty;
            HasCertificateSummary = false;
            IsCertificateValid = false;
        }

        if (result.EffectiveWarnings.Count > 0)
        {
            CertificateWarning = string.Join(Environment.NewLine, result.EffectiveWarnings);
            HasCertificateWarning = true;
        }
        else
        {
            CertificateWarning = string.Empty;
            HasCertificateWarning = false;
        }

        if (!result.IsValid)
        {
            SetError(result.Message);
        }
        else
        {
            ClearError();
        }
    }

    private void ResetCertificateState()
    {
        CertificateSummary = string.Empty;
        HasCertificateSummary = false;
        CertificateWarning = string.Empty;
        HasCertificateWarning = false;
        IsCertificateValid = false;
    }

    private void SetError(string message)
    {
        ValidationMessage = message;
        HasValidationError = true;
    }

    private void ClearError()
    {
        ValidationMessage = string.Empty;
        HasValidationError = false;
    }

    private static string BuildCertificateSummary(CertificateInfo info)
    {
        var dns = info.DnsNames.Count == 0 ? "未声明 SAN" : string.Join(", ", info.DnsNames);
        return $"主题：{info.Subject}\n颁发者：{info.Issuer}\n有效期：{info.NotBefore:yyyy-MM-dd} 至 {info.NotAfter:yyyy-MM-dd}（{info.ExpiryText}）\nSAN：{dns}";
    }
}
