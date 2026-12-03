using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class CertificateService
{
    private readonly AppPaths _paths;
    private readonly AppLogger _logger;

    public CertificateService(AppPaths paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public async Task<CertificateValidationResult> ValidateAsync(
        string certificatePath,
        string keyPath,
        IReadOnlyList<string>? expectedDomains = null,
        CancellationToken cancellationToken = default)
    {
        await Task.Yield();
        if (string.IsNullOrWhiteSpace(certificatePath) || !File.Exists(certificatePath))
        {
            return new CertificateValidationResult(false, "证书文件不存在。");
        }

        if (string.IsNullOrWhiteSpace(keyPath) || !File.Exists(keyPath))
        {
            return new CertificateValidationResult(false, "私钥文件不存在。");
        }

        try
        {
            using var certificate = X509Certificate2.CreateFromPemFile(certificatePath, keyPath);
            var info = ReadInfo(certificate);
            var warnings = new List<string>();

            if (info.IsExpired)
            {
                return new CertificateValidationResult(false, "证书已过期，请更换证书。", info);
            }

            if (info.IsNotYetValid)
            {
                return new CertificateValidationResult(false, "证书尚未生效。", info);
            }

            if (info.DaysRemaining <= 30)
            {
                warnings.Add($"证书将在 {info.DaysRemaining} 天后过期。");
            }

            if (!info.HasPrivateKey)
            {
                warnings.Add("未能从提供的证书和私钥中读取私钥，请确认文件是否匹配。");
            }

            if (expectedDomains is { Count: > 0 })
            {
                var missing = expectedDomains
                    .Where(domain => !IsDomainCovered(info.DnsNames, domain))
                    .ToList();
                if (missing.Count > 0)
                {
                    warnings.Add($"证书 SAN 未包含：{string.Join(", ", missing)}。浏览器可能提示证书名称不匹配。");
                }
            }

            return new CertificateValidationResult(true, "证书读取成功。", info, warnings);
        }
        catch (Exception ex)
        {
            _logger.Warning($"读取 SSL 证书失败：{ex.Message}");
            return new CertificateValidationResult(false, $"无法读取证书或私钥：{ex.Message}");
        }
    }

    public async Task<GeneratedCertificate> GenerateSelfSignedAsync(
        IReadOnlyList<string> domains,
        int validDays = 825,
        CancellationToken cancellationToken = default)
    {
        if (domains.Count == 0)
        {
            throw new InvalidOperationException("请先填写至少一个域名。");
        }

        Directory.CreateDirectory(_paths.CertificatesDirectory);
        using var rsa = RSA.Create(2048);
        var subjectName = domains[0].StartsWith("*.", StringComparison.Ordinal)
            ? domains[0]
            : domains[0];
        var request = new CertificateRequest(
            $"CN={subjectName}",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var sanBuilder = new SubjectAlternativeNameBuilder();
        foreach (var domain in domains)
        {
            sanBuilder.AddDnsName(domain);
        }

        request.CertificateExtensions.Add(sanBuilder.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            critical: false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") },
            critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var notBefore = DateTimeOffset.Now.AddDays(-1);
        var notAfter = DateTimeOffset.Now.AddDays(Math.Clamp(validDays, 1, 3650));
        using var certificate = request.CreateSelfSigned(notBefore, notAfter);

        var baseName = SanitizeFileName(domains[0]) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var certPath = Path.Combine(_paths.CertificatesDirectory, baseName + ".crt");
        var keyPath = Path.Combine(_paths.CertificatesDirectory, baseName + ".key");
        var utf8 = new UTF8Encoding(false);

        await File.WriteAllTextAsync(certPath, certificate.ExportCertificatePem(), utf8, cancellationToken);
        await File.WriteAllTextAsync(keyPath, rsa.ExportPkcs8PrivateKeyPem(), utf8, cancellationToken);

        var info = ReadInfo(certificate);
        _logger.Info($"已生成自签名开发证书：{certPath}");
        return new GeneratedCertificate(certPath, keyPath, info);
    }

    public CertificateInfo ReadInfo(X509Certificate2 certificate)
    {
        var dnsNames = new List<string>();
        foreach (var extension in certificate.Extensions)
        {
            if (extension is X509SubjectAlternativeNameExtension sanExtension)
            {
                dnsNames.AddRange(sanExtension.EnumerateDnsNames());
            }
        }

        if (dnsNames.Count == 0)
        {
            var simpleName = certificate.GetNameInfo(X509NameType.SimpleName, false);
            if (!string.IsNullOrWhiteSpace(simpleName))
            {
                dnsNames.Add(simpleName);
            }
        }

        return new CertificateInfo
        {
            Subject = certificate.Subject,
            Issuer = certificate.Issuer,
            NotBefore = certificate.NotBefore,
            NotAfter = certificate.NotAfter,
            Thumbprint = certificate.Thumbprint,
            HasPrivateKey = certificate.HasPrivateKey,
            DnsNames = dnsNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public static bool IsDomainCovered(IReadOnlyList<string> dnsNames, string domain)
    {
        var normalized = domain.Trim().TrimEnd('.').ToLowerInvariant();
        foreach (var dnsName in dnsNames)
        {
            var san = dnsName.Trim().TrimEnd('.').ToLowerInvariant();
            if (string.Equals(san, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (san.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = san[2..];
                if (normalized.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
                {
                    var prefix = normalized[..^(suffix.Length + 1)];
                    if (prefix.Length > 0 && !prefix.Contains('.'))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static string SanitizeFileName(string domain)
    {
        var builder = new StringBuilder();
        foreach (var c in domain.Replace("*", "wildcard", StringComparison.Ordinal))
        {
            builder.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_');
        }

        return builder.ToString().Trim('.');
    }
}
