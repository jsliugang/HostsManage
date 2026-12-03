using System.Text;
using HostsManage.Models;

namespace HostsManage.Services;

public static class NginxConfigGenerator
{
    public static string Build(NginxSite site)
    {
        return site.State == NginxSiteState.Paused
            ? BuildPaused(site)
            : BuildEnabled(site);
    }

    public static string BuildEnabled(NginxSite site)
    {
        var builder = new StringBuilder();
        var domains = site.DomainList;
        var serverNames = domains.Count == 0 ? "localhost" : string.Join(' ', domains);

        builder.AppendLine("# ------------------------------------------------------------------");
        builder.AppendLine("# Generated and managed by HostsManage. Manual changes may be overwritten.");
        builder.AppendLine($"# Site   : {SanitizeComment(site.Name)}");
        builder.AppendLine($"# Domain : {SanitizeComment(serverNames)}");
        builder.AppendLine($"# Updated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine("# ------------------------------------------------------------------");
        builder.AppendLine();

        if (site.SslEnabled && site.RedirectHttpToHttps)
        {
            AppendServerStart(builder, site.HttpPort, serverNames, site, ssl: false);
            builder.AppendLine("    return 301 https://$host$request_uri;");
            builder.AppendLine("}");
            builder.AppendLine();
        }
        else
        {
            AppendSiteServer(builder, site, serverNames, site.HttpPort, ssl: false);
            builder.AppendLine();
        }

        if (site.SslEnabled)
        {
            AppendSiteServer(builder, site, serverNames, site.HttpsPort, ssl: true);
        }

        return builder.ToString().TrimEnd() + "\n";
    }

    private static string BuildPaused(NginxSite site)
    {
        var enabled = BuildEnabled(site);
        var builder = new StringBuilder();
        builder.AppendLine("# ------------------------------------------------------------------");
        builder.AppendLine("# HostsManage PAUSED site. The server block below is intentionally commented out.");
        builder.AppendLine($"# Site   : {SanitizeComment(site.Name)}");
        builder.AppendLine("# Use the HostsManage UI to resume this site.");
        builder.AppendLine("# ------------------------------------------------------------------");
        foreach (var line in enabled.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            builder.AppendLine(line.Length == 0 ? "#" : "# " + line);
        }

        return builder.ToString().TrimEnd() + "\n";
    }

    private static void AppendSiteServer(StringBuilder builder, NginxSite site, string serverNames, int port, bool ssl)
    {
        AppendServerStart(builder, port, serverNames, site, ssl);
        builder.AppendLine("    charset utf-8;");
        var logStem = site.ConfigFileName.Replace(".conf", "", StringComparison.Ordinal);
        var accessLog = string.IsNullOrWhiteSpace(site.AccessLogPath)
            ? $"logs/{logStem}.access.log"
            : site.AccessLogPath.Trim();
        var errorLog = string.IsNullOrWhiteSpace(site.ErrorLogPath)
            ? $"logs/{logStem}.error.log"
            : site.ErrorLogPath.Trim();
        if (site.AccessLogEnabled)
        {
            builder.AppendLine($"    access_log \"{EscapePath(accessLog)}\";");
        }
        else
        {
            builder.AppendLine("    access_log off;");
        }

        builder.AppendLine($"    error_log  \"{EscapePath(errorLog)}\" {NormalizeErrorLogLevel(site.ErrorLogLevel)};");
        builder.AppendLine();

        if (ssl)
        {
            builder.AppendLine($"    ssl_certificate     \"{EscapePath(site.CertificatePath)}\";");
            builder.AppendLine($"    ssl_certificate_key \"{EscapePath(site.CertificateKeyPath)}\";");
            builder.AppendLine("    ssl_protocols       TLSv1.2 TLSv1.3;");
            builder.AppendLine("    ssl_ciphers         HIGH:!aNULL:!MD5;");
            builder.AppendLine($"    ssl_session_cache   shared:HM_{site.Id:N}:2m;");
            builder.AppendLine("    ssl_session_timeout 10m;");
            builder.AppendLine();
        }

        if (site.SiteType == NginxSiteType.Static)
        {
            builder.AppendLine($"    root  \"{EscapePath(site.RootPath)}\";");
            builder.AppendLine($"    index {NormalizeIndexFiles(site.IndexFiles)};");
            builder.AppendLine();
            builder.AppendLine("    location / {");
            builder.AppendLine(site.SpaFallback
                ? "        try_files $uri $uri/ /index.html;"
                : "        try_files $uri $uri/ =404;");
            builder.AppendLine("    }");
        }
        else
        {
            builder.AppendLine("    location / {");
            builder.AppendLine($"        proxy_pass {site.ProxyTarget.Trim().TrimEnd('/')};");
            builder.AppendLine("        proxy_http_version 1.1;");
            builder.AppendLine("        proxy_set_header Host $host;");
            builder.AppendLine("        proxy_set_header X-Real-IP $remote_addr;");
            builder.AppendLine("        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;");
            builder.AppendLine("        proxy_set_header X-Forwarded-Proto $scheme;");
            builder.AppendLine("        proxy_set_header Upgrade $http_upgrade;");
            builder.AppendLine("        proxy_set_header Connection \"upgrade\";");
            builder.AppendLine("        proxy_read_timeout 300s;");
            builder.AppendLine("        client_max_body_size 50m;");
            builder.AppendLine("    }");
        }

        builder.AppendLine("}");
    }

    private static void AppendServerStart(StringBuilder builder, int port, string serverNames, NginxSite site, bool ssl)
    {
        builder.AppendLine("server {");
        builder.AppendLine(ssl
            ? $"    listen {port} ssl;"
            : $"    listen {port};");
        builder.AppendLine($"    server_name {serverNames};");
        builder.AppendLine();
    }

    private static string NormalizeErrorLogLevel(string level)
    {
        var value = level.Trim().ToLowerInvariant();
        return value is "debug" or "info" or "notice" or "warn" or "error" or "crit" or "alert" or "emerg"
            ? value
            : "warn";
    }

    private static string NormalizeIndexFiles(string indexFiles)
    {
        var files = indexFiles
            .Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(static file => !file.Contains('/') && !file.Contains('\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return files.Length == 0 ? "index.html index.htm" : string.Join(' ', files);
    }

    private static string EscapePath(string path) =>
        path.Trim().Replace('\\', '/').Replace("\"", "\\\"");

    private static string SanitizeComment(string value) =>
        value.Replace('\r', ' ').Replace('\n', ' ').Trim();
}
