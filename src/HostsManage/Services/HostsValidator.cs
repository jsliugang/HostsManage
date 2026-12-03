using System.Net;
using System.Text.RegularExpressions;
using HostsManage.Models;

namespace HostsManage.Services;

public static partial class HostsValidator
{
    [GeneratedRegex(@"^(?=.{1,253}\.?$)(?!-)[A-Za-z0-9_](?:[A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?(?:\.[A-Za-z0-9_](?:[A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?)*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex HostNameRegex();

    public static bool IsValidIp(string value) => IPAddress.TryParse(value.Trim(), out _);

    public static bool IsValidHostName(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 253)
        {
            return false;
        }

        return HostNameRegex().IsMatch(value.Trim());
    }

    public static bool TryNormalizeHostNames(string input, out string normalized, out List<string> hostNames, out string error)
    {
        normalized = string.Empty;
        hostNames = new List<string>();
        error = string.Empty;

        var candidates = input.Split(new[] { ' ', '\t', ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (candidates.Length == 0)
        {
            error = "请至少填写一个域名。";
            return false;
        }

        if (candidates.Length > 100)
        {
            error = "单个映射最多支持 100 个域名。";
            return false;
        }

        foreach (var candidate in candidates)
        {
            var hostName = candidate.Trim().TrimEnd('.');
            if (!IsValidHostName(hostName))
            {
                error = $"域名“{candidate}”格式不正确。仅支持字母、数字、连字符、下划线及点号。";
                return false;
            }

            if (!hostNames.Contains(hostName, StringComparer.OrdinalIgnoreCase))
            {
                hostNames.Add(hostName.ToLowerInvariant());
            }
        }

        normalized = string.Join(' ', hostNames);
        return true;
    }

    public static string? ValidateEntry(HostsEntry entry, IEnumerable<HostsEntry> others)
    {
        if (!IsValidIp(entry.IpAddress))
        {
            return "IP 地址格式不正确。";
        }

        if (!TryNormalizeHostNames(entry.HostNames, out _, out var hostNames, out var hostError))
        {
            return hostError;
        }

        var activeHosts = others
            .Where(other => other.Id != entry.Id && other.IsEnabled)
            .SelectMany(other => other.HostNameList.Select(host => (Host: host.ToLowerInvariant(), other.IpAddress)))
            .ToList();

        foreach (var host in hostNames)
        {
            var collision = activeHosts.FirstOrDefault(item => item.Host == host);
            if (collision.Host is not null)
            {
                return collision.IpAddress == entry.IpAddress.Trim()
                    ? $"域名“{host}”已存在相同映射，无需重复添加。"
                    : $"域名“{host}”已映射到 {collision.IpAddress}，请先修改或停用冲突记录。";
            }
        }

        return null;
    }

    /// <summary>为加载后的列表计算重复映射/格式冲突，返回 entry.Id -> 提示。</summary>
    public static Dictionary<Guid, string> AnalyzeConflicts(IEnumerable<HostsEntry> entries)
    {
        var result = new Dictionary<Guid, string>();
        var enabled = entries.Where(static entry => entry.IsEnabled).ToList();

        foreach (var entry in entries)
        {
            if (!IsValidIp(entry.IpAddress))
            {
                result[entry.Id] = "IP 地址格式不正确";
            }
        }

        var groups = enabled
            .SelectMany(entry => entry.HostNameList.Select(host => (Host: host.ToLowerInvariant(), Entry: entry)))
            .GroupBy(item => item.Host, StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            var items = group.ToList();
            if (items.Count <= 1)
            {
                continue;
            }

            var ips = items.Select(item => item.Entry.IpAddress).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var item in items)
            {
                var message = ips.Count > 1
                    ? $"域名 {group.Key} 同时映射到 {string.Join(", ", ips)}"
                    : $"域名 {group.Key} 存在重复记录";
                AppendWarning(result, item.Entry.Id, message);
            }
        }

        return result;
    }

    private static void AppendWarning(Dictionary<Guid, string> map, Guid id, string message)
    {
        if (map.TryGetValue(id, out var existing))
        {
            if (!existing.Contains(message, StringComparison.Ordinal))
            {
                map[id] = $"{existing}；{message}";
            }
        }
        else
        {
            map[id] = message;
        }
    }
}
