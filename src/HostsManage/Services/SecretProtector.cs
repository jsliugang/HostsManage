using System.Security.Cryptography;
using System.Text;

namespace HostsManage.Services;

/// <summary>
/// 使用 Windows DPAPI 保护 DNS API 凭据，避免在 JSON 中保存明文密钥。
/// </summary>
public sealed class SecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("HostsManage.Nginx.Acme.v1");

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        var bytes = Encoding.UTF8.GetBytes(plainText);
        var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
        {
            return string.Empty;
        }

        try
        {
            var bytes = Convert.FromBase64String(protectedText);
            var plainBytes = ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("无法解密已保存的 DNS 凭据，请重新填写服务商凭据。", ex);
        }
    }
}
