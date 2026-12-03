using HostsManage.Models;
using HostsManage.Services;
using Xunit;

namespace HostsManage.Tests;

public sealed class SslTests
{
    [Fact]
    public void SecretProtector_RoundTripsDnsCredentials()
    {
        var protector = new SecretProtector();
        var plain = "{\"ApiToken\":\"test-token-123\"}";

        var encrypted = protector.Protect(plain);

        Assert.NotEqual(plain, encrypted);
        Assert.Equal(plain, protector.Unprotect(encrypted));
    }

    [Fact]
    public async Task SslCertificateStore_PersistsRecords()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "testdata", "ssl-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var store = new SslCertificateStore(paths, logger);
        var record = new SslCertificateRecord
        {
            Domains = "example.com www.example.com",
            Email = "ops@example.com",
            Provider = DnsProviderKind.Cloudflare,
            ProtectedCredentials = "encrypted-placeholder",
            DeploySiteName = "example",
            NotAfter = DateTime.Now.AddDays(60)
        };

        try
        {
            await store.UpsertAsync(record);
            var loaded = Assert.Single(await store.LoadAsync());

            Assert.Equal("example.com www.example.com", loaded.Domains);
            Assert.Equal(DnsProviderKind.Cloudflare, loaded.Provider);
            Assert.Equal("encrypted-placeholder", loaded.ProtectedCredentials);
            Assert.Equal(60, loaded.DaysRemaining ?? 0, tolerance: 2);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
                // ignored
            }
        }
    }

    [Fact]
    public void WinAcmeService_BuildsDns01ArgumentsForProviders()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "testdata", "winacme-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(root);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var service = new WinAcmeService(paths, new ProcessRunner(), logger);

        try
        {
            var cloudflare = service.BuildIssueArguments(new WinAcmeRequest(
                "hm-test",
                new[] { "example.com", "*.example.com" },
                "ops@example.com",
                DnsProviderKind.Cloudflare,
                new DnsCredentials { ApiToken = "cf-token" },
                Path.Combine(root, "certs"),
                UseStaging: true));

            Assert.Contains("--validationmode", cloudflare);
            Assert.Contains("dns-01", cloudflare);
            Assert.Contains("cloudflare", cloudflare);
            Assert.Contains("cf-token", cloudflare);
            Assert.Contains("--baseuri", cloudflare);
            Assert.Contains("--notaskscheduler", cloudflare);
            Assert.Contains("--pemfilesname", cloudflare);

            var aliyun = service.BuildIssueArguments(new WinAcmeRequest(
                "hm-test", new[] { "example.com" }, "ops@example.com", DnsProviderKind.Aliyun,
                new DnsCredentials { ApiId = "id", ApiSecret = "secret" }, Path.Combine(root, "certs"), false));
            Assert.Contains("aliyun", aliyun);
            Assert.Contains("--aliyunapiid", aliyun);
            Assert.Contains("id", aliyun);

            var tencent = service.BuildIssueArguments(new WinAcmeRequest(
                "hm-test", new[] { "example.com" }, "ops@example.com", DnsProviderKind.Tencent,
                new DnsCredentials { ApiId = "sid", ApiKey = "skey" }, Path.Combine(root, "certs"), false));
            Assert.Contains("tencent", tencent);
            Assert.Contains("--tencentapiid", tencent);
            Assert.Contains("--tencentapikey", tencent);

            var godaddy = service.BuildIssueArguments(new WinAcmeRequest(
                "hm-test", new[] { "example.com" }, "ops@example.com", DnsProviderKind.GoDaddy,
                new DnsCredentials { ApiKey = "key", ApiSecret = "secret" }, Path.Combine(root, "certs"), false));
            Assert.Contains("godaddy", godaddy);
            Assert.Contains("--apikey", godaddy);
            Assert.Contains("--apisecret", godaddy);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
                // ignored
            }
        }
    }

    [Fact]
    public void CertificateRecord_ComputesExpiryStatus()
    {
        var valid = new SslCertificateRecord { NotAfter = DateTime.Now.AddDays(100) };
        var expiring = new SslCertificateRecord { NotAfter = DateTime.Now.AddDays(10) };
        var expired = new SslCertificateRecord { NotAfter = DateTime.Now.AddDays(-1) };

        Assert.Equal(CertificateLifecycleStatus.Valid, valid.Status);
        Assert.Equal(CertificateLifecycleStatus.Expiring, expiring.Status);
        Assert.Equal(CertificateLifecycleStatus.Expired, expired.Status);
        Assert.True(valid.DaysRemaining > 0);
    }
}
