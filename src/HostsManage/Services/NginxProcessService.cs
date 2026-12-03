using System.Diagnostics;
using System.Text.RegularExpressions;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed partial class NginxProcessService
{
    private readonly AppSettingsService _settings;
    private readonly ProcessRunner _processRunner;
    private readonly AppLogger _logger;

    public NginxProcessService(AppSettingsService settings, ProcessRunner processRunner, AppLogger logger)
    {
        _settings = settings;
        _processRunner = processRunner;
        _logger = logger;
    }

    public NginxPaths GetPaths() => NginxPaths.FromRoot(_settings.Current.NginxRootPath);

    public bool IsRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("nginx");
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }
        }
        catch
        {
            return false;
        }
    }

    public async Task<NginxEnvironmentStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        var configured = paths.IsConfigured;
        var running = IsRunning();
        var includeConfigured = false;
        var version = string.Empty;

        if (configured)
        {
            try
            {
                var text = await File.ReadAllTextAsync(paths.ConfigPath, cancellationToken);
                includeConfigured = NginxConfigTextEditor.ContainsManagedInclude(text);
            }
            catch (Exception ex)
            {
                _logger.Warning($"读取 nginx.conf 失败：{ex.Message}");
            }

            version = await GetVersionAsync(cancellationToken) ?? string.Empty;
        }

        string message;
        if (!configured)
        {
            message = paths.HasRoot
                ? "路径无效：未找到 nginx.exe 或 conf/nginx.conf。"
                : "尚未配置 Nginx 目录。";
        }
        else if (!includeConfigured)
        {
            message = running ? "Nginx 正在运行，但尚未初始化 HostsManage include。" : "已完成路径配置，等待初始化 include。";
        }
        else
        {
            message = running ? "Nginx 正在运行，配置集成已就绪。" : "Nginx 未运行，配置集成已就绪。";
        }

        return new NginxEnvironmentStatus(paths, configured, running, includeConfigured, version, message);
    }

    public async Task<NginxOperationResult> TestAsync(CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Fail("Nginx 尚未配置。请先在“设置”中选择 Nginx 根目录。");
        }

        var result = await RunNginxAsync(paths, new[] { "-t" }, TimeSpan.FromSeconds(30), cancellationToken);
        if (result.Success)
        {
            _logger.Info("Nginx 配置检查通过。");
            return NginxOperationResult.Ok("Nginx 配置检查通过。", result.CombinedOutput);
        }

        _logger.Warning($"Nginx 配置检查失败：{result.CombinedOutput}");
        return NginxOperationResult.Fail("Nginx 配置检查失败，请根据详细信息修正。", result.CombinedOutput);
    }

    public async Task<NginxOperationResult> ReloadAsync(bool testFirst = true, CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Fail("Nginx 尚未配置。请先在“设置”中选择 Nginx 根目录。");
        }

        if (!IsRunning())
        {
            return NginxOperationResult.Fail("Nginx 未运行，无法重载。请先启动 Nginx。");
        }

        if (testFirst)
        {
            var test = await TestAsync(cancellationToken);
            if (!test.Success)
            {
                return test;
            }
        }

        var result = await RunNginxAsync(paths, new[] { "-s", "reload" }, TimeSpan.FromSeconds(20), cancellationToken, includeConfig: false);
        if (result.Success)
        {
            _logger.Info("Nginx 配置已重载。");
            return NginxOperationResult.Ok("Nginx 配置已重载。", result.CombinedOutput);
        }

        _logger.Warning($"Nginx 重载失败：{result.CombinedOutput}");
        return NginxOperationResult.Fail("Nginx 重载失败，请检查 Nginx 是否仍在运行。", result.CombinedOutput);
    }

    public async Task<NginxOperationResult> StartAsync(CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Fail("Nginx 尚未配置。请先在“设置”中选择 Nginx 根目录。");
        }

        if (IsRunning())
        {
            return NginxOperationResult.Ok("Nginx 已在运行。");
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = paths.ExecutablePath,
                WorkingDirectory = paths.RootPath,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add(EnsureTrailingSlash(paths.RootPath));
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(paths.ConfigPath);

            using var process = Process.Start(startInfo);
            for (var attempt = 0; attempt < 10; attempt++)
            {
                await Task.Delay(250, cancellationToken);
                if (IsRunning())
                {
                    _logger.Info("Nginx 已启动。");
                    return NginxOperationResult.Ok("Nginx 已启动。");
                }
            }

            var errorTail = ReadErrorLogTail(paths);
            _logger.Warning($"Nginx 启动失败。{errorTail}");
            return NginxOperationResult.Fail("Nginx 启动失败，请查看错误日志。", errorTail);
        }
        catch (Exception ex)
        {
            _logger.Error("启动 Nginx 失败。", ex);
            return NginxOperationResult.Fail($"启动 Nginx 失败：{ex.Message}");
        }
    }

    public async Task<NginxOperationResult> StopAsync(CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return NginxOperationResult.Fail("Nginx 尚未配置。");
        }

        if (!IsRunning())
        {
            return NginxOperationResult.Ok("Nginx 当前未运行。");
        }

        var quit = await RunNginxAsync(paths, new[] { "-s", "quit" }, TimeSpan.FromSeconds(15), cancellationToken, includeConfig: false);
        if (await WaitForStopAsync(TimeSpan.FromSeconds(4), cancellationToken))
        {
            _logger.Info("Nginx 已停止。");
            return NginxOperationResult.Ok("Nginx 已停止。", quit.CombinedOutput);
        }

        var stop = await RunNginxAsync(paths, new[] { "-s", "stop" }, TimeSpan.FromSeconds(15), cancellationToken, includeConfig: false);
        if (await WaitForStopAsync(TimeSpan.FromSeconds(3), cancellationToken))
        {
            _logger.Info("Nginx 已强制停止。");
            return NginxOperationResult.Ok("Nginx 已停止。", stop.CombinedOutput);
        }

        return NginxOperationResult.Fail("Nginx 未能停止，请手动检查进程。", stop.CombinedOutput);
    }

    public async Task<string?> GetVersionAsync(CancellationToken cancellationToken = default)
    {
        var paths = GetPaths();
        if (!paths.IsConfigured)
        {
            return null;
        }

        var result = await RunNginxAsync(paths, new[] { "-v" }, TimeSpan.FromSeconds(6), cancellationToken);
        var text = result.CombinedOutput;
        var match = VersionRegex().Match(text);
        return match.Success ? match.Groups[1].Value : string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static string? DetectRoot()
    {
        var candidates = new List<string>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                candidates.Add(path.Trim().Trim('"'));
            }
        }

        Add(Environment.GetEnvironmentVariable("NGINX_HOME"));
        Add(Path.Combine(AppContext.BaseDirectory, "nginx"));
        Add(@"C:\nginx");
        Add(@"D:\nginx");
        Add(@"E:\nginx");
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nginx"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "nginx"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "nginx"));

        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var entry in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(entry.Trim(), "nginx.exe")))
                {
                    Add(Path.GetDirectoryName(Path.Combine(entry.Trim(), "nginx.exe")));
                }
            }
            catch
            {
                // ignored
            }
        }

        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(static drive => drive.DriveType == DriveType.Fixed && drive.IsReady))
            {
                foreach (var directory in Directory.EnumerateDirectories(drive.RootDirectory.FullName))
                {
                    var name = Path.GetFileName(directory);
                    if (name.Contains("nginx", StringComparison.OrdinalIgnoreCase))
                    {
                        Add(directory);
                    }
                }
            }
        }
        catch
        {
            // 扫描失败不影响常见路径检测。
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(Path.Combine(candidate, "nginx.exe")) &&
                    File.Exists(Path.Combine(candidate, "conf", "nginx.conf")))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch
            {
                // ignored
            }
        }

        return null;
    }

    private async Task<ProcessResult> RunNginxAsync(
        NginxPaths paths,
        IEnumerable<string> extraArguments,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        bool includeConfig = true)
    {
        var arguments = new List<string>
        {
            "-p", EnsureTrailingSlash(paths.RootPath)
        };
        if (includeConfig)
        {
            arguments.Add("-c");
            arguments.Add(paths.ConfigPath);
        }

        arguments.AddRange(extraArguments);
        return await _processRunner.RunAsync(paths.ExecutablePath, arguments, paths.RootPath, timeout, cancellationToken);
    }

    private static async Task<bool> WaitForStopAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, cancellationToken);
            try
            {
                var processes = Process.GetProcessesByName("nginx");
                try
                {
                    if (processes.Length == 0)
                    {
                        return true;
                    }
                }
                finally
                {
                    foreach (var process in processes)
                    {
                        process.Dispose();
                    }
                }
            }
            catch
            {
                // ignored
            }
        }

        return false;
    }

    private static string EnsureTrailingSlash(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)
            ? path
            : path + Path.DirectorySeparatorChar;

    private static string ReadErrorLogTail(NginxPaths paths)
    {
        try
        {
            var logPath = Path.Combine(paths.LogsDirectory, "error.log");
            if (!File.Exists(logPath))
            {
                return string.Empty;
            }

            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = (int)Math.Min(stream.Length, 8192);
            stream.Seek(-length, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch
        {
            return string.Empty;
        }
    }

    [GeneratedRegex(@"nginx/([\d.]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionRegex();
}
