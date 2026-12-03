using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public sealed record SiteFilterOption(SiteFilterKind Kind, string Label);

public partial class NginxViewModel : PageViewModel
{
    private readonly NginxSiteService _nginxSites;
    private readonly AppSettingsService _settings;
    private readonly ElevationService _elevation;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly List<NginxSite> _allSites = new();
    private bool _suppressAutoReloadSave;

    [ObservableProperty]
    private ObservableCollection<NginxSite> sites = new();

    [ObservableProperty]
    private ObservableCollection<NginxExternalConfig> externalConfigs = new();

    [ObservableProperty]
    private bool hasExternalConfigs;

    [ObservableProperty]
    private string externalConfigSummary = string.Empty;

    [ObservableProperty]
    private string externalCountText = "0 个文件";

    [ObservableProperty]
    private bool showEmptyState;

    [ObservableProperty]
    private SiteFilterOption selectedFilter;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private NginxSite? selectedSite;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool hasSites;

    [ObservableProperty]
    private string emptyMessage = "还没有 Nginx 站点";

    [ObservableProperty]
    private string statusSummary = "正在读取站点...";

    [ObservableProperty]
    private string lastUpdatedText = string.Empty;

    [ObservableProperty]
    private bool nginxConfigured;

    [ObservableProperty]
    private bool nginxRunning;

    [ObservableProperty]
    private bool includeReady;

    [ObservableProperty]
    private string includeStatusText = "未初始化";

    [ObservableProperty]
    private string nginxVersion = "未配置";

    [ObservableProperty]
    private string nginxStatusText = "未配置";

    [ObservableProperty]
    private string nginxPathText = "尚未配置 Nginx 目录";

    [ObservableProperty]
    private string configPathText = string.Empty;

    [ObservableProperty]
    private string managedSitesPathText = string.Empty;

    [ObservableProperty]
    private bool autoReload = true;

    [ObservableProperty]
    private bool isAdministrator;

    [ObservableProperty]
    private string lastOperationDetails = string.Empty;

    [ObservableProperty]
    private string lastOperationSummary = string.Empty;

    [ObservableProperty]
    private bool hasOperationDetails;

    public NginxViewModel(
        NginxSiteService nginxSites,
        AppSettingsService settings,
        ElevationService elevation,
        IUserDialogService dialogs,
        INotificationService notifications)
    {
        _nginxSites = nginxSites;
        _settings = settings;
        _elevation = elevation;
        _dialogs = dialogs;
        _notifications = notifications;

        FilterOptions = new[]
        {
            new SiteFilterOption(SiteFilterKind.All, "全部站点"),
            new SiteFilterOption(SiteFilterKind.Enabled, "已启用"),
            new SiteFilterOption(SiteFilterKind.Paused, "已暂停"),
            new SiteFilterOption(SiteFilterKind.Disabled, "已停用"),
            new SiteFilterOption(SiteFilterKind.Ssl, "SSL 站点")
        };
        selectedFilter = FilterOptions[0];
        IsAdministrator = _elevation.IsAdministrator;
    }

    public override string Title => "Nginx 站点";
    public override string Subtitle => "管理本地网站、反向代理与 HTTPS 证书";
    public override string Glyph => "\uE968";

    public IReadOnlyList<SiteFilterOption> FilterOptions { get; }
    public bool IsStandardUser => !_elevation.IsAdministrator;
    public bool HasSslSites => _allSites.Any(site => site.SslEnabled);

    public override async Task RefreshAsync() => await LoadCoreAsync();

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterChanged(SiteFilterOption value) => ApplyFilter();

    partial void OnAutoReloadChanged(bool value)
    {
        if (_suppressAutoReloadSave)
        {
            return;
        }

        _ = SaveAutoReloadAsync(value);
    }

    [RelayCommand]
    private async Task RefreshSitesAsync() => await LoadCoreAsync(showSuccess: true);

    [RelayCommand]
    private void PreviewExternalConfig(NginxExternalConfig? config)
    {
        if (config is null)
        {
            return;
        }

        try
        {
            var content = File.ReadAllText(config.FullPath);
            _dialogs.ShowTextPreview(
                $"外部配置 · {config.FileName}",
                $"{config.FullPath}（只读预览，不会修改）",
                content);
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取外部配置失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ImportExternalConfigAsync(NginxExternalConfig? config)
    {
        if (config is null || IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "原样登记外部 Nginx 配置",
                $"将登记“{config.FileName}”为只读站点。\n\n" +
                "此操作不会修改、移动或重写原配置文件；所有 location、缓存、http2 等自定义指令均原样保留。\n" +
                "登记后可在站点列表中查看和预览，但状态与内容需直接维护原配置文件。\n\n" +
                "继续登记吗？",
                "原样登记",
                danger: false))
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.ImportSiteAsync(config.ToSiteDraft(), config.FullPath));
    }

    [RelayCommand]
    private async Task AddSiteAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var site = _dialogs.ShowNginxSiteEditor(null, _allSites, _settings.Current.NginxRootPath);
        if (site is null)
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.SaveSiteAsync(site, isNew: true));
    }

    [RelayCommand]
    private async Task EditSiteAsync(NginxSite? site)
    {
        if (site is null || IsBusy)
        {
            return;
        }

        if (site.IsRawConfig)
        {
            _notifications.Warning("该站点是原样登记的只读配置，请直接编辑原始 .conf 文件。");
            return;
        }

        var edited = _dialogs.ShowNginxSiteEditor(site.Clone(), _allSites, _settings.Current.NginxRootPath);
        if (edited is null)
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.SaveSiteAsync(edited, isNew: false));
    }

    [RelayCommand]
    private async Task EnableSiteAsync(NginxSite? site)
    {
        if (site is null || IsBusy)
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.ChangeStateAsync(site.Id, NginxSiteState.Enabled));
    }

    [RelayCommand]
    private async Task PauseSiteAsync(NginxSite? site)
    {
        if (site is null || IsBusy)
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.ChangeStateAsync(site.Id, NginxSiteState.Paused));
    }

    [RelayCommand]
    private async Task DisableSiteAsync(NginxSite? site)
    {
        if (site is null || IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "停用 Nginx 站点",
                $"停用站点“{site.Name}”后，其 server 配置将从 Nginx 中移除，域名将无法访问。\n\n继续吗？",
                "停用站点",
                danger: true))
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.ChangeStateAsync(site.Id, NginxSiteState.Disabled));
    }

    [RelayCommand]
    private async Task DeleteSiteAsync(NginxSite? site)
    {
        if (site is null || IsBusy)
        {
            return;
        }

        var isRaw = site.IsRawConfig;
        var title = isRaw ? "取消原样配置登记" : "删除 Nginx 站点";
        var message = isRaw
            ? $"确定取消“{site.Name}”的登记吗？\n\n原配置文件 {site.ConfigFileName} 不会被删除或修改。"
            : $"确定删除站点“{site.Name}”吗？\n\n这会删除对应的 HostsManage 站点配置和生成的 Nginx 配置文件。";
        if (!_dialogs.Confirm(title, message, isRaw ? "取消登记" : "删除站点", danger: !isRaw))
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.DeleteSiteAsync(site.Id));
    }

    [RelayCommand]
    private void PreviewSite(NginxSite? site)
    {
        if (site is null)
        {
            return;
        }

        if (site.IsRawConfig)
        {
            try
            {
                var content = File.ReadAllText(_nginxSites.GetExpectedConfigPath(site));
                _dialogs.ShowTextPreview(
                    $"原样配置 · {site.Name}",
                    "这是当前磁盘上的原始配置文件，HostsManage 不会重写它。",
                    content);
            }
            catch (Exception ex)
            {
                _notifications.Error($"读取配置文件失败：{ex.Message}");
            }

            return;
        }

        _dialogs.ShowTextPreview(
            $"配置预览 · {site.Name}",
            "这是 HostsManage 将写入 hostsmanage.d 的 nginx server 配置。",
            _nginxSites.BuildPreview(site));
    }

    [RelayCommand]
    private async Task ReloadNginxAsync()
    {
        await RunOperationAsync(() => _nginxSites.ReloadAsync());
    }

    [RelayCommand]
    private async Task TestNginxConfigAsync()
    {
        await RunOperationAsync(() => _nginxSites.TestAsync());
    }

    [RelayCommand]
    private async Task StartNginxAsync()
    {
        await RunOperationAsync(() => _nginxSites.StartNginxAsync());
    }

    [RelayCommand]
    private async Task StopNginxAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (NginxRunning && !_dialogs.Confirm(
                "停止 Nginx",
                "停止 Nginx 后，本机所有 Nginx 站点都将不可访问。确定继续吗？",
                "停止 Nginx",
                danger: true))
        {
            return;
        }

        await RunOperationAsync(() => _nginxSites.StopNginxAsync());
    }

    [RelayCommand]
    private async Task InitializeIntegrationAsync()
    {
        await RunOperationAsync(() => _nginxSites.EnsureIntegrationAsync());
    }

    [RelayCommand]
    private void OpenSiteConfig(NginxSite? site)
    {
        if (site is null)
        {
            return;
        }

        var path = _nginxSites.GetExpectedConfigPath(site);
        if (!File.Exists(path))
        {
            _notifications.Warning("该站点尚未生成配置文件。请先启用站点并确认 Nginx 目录配置。");
            return;
        }

        OpenWithNotepad(path);
    }

    [RelayCommand]
    private void OpenSiteContent(NginxSite? site)
    {
        if (site is null)
        {
            return;
        }

        if (site.SiteType == NginxSiteType.Static && Directory.Exists(site.RootPath))
        {
            OpenPath(site.RootPath);
            return;
        }

        var paths = _nginxSites.GetPaths();
        if (paths.IsConfigured)
        {
            OpenPath(paths.RootPath);
        }
        else
        {
            _notifications.Warning("路径不存在或 Nginx 尚未配置。");
        }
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
    private void OpenManagedSitesFolder()
    {
        var paths = _nginxSites.GetPaths();
        if (!paths.HasRoot)
        {
            _notifications.Warning("Nginx 目录尚未配置。");
            return;
        }

        try
        {
            Directory.CreateDirectory(paths.ManagedSitesDirectory);
        }
        catch (Exception ex)
        {
            _notifications.Error($"无法创建/访问受管配置目录：{ex.Message}");
            return;
        }

        OpenPath(paths.ManagedSitesDirectory);
    }

    [RelayCommand]
    private void CopyOperationDetails()
    {
        if (string.IsNullOrWhiteSpace(LastOperationDetails))
        {
            return;
        }

        Clipboard.SetText(LastOperationDetails);
        _notifications.Success("操作详情已复制到剪贴板。");
    }

    [RelayCommand]
    private void DismissOperationDetails()
    {
        HasOperationDetails = false;
        LastOperationDetails = string.Empty;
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
                "需要管理员权限",
                "Nginx 安装在受保护目录或需要管理系统服务时，请以管理员身份运行。\n\n是否重新启动？",
                "重新启动",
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

    private async Task LoadCoreAsync(bool showSuccess = false)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await LoadDataAsync();
            if (showSuccess)
            {
                _notifications.Success("Nginx 站点状态已刷新。");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadDataAsync()
    {
        try
        {
            var sitesTask = _nginxSites.GetSitesAsync();
            var environmentTask = _nginxSites.GetEnvironmentAsync();
            await Task.WhenAll(sitesTask, environmentTask);
            var sites = await sitesTask;
            var environment = await environmentTask;

            _allSites.Clear();
            _allSites.AddRange(sites);
            ExternalConfigs.Clear();
            foreach (var external in _nginxSites.ScanExternalConfigs(sites))
            {
                ExternalConfigs.Add(external);
            }

            HasExternalConfigs = ExternalConfigs.Count > 0;
            ExternalCountText = $"{ExternalConfigs.Count} 个文件";
            ExternalConfigSummary = HasExternalConfigs
                ? $"在 hostsmanage.d 中发现 {ExternalConfigs.Count} 个未纳管配置，可预览或导入为受管站点。"
                : string.Empty;
            IsAdministrator = _elevation.IsAdministrator;
            _suppressAutoReloadSave = true;
            AutoReload = _settings.Current.AutoReloadNginx;
            _suppressAutoReloadSave = false;

            NginxConfigured = environment.IsConfigured;
            NginxRunning = environment.IsRunning;
            IncludeReady = environment.IncludeConfigured;
            IncludeStatusText = environment.IncludeConfigured ? "已初始化" : "未初始化";
            NginxPathText = environment.Paths.HasRoot ? environment.Paths.RootPath : "尚未配置 Nginx 目录";
            ConfigPathText = environment.Paths.HasRoot ? environment.Paths.ConfigPath : "未配置";
            ManagedSitesPathText = environment.Paths.HasRoot ? environment.Paths.ManagedSitesDirectory : "未配置";
            NginxVersion = string.IsNullOrWhiteSpace(environment.Version)
                ? environment.IsConfigured ? "版本未知" : string.Empty
                : "nginx " + environment.Version;
            NginxStatusText = environment.IsConfigured
                ? environment.IsRunning ? "运行中" : "已停止"
                : "未配置";

            ApplyFilter();
            LastUpdatedText = $"上次刷新 {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取 Nginx 站点失败：{ex.Message}");
        }
    }

    private void ApplyFilter()
    {
        var query = _allSites.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var keyword = SearchText.Trim();
            query = query.Where(site =>
                site.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                site.Domains.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                site.RootPath.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                site.ProxyTarget.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedFilter.Kind switch
        {
            SiteFilterKind.Enabled => query.Where(static site => site.State == NginxSiteState.Enabled),
            SiteFilterKind.Paused => query.Where(static site => site.State == NginxSiteState.Paused),
            SiteFilterKind.Disabled => query.Where(static site => site.State == NginxSiteState.Disabled),
            SiteFilterKind.Ssl => query.Where(static site => site.SslEnabled),
            _ => query
        };

        Sites.Clear();
        foreach (var site in query)
        {
            Sites.Add(site);
        }

        HasSites = Sites.Count > 0;
        ShowEmptyState = Sites.Count == 0 && ExternalConfigs.Count == 0;
        EmptyMessage = _allSites.Count == 0
            ? "还没有受管站点，点击“新增站点”创建第一个本地网站。"
            : "没有符合当前筛选条件的站点。";

        var enabled = _allSites.Count(static site => site.State == NginxSiteState.Enabled);
        var paused = _allSites.Count(static site => site.State == NginxSiteState.Paused);
        var disabled = _allSites.Count(static site => site.State == NginxSiteState.Disabled);
        var ssl = _allSites.Count(static site => site.SslEnabled);
        var externalPart = ExternalConfigs.Count > 0 ? $" · {ExternalConfigs.Count} 个外部配置" : string.Empty;
        StatusSummary = $"共 {_allSites.Count} 个站点 · {enabled} 启用 · {paused} 暂停 · {disabled} 停用 · {ssl} 个 SSL{externalPart}";
        OnPropertyChanged(nameof(HasSslSites));
    }

    private async Task RunOperationAsync(Func<Task<NginxOperationResult>> operation)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await operation();
            PresentResult(result);
            await LoadDataAsync();
        }
        catch (Exception ex)
        {
            _notifications.Error($"Nginx 操作失败：{ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void PresentResult(NginxOperationResult result)
    {
        LastOperationSummary = result.Message;
        LastOperationDetails = result.Details;
        HasOperationDetails = !string.IsNullOrWhiteSpace(result.Details);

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

    private async Task SaveAutoReloadAsync(bool value)
    {
        try
        {
            _settings.Current.AutoReloadNginx = value;
            await _settings.SaveAsync();
            _notifications.Success(value ? "已开启保存后自动重载 Nginx。" : "已暂停自动重载，请在需要时手动重载。");
        }
        catch (Exception ex)
        {
            _notifications.Error($"保存设置失败：{ex.Message}");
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
        _dialogs.OpenFolder("Nginx 目录", path);
    }
}
