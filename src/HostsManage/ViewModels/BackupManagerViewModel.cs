using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class BackupManagerViewModel : ObservableObject
{
    private readonly HostsFileService _hostsService;
    private readonly DnsService _dnsService;
    private readonly ElevationService _elevation;
    private readonly IUserDialogService _dialogs;
    private readonly AppPaths _paths;

    [ObservableProperty]
    private ObservableCollection<BackupFile> backups = new();

    [ObservableProperty]
    private BackupFile? selectedBackup;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private string statusMessage = "备份会在每次保存 hosts 前自动创建。";

    [ObservableProperty]
    private bool hasStatus;

    [ObservableProperty]
    private string countText = "0 个备份";

    public BackupManagerViewModel(
        HostsFileService hostsService,
        DnsService dnsService,
        ElevationService elevation,
        IUserDialogService dialogs,
        AppPaths paths)
    {
        _hostsService = hostsService;
        _dnsService = dnsService;
        _elevation = elevation;
        _dialogs = dialogs;
        _paths = paths;
    }

    public bool IsAdministrator => _elevation.IsAdministrator;

    public event Action? CloseRequested;

    [RelayCommand]
    private void Refresh()
    {
        Backups.Clear();
        foreach (var backup in _hostsService.ListBackups())
        {
            Backups.Add(backup);
        }

        SelectedBackup = Backups.FirstOrDefault();
        CountText = $"{Backups.Count} 个备份";
        StatusMessage = Backups.Count == 0 ? "还没有 hosts 备份。" : "选择一份备份即可恢复到 hosts 文件。";
        HasStatus = true;
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (SelectedBackup is null)
        {
            StatusMessage = "请先选择一份备份。";
            HasStatus = true;
            return;
        }

        if (!IsAdministrator)
        {
            if (!_dialogs.Confirm(
                    "需要管理员权限",
                    "恢复 hosts 文件需要管理员权限。是否以管理员身份重新启动 HostsManage？",
                    "重新启动",
                    danger: false))
            {
                return;
            }

            var restart = _elevation.RestartElevated();
            if (restart.Started)
            {
                await Task.Delay(200);
                Application.Current.Shutdown();
            }
            else
            {
                StatusMessage = restart.Message;
                HasStatus = true;
            }

            return;
        }

        if (!_dialogs.Confirm(
                "恢复 hosts 备份",
                $"确定使用 {SelectedBackup.CreatedAtText} 的备份覆盖当前 hosts 文件吗？\n\n恢复前会再自动备份当前 hosts。",
                "恢复",
                danger: true))
        {
            return;
        }

        IsBusy = true;
        try
        {
            var backup = SelectedBackup;
            await _hostsService.RestoreBackupAsync(backup);
            var dns = await _dnsService.FlushAsync();
            var message = dns.Success
                ? $"已从 {backup.FileName} 恢复，并刷新 DNS 缓存。"
                : $"已从 {backup.FileName} 恢复，但 DNS 刷新失败。";
            Refresh();
            StatusMessage = message;
            HasStatus = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"恢复失败：{ex.Message}";
            HasStatus = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_paths.HostsBackupsDirectory);
            _dialogs.OpenFolder("hosts 备份目录", _paths.HostsBackupsDirectory);
        }
        catch (Exception ex)
        {
            StatusMessage = $"打开备份目录失败：{ex.Message}";
            HasStatus = true;
        }
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke();
}
