namespace HostsManage.Services;

public sealed class AppLogger
{
    private readonly AppPaths _paths;
    private readonly object _sync = new();

    public AppLogger(AppPaths paths)
    {
        _paths = paths;
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Warning(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(_paths.LogsDirectory);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
            if (exception is not null)
            {
                line += Environment.NewLine + exception;
            }

            lock (_sync)
            {
                File.AppendAllText(_paths.LogFile, line + Environment.NewLine);
            }
        }
        catch
        {
            // 日志失败不能影响主流程。
        }
    }
}
