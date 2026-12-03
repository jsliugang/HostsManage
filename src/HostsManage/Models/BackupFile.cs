namespace HostsManage.Models;

public sealed class BackupFile
{
    public string FullPath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public BackupKind Kind { get; init; }
    public DateTime CreatedAt { get; init; }
    public long Size { get; init; }

    public string SizeText => Size switch
    {
        < 1024 => $"{Size} B",
        < 1024 * 1024 => $"{Size / 1024d:0.#} KB",
        _ => $"{Size / 1024d / 1024d:0.#} MB"
    };

    public string CreatedAtText => CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
}

public sealed record HostsSaveResult(string? BackupPath);
