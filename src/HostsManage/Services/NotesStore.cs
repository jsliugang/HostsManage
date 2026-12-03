using System.Text;
using System.Text.Json;
using HostsManage.Models;

namespace HostsManage.Services;

/// <summary>
/// 运维笔记存储：
/// - 文件夹层级、标题、置顶等元数据保存在 ops-notes.json
/// - 每篇笔记正文保存为 notes/&lt;id&gt;.md，便于直接用 Markdown 工具打开
/// </summary>
public sealed class NotesStore
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);
    private readonly AppPaths _paths;
    private readonly AppLogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public NotesStore(AppPaths paths, AppLogger logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public string FilePath => Path.Combine(_paths.RootDirectory, "ops-notes.json");
    public string NotesDirectory => Path.Combine(_paths.RootDirectory, "notes");

    public string GetContentPath(Guid noteId) => Path.Combine(NotesDirectory, $"{noteId:N}.md");

    public async Task<NotesDocument> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(NotesDirectory);
            if (!File.Exists(FilePath))
            {
                return new NotesDocument();
            }

            var json = await File.ReadAllTextAsync(FilePath, cancellationToken);
            var document = JsonSerializer.Deserialize<NotesDocument>(json, JsonOptions)
                           ?? new NotesDocument();
            document.Folders ??= new List<NoteFolder>();
            document.Notes ??= new List<NoteEntry>();
            foreach (var folder in document.Folders)
            {
                folder.Name = string.IsNullOrWhiteSpace(folder.Name) ? "未命名文件夹" : folder.Name;
            }

            var migrated = false;
            foreach (var note in document.Notes)
            {
                note.Title = string.IsNullOrWhiteSpace(note.Title) ? "未命名笔记" : note.Title;
                var path = GetContentPath(note.Id);
                if (File.Exists(path))
                {
                    note.Content = await File.ReadAllTextAsync(path, Utf8NoBom, cancellationToken);
                }
                else
                {
                    // 兼容旧版本：旧 JSON 曾直接保存 Content，首次加载时迁移到 .md。
                    note.Content ??= string.Empty;
                    await WriteContentAsync(path, note.Content, cancellationToken);
                    migrated = true;
                }
            }

            if (migrated)
            {
                _logger.Info($"已将 {document.Notes.Count} 篇笔记迁移到独立 .md 文件。");
            }

            return document;
        }
        catch (Exception ex)
        {
            _logger.Error("读取运维笔记失败。", ex);
            return new NotesDocument();
        }
        finally
        {
            _gate.Release();
        }
    }

    public void SaveImmediate(NotesDocument document)
    {
        Directory.CreateDirectory(NotesDirectory);
        foreach (var note in document.Notes)
        {
            WriteContentImmediate(GetContentPath(note.Id), note.Content ?? string.Empty);
        }

        var metadata = BuildMetadata(document);
        var temp = FilePath + ".tmp";
        var json = JsonSerializer.Serialize(metadata, JsonOptions);
        File.WriteAllText(temp, json, Utf8NoBom);
        File.Move(temp, FilePath, overwrite: true);
    }

    public async Task SaveAsync(NotesDocument document, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(NotesDirectory);
            foreach (var note in document.Notes)
            {
                await WriteContentAsync(GetContentPath(note.Id), note.Content ?? string.Empty, cancellationToken);
            }

            var metadata = BuildMetadata(document);
            var temp = FilePath + ".tmp";
            var json = JsonSerializer.Serialize(metadata, JsonOptions);
            await File.WriteAllTextAsync(temp, json, Utf8NoBom, cancellationToken);
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void DeleteContentFile(Guid noteId)
    {
        try
        {
            var path = GetContentPath(noteId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning($"删除笔记 .md 文件失败：{ex.Message}");
        }
    }

    private static NotesDocument BuildMetadata(NotesDocument document)
    {
        return new NotesDocument
        {
            Folders = document.Folders,
            Notes = document.Notes.Select(note => new NoteEntry
            {
                Id = note.Id,
                FolderId = note.FolderId,
                Title = note.Title,
                Content = string.Empty,
                IsPinned = note.IsPinned,
                CreatedAt = note.CreatedAt,
                UpdatedAt = note.UpdatedAt
            }).ToList()
        };
    }

    private static async Task WriteContentAsync(string path, string content, CancellationToken cancellationToken)
    {
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, content, Utf8NoBom, cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    private static void WriteContentImmediate(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content, Utf8NoBom);
        File.Move(temp, path, overwrite: true);
    }
}
