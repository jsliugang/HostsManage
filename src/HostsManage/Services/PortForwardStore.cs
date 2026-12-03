using System.Text.Json;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class PortForwardStore
{
    private readonly AppPaths _paths;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public PortForwardStore(AppPaths paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public string FilePath => Path.Combine(_paths.RootDirectory, "port-forwardings.json");

    public async Task<List<PortForwardRule>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(FilePath))
            {
                return new List<PortForwardRule>();
            }

            var json = await File.ReadAllTextAsync(FilePath, cancellationToken);
            var rules = JsonSerializer.Deserialize<List<PortForwardRule>>(json, JsonOptions)
                        ?? new List<PortForwardRule>();
            foreach (var rule in rules)
            {
                Normalize(rule);
            }

            return rules;
        }
        catch (Exception ex)
        {
            _logger.Error("读取端口转发规则失败。", ex);
            return new List<PortForwardRule>();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(IReadOnlyList<PortForwardRule> rules, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var temp = FilePath + ".tmp";
            var json = JsonSerializer.Serialize(rules, JsonOptions);
            await File.WriteAllTextAsync(temp, json, cancellationToken);
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void Normalize(PortForwardRule rule)
    {
        rule.Name ??= string.Empty;
        rule.ListenAddress = string.IsNullOrWhiteSpace(rule.ListenAddress) ? "0.0.0.0" : rule.ListenAddress.Trim();
        rule.TargetAddress = string.IsNullOrWhiteSpace(rule.TargetAddress) ? "127.0.0.1" : rule.TargetAddress.Trim();
        rule.Note ??= string.Empty;
        rule.ListenPort = Math.Clamp(rule.ListenPort, 0, 65535);
        rule.TargetPort = Math.Clamp(rule.TargetPort, 0, 65535);
    }
}
