namespace HostsManage.Services;

public sealed class AppPaths
{
    public AppPaths(string rootDirectory)
    {
        RootDirectory = rootDirectory;
    }

    public string RootDirectory { get; }
    public string SettingsFile => Path.Combine(RootDirectory, "settings.json");
    public string SitesFile => Path.Combine(RootDirectory, "nginx-sites.json");
    public string LogsDirectory => Path.Combine(RootDirectory, "logs");
    public string LogFile => Path.Combine(LogsDirectory, "app.log");
    public string CertificatesDirectory => Path.Combine(RootDirectory, "certs");
    public string BackupsDirectory => Path.Combine(RootDirectory, "backups");
    public string HostsBackupsDirectory => Path.Combine(BackupsDirectory, "hosts");
    public string NginxBackupsDirectory => Path.Combine(BackupsDirectory, "nginx");

    public string HostsFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"drivers\etc\hosts");

    /// <summary>
    /// 依次尝试用户数据目录、漫游目录、程序目录和临时目录。
    /// 某些受限环境会禁止写入 %LOCALAPPDATA%，此时自动回退，
    /// 而不是让整个应用在启动阶段失败。
    /// </summary>
    public static AppPaths CreateDefault()
    {
        var candidates = new List<string>();
        var customDirectory = Environment.GetEnvironmentVariable("HOSTSMANAGE_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(customDirectory))
        {
            candidates.Add(customDirectory.Trim().Trim('"'));
        }

        AddIfNotEmpty(candidates, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        AddIfNotEmpty(candidates, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "data"));
        candidates.Add(Path.Combine(Path.GetTempPath(), "HostsManage"));

        var failures = new List<string>();
        var attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(candidate);
            }
            catch (Exception ex)
            {
                failures.Add($"{candidate} ({ex.Message})");
                continue;
            }

            if (!attempted.Add(fullPath))
            {
                continue;
            }

            try
            {
                EnsureWritableDirectory(fullPath);
                return new AppPaths(fullPath);
            }
            catch (Exception ex)
            {
                failures.Add($"{fullPath} ({ex.Message})");
            }
        }

        throw new InvalidOperationException(
            "找不到可写的应用数据目录。请通过环境变量 HOSTSMANAGE_DATA_DIR 指定目录。\n尝试过：\n" +
            string.Join(Environment.NewLine, failures));
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(RootDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(CertificatesDirectory);
        Directory.CreateDirectory(HostsBackupsDirectory);
        Directory.CreateDirectory(NginxBackupsDirectory);
    }

    private static void AddIfNotEmpty(List<string> candidates, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            candidates.Add(Path.Combine(value, "HostsManage"));
        }
    }

    private static void EnsureWritableDirectory(string path)
    {
        Directory.CreateDirectory(path);
        var probePath = Path.Combine(path, $".hostsmanage-write-test-{Guid.NewGuid():N}.tmp");
        try
        {
            using var stream = new FileStream(
                probePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.WriteThrough);
            stream.WriteByte(0);
            stream.Flush(true);
        }
        finally
        {
            try
            {
                if (File.Exists(probePath))
                {
                    File.Delete(probePath);
                }
            }
            catch
            {
                // 写入探测失败时不要因为清理临时文件再次抛出异常。
            }
        }
    }
}
