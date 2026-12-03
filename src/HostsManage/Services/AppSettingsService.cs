using System.Text.Encodings.Web;
using System.Text.Json;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class AppSettingsService
{
    private readonly AppPaths _paths;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public AppSettingsService(AppPaths paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
        Current = new AppSettings();
    }

    public AppSettings Current { get; private set; }

    /// <summary>
    /// 同步读取设置。启动阶段在 WPF UI 线程调用，不能使用
    /// “async + GetAwaiter().GetResult()” 形式，否则在 settings.json
    /// 已存在且文件读取发生异步让出时会与 Dispatcher 死锁。
    /// </summary>
    public void Load()
    {
        _gate.Wait();
        try
        {
            if (!File.Exists(_paths.SettingsFile))
            {
                Current = new AppSettings();
                return;
            }

            var json = File.ReadAllText(_paths.SettingsFile);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, _jsonOptions) ?? new AppSettings();
            settings.MaxBackups = Math.Clamp(settings.MaxBackups, 1, 200);
            settings.NginxRootPath = settings.NginxRootPath?.Trim() ?? string.Empty;
            Current = settings;
        }
        catch (Exception ex)
        {
            _logger.Error("读取设置失败，已使用默认设置。", ex);
            Current = new AppSettings();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Current.MaxBackups = Math.Clamp(Current.MaxBackups, 1, 200);
            Current.NginxRootPath = Current.NginxRootPath?.Trim() ?? string.Empty;
            Directory.CreateDirectory(_paths.RootDirectory);
            var json = JsonSerializer.Serialize(Current, _jsonOptions);
            var tempPath = _paths.SettingsFile + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken);
            File.Move(tempPath, _paths.SettingsFile, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }
}
