using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;

namespace HostsManage.ViewModels;

public partial class PortForwardEditorViewModel : ObservableObject
{
    private readonly PortForwardRule? _existing;

    public PortForwardEditorViewModel(PortForwardRule? existing)
    {
        _existing = existing;
        if (existing is null)
        {
            Name = "新建端口转发";
            ListenAddress = "0.0.0.0";
            TargetAddress = "127.0.0.1";
            Enabled = true;
        }
        else
        {
            Name = existing.Name;
            ListenAddress = existing.ListenAddress;
            ListenPort = existing.ListenPort.ToString();
            TargetAddress = existing.TargetAddress;
            TargetPort = existing.TargetPort.ToString();
            Note = existing.Note;
            Enabled = existing.Enabled;
        }
    }

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private string listenAddress = "0.0.0.0";

    [ObservableProperty]
    private string listenPort = string.Empty;

    [ObservableProperty]
    private string targetAddress = "127.0.0.1";

    [ObservableProperty]
    private string targetPort = string.Empty;

    [ObservableProperty]
    private string note = string.Empty;

    [ObservableProperty]
    private bool enabled = true;

    [ObservableProperty]
    private string validationMessage = string.Empty;

    public string Title => _existing is null ? "新增端口转发" : "编辑端口转发";
    public PortForwardRule? Result { get; private set; }
    public event Action<bool>? CloseRequested;

    [RelayCommand]
    private void Save()
    {
        ValidationMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(Name))
        {
            ValidationMessage = "请填写规则名称。";
            return;
        }

        if (!IPAddress.TryParse(ListenAddress.Trim(), out var listen) ||
            listen.AddressFamily != AddressFamily.InterNetwork)
        {
            ValidationMessage = "监听地址必须是 IPv4 地址，例如 0.0.0.0 或 127.0.0.1。";
            return;
        }

        if (!int.TryParse(ListenPort.Trim(), out var listenPort) || listenPort is < 1 or > 65535)
        {
            ValidationMessage = "监听端口必须在 1-65535 之间。";
            return;
        }

        if (!IPAddress.TryParse(TargetAddress.Trim(), out var target) ||
            target.AddressFamily != AddressFamily.InterNetwork)
        {
            ValidationMessage = "目标地址必须是 IPv4 地址，例如 127.0.0.1 或 192.168.1.10。";
            return;
        }

        if (!int.TryParse(TargetPort.Trim(), out var targetPort) || targetPort is < 1 or > 65535)
        {
            ValidationMessage = "目标端口必须在 1-65535 之间。";
            return;
        }

        var rule = _existing?.Clone() ?? new PortForwardRule();
        rule.Name = Name.Trim();
        rule.ListenAddress = listen.ToString();
        rule.ListenPort = listenPort;
        rule.TargetAddress = target.ToString();
        rule.TargetPort = targetPort;
        rule.Note = Note.Trim();
        rule.Enabled = Enabled;
        rule.UpdatedAt = DateTime.Now;
        Result = rule;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}
