namespace HostsManage.Models;

public enum NotificationKind
{
    Info,
    Success,
    Warning,
    Error
}

public enum BackupKind
{
    Hosts,
    NginxConfig
}

public enum NginxSiteType
{
    Static,
    ReverseProxy
}

public enum NginxSiteState
{
    Enabled,
    Paused,
    Disabled
}

public enum HostsFilterKind
{
    All,
    Enabled,
    Disabled,
    Warning
}

public enum SiteFilterKind
{
    All,
    Enabled,
    Paused,
    Disabled,
    Ssl
}
