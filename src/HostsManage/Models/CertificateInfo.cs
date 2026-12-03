namespace HostsManage.Models;

public sealed class CertificateInfo
{
    public string Subject { get; init; } = string.Empty;
    public string Issuer { get; init; } = string.Empty;
    public DateTime NotBefore { get; init; }
    public DateTime NotAfter { get; init; }
    public string Thumbprint { get; init; } = string.Empty;
    public bool HasPrivateKey { get; init; }
    public IReadOnlyList<string> DnsNames { get; init; } = Array.Empty<string>();

    public int DaysRemaining => (int)Math.Floor((NotAfter - DateTime.Now).TotalDays);
    public bool IsExpired => DateTime.Now > NotAfter;
    public bool IsNotYetValid => DateTime.Now < NotBefore;
    public string ExpiryText => IsExpired
        ? "已过期"
        : DaysRemaining <= 30
            ? $"{DaysRemaining} 天后过期"
            : $"{NotAfter:yyyy-MM-dd} 到期";
}

public sealed record CertificateValidationResult(
    bool IsValid,
    string Message,
    CertificateInfo? Info = null,
    IReadOnlyList<string>? Warnings = null)
{
    public IReadOnlyList<string> EffectiveWarnings => Warnings ?? Array.Empty<string>();
}

public sealed record GeneratedCertificate(string CertificatePath, string KeyPath, CertificateInfo Info);
