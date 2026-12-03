using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed record PortForwardResult(bool Success, string Message, string Details = "");

/// <summary>
/// Windows netsh portproxy 封装。只支持 IPv4 TCP 转发（Windows 自带 portproxy 的限制）。
/// </summary>
public sealed class PortForwardService
{
    private readonly AppPaths _paths;
    private readonly PortForwardStore _store;
    private readonly ProcessRunner _processRunner;
    private readonly AppLogger _logger;

    public PortForwardService(AppPaths paths, PortForwardStore store, ProcessRunner processRunner, AppLogger logger)
    {
        _paths = paths;
        _store = store;
        _processRunner = processRunner;
        _logger = logger;
    }

    public Task<List<PortForwardRule>> GetRulesAsync(CancellationToken cancellationToken = default)
        => _store.LoadAsync(cancellationToken);

    public async Task<PortForwardResult> SaveAsync(
        PortForwardRule rule,
        bool apply,
        CancellationToken cancellationToken = default)
    {
        var rules = await _store.LoadAsync(cancellationToken);
        if (rules.Any(existing =>
                existing.Id != rule.Id &&
                string.Equals(existing.ListenAddress, rule.ListenAddress, StringComparison.OrdinalIgnoreCase) &&
                existing.ListenPort == rule.ListenPort))
        {
            return new PortForwardResult(false,
                $"监听地址 {rule.ListenAddress}:{rule.ListenPort} 已被规则“{rules.First(existing =>
                    existing.Id != rule.Id &&
                    existing.ListenAddress.Equals(rule.ListenAddress, StringComparison.OrdinalIgnoreCase) &&
                    existing.ListenPort == rule.ListenPort).Name}”占用。");
        }

        var validation = Validate(rule);
        if (validation is not null)
        {
            return validation;
        }

        var old = rules.FirstOrDefault(existing => existing.Id == rule.Id);
        if (old is not null && old.Enabled && !SameEndpoint(old, rule))
        {
            await RemovePortProxyAsync(old, cancellationToken);
        }

        if (apply && rule.Enabled)
        {
            var applyResult = await AddPortProxyAsync(rule, cancellationToken);
            if (!applyResult.Success)
            {
                return applyResult;
            }

            rule.SystemApplied = true;
        }
        else
        {
            rule.SystemApplied = false;
        }

        rule.UpdatedAt = DateTime.Now;
        if (old is null)
        {
            rule.CreatedAt = DateTime.Now;
            rules.Add(rule);
        }
        else
        {
            var index = rules.FindIndex(existing => existing.Id == rule.Id);
            rules[index] = rule;
        }

        await _store.SaveAsync(rules, cancellationToken);
        return new PortForwardResult(true, apply ? "端口转发规则已保存并应用。" : "端口转发规则已保存。");
    }

    public async Task<PortForwardResult> SetEnabledAsync(
        PortForwardRule rule,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        var rules = await _store.LoadAsync(cancellationToken);
        var existing = rules.FirstOrDefault(item => item.Id == rule.Id);
        if (existing is null)
        {
            return new PortForwardResult(false, "规则不存在。");
        }

        if (enabled)
        {
            var apply = await AddPortProxyAsync(existing, cancellationToken);
            if (!apply.Success)
            {
                return apply;
            }

            existing.Enabled = true;
            existing.SystemApplied = true;
            existing.UpdatedAt = DateTime.Now;
            await _store.SaveAsync(rules, cancellationToken);
            return new PortForwardResult(true, "端口转发已启用。");
        }

        var remove = await RemovePortProxyAsync(existing, cancellationToken);
        if (!remove.Success)
        {
            return remove;
        }

        existing.Enabled = false;
        existing.SystemApplied = false;
        existing.UpdatedAt = DateTime.Now;
        await _store.SaveAsync(rules, cancellationToken);
        return new PortForwardResult(true, "端口转发已暂停，规则保留。");
    }

    public async Task<PortForwardResult> DeleteAsync(PortForwardRule rule, CancellationToken cancellationToken = default)
    {
        if (rule.Enabled || rule.SystemApplied)
        {
            var remove = await RemovePortProxyAsync(rule, cancellationToken);
            if (!remove.Success)
            {
                return remove;
            }
        }

        var rules = await _store.LoadAsync(cancellationToken);
        rules.RemoveAll(item => item.Id == rule.Id);
        await _store.SaveAsync(rules, cancellationToken);
        return new PortForwardResult(true, "端口转发规则已删除。");
    }

    public async Task<PortForwardResult> ApplyAllAsync(CancellationToken cancellationToken = default)
    {
        var rules = await _store.LoadAsync(cancellationToken);
        var failures = new List<string>();
        foreach (var rule in rules.Where(rule => rule.Enabled))
        {
            var result = await AddPortProxyAsync(rule, cancellationToken);
            rule.SystemApplied = result.Success;
            if (!result.Success)
            {
                failures.Add($"{rule.Name}: {result.Message}");
            }
        }

        await _store.SaveAsync(rules, cancellationToken);
        return failures.Count == 0
            ? new PortForwardResult(true, $"已应用 {rules.Count(rule => rule.Enabled)} 条启用的转发规则。")
            : new PortForwardResult(false, $"{failures.Count} 条规则应用失败。", string.Join(Environment.NewLine, failures));
    }

    public async Task<IReadOnlyList<PortProxyEndpoint>> GetSystemEndpointsAsync(CancellationToken cancellationToken = default)
    {
        var output = await RunNetshAsync(new[]
        {
            "interface", "portproxy", "show", "v4tov4"
        }, cancellationToken);

        if (!output.Success)
        {
            return Array.Empty<PortProxyEndpoint>();
        }

        var endpoints = new List<PortProxyEndpoint>();
        foreach (var line in output.Output.Split('\n'))
        {
            var parts = Regex.Split(line.Trim(), @"\s+");
            if (parts.Length != 4 ||
                !int.TryParse(parts[1], out var listenPort) ||
                !int.TryParse(parts[3], out var targetPort) ||
                listenPort is < 1 or > 65535 ||
                targetPort is < 1 or > 65535)
            {
                continue;
            }

            endpoints.Add(new PortProxyEndpoint(parts[0], listenPort, parts[2], targetPort));
        }

        return endpoints;
    }

    public async Task<PortForwardResult> ImportSystemRulesAsync(CancellationToken cancellationToken = default)
    {
        var endpoints = await GetSystemEndpointsAsync(cancellationToken);
        if (endpoints.Count == 0)
        {
            return new PortForwardResult(false, "没有发现系统现有的 IPv4 端口转发规则（或 netsh 无法读取）。");
        }

        var rules = await _store.LoadAsync(cancellationToken);
        var added = 0;
        foreach (var endpoint in endpoints)
        {
            if (rules.Any(rule =>
                    rule.ListenAddress.Equals(endpoint.ListenAddress, StringComparison.OrdinalIgnoreCase) &&
                    rule.ListenPort == endpoint.ListenPort))
            {
                continue;
            }

            rules.Add(new PortForwardRule
            {
                Name = $"导入 {endpoint.ListenPort}",
                ListenAddress = endpoint.ListenAddress,
                ListenPort = endpoint.ListenPort,
                TargetAddress = endpoint.TargetAddress,
                TargetPort = endpoint.TargetPort,
                Enabled = true,
                SystemApplied = true,
                Note = "从 netsh 系统规则导入"
            });
            added++;
        }

        await _store.SaveAsync(rules, cancellationToken);
        return new PortForwardResult(true, added == 0
            ? "系统规则均已存在，没有新增。"
            : $"已导入 {added} 条系统端口转发规则。");
    }

    public async Task<PortForwardResult> TestTargetAsync(PortForwardRule rule, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = new TcpClient();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            await client.ConnectAsync(rule.TargetAddress, rule.TargetPort, timeout.Token);
            return new PortForwardResult(true,
                $"目标 {rule.TargetAddress}:{rule.TargetPort} 可以建立 TCP 连接。");
        }
        catch (Exception ex)
        {
            return new PortForwardResult(false,
                $"无法连接目标 {rule.TargetAddress}:{rule.TargetPort}。",
                ex.Message);
        }
    }

    public async Task<PortForwardResult> AddFirewallRuleAsync(PortForwardRule rule, CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(
            "netsh.exe",
            new[]
            {
                "advfirewall", "firewall", "add", "rule",
                $"name=HostsManage PortForward {rule.Name}",
                "dir=in", "action=allow", "protocol=TCP",
                $"localport={rule.ListenPort}"
            },
            timeout: TimeSpan.FromSeconds(20),
            cancellationToken: cancellationToken);

        return result.Success
            ? new PortForwardResult(true, $"已为 TCP 端口 {rule.ListenPort} 添加入站防火墙规则。")
            : new PortForwardResult(false, "添加防火墙规则失败。", result.CombinedOutput);
    }

    public static IReadOnlyList<string> BuildCommand(PortForwardRule rule)
        => new[]
        {
            "netsh",
            "interface",
            "portproxy",
            "add",
            "v4tov4",
            $"listenport={rule.ListenPort}",
            $"listenaddress={rule.ListenAddress}",
            $"connectport={rule.TargetPort}",
            $"connectaddress={rule.TargetAddress}"
        };

    public static string BuildCommandText(PortForwardRule rule)
        => string.Join(' ', BuildCommand(rule));

    /// <summary>
    /// 传给 ProcessRunner 的参数不包含第 0 项可执行文件名，避免变成 netsh netsh ...
    /// </summary>
    public static IReadOnlyList<string> BuildNetshArguments(PortForwardRule rule)
        => BuildCommand(rule).Skip(1).ToArray();

    private async Task<PortForwardResult> AddPortProxyAsync(PortForwardRule rule, CancellationToken cancellationToken)
    {
        await RemovePortProxyAsync(rule, cancellationToken);
        var result = await _processRunner.RunAsync(
            "netsh.exe",
            BuildNetshArguments(rule),
            timeout: TimeSpan.FromSeconds(20),
            cancellationToken: cancellationToken);

        if (!result.Success)
        {
            _logger.Warning($"应用端口转发失败：{rule.EndpointText} -> {rule.TargetText}");
            return new PortForwardResult(false, "应用端口转发失败，请确认以管理员身份运行。", result.CombinedOutput);
        }

        _logger.Info($"端口转发已应用：{rule.EndpointText} -> {rule.TargetText}");
        return new PortForwardResult(true, "端口转发已应用。");
    }

    private async Task<PortForwardResult> RemovePortProxyAsync(PortForwardRule rule, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            "netsh.exe",
            new[]
            {
                "interface", "portproxy", "delete", "v4tov4",
                $"listenport={rule.ListenPort}",
                $"listenaddress={rule.ListenAddress}"
            },
            timeout: TimeSpan.FromSeconds(20),
            cancellationToken: cancellationToken);

        // 不存在的规则也视为成功，便于重复应用和清理。
        if (!result.Success &&
            !result.CombinedOutput.Contains("找不到", StringComparison.OrdinalIgnoreCase) &&
            !result.CombinedOutput.Contains("not found", StringComparison.OrdinalIgnoreCase) &&
            !result.CombinedOutput.Contains("没有", StringComparison.OrdinalIgnoreCase))
        {
            return new PortForwardResult(false, "移除端口转发失败。", result.CombinedOutput);
        }

        return new PortForwardResult(true, "端口转发已移除。");
    }

    private async Task<(bool Success, string Output)> RunNetshAsync(
        IEnumerable<string> args,
        CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            "netsh.exe",
            args,
            timeout: TimeSpan.FromSeconds(20),
            cancellationToken: cancellationToken);
        return (result.Success, result.CombinedOutput);
    }

    private static PortForwardResult? Validate(PortForwardRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            return new PortForwardResult(false, "请填写规则名称。");
        }

        if (!IPAddress.TryParse(rule.ListenAddress, out var listen) ||
            listen.AddressFamily != AddressFamily.InterNetwork)
        {
            return new PortForwardResult(false, "监听地址必须是 IPv4 地址，例如 0.0.0.0 或 127.0.0.1。");
        }

        if (rule.ListenPort is < 1 or > 65535)
        {
            return new PortForwardResult(false, "监听端口必须在 1-65535 之间。");
        }

        if (!IPAddress.TryParse(rule.TargetAddress, out var target) ||
            target.AddressFamily != AddressFamily.InterNetwork)
        {
            return new PortForwardResult(false, "目标地址必须是 IPv4 地址，例如 127.0.0.1 或 192.168.1.10。");
        }

        if (rule.TargetPort is < 1 or > 65535)
        {
            return new PortForwardResult(false, "目标端口必须在 1-65535 之间。");
        }

        return null;
    }

    private static bool SameEndpoint(PortForwardRule left, PortForwardRule right)
        => string.Equals(left.ListenAddress, right.ListenAddress, StringComparison.OrdinalIgnoreCase) &&
           left.ListenPort == right.ListenPort &&
           string.Equals(left.TargetAddress, right.TargetAddress, StringComparison.OrdinalIgnoreCase) &&
           left.TargetPort == right.TargetPort;
}
