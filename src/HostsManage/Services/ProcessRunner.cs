using System.Diagnostics;
using System.Text;

namespace HostsManage.Services;

public sealed record ProcessResult(int ExitCode, string Output, string Error, bool TimedOut = false)
{
    public bool Success => !TimedOut && ExitCode == 0;
    public string CombinedOutput => string.Join(
        Environment.NewLine,
        new[] { Output, Error }.Where(static text => !string.IsNullOrWhiteSpace(text)));

    public static ProcessResult Failure(string message) => new(-1, string.Empty, message);
}

public sealed class ProcessRunner
{
    public async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return ProcessResult.Failure($"无法启动进程：{fileName}");
            }
        }
        catch (Exception ex)
        {
            return ProcessResult.Failure($"无法启动进程：{fileName}。{ex.Message}");
        }

        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(30);
        using var timeoutCts = new CancellationTokenSource(effectiveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // ignored
                }
            }
        }

        string output;
        string error;
        try
        {
            output = await outputTask;
            error = await errorTask;
        }
        catch
        {
            output = string.Empty;
            error = string.Empty;
        }

        var exitCode = process.HasExited ? process.ExitCode : -1;
        return new ProcessResult(exitCode, output.Trim(), error.Trim(), timedOut);
    }
}
