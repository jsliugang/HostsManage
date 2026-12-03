using PropertyChanged;

namespace HostsManage.Models;

[AddINotifyPropertyChangedInterface]
public sealed class AppSettings
{
    public string NginxRootPath { get; set; } = string.Empty;
    public bool AutoReloadNginx { get; set; } = true;
    public bool ConfirmDestructiveActions { get; set; } = true;
    public int MaxBackups { get; set; } = 30;
}
