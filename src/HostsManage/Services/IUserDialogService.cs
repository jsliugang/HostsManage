using HostsManage.Models;

namespace HostsManage.Services;

public interface IUserDialogService
{
    bool Confirm(string title, string message, string confirmText = "确定", string cancelText = "取消", bool danger = false);
    HostsEntry? ShowHostsEntryEditor(HostsEntry? existing, IReadOnlyList<HostsEntry> siblings);
    NginxSite? ShowNginxSiteEditor(NginxSite? existing, IReadOnlyList<NginxSite> siblings, string? initialRootPath);
    CertificateEditorResult? ShowSslCertificateEditor(IReadOnlyList<NginxSite> sites);
    PortForwardRule? ShowPortForwardEditor(PortForwardRule? existing);
    string? ShowTextInput(string title, string label, string? initialValue = null);
    string? PickFolder(string title, string? initialDirectory = null);
    string? PickFile(string title, string filter, string? initialDirectory = null);
    void OpenFolder(string title, string path);
    void ShowTextPreview(string title, string subtitle, string content);
    void ShowBackupManager();
}
