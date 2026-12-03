using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class HostsEntryEditorViewModel : ObservableObject
{
    private readonly HostsEntry? _existing;
    private readonly IReadOnlyList<HostsEntry> _siblings;

    [ObservableProperty]
    private string ipAddress = "127.0.0.1";

    [ObservableProperty]
    private string hostNames = string.Empty;

    [ObservableProperty]
    private string comment = string.Empty;

    [ObservableProperty]
    private bool isEnabled = true;

    [ObservableProperty]
    private string validationMessage = string.Empty;

    [ObservableProperty]
    private bool hasValidationError;

    public HostsEntryEditorViewModel(HostsEntry? existing, IReadOnlyList<HostsEntry> siblings)
    {
        _existing = existing;
        _siblings = siblings;
        IsNew = existing is null;

        if (existing is not null)
        {
            IpAddress = existing.IpAddress;
            HostNames = existing.HostNames;
            Comment = existing.Comment;
            IsEnabled = existing.IsEnabled;
        }
    }

    public bool IsNew { get; }
    public string Title => IsNew ? "新增 hosts 映射" : "编辑 hosts 映射";
    public string Subtitle => IsNew
        ? "填写 IP 地址与域名，保存后立即写入 Windows hosts。"
        : "修改会直接写回 hosts 文件，并创建自动备份。";
    public string SaveText => IsNew ? "添加映射" : "保存修改";
    public HostsEntry? Result { get; private set; }

    public event Action<bool>? CloseRequested;

    [RelayCommand]
    private void UseLocalhost()
    {
        IpAddress = "127.0.0.1";
    }

    [RelayCommand]
    private void UseZeroAddress()
    {
        IpAddress = "0.0.0.0";
    }

    [RelayCommand]
    private void Save()
    {
        ValidationMessage = string.Empty;
        HasValidationError = false;

        var ip = IpAddress.Trim();
        if (!IPAddress.TryParse(ip, out var address))
        {
            SetError("IP 地址格式不正确，例如 127.0.0.1 或 ::1。");
            return;
        }

        if (!HostsValidator.TryNormalizeHostNames(HostNames, out var normalizedHosts, out _, out var hostError))
        {
            SetError(hostError);
            return;
        }

        var result = _existing?.Clone(keepIdentity: true) ?? new HostsEntry();
        result.IpAddress = address.ToString();
        result.HostNames = normalizedHosts;
        result.Comment = Comment.Trim();
        result.IsEnabled = IsEnabled;
        result.IsModified = true;

        var conflict = HostsValidator.ValidateEntry(result, _siblings);
        if (conflict is not null)
        {
            SetError(conflict);
            return;
        }

        Result = result;
        CloseRequested?.Invoke(true);
    }

    private void SetError(string message)
    {
        ValidationMessage = message;
        HasValidationError = true;
    }
}
