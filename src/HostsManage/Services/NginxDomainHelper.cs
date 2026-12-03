namespace HostsManage.Services;

public static class NginxDomainHelper
{
    public static bool TryNormalize(string input, out string normalized, out List<string> domains, out string error)
    {
        normalized = string.Empty;
        domains = new List<string>();
        error = string.Empty;

        var candidates = input.Split(new[] { ' ', '\t', ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (candidates.Length == 0)
        {
            error = "请至少填写一个域名。";
            return false;
        }

        if (candidates.Length > 50)
        {
            error = "单个站点最多支持 50 个域名。";
            return false;
        }

        foreach (var candidate in candidates)
        {
            var domain = candidate.Trim().TrimEnd('.').ToLowerInvariant();
            var valueToValidate = domain;
            if (domain.StartsWith("*.", StringComparison.Ordinal))
            {
                valueToValidate = domain[2..];
            }

            if (valueToValidate.Length == 0 || !HostsValidator.IsValidHostName(valueToValidate))
            {
                error = $"域名“{candidate}”格式不正确。通配符仅支持最左侧的 *.";
                return false;
            }

            if (!domains.Contains(domain, StringComparer.OrdinalIgnoreCase))
            {
                domains.Add(domain);
            }
        }

        normalized = string.Join(' ', domains);
        return true;
    }

    public static List<string> ParseUnchecked(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new List<string>();
        }

        return value
            .Split(new[] { ' ', '\t', ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(domain => domain.Trim().TrimEnd('.').ToLowerInvariant())
            .Where(domain => domain.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool ContainsDomain(IEnumerable<string> source, string candidate)
    {
        var normalized = candidate.ToLowerInvariant();
        return source.Any(domain => string.Equals(domain, normalized, StringComparison.OrdinalIgnoreCase));
    }
}
