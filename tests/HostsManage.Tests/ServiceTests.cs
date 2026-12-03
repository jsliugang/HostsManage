using HostsManage.Models;
using HostsManage.Services;
using Xunit;

namespace HostsManage.Tests;

public sealed class ServiceTests
{
    [Fact]
    public async Task CertificateService_GeneratesAndValidatesSelfSignedCertificate()
    {
        var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata", "certs-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(testRoot);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var service = new CertificateService(paths, logger);

        try
        {
            var generated = await service.GenerateSelfSignedAsync(new[] { "demo.local", "www.demo.local" }, 30);
            Assert.True(File.Exists(generated.CertificatePath));
            Assert.True(File.Exists(generated.KeyPath));

            var validation = await service.ValidateAsync(
                generated.CertificatePath,
                generated.KeyPath,
                new[] { "demo.local", "www.demo.local" });

            Assert.True(validation.IsValid);
            Assert.NotNull(validation.Info);
            Assert.Contains("demo.local", validation.Info!.DnsNames);
            Assert.True(validation.Info.HasPrivateKey);
            Assert.True(CertificateService.IsDomainCovered(new[] { "*.demo.local" }, "api.demo.local"));
            Assert.False(CertificateService.IsDomainCovered(new[] { "*.demo.local" }, "demo.local"));
        }
        finally
        {
            TryDeleteDirectory(testRoot);
        }
    }

    [Fact]
    public async Task BackupService_CreatesListsAndPrunesBackups()
    {
        var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata", "backup-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(testRoot);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var settings = new AppSettingsService(paths, logger);
        settings.Current.MaxBackups = 2;
        var service = new BackupService(paths, settings, logger);
        var source = Path.Combine(testRoot, "hosts-source.txt");
        await File.WriteAllTextAsync(source, "127.0.0.1 test.local");

        try
        {
            var first = await service.CreateAsync(source, BackupKind.Hosts);
            Assert.NotNull(first);
            await Task.Delay(20);
            await service.CreateAsync(source, BackupKind.Hosts);
            await Task.Delay(20);
            await service.CreateAsync(source, BackupKind.Hosts);

            var backups = service.List(BackupKind.Hosts);
            Assert.True(backups.Count <= 2);
            Assert.All(backups, backup => Assert.True(File.Exists(backup.FullPath)));
        }
        finally
        {
            TryDeleteDirectory(testRoot);
        }
    }

    [Fact]
    public async Task NginxSiteStore_PersistsSitesAsJson()
    {
        var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata", "store-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(testRoot);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);
        var store = new NginxSiteStore(paths, logger);
        var site = new NginxSite
        {
            Name = "JSON 站点",
            Domains = "json.local",
            SiteType = NginxSiteType.Static,
            RootPath = testRoot,
            State = NginxSiteState.Paused
        };

        try
        {
            await store.UpsertAsync(site);
            var loaded = await store.LoadAsync();

            Assert.Single(loaded);
            Assert.Equal("JSON 站点", loaded[0].Name);
            Assert.Equal(NginxSiteState.Paused, loaded[0].State);
            Assert.Equal("json.local", loaded[0].Domains);
        }
        finally
        {
            TryDeleteDirectory(testRoot);
        }
    }

    [Fact]
    public void Validator_RejectsDuplicateDomainsAndMissingDirectories()
    {
        var existing = new NginxSite
        {
            Name = "existing",
            Domains = "same.local",
            RootPath = AppContext.BaseDirectory,
            State = NginxSiteState.Enabled
        };
        var candidate = new NginxSite
        {
            Name = "candidate",
            Domains = "same.local",
            RootPath = Path.Combine(AppContext.BaseDirectory, "does-not-exist-" + Guid.NewGuid().ToString("N"))
        };

        var errors = NginxSiteValidator.Validate(candidate, new[] { existing }, isNew: true);
        Assert.Contains(errors, error => error.Contains("已被站点", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("不存在", StringComparison.Ordinal));
    }

    [Fact]
    public void AppPaths_UsesWritableCustomDirectory()
    {
        var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata", "paths-" + Guid.NewGuid().ToString("N"));
        var original = Environment.GetEnvironmentVariable("HOSTSMANAGE_DATA_DIR");
        try
        {
            Environment.SetEnvironmentVariable("HOSTSMANAGE_DATA_DIR", testRoot);
            var paths = AppPaths.CreateDefault();
            Assert.Equal(Path.GetFullPath(testRoot), paths.RootDirectory);
            paths.EnsureCreated();
            Assert.True(Directory.Exists(paths.HostsBackupsDirectory));
            Assert.True(Directory.Exists(paths.CertificatesDirectory));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOSTSMANAGE_DATA_DIR", original);
            TryDeleteDirectory(testRoot);
        }
    }

    [Fact]
    public void ElevationService_DetectsEffectiveIntegrityLevel()
    {
        var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata", "elevation-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(testRoot);
        paths.EnsureCreated();
        try
        {
            var service = new ElevationService(new AppLogger(paths));
            Assert.True(service.IntegrityRid >= 0, "应能读取当前进程令牌完整性级别");
            Assert.Equal(service.IsAdministrator, service.IsInAdministratorsGroup && service.IntegrityRid >= 0x3000);
            Assert.False(string.IsNullOrWhiteSpace(service.PermissionText));
        }
        finally
        {
            TryDeleteDirectory(testRoot);
        }
    }

    [Fact]
    public async Task AppSettingsService_LoadsExistingSettingsSynchronously()
    {
        var testRoot = Path.Combine(AppContext.BaseDirectory, "testdata", "settings-" + Guid.NewGuid().ToString("N"));
        var paths = new AppPaths(testRoot);
        paths.EnsureCreated();
        var logger = new AppLogger(paths);

        try
        {
            var writer = new AppSettingsService(paths, logger);
            writer.Current.NginxRootPath = @"C:\nginx-test";
            writer.Current.AutoReloadNginx = false;
            writer.Current.MaxBackups = 12;
            await writer.SaveAsync();

            var reader = new AppSettingsService(paths, logger);
            reader.Load();

            Assert.Equal(@"C:\nginx-test", reader.Current.NginxRootPath);
            Assert.False(reader.Current.AutoReloadNginx);
            Assert.Equal(12, reader.Current.MaxBackups);
        }
        finally
        {
            TryDeleteDirectory(testRoot);
        }
    }

    [Fact]
    public void KnowledgeBase_LoadsEmbeddedNginxArticles()
    {
        var service = new KnowledgeBaseService();
        var categories = service.Load();

        Assert.Equal(3, categories.Count);
        Assert.Equal(new[] { "常用命令说明", "常用配置说明", "更多配置说明" }, categories.Select(item => item.Title));
        Assert.True(categories.Sum(item => item.Articles.Count) >= 70);

        var allArticles = categories.SelectMany(item => item.Articles).ToList();
        Assert.All(allArticles, article =>
        {
            Assert.False(string.IsNullOrWhiteSpace(article.Title));
            Assert.NotEmpty(article.Sections);
            Assert.False(string.IsNullOrWhiteSpace(article.SearchText));
        });
        Assert.Contains(allArticles, article => article.Sections.Any(section => section.HasCode));
        Assert.Contains(allArticles, article => article.SearchText.Contains("proxy_pass", StringComparison.Ordinal));
        Assert.Contains(allArticles, article => article.SearchText.Contains("https://www.yuque.com/fileceo/lks2x5/", StringComparison.Ordinal));
    }

    [Fact]
    public void NginxPaths_NormalizesRoot()
    {
        var paths = NginxPaths.FromRoot(@" C:\nginx ");
        Assert.Equal(@"C:\nginx", paths.RootPath);
        Assert.Equal(@"C:\nginx\nginx.exe", paths.ExecutablePath);
        Assert.Equal(@"C:\nginx\conf\nginx.conf", paths.ConfigPath);
        Assert.Equal(@"C:\nginx\conf\hostsmanage.d", paths.ManagedSitesDirectory);
        Assert.False(paths.IsConfigured);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // ignored
        }
    }
}
