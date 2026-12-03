using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed record SslOperationResult(bool Success, string Message, string Details = "");

public sealed class SslCertificateService
{
    private readonly AppPaths _paths;
    private readonly SslCertificateStore _store;
    private readonly SecretProtector _protector;
    private readonly WinAcmeService _winAcme;
    private readonly NginxSiteService _nginxSites;
    private readonly ProcessRunner _processRunner;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public SslCertificateService(
        AppPaths paths,
        SslCertificateStore store,
        SecretProtector protector,
        WinAcmeService winAcme,
        NginxSiteService nginxSites,
        ProcessRunner processRunner,
        AppLogger logger)
    {
        _paths = paths;
        _store = store;
        _protector = protector;
        _winAcme = winAcme;
        _nginxSites = nginxSites;
        _processRunner = processRunner;
        _logger = logger;
    }

    public bool IsWinAcmeAvailable => _winAcme.IsAvailable;
    public string WinAcmePath => _winAcme.WacsPath;

    public Task<List<SslCertificateRecord>> GetRecordsAsync(CancellationToken cancellationToken = default)
        => _store.LoadAsync(cancellationToken);

    public async Task<SslOperationResult> IssueAsync(
        SslCertificateRecord record,
        DnsCredentials credentials,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var validation = Validate(record, credentials);
            if (validation is not null)
            {
                return validation;
            }

            record.ProtectedCredentials = _protector.Protect(JsonSerializer.Serialize(credentials));
            record.FriendlyName = string.IsNullOrWhiteSpace(record.FriendlyName)
                ? $"hm-{record.Id:N}"
                : record.FriendlyName;
            record.CertificateDirectory = GetCertificateDirectory(record.Id);
            Directory.CreateDirectory(record.CertificateDirectory);
            record.LastAttemptAt = DateTime.Now;

            if (!_winAcme.IsAvailable)
            {
                record.LastMessage = "未找到 win-acme。请把 win-acme pluggable 版本放入 tools\\win-acme。";
                record.StoredStatus = CertificateLifecycleStatus.Error;
                await _store.UpsertAsync(record, cancellationToken);
                return new SslOperationResult(false, record.LastMessage);
            }

            var request = new WinAcmeRequest(
                record.FriendlyName,
                record.DomainList,
                record.Email,
                record.Provider,
                credentials,
                record.CertificateDirectory,
                record.UseStaging);

            var result = await _winAcme.IssueAsync(request, cancellationToken);
            if (!result.Success)
            {
                record.LastMessage = result.Message;
                if (record.NotAfter is null)
                {
                    record.StoredStatus = CertificateLifecycleStatus.Error;
                }

                await _store.UpsertAsync(record, cancellationToken);
                return new SslOperationResult(false, "证书申请失败。", result.Message);
            }

            var apply = await ApplyPemAsync(record, result, cancellationToken);
            if (!apply.Success)
            {
                record.LastMessage = apply.Message;
                await _store.UpsertAsync(record, cancellationToken);
                return apply;
            }

            record.LastIssuedAt = DateTime.Now;
            record.LastMessage = record.UseStaging
                ? "Staging 测试证书已签发。正式使用请关闭 Staging 后重新申请。"
                : "证书已签发。";
            record.StoredStatus = CertificateLifecycleStatus.Valid;
            await _store.UpsertAsync(record, cancellationToken);

            if (record.DeploySiteId is Guid siteId)
            {
                var deploy = await DeployToSiteAsync(record, siteId, cancellationToken);
                record.LastMessage = deploy.Success
                    ? record.LastMessage + " " + deploy.Message
                    : record.LastMessage + " 但部署失败：" + deploy.Message;
                await _store.UpsertAsync(record, cancellationToken);
                return deploy.Success
                    ? new SslOperationResult(true, record.LastMessage)
                    : new SslOperationResult(false, "证书已签发，但部署到 Nginx 失败。", deploy.Message);
            }

            return new SslOperationResult(true, record.LastMessage);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SslOperationResult> RenewAsync(
        SslCertificateRecord record,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (string.IsNullOrWhiteSpace(record.ProtectedCredentials))
            {
                return new SslOperationResult(false, "没有保存 DNS 凭据，无法自动续签。请重新填写凭据并申请。");
            }

            DnsCredentials credentials;
            try
            {
                var json = _protector.Unprotect(record.ProtectedCredentials);
                credentials = JsonSerializer.Deserialize<DnsCredentials>(json) ?? new DnsCredentials();
            }
            catch (Exception ex)
            {
                return new SslOperationResult(false, $"读取 DNS 凭据失败：{ex.Message}");
            }

            record.LastAttemptAt = DateTime.Now;
            var environment = BuildEnvironment(record.Provider, credentials);
            var result = await _winAcme.RenewAsync(
                record.FriendlyName,
                record.CertificateDirectory,
                cancellationToken,
                environment);

            if (!result.Success)
            {
                record.LastMessage = result.Message;
                if (record.NotAfter is null)
                {
                    record.StoredStatus = CertificateLifecycleStatus.Error;
                }

                await _store.UpsertAsync(record, cancellationToken);
                return new SslOperationResult(false, "证书续签失败。", result.Message);
            }

            var apply = await ApplyPemAsync(record, result, cancellationToken);
            if (!apply.Success)
            {
                record.LastMessage = apply.Message;
                await _store.UpsertAsync(record, cancellationToken);
                return apply;
            }

            record.LastIssuedAt = DateTime.Now;
            record.StoredStatus = CertificateLifecycleStatus.Valid;
            record.LastMessage = "证书续签成功。";
            await _store.UpsertAsync(record, cancellationToken);

            if (record.DeploySiteId is not null)
            {
                var reload = await _nginxSites.ReloadAsync(cancellationToken);
                if (!reload.Success)
                {
                    record.LastMessage += " 但 Nginx 重载失败：" + reload.Message;
                    await _store.UpsertAsync(record, cancellationToken);
                    return new SslOperationResult(false, "证书已续签，但 Nginx 重载失败。", reload.Message);
                }

                record.LastMessage += " Nginx 已重载。";
                await _store.UpsertAsync(record, cancellationToken);
            }

            return new SslOperationResult(true, record.LastMessage);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<SslOperationResult>> RenewDueAsync(CancellationToken cancellationToken = default)
    {
        var records = await _store.LoadAsync(cancellationToken);
        var due = records.Where(record =>
            record.AutoRenew &&
            record.NotAfter is not null &&
            record.NotAfter <= DateTime.Now.AddDays(record.RenewBeforeDays)).ToList();

        var results = new List<SslOperationResult>();
        foreach (var record in due)
        {
            results.Add(await RenewAsync(record, cancellationToken));
        }

        return results;
    }

    public async Task<SslOperationResult> DeployToSiteAsync(
        SslCertificateRecord record,
        Guid siteId,
        CancellationToken cancellationToken = default)
    {
        var sites = await _nginxSites.GetSitesAsync(cancellationToken);
        var site = sites.FirstOrDefault(item => item.Id == siteId);
        if (site is null)
        {
            return new SslOperationResult(false, "关联的 Nginx 站点不存在。");
        }

        if (site.IsRawConfig)
        {
            return new SslOperationResult(false,
                "该站点是原样保留配置，应用不能自动改写。请手动把证书路径写入原 .conf 文件。");
        }

        if (string.IsNullOrWhiteSpace(record.FullChainPath) || !File.Exists(record.FullChainPath) ||
            !File.Exists(record.PrivateKeyPath))
        {
            return new SslOperationResult(false, "证书文件不存在，无法部署。");
        }

        site.SslEnabled = true;
        site.CertificatePath = record.FullChainPath;
        site.CertificateKeyPath = record.PrivateKeyPath;
        site.UpdatedAt = DateTime.Now;
        var save = await _nginxSites.SaveSiteAsync(site, isNew: false, cancellationToken);
        if (!save.Success)
        {
            return new SslOperationResult(false, "更新 Nginx 站点配置失败。", save.Details);
        }

        record.DeploySiteId = site.Id;
        record.DeploySiteName = site.Name;
        record.LastMessage = $"证书已部署到站点 {site.Name}。";
        await _store.UpsertAsync(record, cancellationToken);
        return new SslOperationResult(true, record.LastMessage);
    }

    public async Task<SslOperationResult> DeleteAsync(
        SslCertificateRecord record,
        bool deleteFiles,
        CancellationToken cancellationToken = default)
    {
        await _store.RemoveAsync(record.Id, cancellationToken);
        if (deleteFiles && Directory.Exists(record.CertificateDirectory))
        {
            try
            {
                Directory.Delete(record.CertificateDirectory, recursive: true);
            }
            catch (Exception ex)
            {
                return new SslOperationResult(false, $"记录已删除，但证书目录清理失败：{ex.Message}");
            }
        }

        return new SslOperationResult(true, "证书记录已删除。");
    }

    public async Task<SslOperationResult> ExportAsync(
        SslCertificateRecord record,
        string destinationDirectory,
        bool createZip,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(record.FullChainPath) || !File.Exists(record.PrivateKeyPath))
        {
            return new SslOperationResult(false, "证书文件不存在。");
        }

        Directory.CreateDirectory(destinationDirectory);
        var baseName = SanitizeFileName(record.PrimaryDomain);
        var files = new[]
        {
            (Source: record.FullChainPath, Name: $"{baseName}-fullchain.pem"),
            (Source: record.PrivateKeyPath, Name: $"{baseName}-privkey.pem"),
            (Source: record.CertificatePath, Name: $"{baseName}-cert.pem"),
            (Source: record.ChainPath, Name: $"{baseName}-chain.pem")
        };

        foreach (var file in files.Where(file => !string.IsNullOrWhiteSpace(file.Source) && File.Exists(file.Source)))
        {
            File.Copy(file.Source, Path.Combine(destinationDirectory, file.Name), overwrite: true);
        }

        var readme = Path.Combine(destinationDirectory, "README.txt");
        await File.WriteAllTextAsync(readme,
            "HostsManage 导出的 Let's Encrypt 证书\r\n" +
            "fullchain.pem 用于 Nginx ssl_certificate，privkey.pem 用于 ssl_certificate_key。\r\n" +
            "私钥属于敏感信息，请限制访问权限，不要提交到代码仓库。\r\n",
            cancellationToken);

        if (!createZip)
        {
            return new SslOperationResult(true, $"证书已导出到：{destinationDirectory}");
        }

        var zipPath = Path.Combine(destinationDirectory, $"{baseName}-certificate.zip");
        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        ZipFile.CreateFromDirectory(destinationDirectory, zipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        return new SslOperationResult(true, $"证书已导出并打包：{zipPath}");
    }

    public async Task<SslOperationResult> InstallAutoRenewTaskAsync(CancellationToken cancellationToken = default)
    {
        var exePath = Path.Combine(AppContext.BaseDirectory, "HostsManage.exe");
        if (!File.Exists(exePath))
        {
            return new SslOperationResult(false, "找不到 HostsManage.exe，无法安装计划任务。");
        }

        // 用 .cmd 包装，避免 schtasks /TR 对内嵌引号的处理差异。
        var wrapperPath = Path.Combine(_paths.RootDirectory, "renew-ssl.cmd");
        await File.WriteAllTextAsync(
            wrapperPath,
            "@echo off\r\n" +
            $"\"{exePath}\" --renew-certificates\r\n",
            cancellationToken);
        var result = await _processRunner.RunAsync(
            "schtasks.exe",
            new[]
            {
                "/Create",
                "/TN", "HostsManage SSL Auto Renew",
                "/TR", wrapperPath,
                "/SC", "DAILY",
                "/ST", "03:15",
                "/RL", "HIGHEST",
                "/F"
            },
            timeout: TimeSpan.FromSeconds(30),
            cancellationToken: cancellationToken);

        if (!result.Success)
        {
            return new SslOperationResult(false, "安装自动续签计划任务失败。", result.CombinedOutput);
        }

        return new SslOperationResult(true,
            "已创建每日 03:15 运行的自动续签计划任务（HostsManage SSL Auto Renew）。" +
            "任务需要管理员权限，且运行账户必须能解密当前用户保存的 DNS 凭据。");
    }

    private async Task<SslOperationResult> ApplyPemAsync(
        SslCertificateRecord record,
        WinAcmePemResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(result.FullChainPath) || !File.Exists(result.PrivateKeyPath))
            {
                return new SslOperationResult(false, "win-acme 返回的 PEM 文件不存在。");
            }

            Directory.CreateDirectory(record.CertificateDirectory);
            var fullChain = Path.Combine(record.CertificateDirectory, "fullchain.pem");
            var privateKey = Path.Combine(record.CertificateDirectory, "privkey.pem");
            var cert = Path.Combine(record.CertificateDirectory, "cert.pem");
            var chain = Path.Combine(record.CertificateDirectory, "chain.pem");

            File.Copy(result.FullChainPath, fullChain, overwrite: true);
            File.Copy(result.PrivateKeyPath, privateKey, overwrite: true);
            File.Copy(string.IsNullOrWhiteSpace(result.CertificatePath) ? result.FullChainPath : result.CertificatePath,
                cert, overwrite: true);
            if (!string.IsNullOrWhiteSpace(result.ChainPath) && File.Exists(result.ChainPath))
            {
                File.Copy(result.ChainPath, chain, overwrite: true);
            }

            using var certificate = X509Certificate2.CreateFromPemFile(fullChain, privateKey);
            record.FullChainPath = fullChain;
            record.PrivateKeyPath = privateKey;
            record.CertificatePath = cert;
            record.ChainPath = File.Exists(chain) ? chain : string.Empty;
            record.NotBefore = certificate.NotBefore;
            record.NotAfter = certificate.NotAfter;
            record.Issuer = certificate.Issuer;
            record.StoredStatus = CertificateLifecycleStatus.Valid;
            await Task.CompletedTask;
            return new SslOperationResult(true, "证书文件已保存。");
        }
        catch (Exception ex)
        {
            _logger.Error("保存 PEM 证书失败。", ex);
            return new SslOperationResult(false, $"证书文件保存/解析失败：{ex.Message}");
        }
    }

    private SslOperationResult? Validate(SslCertificateRecord record, DnsCredentials credentials)
    {
        if (record.DomainList.Count == 0)
        {
            return new SslOperationResult(false, "请至少填写一个域名。");
        }

        if (record.DomainList.Any(domain =>
                domain.Contains("://", StringComparison.Ordinal) ||
                domain.Contains('/', StringComparison.Ordinal) ||
                domain.Contains(' ', StringComparison.Ordinal)))
        {
            return new SslOperationResult(false, "域名格式不正确，请只填写域名，例如 example.com 或 *.example.com。");
        }

        if (string.IsNullOrWhiteSpace(record.Email) || !record.Email.Contains('@'))
        {
            return new SslOperationResult(false, "请填写有效的 ACME 账户邮箱。");
        }

        if (record.Provider == DnsProviderKind.Cloudflare && string.IsNullOrWhiteSpace(credentials.ApiToken))
        {
            return new SslOperationResult(false, "请填写 Cloudflare API Token。");
        }

        if (record.Provider == DnsProviderKind.Aliyun &&
            (string.IsNullOrWhiteSpace(credentials.ApiId) || string.IsNullOrWhiteSpace(credentials.ApiSecret)))
        {
            return new SslOperationResult(false, "请填写阿里云 AccessKey ID 和 Secret。");
        }

        if (record.Provider == DnsProviderKind.Tencent &&
            (string.IsNullOrWhiteSpace(credentials.ApiId) || string.IsNullOrWhiteSpace(credentials.ApiKey)))
        {
            return new SslOperationResult(false, "请填写腾讯云 SecretId 和 SecretKey。");
        }

        if (record.Provider == DnsProviderKind.GoDaddy &&
            (string.IsNullOrWhiteSpace(credentials.ApiKey) || string.IsNullOrWhiteSpace(credentials.ApiSecret)))
        {
            return new SslOperationResult(false, "请填写 GoDaddy API Key 和 Secret。");
        }

        if (record.Provider == DnsProviderKind.Huawei &&
            (string.IsNullOrWhiteSpace(credentials.AccessKey) ||
             string.IsNullOrWhiteSpace(credentials.SecretKey)))
        {
            return new SslOperationResult(false, "请填写华为云 AK 和 SK。");
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string> BuildEnvironment(
        DnsProviderKind provider, DnsCredentials credentials)
    {
        if (provider != DnsProviderKind.Huawei)
        {
            return new Dictionary<string, string>();
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["HOSTSMANAGE_HUAWEI_AK"] = credentials.AccessKey,
            ["HOSTSMANAGE_HUAWEI_SK"] = credentials.SecretKey,
            ["HOSTSMANAGE_HUAWEI_REGION"] = credentials.Region,
            ["HOSTSMANAGE_HUAWEI_PROJECT_ID"] = credentials.ProjectId
        };
    }

    private string GetCertificateDirectory(Guid id)
        => Path.Combine(_paths.CertificatesDirectory, "letsencrypt", id.ToString("N"));

    private static string SanitizeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "certificate" : sanitized;
    }
}
