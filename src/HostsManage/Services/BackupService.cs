using HostsManage.Models;

namespace HostsManage.Services;

public sealed class BackupService
{
    private readonly AppPaths _paths;
    private readonly AppSettingsService _settings;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public BackupService(AppPaths paths, AppSettingsService settings, AppLogger logger)
    {
        _paths = paths;
        _settings = settings;
        _logger = logger;
    }

    public string GetDirectory(BackupKind kind) => kind switch
    {
        BackupKind.Hosts => _paths.HostsBackupsDirectory,
        _ => _paths.NginxBackupsDirectory
    };

    public async Task<BackupFile?> CreateAsync(string sourcePath, BackupKind kind, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sourcePath))
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = GetDirectory(kind);
            Directory.CreateDirectory(directory);
            var prefix = kind == BackupKind.Hosts ? "hosts" : "nginx";
            var name = $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.bak";
            var destination = Path.Combine(directory, name);

            await CopySharedAsync(sourcePath, destination, cancellationToken);
            var info = new FileInfo(destination);
            await PruneAsync(kind, cancellationToken);
            _logger.Info($"已创建备份：{destination}");
            return new BackupFile
            {
                FullPath = destination,
                FileName = name,
                Kind = kind,
                CreatedAt = info.LastWriteTime,
                Size = info.Length
            };
        }
        catch (Exception ex)
        {
            _logger.Error("创建备份失败。", ex);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public IReadOnlyList<BackupFile> List(BackupKind kind)
    {
        var directory = GetDirectory(kind);
        if (!Directory.Exists(directory))
        {
            return Array.Empty<BackupFile>();
        }

        try
        {
            return new DirectoryInfo(directory)
                .EnumerateFiles("*.bak", SearchOption.TopDirectoryOnly)
                .OrderByDescending(file => file.LastWriteTime)
                .Select(file => new BackupFile
                {
                    FullPath = file.FullName,
                    FileName = file.Name,
                    Kind = kind,
                    CreatedAt = file.LastWriteTime,
                    Size = file.Length
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.Error("读取备份列表失败。", ex);
            return Array.Empty<BackupFile>();
        }
    }

    public async Task<BackupFile?> RestoreAsync(BackupFile backup, string targetPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(backup.FullPath))
        {
            throw new FileNotFoundException("备份文件不存在。", backup.FullPath);
        }

        var currentBackup = await CreateAsync(targetPath, backup.Kind, cancellationToken);
        var bytes = await File.ReadAllBytesAsync(backup.FullPath, cancellationToken);
        TextFileCodec.WriteBytesAtomic(targetPath, bytes);
        _logger.Info($"已从备份恢复：{backup.FullPath} -> {targetPath}");
        return currentBackup;
    }

    private async Task CopySharedAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var destination = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.Asynchronous);
        await source.CopyToAsync(destination, cancellationToken);
        await destination.FlushAsync(cancellationToken);
    }

    private Task PruneAsync(BackupKind kind, CancellationToken cancellationToken)
    {
        var max = Math.Clamp(_settings.Current.MaxBackups, 1, 200);
        var directory = GetDirectory(kind);
        if (!Directory.Exists(directory))
        {
            return Task.CompletedTask;
        }

        var files = new DirectoryInfo(directory)
            .EnumerateFiles("*.bak", SearchOption.TopDirectoryOnly)
            .OrderByDescending(file => file.LastWriteTime)
            .Skip(max)
            .ToList();

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                file.Delete();
            }
            catch (Exception ex)
            {
                _logger.Warning($"清理旧备份失败：{file.FullName} - {ex.Message}");
            }
        }

        return Task.CompletedTask;
    }
}
