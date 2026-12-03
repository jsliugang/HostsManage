using System.Security.Cryptography;
using HostsManage.Models;

namespace HostsManage.Services;

public sealed class HostsFileChangedException : Exception
{
    public HostsFileChangedException()
        : base("hosts 文件已被其他程序修改。为避免覆盖变更，请先重新加载。")
    {
    }
}

public sealed class HostsPermissionException : Exception
{
    public HostsPermissionException()
        : base("写入 hosts 文件被 Windows 拒绝。请确认当前进程具有有效的管理员权限，并检查 hosts 文件 ACL 或安全软件是否阻止写入。")
    {
    }
}

public sealed class HostsFileService
{
    private readonly AppPaths _paths;
    private readonly BackupService _backups;
    private readonly AppLogger _logger;

    public HostsFileService(AppPaths paths, BackupService backups, AppLogger logger)
    {
        _paths = paths;
        _backups = backups;
        _logger = logger;
        HostsPath = paths.HostsFilePath;
    }

    public string HostsPath { get; }

    public async Task<HostsDocument> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(HostsPath))
        {
            throw new FileNotFoundException("找不到 Windows hosts 文件。", HostsPath);
        }

        var bytes = await ReadAllBytesWithRetryAsync(HostsPath, cancellationToken);
        var (text, format) = TextFileCodec.ReadBytes(bytes);
        var document = HostsParser.Parse(
            text,
            format,
            HostsPath,
            Convert.ToHexString(SHA256.HashData(bytes)),
            File.GetLastWriteTimeUtc(HostsPath));

        var conflicts = HostsValidator.AnalyzeConflicts(document.Entries);
        foreach (var entry in document.Entries)
        {
            entry.Warning = conflicts.TryGetValue(entry.Id, out var warning) ? warning : string.Empty;
        }

        return document;
    }

    public async Task<HostsSaveResult> SaveAsync(HostsDocument document, string reason, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(HostsPath))
        {
            throw new FileNotFoundException("找不到 Windows hosts 文件。", HostsPath);
        }

        var currentBytes = await ReadAllBytesWithRetryAsync(HostsPath, cancellationToken);
        var currentHash = Convert.ToHexString(SHA256.HashData(currentBytes));
        if (!string.IsNullOrEmpty(document.ContentHash) &&
            !string.Equals(document.ContentHash, currentHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new HostsFileChangedException();
        }

        var backup = await _backups.CreateAsync(HostsPath, BackupKind.Hosts, cancellationToken);
        var text = document.BuildText();
        var bytesToWrite = document.Format.Encode(text);

        try
        {
            var attributes = File.GetAttributes(HostsPath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(HostsPath, attributes & ~FileAttributes.ReadOnly);
            }

            TextFileCodec.WriteBytesAtomic(HostsPath, bytesToWrite);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("写入 hosts 文件被拒绝。", ex);
            throw new HostsPermissionException();
        }

        document.ContentHash = Convert.ToHexString(SHA256.HashData(bytesToWrite));
        document.LastWriteTimeUtc = File.GetLastWriteTimeUtc(HostsPath);
        document.AcceptChanges();
        _logger.Info($"hosts 已保存（{reason}，共 {document.Entries.Count} 条记录）。");
        return new HostsSaveResult(backup?.FullPath);
    }

    public async Task<BackupFile?> CreateBackupAsync(CancellationToken cancellationToken = default)
        => await _backups.CreateAsync(HostsPath, BackupKind.Hosts, cancellationToken);

    public IReadOnlyList<BackupFile> ListBackups() => _backups.List(BackupKind.Hosts);

    public async Task RestoreBackupAsync(BackupFile backup, CancellationToken cancellationToken = default)
    {
        var backupRoot = Path.GetFullPath(_paths.HostsBackupsDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var backupPath = Path.GetFullPath(backup.FullPath);
        if (!backupPath.StartsWith(backupRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("只能从 HostsManage 备份目录恢复文件。");
        }

        try
        {
            await _backups.RestoreAsync(backup, HostsPath, cancellationToken);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("恢复 hosts 备份被拒绝。", ex);
            throw new HostsPermissionException();
        }

        _logger.Info($"hosts 已从备份恢复：{backup.FileName}");
    }

    public async Task<string?> GetCurrentHashAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(HostsPath))
        {
            return null;
        }

        var bytes = await ReadAllBytesWithRetryAsync(HostsPath, cancellationToken);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    /// <summary>
    /// 仅打开 hosts 的写句柄做权限探测，不写入、不截断文件。
    /// </summary>
    public (bool Success, string Detail) ProbeWriteAccess()
    {
        try
        {
            using var stream = new FileStream(
                HostsPath,
                FileMode.Open,
                FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
            return (true, "可以打开 hosts 写句柄");
        }
        catch (Exception ex)
        {
            return (false, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task<byte[]> ReadAllBytesWithRetryAsync(string path, CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                await using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    81920,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory, cancellationToken);
                return memory.ToArray();
            }
            catch (IOException ex)
            {
                lastError = ex;
                await Task.Delay(120, cancellationToken);
            }
        }

        throw lastError ?? new IOException("读取 hosts 文件失败。");
    }
}
