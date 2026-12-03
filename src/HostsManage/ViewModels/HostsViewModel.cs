using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public sealed record HostsFilterOption(HostsFilterKind Kind, string Label);

public partial class HostsViewModel : PageViewModel
{
    private readonly HostsFileService _hostsService;
    private readonly DnsService _dnsService;
    private readonly ElevationService _elevation;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly List<HostsEntry> _allEntries = new();
    private HostsDocument? _document;

    [ObservableProperty]
    private ObservableCollection<HostsEntry> entries = new();

    [ObservableProperty]
    private HostsFilterOption selectedFilter;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private HostsEntry? selectedEntry;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool hasEntries;

    [ObservableProperty]
    private string emptyMessage = "还没有 hosts 映射";

    [ObservableProperty]
    private string statusSummary = "正在读取 hosts...";

    [ObservableProperty]
    private string lastUpdatedText = string.Empty;

    [ObservableProperty]
    private int warningCount;

    [ObservableProperty]
    private bool hasWarnings;

    [ObservableProperty]
    private bool isAdministrator;

    public HostsViewModel(
        HostsFileService hostsService,
        DnsService dnsService,
        ElevationService elevation,
        IUserDialogService dialogs,
        INotificationService notifications)
    {
        _hostsService = hostsService;
        _dnsService = dnsService;
        _elevation = elevation;
        _dialogs = dialogs;
        _notifications = notifications;

        FilterOptions = new[]
        {
            new HostsFilterOption(HostsFilterKind.All, "全部记录"),
            new HostsFilterOption(HostsFilterKind.Enabled, "已启用"),
            new HostsFilterOption(HostsFilterKind.Disabled, "已停用"),
            new HostsFilterOption(HostsFilterKind.Warning, "有冲突")
        };
        selectedFilter = FilterOptions[0];
        IsAdministrator = _elevation.IsAdministrator;
    }

    public override string Title => "Hosts 管理";
    public override string Subtitle => "安全地增删改查 Windows hosts，并即时生效";
    public override string Glyph => "\uE774";

    public IReadOnlyList<HostsFilterOption> FilterOptions { get; }
    public string HostsPath => _hostsService.HostsPath;
    public bool IsStandardUser => !_elevation.IsAdministrator;

    public override async Task RefreshAsync()
    {
        await LoadAsync(showSuccess: false);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterChanged(HostsFilterOption value) => ApplyFilter();

    [RelayCommand]
    private async Task RefreshHostsAsync() => await LoadAsync(showSuccess: true);

    [RelayCommand]
    private async Task AddEntryAsync()
    {
        if (!await EnsureWritableAsync())
        {
            return;
        }

        var entry = _dialogs.ShowHostsEntryEditor(null, _allEntries);
        if (entry is null || _document is null)
        {
            return;
        }

        entry.IsModified = true;
        _document.Entries.Add(entry);
        _allEntries.Add(entry);
        await PersistAsync("新增映射");
    }

    [RelayCommand]
    private async Task EditEntryAsync(HostsEntry? entry)
    {
        if (entry is null || _document is null || !await EnsureWritableAsync())
        {
            return;
        }

        var result = _dialogs.ShowHostsEntryEditor(entry, _allEntries);
        if (result is null)
        {
            return;
        }

        entry.IpAddress = result.IpAddress;
        entry.HostNames = result.HostNames;
        entry.Comment = result.Comment;
        entry.IsEnabled = result.IsEnabled;
        entry.IsModified = true;
        entry.Warning = string.Empty;
        await PersistAsync("修改映射");
    }

    [RelayCommand]
    private async Task ToggleEntryAsync(HostsEntry? entry)
    {
        if (entry is null || _document is null || !await EnsureWritableAsync())
        {
            return;
        }

        entry.IsEnabled = !entry.IsEnabled;
        entry.IsModified = true;
        entry.Warning = string.Empty;
        await PersistAsync(entry.IsEnabled ? "启用映射" : "停用映射");
    }

    [RelayCommand]
    private async Task DeleteEntryAsync(HostsEntry? entry)
    {
        if (entry is null || _document is null || !await EnsureWritableAsync())
        {
            return;
        }

        if (!_dialogs.Confirm(
                "删除 hosts 映射",
                $"确定要删除以下映射吗？\n\n{entry.IpAddress}  {entry.HostNames}\n\n删除后可以使用备份恢复。",
                "删除",
                danger: true))
        {
            return;
        }

        _document.Entries.Remove(entry);
        _allEntries.Remove(entry);
        await PersistAsync("删除映射");
    }

    [RelayCommand]
    private async Task EnableAllAsync()
    {
        if (_document is null || _allEntries.Count == 0 || !await EnsureWritableAsync())
        {
            return;
        }

        foreach (var entry in _allEntries)
        {
            if (!entry.IsEnabled)
            {
                entry.IsEnabled = true;
                entry.IsModified = true;
                entry.Warning = string.Empty;
            }
        }

        await PersistAsync("启用全部映射");
    }

    [RelayCommand]
    private async Task DisableAllAsync()
    {
        if (_document is null || _allEntries.Count == 0 || !await EnsureWritableAsync())
        {
            return;
        }

        if (!_dialogs.Confirm(
                "停用全部 hosts 映射",
                $"将停用当前 {_allEntries.Count} 条映射，使其不再参与域名解析。\n\n确定继续吗？",
                "全部停用",
                danger: true))
        {
            return;
        }

        foreach (var entry in _allEntries)
        {
            if (entry.IsEnabled)
            {
                entry.IsEnabled = false;
                entry.IsModified = true;
                entry.Warning = string.Empty;
            }
        }

        await PersistAsync("停用全部映射");
    }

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
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "notepad.exe",
                Arguments = $"\"{HostsPath}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _notifications.Error($"打开 hosts 失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        try
        {
            var backup = await _hostsService.CreateBackupAsync();
            if (backup is null)
            {
                _notifications.Error("创建备份失败。");
                return;
            }

            _notifications.Success($"已创建 hosts 备份：{backup.FileName}");
        }
        catch (Exception ex)
        {
            _notifications.Error($"创建备份失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void ManageBackups() => _dialogs.ShowBackupManager();

    [RelayCommand]
    private async Task RestartAsAdminAsync()
    {
        if (_elevation.IsAdministrator)
        {
            _notifications.Info("当前已经是管理员权限。");
            return;
        }

        if (!_dialogs.Confirm(
                "需要管理员权限",
                "保存 hosts 文件需要管理员权限。是否以管理员身份重新启动 HostsManage？",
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

    private async Task LoadAsync(bool showSuccess)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var document = await _hostsService.LoadAsync();
            _document = document;
            _allEntries.Clear();
            _allEntries.AddRange(document.Entries);
            IsAdministrator = _elevation.IsAdministrator;
            ApplyFilter();
            LastUpdatedText = $"上次刷新 {DateTime.Now:HH:mm:ss}";
            if (showSuccess)
            {
                _notifications.Success("hosts 已重新加载。");
            }
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取 hosts 失败：{ex.Message}");
            StatusSummary = "读取失败";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        var query = _allEntries.AsEnumerable();
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var keyword = SearchText.Trim();
            query = query.Where(entry =>
                entry.IpAddress.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                entry.HostNames.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                entry.Comment.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedFilter.Kind switch
        {
            HostsFilterKind.Enabled => query.Where(static entry => entry.IsEnabled),
            HostsFilterKind.Disabled => query.Where(static entry => !entry.IsEnabled),
            HostsFilterKind.Warning => query.Where(static entry => entry.HasWarning),
            _ => query
        };

        var visible = query.ToList();
        Entries.Clear();
        foreach (var entry in visible)
        {
            Entries.Add(entry);
        }

        HasEntries = Entries.Count > 0;
        EmptyMessage = _allEntries.Count == 0
            ? "还没有 hosts 映射，点击“新增映射”开始添加。"
            : "没有符合当前筛选条件的记录。";

        var enabled = _allEntries.Count(static entry => entry.IsEnabled);
        var disabled = _allEntries.Count - enabled;
        WarningCount = _allEntries.Count(static entry => entry.HasWarning);
        HasWarnings = WarningCount > 0;
        StatusSummary = $"共 {_allEntries.Count} 条 · {enabled} 启用 · {disabled} 停用" +
                        (WarningCount > 0 ? $" · {WarningCount} 条冲突" : string.Empty);
    }

    private async Task PersistAsync(string reason)
    {
        if (_document is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _hostsService.SaveAsync(_document, reason);
            var dns = await _dnsService.FlushAsync();
            await ReloadCoreAsync();
            _notifications.Success(dns.Success
                ? $"{reason}成功，已刷新 DNS 缓存。"
                : $"{reason}成功，但 DNS 刷新失败。");
        }
        catch (HostsFileChangedException ex)
        {
            _notifications.Warning(ex.Message);
            await ReloadCoreAsync();
        }
        catch (HostsPermissionException ex)
        {
            _notifications.Error(ex.Message);
            await ReloadCoreAsync();
        }
        catch (Exception ex)
        {
            _notifications.Error($"{reason}失败：{ex.Message}");
            await ReloadCoreAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReloadCoreAsync()
    {
        var document = await _hostsService.LoadAsync();
        _document = document;
        _allEntries.Clear();
        _allEntries.AddRange(document.Entries);
        IsAdministrator = _elevation.IsAdministrator;
        ApplyFilter();
        LastUpdatedText = $"上次刷新 {DateTime.Now:HH:mm:ss}";
    }

    private async Task<bool> EnsureWritableAsync()
    {
        if (_elevation.IsAdministrator)
        {
            return true;
        }

        if (!_dialogs.Confirm(
                "需要有效管理员权限",
                "当前进程没有可用的管理员写入权限。\n" +
                $"权限状态：{_elevation.PermissionText}（完整性级别：{_elevation.IntegrityText}）。\n\n" +
                "即使当前账户属于管理员组，受限令牌或沙箱环境也无法写入 Windows hosts。\n" +
                "是否以管理员身份重新启动 HostsManage？重启后可使用完整功能。",
                "以管理员身份重启",
                danger: false))
        {
            _notifications.Warning("已取消操作。读取操作无需管理员权限。");
            return false;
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

        return false;
    }
}
