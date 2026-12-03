using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class DashboardViewModel : PageViewModel
{
    private readonly HostsFileService _hostsFileService;
    private readonly NginxSiteService _nginxSites;
    private readonly DnsService _dnsService;
    private readonly ElevationService _elevation;
    private readonly AppPaths _paths;
    private readonly INotificationService _notifications;
    private readonly IUserDialogService _dialogs;

    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private int totalHosts;
    [ObservableProperty] private int enabledHosts;
    [ObservableProperty] private int disabledHosts;
    [ObservableProperty] private int warningHosts;
    [ObservableProperty] private int totalSites;
    [ObservableProperty] private int enabledSites;
    [ObservableProperty] private int pausedSites;
    [ObservableProperty] private int disabledSites;
    [ObservableProperty] private int sslSites;
    [ObservableProperty] private bool nginxRunning;
    [ObservableProperty] private bool nginxConfigured;
    [ObservableProperty] private bool includeReady;
    [ObservableProperty] private string nginxVersion = "未配置";
    [ObservableProperty] private string nginxPath = string.Empty;
    [ObservableProperty] private string nginxStatusText = "未配置";
    [ObservableProperty] private string lastRefreshedText = "尚未刷新";
    [ObservableProperty] private string hostsStateText = "0 条记录";

    public DashboardViewModel(
        HostsFileService hostsFileService,
        NginxSiteService nginxSites,
        DnsService dnsService,
        ElevationService elevation,
        AppPaths paths,
        INotificationService notifications,
        IUserDialogService dialogs)
    {
        _hostsFileService = hostsFileService;
        _nginxSites = nginxSites;
        _dnsService = dnsService;
        _elevation = elevation;
        _paths = paths;
        _notifications = notifications;
        _dialogs = dialogs;
    }

    public override string Title => "总览";
    public override string Subtitle => "Hosts 与 Nginx 本地开发环境的一站式控制台";
    public override string Glyph => "\uE80F";

    public bool IsAdministrator => _elevation.IsAdministrator;
    public bool IsStandardUser => !_elevation.IsAdministrator;
    public string PermissionText => _elevation.PermissionText;
    public string HostsPath => _hostsFileService.HostsPath;
    public string AppDataPath => _paths.RootDirectory;
    public string NginxConfigPath => _nginxSites.GetPaths().ConfigPath;
    public string HostsEnabledRatio => TotalHosts == 0 ? "暂无记录" : $"{EnabledHosts} 条已启用";

    public override async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var hostsTask = _hostsFileService.LoadAsync();
            var sitesTask = _nginxSites.GetSitesAsync();
            var environmentTask = _nginxSites.GetEnvironmentAsync();
            await Task.WhenAll(hostsTask, sitesTask, environmentTask);

            var document = await hostsTask;
            var sites = await sitesTask;
            var environment = await environmentTask;

            TotalHosts = document.Entries.Count;
            EnabledHosts = document.Entries.Count(entry => entry.IsEnabled);
            DisabledHosts = TotalHosts - EnabledHosts;
            WarningHosts = document.Entries.Count(entry => entry.HasWarning);
            HostsStateText = TotalHosts == 0 ? "暂无记录" : $"{EnabledHosts} 启用 · {DisabledHosts} 停用";
            OnPropertyChanged(nameof(HostsEnabledRatio));

            TotalSites = sites.Count;
            EnabledSites = sites.Count(site => site.State == NginxSiteState.Enabled);
            PausedSites = sites.Count(site => site.State == NginxSiteState.Paused);
            DisabledSites = sites.Count(site => site.State == NginxSiteState.Disabled);
            SslSites = sites.Count(site => site.SslEnabled);

            NginxConfigured = environment.IsConfigured;
            NginxRunning = environment.IsRunning;
            IncludeReady = environment.IncludeConfigured;
            NginxPath = environment.Paths.HasRoot ? environment.Paths.RootPath : "尚未配置";
            NginxVersion = string.IsNullOrWhiteSpace(environment.Version)
                ? environment.IsConfigured ? "版本未知" : "未配置"
                : "nginx " + environment.Version;
            NginxStatusText = environment.IsConfigured
                ? environment.IsRunning ? "运行中" : "已停止"
                : "未配置";
            LastRefreshedText = $"刷新于 {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取环境状态失败：{ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RefreshDashboardAsync() => await RefreshAsync();

    [RelayCommand]
    private async Task FlushDnsAsync()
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

    [RelayCommand]
    private void OpenHostsFile()
    {
        if (!File.Exists(_hostsFileService.HostsPath))
        {
            _notifications.Error("找不到 hosts 文件。");
            return;
        }

        OpenWithNotepad(_hostsFileService.HostsPath);
    }

    [RelayCommand]
    private void OpenNginxConfig()
    {
        var path = _nginxSites.GetPaths().ConfigPath;
        if (!File.Exists(path))
        {
            _notifications.Warning("尚未配置有效的 nginx.conf 路径。请先到“设置”中配置 Nginx。");
            return;
        }

        OpenWithNotepad(path);
    }

    [RelayCommand]
    private void OpenNginxFolder()
    {
        var paths = _nginxSites.GetPaths();
        if (!paths.HasRoot || !Directory.Exists(paths.RootPath))
        {
            _notifications.Warning("Nginx 目录尚未配置。");
            return;
        }

        OpenPath(paths.RootPath);
    }

    [RelayCommand]
    private void OpenAppData()
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        OpenPath(_paths.RootDirectory);
    }

    [RelayCommand]
    private async Task ReloadNginxAsync()
    {
        var result = await _nginxSites.ReloadAsync();
        PresentResult(result);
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
                "保存 hosts 或操作系统目录中的 Nginx 需要管理员权限。\n\n是否现在重新启动？",
                "重新启动",
                danger: false))
        {
            return;
        }

        var result = _elevation.RestartElevated();
        if (result.Started)
        {
            await Task.Delay(200);
            System.Windows.Application.Current.Shutdown();
        }
        else
        {
            _notifications.Warning(result.Message);
        }
    }

    private void PresentResult(NginxOperationResult result)
    {
        if (!result.Success)
        {
            _notifications.Error(result.Message);
        }
        else if (result.Warning)
        {
            _notifications.Warning(result.Message);
        }
        else
        {
            _notifications.Success(result.Message);
        }
    }

    private void OpenWithNotepad(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "notepad.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _notifications.Error($"打开文件失败：{ex.Message}");
        }
    }

    private void OpenPath(string path)
    {
        _dialogs.OpenFolder("打开目录", path);
    }
}
