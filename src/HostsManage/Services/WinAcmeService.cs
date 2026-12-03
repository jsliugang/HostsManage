using System.Text;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed record WinAcmeRequest(
    string FriendlyName,
    IReadOnlyList<string> Domains,
    string Email,
    DnsProviderKind Provider,
    DnsCredentials Credentials,
    string OutputDirectory,
    bool UseStaging);

public sealed record WinAcmePemResult(
    bool Success,
    string Message,
    string FullChainPath = "",
    string PrivateKeyPath = "",
    string CertificatePath = "",
    string ChainPath = "");

/// <summary>
/// win-acme 命令行封装。win-acme 负责 ACME 账户、DNS-01 验证、密钥生成和续期记录；
/// HostsManage 负责 UI、凭据保护、证书文件稳定化和 Nginx 部署。
/// </summary>
public sealed class WinAcmeService
{
    public const string StagingDirectory = "https://acme-staging-v02.api.letsencrypt.org/directory";

    private readonly AppPaths _paths;
    private readonly ProcessRunner _processRunner;
    private readonly AppLogger _logger;

    public WinAcmeService(AppPaths paths, ProcessRunner processRunner, AppLogger logger)
    {
        _paths = paths;
        _processRunner = processRunner;
        _logger = logger;
    }

    public string WacsPath
    {
        get
        {
            var candidates = new[]
            {
                Path.Combine(AppContext.BaseDirectory, "tools", "win-acme", "wacs.exe"),
                Path.Combine(AppContext.BaseDirectory, "win-acme", "wacs.exe"),
                Path.Combine(_paths.RootDirectory, "tools", "win-acme", "wacs.exe")
            };
            return candidates.FirstOrDefault(File.Exists) ?? candidates[0];
        }
    }

    public string ToolsDirectory => Path.GetDirectoryName(WacsPath) ?? AppContext.BaseDirectory;

    public string HuaweiScriptPath => Path.Combine(ToolsDirectory, "scripts", "huawei-dns.ps1");

    public bool IsAvailable => File.Exists(WacsPath);

    public IReadOnlyList<string> BuildIssueArguments(WinAcmeRequest request)
    {
        var args = new List<string>
        {
            "--source", "manual",
            "--host", string.Join(",", request.Domains),
            "--emailaddress", request.Email,
            "--accepttos",
            "--validationmode", "dns-01",
            "--store", "pemfiles",
            "--pemfilespath", request.OutputDirectory,
            "--pemfilesname", request.FriendlyName,
            "--friendlyname", request.FriendlyName,
            "--notaskscheduler"
        };

        if (request.UseStaging)
        {
            args.Add("--baseuri");
            args.Add(StagingDirectory);
        }

        args.AddRange(BuildValidationArguments(request.Provider, request.Credentials, request.FriendlyName));
        return args;
    }

    public IReadOnlyList<string> BuildRenewArguments(string friendlyName)
    {
        return new[]
        {
            "--renew",
            "--friendlyname", friendlyName,
            "--notaskscheduler"
        };
    }

    public IReadOnlyDictionary<string, string> BuildEnvironment(WinAcmeRequest request)
    {
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (request.Provider == DnsProviderKind.Huawei)
        {
            environment["HOSTSMANAGE_HUAWEI_AK"] = request.Credentials.AccessKey;
            environment["HOSTSMANAGE_HUAWEI_SK"] = request.Credentials.SecretKey;
            environment["HOSTSMANAGE_HUAWEI_REGION"] = request.Credentials.Region;
            environment["HOSTSMANAGE_HUAWEI_PROJECT_ID"] = request.Credentials.ProjectId;
        }

        return environment;
    }

    public async Task<WinAcmePemResult> IssueAsync(WinAcmeRequest request, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable)
        {
            return new WinAcmePemResult(false,
                "未找到 win-acme。请将 win-acme pluggable 版本放到 tools\\win-acme 目录，并确保 wacs.exe 存在。");
        }

        Directory.CreateDirectory(request.OutputDirectory);

        try
        {
            var arguments = BuildIssueArguments(request);
            _logger.Info($"开始申请证书：{string.Join(",", request.Domains)}；DNS={request.Provider}；Staging={request.UseStaging}");
            var result = await _processRunner.RunAsync(
                WacsPath,
                arguments,
                Path.GetDirectoryName(WacsPath),
                TimeSpan.FromMinutes(12),
                cancellationToken,
                BuildEnvironment(request));

            return await ResolveResultAsync(result, request.OutputDirectory, request.FriendlyName, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.Error("调用 win-acme 失败。", ex);
            return new WinAcmePemResult(false, $"调用 win-acme 失败：{ex.Message}");
        }
    }

    public async Task<WinAcmePemResult> RenewAsync(string friendlyName, string outputDirectory,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        if (!IsAvailable)
        {
            return new WinAcmePemResult(false,
                "未找到 win-acme。请将 win-acme pluggable 版本放到 tools\\win-acme 目录，并确保 wacs.exe 存在。");
        }

        var result = await _processRunner.RunAsync(
            WacsPath,
            BuildRenewArguments(friendlyName),
            Path.GetDirectoryName(WacsPath),
            TimeSpan.FromMinutes(12),
            cancellationToken,
            environment);
        return await ResolveResultAsync(result, outputDirectory, friendlyName, cancellationToken);
    }

    private IEnumerable<string> BuildValidationArguments(
        DnsProviderKind provider, DnsCredentials credentials, string friendlyName)
    {
        switch (provider)
        {
            case DnsProviderKind.Cloudflare:
                return new[]
                {
                    "--validation", "cloudflare",
                    "--cloudflareapitoken", Require(credentials.ApiToken, "Cloudflare API Token")
                };
            case DnsProviderKind.Aliyun:
                return new[]
                {
                    "--validation", "aliyun",
                    "--aliyunapiid", Require(credentials.ApiId, "阿里云 AccessKey ID"),
                    "--aliyunapisecret", Require(credentials.ApiSecret, "阿里云 AccessKey Secret")
                };
            case DnsProviderKind.Tencent:
                return new[]
                {
                    "--validation", "tencent",
                    "--tencentapiid", Require(credentials.ApiId, "腾讯云 SecretId"),
                    "--tencentapikey", Require(credentials.ApiKey, "腾讯云 SecretKey")
                };
            case DnsProviderKind.GoDaddy:
                return new[]
                {
                    "--validation", "godaddy",
                    "--apikey", Require(credentials.ApiKey, "GoDaddy API Key"),
                    "--apisecret", Require(credentials.ApiSecret, "GoDaddy API Secret")
                };
            case DnsProviderKind.Huawei:
                if (!File.Exists(HuaweiScriptPath))
                {
                    throw new FileNotFoundException(
                        "未找到华为云 DNS 验证脚本。", HuaweiScriptPath);
                }

                Require(credentials.AccessKey, "华为云 AccessKey");
                Require(credentials.SecretKey, "华为云 SecretKey");
                return new[]
                {
                    "--validation", "script",
                    "--dnsscript", HuaweiScriptPath,
                    "--dnscreatescriptarguments", "create {Identifier} {RecordName} {Token} {ZoneName}",
                    "--dnsdeletescriptarguments", "delete {Identifier} {RecordName} {Token} {ZoneName}"
                };
            default:
                throw new ArgumentOutOfRangeException(nameof(provider), provider, "不支持的 DNS 服务商。");
        }
    }

    private async Task<WinAcmePemResult> ResolveResultAsync(
        ProcessResult result, string outputDirectory, string friendlyName, CancellationToken cancellationToken)
    {
        var output = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(result.Output))
        {
            output.AppendLine(result.Output);
        }

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            output.AppendLine(result.Error);
        }

        if (!result.Success)
        {
            var message = result.TimedOut
                ? "win-acme 执行超时。请检查 DNS API 权限、网络或 DNS 传播时间。"
                : "win-acme 申请/续签失败。";
            message += Environment.NewLine + Tail(output.ToString(), 2200);
            _logger.Warning(message);
            return new WinAcmePemResult(false, message);
        }

        var files = FindPemFiles(outputDirectory, friendlyName);
        if (files is null)
        {
            var message = "win-acme 已结束，但没有找到 PEM 证书文件。请检查 win-acme 日志和插件是否正确加载。";
            message += Environment.NewLine + Tail(output.ToString(), 1200);
            return new WinAcmePemResult(false, message);
        }

        await Task.CompletedTask;
        return new WinAcmePemResult(
            true,
            "win-acme 执行成功。",
            files.Value.FullChain,
            files.Value.PrivateKey,
            files.Value.Certificate,
            files.Value.Chain);
    }

    private static (string FullChain, string PrivateKey, string Certificate, string Chain)? FindPemFiles(
        string directory, string friendlyName)
    {
        if (!Directory.Exists(directory))
        {
            return null;
        }

        var prefix = friendlyName.Replace("*", "_", StringComparison.Ordinal);
        var chain = Path.Combine(directory, $"{prefix}-chain.pem");
        var key = Path.Combine(directory, $"{prefix}-key.pem");
        var crt = Path.Combine(directory, $"{prefix}-crt.pem");
        var chainOnly = Path.Combine(directory, $"{prefix}-chain-only.pem");

        if (File.Exists(chain) && File.Exists(key))
        {
            return (chain, key, File.Exists(crt) ? crt : chain, File.Exists(chainOnly) ? chainOnly : string.Empty);
        }

        var newestChain = Directory.EnumerateFiles(directory, "*-chain.pem")
            .Where(path => !path.EndsWith("-chain-only.pem", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (newestChain is null)
        {
            return null;
        }

        var newestKey = Directory.EnumerateFiles(directory, "*-key.pem")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (newestKey is null)
        {
            return null;
        }

        var newestCrt = Directory.EnumerateFiles(directory, "*-crt.pem")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault() ?? newestChain;
        var newestChainOnly = Directory.EnumerateFiles(directory, "*-chain-only.pem")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault() ?? string.Empty;
        return (newestChain, newestKey, newestCrt, newestChainOnly);
    }

    private static string Require(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"请填写{name}。");
        }

        return value.Trim();
    }

    private static string Tail(string text, int maxLength)
    {
        var normalized = text.Trim();
        return normalized.Length <= maxLength ? normalized : normalized[^maxLength..];
    }
}
