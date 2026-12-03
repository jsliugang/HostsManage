using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DnsService _dnsService;
    private readonly ElevationService _elevation;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly DispatcherTimer _toastTimer;
    private bool _suppressActivation;

    [ObservableProperty]
    private NavigationItem? selectedNavigation;

    [ObservableProperty]
    private PageViewModel? currentPage;

    [ObservableProperty]
    private bool isToastVisible;

    [ObservableProperty]
    private string toastTitle = string.Empty;

    [ObservableProperty]
    private string toastMessage = string.Empty;

    [ObservableProperty]
    private NotificationKind toastKind = NotificationKind.Info;

    [ObservableProperty]
    private bool isBusy;

    public MainViewModel(
        DashboardViewModel dashboard,
        HostsViewModel hosts,
        NginxViewModel nginx,
        CertificateViewModel certificates,
        PortForwardingViewModel portForwarding,
        NotesViewModel notes,
        KnowledgeViewModel knowledge,
        SettingsViewModel settings,
        DnsService dnsService,
        ElevationService elevation,
        IUserDialogService dialogs,
        INotificationService notifications)
    {
        _dnsService = dnsService;
        _elevation = elevation;
        _dialogs = dialogs;
        _notifications = notifications;

        NavigationItems = new ObservableCollection<NavigationItem>
        {
            new("\uE80F", "总览", "环境状态与快捷操作", dashboard),
            new("\uE774", "Hosts 管理", "域名映射与 DNS 刷新", hosts),
            new("\uE968", "Nginx 站点", "本地网站与 SSL", nginx),
            new("\uE72E", "SSL 证书", "Let's Encrypt 申请与续签", certificates),
            new("\uE8AB", "端口转发", "IPv4 TCP 端口映射", portForwarding),
            new("\uE70B", "运维笔记", "多级文件夹与自动保存", notes),
            new("\uE82D", "Nginx 知识库", "命令、配置与进阶示例", knowledge),
            new("\uE713", "设置", "路径、备份与权限", settings)
        };

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _toastTimer.Tick += (_, _) =>
        {
            IsToastVisible = false;
            _toastTimer.Stop();
        };

        WeakReferenceMessenger.Default.Register<AppNotificationMessage>(
            this,
            static (recipient, message) => ((MainViewModel)recipient).ReceiveNotification(message));
    }

    public ObservableCollection<NavigationItem> NavigationItems { get; }

    public bool IsAdministrator => _elevation.IsAdministrator;
    public bool IsStandardUser => !_elevation.IsAdministrator;
    public string PermissionText => _elevation.PermissionText;
    public string AppVersion => "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    public string AdminHint => _elevation.PermissionHint;

    public async Task InitializeAsync()
    {
        _suppressActivation = true;
        SelectedNavigation = NavigationItems[0];
        CurrentPage = NavigationItems[0].Page;
        _suppressActivation = false;
        await ActivatePageAsync(CurrentPage);

        if (!_elevation.IsAdministrator && _elevation.IsInAdministratorsGroup)
        {
            _notifications.Warning(
                $"当前为受限管理员（完整性级别：{_elevation.IntegrityText}），Windows 不允许写入 hosts。请在设置中查看权限诊断并提权。");
        }
    }

    partial void OnSelectedNavigationChanged(NavigationItem? value)
    {
        if (value is null)
        {
            return;
        }

        CurrentPage = value.Page;
        if (!_suppressActivation)
        {
            _ = ActivatePageAsync(value.Page);
        }
    }

    private async Task ActivatePageAsync(PageViewModel? page)
    {
        if (page is null)
        {
            return;
        }

        try
        {
            await page.RefreshAsync();
        }
        catch (Exception ex)
        {
            _notifications.Error($"加载页面失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        var settings = NavigationItems.FirstOrDefault(item => item.Title == "设置");
        if (settings is not null)
        {
            SelectedNavigation = settings;
        }
    }

    [RelayCommand]
    private async Task RefreshPageAsync()
    {
        await ActivatePageAsync(CurrentPage);
    }

    [RelayCommand]
    private async Task FlushDnsAsync()
    {
        try
        {
            var result = await _dnsService.FlushAsync();
            if (result.Success)
            {
                _notifications.Success(result.Message);
            }
            else
            {
                _notifications.Error(result.Message);
            }
        }
        catch (Exception ex)
        {
            _notifications.Error($"刷新 DNS 失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task RestartAsAdminAsync()
    {
        if (IsAdministrator)
        {
            _notifications.Info("当前已经是管理员权限。");
            return;
        }

        if (!_dialogs.Confirm(
                "以管理员身份重新启动",
                $"当前权限状态：{PermissionText}（完整性级别：{_elevation.IntegrityText}）。\n\n" +
                "读取 hosts 不需要管理员权限；保存 hosts、修改 Nginx 系统目录或启动/停止 Nginx 时建议使用有效管理员权限。\n\n" +
                "是否现在以管理员身份重新启动 HostsManage？",
                "重新启动",
                "稍后",
                danger: false))
        {
            return;
        }

        var result = _elevation.RestartElevated();
        if (result.Started)
        {
            await Task.Delay(200);
            Application.Current.Shutdown();
        }
        else
        {
            _notifications.Warning(result.Message);
        }
    }

    [RelayCommand]
    private void DismissToast()
    {
        _toastTimer.Stop();
        IsToastVisible = false;
    }

    private void ReceiveNotification(AppNotificationMessage message)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => ShowToast(message));
            return;
        }

        ShowToast(message);
    }

    private void ShowToast(AppNotificationMessage message)
    {
        ToastMessage = message.Message;
        ToastKind = message.Kind;
        ToastTitle = message.Kind switch
        {
            NotificationKind.Success => "操作成功",
            NotificationKind.Warning => "请注意",
            NotificationKind.Error => "操作失败",
            _ => "提示"
        };
        IsToastVisible = true;

        _toastTimer.Stop();
        _toastTimer.Start();
    }
}
