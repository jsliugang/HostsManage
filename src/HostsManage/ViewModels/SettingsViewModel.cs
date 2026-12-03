using System.Diagnostics;
using System.Reflection;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class SettingsViewModel : PageViewModel
{
    private readonly AppSettingsService _settings;
    private readonly AppPaths _paths;
    private readonly HostsFileService _hostsService;
    private readonly NginxSiteService _nginxSites;
    private readonly NginxProcessService _nginxProcess;
    private readonly ElevationService _elevation;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;

    [ObservableProperty]
    private string nginxRootPath = string.Empty;

    [ObservableProperty]
    private bool autoReloadNginx = true;

    [ObservableProperty]
    private int maxBackups = 30;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string validationMessage = string.Empty;

    [ObservableProperty]
    private bool hasValidationMessage;

    [ObservableProperty]
    private string nginxExePath = string.Empty;

    [ObservableProperty]
    private string nginxConfigPath = string.Empty;

    [ObservableProperty]
    private string managedSitesDirectory = string.Empty;

    [ObservableProperty]
    private string nginxStatusText = "未检测";

    [ObservableProperty]
    private string nginxVersion = "版本未知";

    [ObservableProperty]
    private bool isNginxRunning;

    [ObservableProperty]
    private string includeStatusText = "未初始化";

    [ObservableProperty]
    private bool isAdministrator;

    [ObservableProperty]
    private int hostsBackupCount;

    [ObservableProperty]
    private int nginxBackupCount;

    public SettingsViewModel(
        AppSettingsService settings,
        AppPaths paths,
        HostsFileService hostsService,
        NginxSiteService nginxSites,
        NginxProcessService nginxProcess,
        ElevationService elevation,
        IUserDialogService dialogs,
        INotificationService notifications)
    {
        _settings = settings;
        _paths = paths;
        _hostsService = hostsService;
        _nginxSites = nginxSites;
        _nginxProcess = nginxProcess;
        _elevation = elevation;
        _dialogs = dialogs;
        _notifications = notifications;
        IsAdministrator = _elevation.IsAdministrator;
    }

    public override string Title => "设置";
    public override string Subtitle => "配置 Nginx 路径、自动重载、备份与权限";
    public override string Glyph => "\uE713";

    public string HostsPath => _hostsService.HostsPath;
    public string AppDataPath => _paths.RootDirectory;
    public string LogPath => _paths.LogFile;
    public string BackupsPath => _paths.BackupsDirectory;
    public bool IsStandardUser => !_elevation.IsAdministrator;
    public string PermissionText => _elevation.PermissionText;
    public string PermissionDescription => IsAdministrator
        ? "当前以有效管理员权限运行，可以保存 hosts 和管理受保护的 Nginx 目录。"
        : _elevation.IsInAdministratorsGroup
            ? $"当前账户属于管理员组，但进程运行在受限令牌下（完整性级别：{_elevation.IntegrityText}），无法直接写入 hosts。请提权重启，或从资源管理器右键“以管理员身份运行”。"
            : "当前为标准权限。读取 hosts 正常；保存 hosts、启动/停止 Nginx 或修改受保护目录时请先提权。";
    public string AppVersion => "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    public string Technology => ".NET 8.0 · WPF · CommunityToolkit.Mvvm · PropertyChanged.Fody · HandyControl";

    public override async Task RefreshAsync()
    {
        NginxRootPath = _settings.Current.NginxRootPath;
        AutoReloadNginx = _settings.Current.AutoReloadNginx;
        MaxBackups = _settings.Current.MaxBackups;
        IsAdministrator = _elevation.IsAdministrator;
        UpdateDraftPaths();
        await RefreshEnvironmentAsync();
        UpdateBackupCounts();
    }

    partial void OnNginxRootPathChanged(string value)
    {
        UpdateDraftPaths();
        ValidationMessage = string.Empty;
        HasValidationMessage = false;
    }

    [RelayCommand]
    private void BrowseNginxRoot()
    {
        var folder = _dialogs.PickFolder("选择 Nginx 根目录（包含 nginx.exe 和 conf 文件夹）", NginxRootPath);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            NginxRootPath = folder;
        }
    }

    [RelayCommand]
    private async Task AutoDetectNginxAsync()
    {
        var root = await Task.Run(NginxProcessService.DetectRoot);
        if (string.IsNullOrWhiteSpace(root))
        {
            _notifications.Warning("未自动检测到 Nginx，请手动选择包含 nginx.exe 的目录。");
            return;
        }

        NginxRootPath = root;
        _notifications.Success($"已检测到 Nginx 目录：{root}。点击“保存设置”应用。");
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (await SaveSettingsCoreAsync(showSuccess: true))
        {
            await RefreshEnvironmentAsync();
            UpdateBackupCounts();
        }
    }

    [RelayCommand]
    private async Task InitializeIntegrationAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (!await SaveSettingsCoreAsync(showSuccess: false))
            {
                return;
            }

            var result = await _nginxSites.EnsureIntegrationAsync();
            PresentResult(result);
            await RefreshEnvironmentCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task TestNginxConfigAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (!await SaveSettingsCoreAsync(showSuccess: false))
            {
                return;
            }

            var result = await _nginxSites.TestAsync();
            PresentResult(result);
            await RefreshEnvironmentCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ShowPermissionDiagnostics()
    {
        var probe = _hostsService.ProbeWriteAccess();
        var details = new System.Text.StringBuilder();
        details.AppendLine("HostsManage 权限诊断");
        details.AppendLine(new string('-', 48));
        details.AppendLine($"时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        details.AppendLine($"用户：{Environment.UserDomainName}\\{Environment.UserName}");
        details.AppendLine($"进程：{Environment.ProcessPath}");
        details.AppendLine($"系统：{Environment.OSVersion} / {(Environment.Is64BitProcess ? "x64" : "x86")}");
        details.AppendLine($"管理员组：{YesNo(_elevation.IsInAdministratorsGroup)}");
        details.AppendLine($"完整性级别：{_elevation.IntegrityText} (0x{_elevation.IntegrityRid:X4})");
        details.AppendLine($"有效管理员：{YesNo(_elevation.IsAdministrator)}");
        details.AppendLine($"hosts 路径：{_hostsService.HostsPath}");
        details.AppendLine($"hosts 写句柄探测：{YesNo(probe.Success)}");
        if (!probe.Success)
        {
            details.AppendLine($"  原因：{probe.Detail}");
        }

        details.AppendLine($"应用数据目录：{_paths.RootDirectory}");
        details.AppendLine();
        details.AppendLine("结论与建议");
        details.AppendLine(new string('-', 48));
        if (_elevation.IsAdministrator)
        {
            details.AppendLine("当前进程具有有效管理员权限。若写入仍然失败，请检查 hosts 文件 ACL、只读属性以及安全软件拦截。");
        }
        else if (_elevation.IsInAdministratorsGroup)
        {
            details.AppendLine("当前账户属于管理员组，但进程运行在 Low/Medium 完整性级别。");
            details.AppendLine("Windows 的完整性控制会阻止该进程写入系统 hosts 文件。");
            details.AppendLine("如果点击“以管理员身份重启”后仍然显示受限管理员，通常说明当前桌面/会话本身被沙箱、");
            details.AppendLine("安全策略或低完整性父进程限制，UAC 无法生成高完整性令牌。");
            details.AppendLine("请在不带此类限制的普通 Windows 管理员会话中启动本程序，");
            details.AppendLine("或请系统管理员调整该会话/沙箱策略。");
        }
        else
        {
            details.AppendLine("当前是普通用户令牌，请以管理员身份运行 HostsManage。");
        }

        details.AppendLine();
        details.AppendLine($"最近日志：{_paths.LogFile}");
        _dialogs.ShowTextPreview("权限诊断", "诊断信息可复制给系统管理员", details.ToString());
    }

    [RelayCommand]
    private void OpenHostsFile() => OpenWithNotepad(_hostsService.HostsPath);

    [RelayCommand]
    private void OpenNginxConfig()
    {
        if (!File.Exists(NginxConfigPath))
        {
            _notifications.Warning("nginx.conf 不存在，请先配置有效的 Nginx 根目录。");
            return;
        }

        OpenWithNotepad(NginxConfigPath);
    }

    [RelayCommand]
    private void OpenNginxFolder()
    {
        if (!Directory.Exists(NginxRootPath))
        {
            _notifications.Warning("Nginx 目录不存在。");
            return;
        }

        OpenPath(NginxRootPath);
    }

    [RelayCommand]
    private void OpenAppData()
    {
        Directory.CreateDirectory(_paths.RootDirectory);
        OpenPath(_paths.RootDirectory);
    }

    [RelayCommand]
    private void OpenLogs()
    {
        Directory.CreateDirectory(_paths.LogsDirectory);
        if (!File.Exists(_paths.LogFile))
        {
            File.WriteAllText(_paths.LogFile, string.Empty);
        }

        OpenWithNotepad(_paths.LogFile);
    }

    [RelayCommand]
    private void OpenBackupsFolder()
    {
        Directory.CreateDirectory(_paths.BackupsDirectory);
        OpenPath(_paths.BackupsDirectory);
    }

    [RelayCommand]
    private async Task CreateHostsBackupAsync()
    {
        try
        {
            var backup = await _hostsService.CreateBackupAsync();
            if (backup is null)
            {
                _notifications.Error("创建备份失败。");
                return;
            }

            UpdateBackupCounts();
            _notifications.Success($"已创建备份：{backup.FileName}");
        }
        catch (Exception ex)
        {
            _notifications.Error($"创建备份失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void ManageBackups()
    {
        _dialogs.ShowBackupManager();
        UpdateBackupCounts();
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
                "保存 hosts 或管理受保护的 Nginx 目录需要管理员权限。\n\n是否现在重新启动 HostsManage？",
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

    private async Task<bool> SaveSettingsCoreAsync(bool showSuccess)
    {
        ValidationMessage = string.Empty;
        HasValidationMessage = false;

        var root = NginxRootPath?.Trim().Trim('"') ?? string.Empty;
        if (root.Length > 0)
        {
            var exe = Path.Combine(root, "nginx.exe");
            var config = Path.Combine(root, "conf", "nginx.conf");
            if (!File.Exists(exe) || !File.Exists(config))
            {
                SetValidationMessage("所选目录无效：需要同时存在 nginx.exe 和 conf\\nginx.conf。");
                return false;
            }
        }

        try
        {
            _settings.Current.NginxRootPath = root;
            _settings.Current.AutoReloadNginx = AutoReloadNginx;
            _settings.Current.MaxBackups = Math.Clamp(MaxBackups, 1, 200);
            MaxBackups = _settings.Current.MaxBackups;
            await _settings.SaveAsync();
            NginxRootPath = root;
            UpdateDraftPaths();
            UpdateBackupCounts();
            if (showSuccess)
            {
                _notifications.Success("设置已保存。");
            }

            return true;
        }
        catch (Exception ex)
        {
            SetValidationMessage($"保存设置失败：{ex.Message}");
            return false;
        }
    }

    private async Task RefreshEnvironmentAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await RefreshEnvironmentCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshEnvironmentCoreAsync()
    {
        try
        {
            var status = await _nginxSites.GetEnvironmentAsync();
            NginxExePath = status.Paths.HasRoot ? status.Paths.ExecutablePath : "未配置";
            NginxConfigPath = status.Paths.HasRoot ? status.Paths.ConfigPath : "未配置";
            ManagedSitesDirectory = status.Paths.HasRoot ? status.Paths.ManagedSitesDirectory : "未配置";
            IsNginxRunning = status.IsRunning;
            NginxVersion = string.IsNullOrWhiteSpace(status.Version)
                ? status.IsConfigured ? "版本未知" : "未配置"
                : "nginx " + status.Version;
            NginxStatusText = status.IsConfigured
                ? status.IsRunning ? "运行中" : "已停止"
                : "未配置";
            IncludeStatusText = status.IncludeConfigured ? "已初始化" : "未初始化";
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取 Nginx 环境失败：{ex.Message}");
        }
    }

    private void UpdateDraftPaths()
    {
        var paths = NginxPaths.FromRoot(NginxRootPath);
        NginxExePath = paths.HasRoot ? paths.ExecutablePath : "未配置";
        NginxConfigPath = paths.HasRoot ? paths.ConfigPath : "未配置";
        ManagedSitesDirectory = paths.HasRoot ? paths.ManagedSitesDirectory : "未配置";
    }

    private void UpdateBackupCounts()
    {
        try
        {
            HostsBackupCount = _hostsService.ListBackups().Count;
            NginxBackupCount = Directory.Exists(_paths.NginxBackupsDirectory)
                ? Directory.EnumerateFiles(_paths.NginxBackupsDirectory, "*.bak").Count()
                : 0;
        }
        catch
        {
            HostsBackupCount = 0;
            NginxBackupCount = 0;
        }
    }

    private void SetValidationMessage(string message)
    {
        ValidationMessage = message;
        HasValidationMessage = !string.IsNullOrWhiteSpace(message);
    }

    private static string YesNo(bool value) => value ? "是" : "否";

    private void PresentResult(NginxOperationResult result)
    {
        if (result.Details.Length > 0)
        {
            _notifications.Show(
                result.Message,
                result.Success ? result.Warning ? NotificationKind.Warning : NotificationKind.Success : NotificationKind.Error);
        }
        else if (!result.Success)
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
