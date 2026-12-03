using System.Text.Json.Serialization;

namespace HostsManage.Models;

public sealed class NoteFolder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public sealed class NoteEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? FolderId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public bool IsPinned { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public int CharacterCount => Content?.Length ?? 0;
}

public sealed class NotesDocument
{
    public List<NoteFolder> Folders { get; set; } = new();
    public List<NoteEntry> Notes { get; set; } = new();
}
