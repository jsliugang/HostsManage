using HostsManage.Models;

namespace HostsManage.Services;

public static class NginxSiteValidator
{
    public static List<string> Validate(NginxSite site, IReadOnlyList<NginxSite> existingSites, bool isNew)
    {
        var errors = new List<string>();
        site.Name = site.Name.Trim();
        site.Domains = site.Domains.Trim();

        if (string.IsNullOrWhiteSpace(site.Name))
        {
            errors.Add("站点名称不能为空。");
        }
        else if (site.Name.Length > 80)
        {
            errors.Add("站点名称不能超过 80 个字符。");
        }
        else if (existingSites.Any(other => other.Id != site.Id &&
                                            string.Equals(other.Name, site.Name, StringComparison.OrdinalIgnoreCase)))
        {
            errors.Add("已存在同名站点。");
        }

        if (!NginxDomainHelper.TryNormalize(site.Domains, out var normalizedDomains, out var domains, out var domainError))
        {
            errors.Add(domainError);
        }
        else
        {
            site.Domains = normalizedDomains;
            foreach (var other in existingSites.Where(other => other.Id != site.Id))
            {
                var conflicts = other.DomainList.Intersect(domains, StringComparer.OrdinalIgnoreCase).ToList();
                if (conflicts.Count > 0)
                {
                    errors.Add($"域名 {string.Join(", ", conflicts)} 已被站点“{other.Name}”使用。");
                }
            }
        }

        if (site.HttpPort is < 1 or > 65535)
        {
            errors.Add("HTTP 端口必须在 1-65535 之间。");
        }

        if (site.SslEnabled)
        {
            if (site.HttpsPort is < 1 or > 65535)
            {
                errors.Add("HTTPS 端口必须在 1-65535 之间。");
            }

            if (site.HttpsPort == site.HttpPort)
            {
                errors.Add("HTTPS 端口不能与 HTTP 端口相同。");
            }

            if (string.IsNullOrWhiteSpace(site.CertificatePath) || !File.Exists(site.CertificatePath))
            {
                errors.Add("SSL 证书文件不存在。");
            }

            if (string.IsNullOrWhiteSpace(site.CertificateKeyPath) || !File.Exists(site.CertificateKeyPath))
            {
                errors.Add("SSL 私钥文件不存在。");
            }
        }

        if (site.SiteType == NginxSiteType.Static)
        {
            if (string.IsNullOrWhiteSpace(site.RootPath))
            {
                errors.Add("静态站点必须填写网站根目录。");
            }
            else if (!Directory.Exists(site.RootPath))
            {
                errors.Add($"网站根目录不存在：{site.RootPath}");
            }

            if (string.IsNullOrWhiteSpace(site.IndexFiles))
            {
                errors.Add("默认首页文档不能为空。");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(site.ProxyTarget) ||
                !Uri.TryCreate(site.ProxyTarget.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errors.Add("反向代理目标必须是有效的 http:// 或 https:// 地址。");
            }
        }

        return errors;
    }
}
