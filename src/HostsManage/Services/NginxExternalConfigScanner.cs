using System.Globalization;
using System.Text.RegularExpressions;
using HostsManage.Models;

namespace HostsManage.Services;

/// <summary>
/// 扫描 hostsmanage.d 中不是由 HostsManage 生成的 .conf 文件。
/// 解析采用只读、best-effort 的方式，用于发现和展示现有站点，
/// 不会修改任何外部文件。
/// </summary>
public static class NginxExternalConfigScanner
{
    private static readonly Regex ServerNameRegex = new(@"server_name\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ListenRegex = new(@"listen\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RootRegex = new(@"(?<![\w_])root\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ProxyPassRegex = new(@"proxy_pass\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SslCertificateRegex = new(@"(?<![\w_])ssl_certificate\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SslCertificateKeyRegex = new(@"ssl_certificate_key\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AccessLogRegex = new(@"access_log\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ErrorLogRegex = new(@"error_log\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex IndexRegex = new(@"(?<![\w_])index\s+([^;]+);", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RedirectRegex = new(@"return\s+(?:301|302|307|308)\s+https://", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SpaFallbackRegex = new(@"try_files\s+[^;]*\/index\.html\s*;", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex ManagedConfigRegex = new(@"^hm-[0-9a-fA-F]{32}\.conf$", RegexOptions.Compiled);

    public static IReadOnlyList<NginxExternalConfig> Scan(string managedDirectory, IEnumerable<string> managedFileNames)
    {
        if (string.IsNullOrWhiteSpace(managedDirectory) || !Directory.Exists(managedDirectory))
        {
            return Array.Empty<NginxExternalConfig>();
        }

        var excluded = new HashSet<string>(managedFileNames, StringComparer.OrdinalIgnoreCase);
        var result = new List<NginxExternalConfig>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(managedDirectory, "*.conf", SearchOption.TopDirectoryOnly)
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var fileName = Path.GetFileName(file);
                if (excluded.Contains(fileName) || ManagedConfigRegex.IsMatch(fileName))
                {
                    continue;
                }

                if (TryParse(file, out var config))
                {
                    result.Add(config);
                }
            }
        }
        catch
        {
            // 扫描失败不影响已纳管站点列表。
        }

        return result;
    }

    public static bool TryParse(string path, out NginxExternalConfig config)
    {
        config = null!;
        try
        {
            var text = File.ReadAllText(path);
            var code = StripComments(text);
            var domains = ExtractValues(ServerNameRegex, code)
                .SelectMany(value => value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                .Select(value => value.Trim().Trim('"').Trim('\'').TrimEnd('.'))
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var httpPorts = new List<int>();
            var httpsPorts = new List<int>();
            foreach (Match match in ListenRegex.Matches(code))
            {
                var value = match.Groups[1].Value.Trim();
                var isSsl = value.Contains("ssl", StringComparison.OrdinalIgnoreCase);
                var port = ParseListenPort(value);
                if (port is < 1 or > 65535)
                {
                    continue;
                }

                var target = isSsl ? httpsPorts : httpPorts;
                if (!target.Contains(port))
                {
                    target.Add(port);
                }
            }

            var certificatePath = CleanPath(FirstValue(SslCertificateRegex, code));
            var certificateKeyPath = CleanPath(FirstValue(SslCertificateKeyRegex, code));
            var proxyTarget = FirstValue(ProxyPassRegex, code).Trim();
            var rootPath = CleanPath(FirstValue(RootRegex, code));
            var siteType = string.IsNullOrWhiteSpace(proxyTarget) ? NginxSiteType.Static : NginxSiteType.ReverseProxy;
            var sslEnabled = httpsPorts.Count > 0 || !string.IsNullOrWhiteSpace(certificatePath);
            var httpPort = httpPorts.FirstOrDefault(80);
            if (httpPort == 0)
            {
                httpPort = 80;
            }

            var httpsPort = httpsPorts.FirstOrDefault(443);
            if (httpsPort == 0)
            {
                httpsPort = 443;
            }

            var indexFiles = FirstValue(IndexRegex, code).Trim();
            if (string.IsNullOrWhiteSpace(indexFiles))
            {
                indexFiles = "index.html index.htm";
            }

            var accessLog = ParseAccessLog(FirstValue(AccessLogRegex, code));
            var errorLog = ParseErrorLog(FirstValue(ErrorLogRegex, code));

            config = new NginxExternalConfig
            {
                FileName = Path.GetFileName(path),
                FullPath = path,
                Name = Path.GetFileNameWithoutExtension(path),
                Domains = string.Join(' ', domains),
                SiteType = siteType,
                RootPath = rootPath,
                ProxyTarget = proxyTarget,
                HttpPort = httpPort,
                SslEnabled = sslEnabled,
                HttpsPort = httpsPort,
                CertificatePath = certificatePath,
                CertificateKeyPath = certificateKeyPath,
                RedirectHttpToHttps = RedirectRegex.IsMatch(code),
                SpaFallback = SpaFallbackRegex.IsMatch(code),
                IndexFiles = indexFiles,
                AccessLogEnabled = accessLog.Enabled,
                AccessLogPath = accessLog.Path,
                ErrorLogPath = errorLog.Path,
                ErrorLogLevel = errorLog.Level,
                LastWriteTime = File.GetLastWriteTime(path)
            };
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string StripComments(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return string.Join('\n', lines.Select(line =>
        {
            var hash = line.IndexOf('#');
            return hash >= 0 ? line[..hash] : line;
        }));
    }

    private static IEnumerable<string> ExtractValues(Regex regex, string code)
        => regex.Matches(code).Cast<Match>().Select(match => match.Groups[1].Value);

    private static string FirstValue(Regex regex, string code)
        => ExtractValues(regex, code).FirstOrDefault() ?? string.Empty;

    private static string CleanPath(string value)
        => value.Trim().Trim('"').Trim('\'').Replace('\\', '/').Trim();

    private static int ParseListenPort(string value)
    {
        var token = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(token) || token.StartsWith("unix:", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var portText = token.Contains(':') ? token[(token.LastIndexOf(':') + 1)..] : token;
        return int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) ? port : 0;
    }

    private static (bool Enabled, string Path) ParseAccessLog(string value)
    {
        var tokens = SplitDirectiveTokens(value);
        if (tokens.Count == 0)
        {
            return (true, string.Empty);
        }

        if (string.Equals(tokens[0], "off", StringComparison.OrdinalIgnoreCase))
        {
            return (false, string.Empty);
        }

        return (true, CleanPath(tokens[0]));
    }

    private static (string Path, string Level) ParseErrorLog(string value)
    {
        var tokens = SplitDirectiveTokens(value);
        if (tokens.Count == 0)
        {
            return (string.Empty, "warn");
        }

        var path = CleanPath(tokens[0]);
        var level = tokens.Count > 1 ? tokens[1].Trim().ToLowerInvariant() : "warn";
        if (level is not ("debug" or "info" or "notice" or "warn" or "error" or "crit" or "alert" or "emerg"))
        {
            level = "warn";
        }

        return (path, level);
    }

    private static List<string> SplitDirectiveTokens(string value)
    {
        var matches = Regex.Matches(value, "\"[^\"]*\"|'[^']*'|[^\\s]+");
        return matches.Cast<Match>().Select(match => match.Value.Trim()).Where(token => token.Length > 0).ToList();
    }
}
