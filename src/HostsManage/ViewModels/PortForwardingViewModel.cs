using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class PortForwardingViewModel : PageViewModel
{
    private readonly PortForwardService _service;
    private readonly ElevationService _elevation;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;

    [ObservableProperty]
    private ObservableCollection<PortForwardRule> rules = new();

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string statusSummary = "正在读取端口转发规则...";

    [ObservableProperty]
    private string systemHint = string.Empty;

    [ObservableProperty]
    private bool hasRules;

    [ObservableProperty]
    private bool showEmptyState;

    public PortForwardingViewModel(
        PortForwardService service,
        ElevationService elevation,
        IUserDialogService dialogs,
        INotificationService notifications)
    {
        _service = service;
        _elevation = elevation;
        _dialogs = dialogs;
        _notifications = notifications;
    }

    public override string Title => "端口转发";
    public override string Subtitle => "Windows IPv4 TCP 端口映射、暂停与运维备注";
    public override string Glyph => "\uE8AB";

    public override Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    [RelayCommand]
    private async Task AddRuleAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var rule = _dialogs.ShowPortForwardEditor(null);
        if (rule is null)
        {
            return;
        }

        await RunAsync(() => _service.SaveAsync(rule, apply: rule.Enabled),
            rule.Enabled ? "正在应用端口转发..." : "正在保存规则...");
    }

    [RelayCommand]
    private async Task EditRuleAsync(PortForwardRule? rule)
    {
        if (rule is null || IsBusy)
        {
            return;
        }

        var edited = _dialogs.ShowPortForwardEditor(rule.Clone());
        if (edited is null)
        {
            return;
        }

        await RunAsync(() => _service.SaveAsync(edited, apply: edited.Enabled),
            edited.Enabled ? "正在更新端口转发..." : "正在保存规则...");
    }

    [RelayCommand]
    private async Task ToggleRuleAsync(PortForwardRule? rule)
    {
        if (rule is null || IsBusy)
        {
            return;
        }

        var enable = !rule.Enabled;
        if (!enable && !_dialogs.Confirm(
                "暂停端口转发",
                $"将移除系统转发 {rule.ForwardText}，但保留规则配置。继续吗？",
                "暂停转发",
                danger: false))
        {
            return;
        }

        await RunAsync(() => _service.SetEnabledAsync(rule, enable),
            enable ? "正在启用端口转发..." : "正在暂停端口转发...");
    }

    [RelayCommand]
    private async Task DeleteRuleAsync(PortForwardRule? rule)
    {
        if (rule is null || IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "删除端口转发",
                $"确定删除“{rule.Name}”吗？\n\n如果规则处于启用状态，会同时移除系统 portproxy。",
                "删除规则",
                danger: true))
        {
            return;
        }

        await RunAsync(() => _service.DeleteAsync(rule), "正在删除端口转发...");
    }

    [RelayCommand]
    private async Task ApplyAllAsync()
    {
        if (IsBusy)
        {
            return;
        }

        await RunAsync(() => _service.ApplyAllAsync(), "正在应用全部启用规则...");
    }

    [RelayCommand]
    private async Task ImportSystemRulesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "导入系统端口转发",
                "将读取 netsh interface portproxy show v4tov4，并把尚未登记的规则导入 HostsManage。继续吗？",
                "开始导入",
                danger: false))
        {
            return;
        }

        await RunAsync(() => _service.ImportSystemRulesAsync(), "正在读取系统规则...");
    }

    [RelayCommand]
    private async Task TestTargetAsync(PortForwardRule? rule)
    {
        if (rule is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _service.TestTargetAsync(rule);
            if (result.Success)
            {
                _notifications.Success(result.Message);
            }
            else
            {
                _notifications.Warning(result.Message + "\n" + result.Details);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task AddFirewallRuleAsync(PortForwardRule? rule)
    {
        if (rule is null || IsBusy)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "添加 Windows 防火墙规则",
                $"将为 TCP 端口 {rule.ListenPort} 添加入站允许规则。\n\n" +
                "这需要管理员权限；如果端口已开放，可能产生重复规则。继续吗？",
                "添加防火墙规则",
                danger: false))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _service.AddFirewallRuleAsync(rule);
            if (result.Success)
            {
                _notifications.Success(result.Message);
            }
            else
            {
                _notifications.Error(result.Message + "\n" + result.Details);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CopyCommand(PortForwardRule? rule)
    {
        if (rule is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(PortForwardService.BuildCommandText(rule));
            _notifications.Success("netsh 命令已复制到剪贴板。");
        }
        catch (Exception ex)
        {
            _notifications.Error($"复制失败：{ex.Message}");
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var list = await _service.GetRulesAsync();
            var endpoints = await _service.GetSystemEndpointsAsync();
            var endpointSet = endpoints
                .Select(endpoint => $"{endpoint.ListenAddress}:{endpoint.ListenPort}")
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var rule in list)
            {
                rule.SystemApplied = endpointSet.Contains(rule.EndpointText);
            }

            Rules.Clear();
            foreach (var rule in list.OrderBy(rule => rule.ListenPort))
            {
                Rules.Add(rule);
            }

            HasRules = Rules.Count > 0;
            ShowEmptyState = !HasRules;
            var enabled = Rules.Count(rule => rule.Enabled);
            var running = Rules.Count(rule => rule.SystemApplied);
            StatusSummary = $"共 {Rules.Count} 条规则 · {enabled} 启用 · {running} 系统运行中";
            SystemHint = _elevation.IsAdministrator
                ? "当前具备管理员权限，可以应用、暂停端口转发。"
                : "当前不是有效管理员，netsh 端口转发会失败。请以管理员身份运行。";
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取端口转发失败：{ex.Message}");
            StatusSummary = "读取端口转发失败";
        }
    }

    private async Task RunAsync(Func<Task<PortForwardResult>> operation, string busyMessage)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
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
                    : "\n" + result.Details));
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
        }
    }
}
