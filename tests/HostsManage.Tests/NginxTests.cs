using HostsManage.Models;
using HostsManage.Services;
using Xunit;

namespace HostsManage.Tests;

public sealed class NginxTests
{
    private static NginxSite CreateStaticSite() => new()
    {
        Name = "演示站点",
        Domains = "demo.local www.demo.local",
        SiteType = NginxSiteType.Static,
        RootPath = @"C:\www\demo",
        HttpPort = 8080,
        IndexFiles = "index.html index.htm",
        State = NginxSiteState.Enabled
    };

    [Fact]
    public void Generator_BuildsStaticServer()
    {
        var config = NginxConfigGenerator.Build(CreateStaticSite());

        Assert.Contains("listen 8080;", config);
        Assert.Contains("server_name demo.local www.demo.local;", config);
        Assert.Contains("root  \"C:/www/demo\";", config);
        Assert.Contains("try_files $uri $uri/ =404;", config);
        Assert.DoesNotContain("ssl_certificate", config);
    }

    [Fact]
    public void Generator_AddsSpaFallbackAndSsl()
    {
        var site = CreateStaticSite();
        site.SpaFallback = true;
        site.SslEnabled = true;
        site.HttpsPort = 8443;
        site.CertificatePath = @"C:\certs\demo.crt";
        site.CertificateKeyPath = @"C:\certs\demo.key";
        site.RedirectHttpToHttps = true;

        var config = NginxConfigGenerator.Build(site);

        Assert.Contains("try_files $uri $uri/ /index.html;", config);
        Assert.Contains("return 301 https://$host$request_uri;", config);
        Assert.Contains("listen 8443 ssl;", config);
        Assert.Contains("ssl_certificate     \"C:/certs/demo.crt\";", config);
        Assert.Contains("ssl_certificate_key \"C:/certs/demo.key\";", config);
    }

    [Fact]
    public void Generator_BuildsReverseProxy()
    {
        var site = CreateStaticSite();
        site.SiteType = NginxSiteType.ReverseProxy;
        site.ProxyTarget = "http://127.0.0.1:3000/";

        var config = NginxConfigGenerator.Build(site);

        Assert.Contains("proxy_pass http://127.0.0.1:3000;", config);
        Assert.Contains("proxy_set_header Host $host;", config);
        Assert.Contains("proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;", config);
        Assert.DoesNotContain("root  \"", config);
    }

    [Fact]
    public void Generator_PausedSiteIsFullyCommented()
    {
        var site = CreateStaticSite();
        site.State = NginxSiteState.Paused;

        var config = NginxConfigGenerator.Build(site);

        Assert.Contains("PAUSED", config);
        Assert.DoesNotContain("\nserver {", config);
        Assert.Contains("# server {", config);
    }

    [Fact]
    public void Generator_UsesCustomLogPathsAndLevel()
    {
        var site = CreateStaticSite();
        site.AccessLogEnabled = true;
        site.AccessLogPath = @"D:\logs\demo.access.log";
        site.ErrorLogPath = @"D:\logs\demo.error.log";
        site.ErrorLogLevel = "error";

        var config = NginxConfigGenerator.Build(site);

        Assert.Contains("access_log \"D:/logs/demo.access.log\";", config);
        Assert.Contains("error_log  \"D:/logs/demo.error.log\" error;", config);
    }

    [Fact]
    public void ExternalScanner_ParsesExistingHttpsAndStaticConfigs()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "testdata", "external-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "meishu-https.conf"), """
                server {
                    listen 80;
                    server_name meishu.yudiedu.cn;
                    location / { return 301 https://$host$request_uri; }
                    access_log logs/meishu.access.log;
                    error_log logs/meishu.error.log warn;
                }
                server {
                    listen 443 ssl;
                    server_name meishu.yudiedu.cn;
                    ssl_certificate E:/nginx/ssl/meishu.pem;
                    ssl_certificate_key E:/nginx/ssl/meishu-key.pem;
                    location / { proxy_pass https://192.168.2.222:7778; }
                }
                """);
            File.WriteAllText(Path.Combine(root, "shufa.conf"), """
                server {
                    listen 80;
                    server_name shufa.yudiedu.cn;
                    root E:/www/shufa/dist;
                    index index.html;
                    location / { try_files $uri $uri/ /index.html; }
                    access_log logs/shufa.access.log;
                    error_log logs/shufa.error.log warn;
                }
                """);
            File.WriteAllText(Path.Combine(root, "hm-0123456789abcdef0123456789abcdef.conf"), "server { listen 80; }");

            var external = NginxExternalConfigScanner.Scan(root, Array.Empty<string>());
            Assert.Equal(2, external.Count);

            var meishu = Assert.Single(external, item => item.FileName == "meishu-https.conf");
            Assert.True(meishu.SslEnabled);
            Assert.True(meishu.RedirectHttpToHttps);
            Assert.Equal(NginxSiteType.ReverseProxy, meishu.SiteType);
            Assert.Equal(80, meishu.HttpPort);
            Assert.Equal(443, meishu.HttpsPort);
            Assert.Contains("meishu.yudiedu.cn", meishu.Domains);
            Assert.Equal("https://192.168.2.222:7778", meishu.ProxyTarget);
            Assert.Equal("logs/meishu.access.log", meishu.AccessLogPath);
            Assert.Equal("logs/meishu.error.log", meishu.ErrorLogPath);

            var shufa = Assert.Single(external, item => item.FileName == "shufa.conf");
            Assert.False(shufa.SslEnabled);
            Assert.Equal(NginxSiteType.Static, shufa.SiteType);
            Assert.True(shufa.SpaFallback);
            Assert.Equal("E:/www/shufa/dist", shufa.RootPath);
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
    public void NginxSite_RawConfigUsesOriginalFileName()
    {
        var managed = new NginxSite { Name = "managed" };
        Assert.False(managed.IsRawConfig);
        Assert.EndsWith(".conf", managed.ConfigFileName);

        var raw = new NginxSite
        {
            Name = "raw",
            ConfigFileNameOverride = "meishu-https.conf"
        };
        Assert.True(raw.IsRawConfig);
        Assert.Equal("meishu-https.conf", raw.ConfigFileName);
        Assert.Equal("原样配置", raw.ManagementModeText);
    }

    [Fact]
    public void ConfigTextEditor_InsertsIncludeIntoHttpBlockAndIsIdempotent()
    {
        const string config = """
worker_processes  1;
events {
    worker_connections  1024;
}
http {
    include       mime.types;
    server {
        listen 80;
        server_name localhost;
    }
}
""";

        var result = NginxConfigTextEditor.EnsureInclude(config, @"C:\nginx\conf\hostsmanage.d");
        Assert.True(result.Success);
        Assert.Contains("include \"C:/nginx/conf/hostsmanage.d/*.conf\";", result.Text);
        Assert.True(NginxConfigTextEditor.ContainsManagedInclude(result.Text));

        var httpIndex = result.Text.IndexOf("http {", StringComparison.Ordinal);
        var includeIndex = result.Text.IndexOf("hostsmanage.d", StringComparison.Ordinal);
        var closingIndex = result.Text.LastIndexOf('}');
        Assert.True(includeIndex > httpIndex);
        Assert.True(includeIndex < closingIndex);

        var second = NginxConfigTextEditor.EnsureInclude(result.Text, @"C:\nginx\conf\hostsmanage.d");
        Assert.True(second.Success);
        Assert.Equal(result.Text, second.Text);
    }

    [Fact]
    public void ConfigTextEditor_ReportsMissingHttpBlock()
    {
        var result = NginxConfigTextEditor.EnsureInclude("worker_processes 1;", @"C:\nginx\conf\hostsmanage.d");
        Assert.False(result.Success);
        Assert.Contains("http", result.Message);
    }

    [Fact]
    public void DomainHelper_SupportsWildcardAndRejectsBadValues()
    {
        Assert.True(NginxDomainHelper.TryNormalize("*.demo.local, API.demo.local", out var normalized, out var domains, out _));
        Assert.Equal("*.demo.local api.demo.local", normalized);
        Assert.Equal(2, domains.Count);

        Assert.False(NginxDomainHelper.TryNormalize("bad domain!", out _, out _, out var error));
        Assert.Contains("格式不正确", error);
    }
}
