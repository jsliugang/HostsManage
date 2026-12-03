using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class CertificateViewModel : PageViewModel
{
    private readonly SslCertificateService _certificates;
    private readonly NginxSiteService _nginxSites;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;

    [ObservableProperty]
    private ObservableCollection<SslCertificateRecord> certificates = new();

    [ObservableProperty]
    private SslCertificateRecord? selectedCertificate;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string busyMessage = string.Empty;

    [ObservableProperty]
    private string statusSummary = "正在读取证书...";

    [ObservableProperty]
    private bool hasCertificates;

    [ObservableProperty]
    private bool showEmptyState;

    [ObservableProperty]
    private bool winAcmeAvailable;

    [ObservableProperty]
    private string winAcmePath = string.Empty;

    public CertificateViewModel(
        SslCertificateService certificates,
        NginxSiteService nginxSites,
        IUserDialogService dialogs,
        INotificationService notifications)
    {
        _certificates = certificates;
        _nginxSites = nginxSites;
        _dialogs = dialogs;
        _notifications = notifications;
    }

    public override string Title => "SSL 证书";
    public override string Subtitle => "Let's Encrypt DNS-01 申请、续签、导出与 Nginx 部署";
    public override string Glyph => "\uE72E";

    public override Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private async Task AddCertificateAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var sites = await _nginxSites.GetSitesAsync();
        var result = _dialogs.ShowSslCertificateEditor(sites);
        if (result is null)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "开始申请 Let's Encrypt 证书",
                $"域名：{result.Record.DomainsDisplay}\n" +
                $"服务商：{result.Record.ProviderText}\n" +
                $"环境：{(result.Record.UseStaging ? "Staging 测试环境" : "Production 正式环境")}\n\n" +
                "DNS-01 验证会调用所选 DNS 服务商 API 创建 TXT 记录，申请过程可能需要几分钟。继续吗？",
                "开始申请",
                danger: false))
        {
            return;
        }

        await RunOperationAsync(
            () => _certificates.IssueAsync(result.Record, result.Credentials),
            "正在通过 DNS-01 申请证书，请勿关闭程序...");
    }

    [RelayCommand]
    private async Task RenewAsync(SslCertificateRecord? record)
    {
        if (record is null || IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "续签 Let's Encrypt 证书",
                $"将续签：{record.DomainsDisplay}\n\n" +
                "续签会调用 win-acme 的已保存续期记录和 DNS API 凭据。继续吗？",
                "开始续签",
                danger: false))
        {
            return;
        }

        await RunOperationAsync(
            () => _certificates.RenewAsync(record),
            "正在续签证书，请勿关闭程序...");
    }

    [RelayCommand]
    private async Task ExportAsync(SslCertificateRecord? record)
    {
        if (record is null || IsBusy)
        {
            return;
        }

        var folder = _dialogs.PickFolder("选择证书导出目录", Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        await RunOperationAsync(
            () => _certificates.ExportAsync(record, folder, createZip: false),
            "正在导出证书...");
    }

    [RelayCommand]
    private void OpenCertificateFolder(SslCertificateRecord? record)
    {
        if (record is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(record.CertificateDirectory) || !Directory.Exists(record.CertificateDirectory))
        {
            _notifications.Warning("证书目录还不存在，请先申请证书。");
            return;
        }

        _dialogs.OpenFolder("Let's Encrypt 证书目录", record.CertificateDirectory);
    }

    [RelayCommand]
    private async Task DeleteAsync(SslCertificateRecord? record)
    {
        if (record is null || IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "删除 SSL 证书记录",
                $"确定删除“{record.DomainsDisplay}”的证书记录和本地证书文件吗？\n\n" +
                "已经部署到 Nginx 的站点配置不会自动回滚。",
                "删除记录和文件",
                danger: true))
        {
            return;
        }

        await RunOperationAsync(
            () => _certificates.DeleteAsync(record, deleteFiles: true),
            "正在删除证书...");
    }

    [RelayCommand]
    private async Task InstallAutoRenewTaskAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "安装自动续签计划任务",
                "将创建 Windows 计划任务“HostsManage SSL Auto Renew”，每天 03:15 以最高权限运行：\n\n" +
                "HostsManage.exe --renew-certificates\n\n" +
                "需要管理员权限，并且运行账户必须能解密当前用户保存的 DNS 凭据。继续吗？",
                "安装计划任务",
                danger: false))
        {
            return;
        }

        await RunOperationAsync(
            () => _certificates.InstallAutoRenewTaskAsync(),
            "正在安装计划任务...");
    }

    private async Task LoadAsync()
    {
        try
        {
            var records = await _certificates.GetRecordsAsync();
            Certificates.Clear();
            foreach (var record in records.OrderBy(record => record.NotAfter ?? DateTime.MaxValue))
            {
                Certificates.Add(record);
            }

            HasCertificates = Certificates.Count > 0;
            ShowEmptyState = !HasCertificates;
            var expiring = Certificates.Count(record =>
                record.Status is CertificateLifecycleStatus.Expiring or CertificateLifecycleStatus.Expired);
            StatusSummary = HasCertificates
                ? $"共 {Certificates.Count} 张证书 · {expiring} 张需要关注"
                : "还没有证书记录";
            SelectedCertificate ??= Certificates.FirstOrDefault();
            WinAcmeAvailable = _certificates.IsWinAcmeAvailable;
            WinAcmePath = _certificates.WinAcmePath;
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取 SSL 证书失败：{ex.Message}");
            StatusSummary = "读取证书失败";
        }
    }

    private async Task RunOperationAsync(Func<Task<SslOperationResult>> operation, string busyMessage)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        BusyMessage = busyMessage;
        try
        {
            var result = await operation();
            if (result.Success)
            {
                _notifications.Success(result.Message);
            }
            else
            {
                _notifications.Error(result.Message + (string.IsNullOrWhiteSpace(result.Details)
                    ? string.Empty
                    : Environment.NewLine + result.Details));
            }

            await LoadAsync();
        }
        catch (Exception ex)
        {
            _notifications.Error($"操作失败：{ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }
}
