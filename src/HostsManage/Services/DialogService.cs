using System.Windows;
using HostsManage.Models;
using HostsManage.ViewModels;
using HostsManage.Views.Dialogs;
using Microsoft.Win32;

namespace HostsManage.Services;

public sealed class DialogService : IUserDialogService
{
    private readonly AppPaths _paths;
    private readonly CertificateService _certificates;
    private readonly HostsFileService _hostsService;
    private readonly DnsService _dnsService;
    private readonly ElevationService _elevation;

    public DialogService(
        AppPaths paths,
        CertificateService certificates,
        HostsFileService hostsService,
        DnsService dnsService,
        ElevationService elevation)
    {
        _paths = paths;
        _certificates = certificates;
        _hostsService = hostsService;
        _dnsService = dnsService;
        _elevation = elevation;
    }

    public bool Confirm(string title, string message, string confirmText = "确定", string cancelText = "取消", bool danger = false)
        => ConfirmDialog.Show(GetOwner(), title, message, confirmText, cancelText, danger);

    public HostsEntry? ShowHostsEntryEditor(HostsEntry? existing, IReadOnlyList<HostsEntry> siblings)
    {
        var viewModel = new HostsEntryEditorViewModel(existing, siblings);
        var dialog = new HostsEntryDialog
        {
            DataContext = viewModel,
            Owner = GetOwner(),
            Title = viewModel.Title
        };
        viewModel.CloseRequested += result =>
        {
            dialog.DialogResult = result;
            dialog.Close();
        };

        return dialog.ShowDialog() == true ? viewModel.Result : null;
    }

    public NginxSite? ShowNginxSiteEditor(NginxSite? existing, IReadOnlyList<NginxSite> siblings, string? initialRootPath)
    {
        var viewModel = new NginxSiteEditorViewModel(existing, siblings, this, _certificates);
        var dialog = new NginxSiteDialog
        {
            DataContext = viewModel,
            Owner = GetOwner(),
            Title = viewModel.Title
        };
        viewModel.CloseRequested += result =>
        {
            dialog.DialogResult = result;
            dialog.Close();
        };

        return dialog.ShowDialog() == true ? viewModel.Result : null;
    }

    public CertificateEditorResult? ShowSslCertificateEditor(IReadOnlyList<NginxSite> sites)
    {
        var viewModel = new CertificateEditorViewModel(sites);
        var dialog = new CertificateEditorDialog
        {
            DataContext = viewModel,
            Owner = GetOwner(),
            Title = viewModel.Title
        };
        viewModel.CloseRequested += result =>
        {
            dialog.DialogResult = result;
            dialog.Close();
        };

        return dialog.ShowDialog() == true ? viewModel.Result : null;
    }

    public PortForwardRule? ShowPortForwardEditor(PortForwardRule? existing)
    {
        var viewModel = new PortForwardEditorViewModel(existing);
        var dialog = new PortForwardDialog
        {
            DataContext = viewModel,
            Owner = GetOwner(),
            Title = viewModel.Title
        };
        viewModel.CloseRequested += result =>
        {
            dialog.DialogResult = result;
            dialog.Close();
        };

        return dialog.ShowDialog() == true ? viewModel.Result : null;
    }

    public string? ShowTextInput(string title, string label, string? initialValue = null)
    {
        var dialog = new TextInputDialog(title, label, initialValue) { Owner = GetOwner() };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    public string? PickFolder(string title, string? initialDirectory = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false
        };
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog(GetOwner()) == true ? dialog.FolderName : null;
    }

    public string? PickFile(string title, string filter, string? initialDirectory = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            CheckFileExists = true,
            Multiselect = false
        };
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog(GetOwner()) == true ? dialog.FileName : null;
    }

    public void OpenFolder(string title, string path)
    {
        try
        {
            ShellFolderLauncher.Open(path);
        }
        catch (Exception ex)
        {
            // 在受限/低完整性会话中，Windows 可能拒绝启动 Explorer 窗口。
            // 内置目录内容预览保证用户仍能查看目录结构，而不是只得到一条错误提示。
            var listing = BuildDirectoryListing(path);
            ShowTextPreview(
                title + " · 内置目录浏览",
                $"外部资源管理器启动失败：{ex.Message}\n目录：{path}",
                listing);
        }
    }

    public void ShowTextPreview(string title, string subtitle, string content)
        => TextPreviewDialog.Show(GetOwner(), title, subtitle, content);

    private static string BuildDirectoryListing(string path)
    {
        if (!Directory.Exists(path))
        {
            return $"目录不存在：{path}";
        }

        try
        {
            var lines = new List<string>
            {
                $"目录：{path}",
                new string('-', 72)
            };

            foreach (var directory in Directory.EnumerateDirectories(path).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add($"[文件夹]  {Path.GetFileName(directory)}");
            }

            foreach (var file in Directory.EnumerateFiles(path)
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                         .Take(500))
            {
                var info = new FileInfo(file);
                lines.Add($"[文件]    {info.Name,-48} {FormatSize(info.Length),10}  {info.LastWriteTime:yyyy-MM-dd HH:mm}");
            }

            if (lines.Count == 2)
            {
                lines.Add("（空目录）");
            }

            return string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            return $"无法读取目录内容：{ex.Message}{Environment.NewLine}{path}";
        }
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} KB",
        _ => $"{bytes / 1024d / 1024d:0.#} MB"
    };

    public void ShowBackupManager()
    {
        var viewModel = new BackupManagerViewModel(_hostsService, _dnsService, _elevation, this, _paths);
        var dialog = new BackupManagerDialog
        {
            DataContext = viewModel,
            Owner = GetOwner()
        };
        viewModel.CloseRequested += dialog.Close;
        viewModel.RefreshCommand.Execute(null);
        dialog.ShowDialog();
    }

    private static Window? GetOwner()
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
           ?? Application.Current?.MainWindow;
}
