using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class NotesViewModel : PageViewModel
{
    private readonly NotesStore _store;
    private readonly IUserDialogService _dialogs;
    private readonly INotificationService _notifications;
    private readonly DispatcherTimer _autoSaveTimer;
    private readonly DispatcherTimer _previewTimer;
    private NotesDocument _document = new();
    private NoteEntry? _currentNote;
    private bool _loading;
    private bool _loaded;

    [ObservableProperty]
    private ObservableCollection<NoteTreeNode> rootNodes = new();

    [ObservableProperty]
    private NoteTreeNode? selectedNode;

    [ObservableProperty]
    private string noteTitle = string.Empty;

    [ObservableProperty]
    private string noteContent = string.Empty;

    [ObservableProperty]
    private FlowDocument? previewDocument;

    [ObservableProperty]
    private string noteFilePath = string.Empty;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private bool isDirty;

    [ObservableProperty]
    private bool hasNoteSelection;

    [ObservableProperty]
    private bool isFolderSelected;

    [ObservableProperty]
    private string noteMetaText = "选择或新建一篇笔记";

    [ObservableProperty]
    private string noteStatsText = string.Empty;

    [ObservableProperty]
    private string statusSummary = "正在读取运维笔记...";

    [ObservableProperty]
    private bool isBusy;

    public NotesViewModel(NotesStore store, IUserDialogService dialogs, INotificationService notifications)
    {
        _store = store;
        _dialogs = dialogs;
        _notifications = notifications;
        _autoSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _autoSaveTimer.Tick += (_, _) =>
        {
            if (IsDirty)
            {
                SaveCurrent(showToast: false);
            }
        };
        _autoSaveTimer.Start();

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };
    }

    public override string Title => "运维笔记";
    public override string Subtitle => "Markdown 编辑、实时预览、多级文件夹与 .md 文件存储";
    public override string Glyph => "\uE70B";

    public override Task RefreshAsync() => LoadAsync();

    partial void OnSearchTextChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        SaveCurrent(showToast: false);
        BuildTree(value.Trim(), SelectedNode?.Id);
    }

    partial void OnNoteTitleChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        IsDirty = true;
        if (SelectedNode is { IsNote: true } node)
        {
            node.Name = string.IsNullOrWhiteSpace(value) ? "未命名笔记" : value;
        }

        UpdateNoteMeta();
    }

    partial void OnNoteContentChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        IsDirty = true;
        UpdateNoteMeta();
        QueuePreview();
    }

    public void SelectNode(NoteTreeNode? node)
    {
        if (ReferenceEquals(SelectedNode, node))
        {
            return;
        }

        SaveCurrent(showToast: false);
        SelectedNode = node;
        _currentNote = node?.Note;
        _loading = true;
        try
        {
            if (node is { IsNote: true, Note: not null })
            {
                HasNoteSelection = true;
                IsFolderSelected = false;
                NoteTitle = node.Note.Title;
                NoteContent = node.Note.Content;
                NoteFilePath = _store.GetContentPath(node.Note.Id);
                IsDirty = false;
                UpdateNoteMeta();
                UpdatePreview();
            }
            else
            {
                HasNoteSelection = false;
                IsFolderSelected = node?.IsFolder == true;
                NoteTitle = string.Empty;
                NoteContent = string.Empty;
                PreviewDocument = null;
                NoteFilePath = string.Empty;
                IsDirty = false;
                NoteMetaText = node?.IsFolder == true
                    ? $"文件夹：{node.Name}。可在右侧新建子文件夹或笔记。"
                    : "选择或新建一篇笔记";
                NoteStatsText = string.Empty;
            }
        }
        finally
        {
            _loading = false;
        }
    }

    public void InsertMarkdown(string prefix, string suffix, string placeholder)
    {
        // 实际插入由 NotesView 的编辑器处理，这里仅保留可测试的占位入口。
        NoteContent = $"{NoteContent}{prefix}{placeholder}{suffix}";
    }

    [RelayCommand]
    private Task Save() => Task.FromResult(SaveCurrent(showToast: true));

    [RelayCommand]
    private void NewRootFolder()
    {
        var name = _dialogs.ShowTextInput("新建文件夹", "文件夹名称", "新文件夹");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var folder = new NoteFolder { Name = name.Trim() };
        _document.Folders.Add(folder);
        SaveDocument();
        BuildTree(SearchText.Trim(), folder.Id);
        _notifications.Success("文件夹已创建。");
    }

    [RelayCommand]
    private void NewSubfolder()
    {
        var parentId = GetCurrentFolderId();
        if (parentId is null)
        {
            _notifications.Warning("请先选择一个文件夹，再新建子文件夹。");
            return;
        }

        var name = _dialogs.ShowTextInput("新建子文件夹", "文件夹名称", "新子文件夹");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var folder = new NoteFolder { Name = name.Trim(), ParentId = parentId };
        _document.Folders.Add(folder);
        SaveDocument();
        BuildTree(SearchText.Trim(), folder.Id);
        _notifications.Success("子文件夹已创建。");
    }

    [RelayCommand]
    private void NewNote()
    {
        var folderId = GetCurrentFolderId();
        var note = new NoteEntry
        {
            FolderId = folderId,
            Title = "未命名笔记",
            Content = string.Empty
        };
        note.UpdatedAt = DateTime.Now;
        _document.Notes.Add(note);
        SaveDocument();
        BuildTree(SearchText.Trim(), note.Id);
        _notifications.Success("笔记已创建，可以直接开始编辑。");
    }

    [RelayCommand]
    private void RenameSelected()
    {
        if (SelectedNode is null)
        {
            return;
        }

        var name = _dialogs.ShowTextInput("重命名", "新名称", SelectedNode.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        if (SelectedNode.IsFolder && SelectedNode.Folder is not null)
        {
            SelectedNode.Folder.Name = name.Trim();
            SelectedNode.Name = name.Trim();
        }
        else if (SelectedNode.Note is not null)
        {
            SelectedNode.Note.Title = name.Trim();
            SelectedNode.Note.UpdatedAt = DateTime.Now;
            SelectedNode.Name = name.Trim();
            if (ReferenceEquals(_currentNote, SelectedNode.Note))
            {
                _loading = true;
                NoteTitle = name.Trim();
                _loading = false;
            }
        }

        SaveDocument();
        BuildTree(SearchText.Trim(), SelectedNode?.Id);
        _notifications.Success("名称已更新。");
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (SelectedNode is null)
        {
            return;
        }

        if (!_dialogs.Confirm(
                "删除笔记内容",
                SelectedNode.IsFolder
                    ? $"确定删除文件夹“{SelectedNode.Name}”及其所有子文件夹和笔记吗？\n\n此操作不可撤销。"
                    : $"确定删除笔记“{SelectedNode.Name}”吗？\n\n此操作不可撤销。",
                "删除",
                danger: true))
        {
            return;
        }

        if (SelectedNode.IsFolder)
        {
            var ids = CollectFolderIds(SelectedNode.Id);
            var removedNoteIds = _document.Notes
                .Where(note => note.FolderId is Guid folderId && ids.Contains(folderId))
                .Select(note => note.Id)
                .ToList();
            foreach (var noteId in removedNoteIds)
            {
                _store.DeleteContentFile(noteId);
            }

            _document.Notes.RemoveAll(note => note.FolderId is Guid folderId && ids.Contains(folderId));
            _document.Folders.RemoveAll(folder => ids.Contains(folder.Id));
        }
        else if (SelectedNode.Note is not null)
        {
            _store.DeleteContentFile(SelectedNode.Note.Id);
            _document.Notes.RemoveAll(note => note.Id == SelectedNode.Note.Id);
        }

        _currentNote = null;
        HasNoteSelection = false;
        IsFolderSelected = false;
        IsDirty = false;
        PreviewDocument = null;
        SaveDocument();
        BuildTree(SearchText.Trim(), null);
        _notifications.Success("已删除。");
    }

    [RelayCommand]
    private void TogglePin()
    {
        if (_currentNote is null)
        {
            return;
        }

        _currentNote.IsPinned = !_currentNote.IsPinned;
        _currentNote.UpdatedAt = DateTime.Now;
        SaveDocument();
        BuildTree(SearchText.Trim(), _currentNote.Id);
        _notifications.Success(_currentNote.IsPinned ? "笔记已置顶。" : "已取消置顶。");
    }

    [RelayCommand]
    private void CopyNote()
    {
        if (_currentNote is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(string.IsNullOrWhiteSpace(_currentNote.Title)
                ? _currentNote.Content
                : $"# {_currentNote.Title}{Environment.NewLine}{Environment.NewLine}{_currentNote.Content}");
            _notifications.Success("笔记 Markdown 已复制。");
        }
        catch (Exception ex)
        {
            _notifications.Error($"复制失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void ExportNote()
    {
        if (_currentNote is null)
        {
            return;
        }

        var folder = _dialogs.PickFolder("选择笔记导出目录", Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        try
        {
            SaveCurrent(showToast: false);
            var name = string.IsNullOrWhiteSpace(_currentNote.Title) ? "未命名笔记" : _currentNote.Title;
            foreach (var invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            var path = Path.Combine(folder, name + ".md");
            File.WriteAllText(path,
                $"# {_currentNote.Title}{Environment.NewLine}{Environment.NewLine}{_currentNote.Content}");
            _notifications.Success($"笔记已导出：{path}");
        }
        catch (Exception ex)
        {
            _notifications.Error($"导出笔记失败：{ex.Message}");
        }
    }

    [RelayCommand]
    private void OpenNotesFolder()
    {
        Directory.CreateDirectory(_store.NotesDirectory);
        _dialogs.OpenFolder("运维笔记 .md 文件目录", _store.NotesDirectory);
    }

    [RelayCommand]
    private void ExpandAll()
    {
        foreach (var node in EnumerateNodes(RootNodes))
        {
            node.IsExpanded = true;
        }
    }

    [RelayCommand]
    private void CollapseAll()
    {
        foreach (var node in EnumerateNodes(RootNodes))
        {
            node.IsExpanded = false;
        }
    }

    private async Task LoadAsync()
    {
        if (_loaded)
        {
            return;
        }

        try
        {
            _document = await _store.LoadAsync();
            _loaded = true;
            BuildTree(string.Empty, null);
            StatusSummary = _document.Notes.Count == 0
                ? "还没有笔记，点击“新建笔记”开始记录。"
                : $"共 {_document.Folders.Count} 个文件夹 · {_document.Notes.Count} 篇笔记 · Markdown 文件";
        }
        catch (Exception ex)
        {
            _notifications.Error($"读取运维笔记失败：{ex.Message}");
            StatusSummary = "读取运维笔记失败";
        }
    }

    private void BuildTree(string filter, Guid? preferredId)
    {
        SaveCurrent(showToast: false);
        var folderNodes = _document.Folders.ToDictionary(
            folder => folder.Id,
            folder => new NoteTreeNode
            {
                Id = folder.Id,
                IsFolder = true,
                Folder = folder,
                Name = folder.Name
            });

        var matchedNoteIds = new HashSet<Guid>();
        var rootNoteNodes = new List<NoteTreeNode>();
        foreach (var note in _document.Notes)
        {
            if (filter.Length > 0 &&
                !note.Title.Contains(filter, StringComparison.OrdinalIgnoreCase) &&
                !note.Content.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            matchedNoteIds.Add(note.Id);
            var node = new NoteTreeNode
            {
                Id = note.Id,
                IsFolder = false,
                Note = note,
                Name = note.Title
            };
            if (note.FolderId is Guid folderId && folderNodes.TryGetValue(folderId, out var parent))
            {
                node.Parent = parent;
                parent.Children.Add(node);
            }
            else if (note.FolderId is null)
            {
                rootNoteNodes.Add(node);
            }
        }

        foreach (var folderNode in folderNodes.Values.OrderBy(node => node.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (folderNode.Folder?.ParentId is Guid parentId &&
                folderNodes.TryGetValue(parentId, out var parent))
            {
                folderNode.Parent = parent;
                parent.Children.Add(folderNode);
            }
        }

        foreach (var folderNode in folderNodes.Values)
        {
            SortChildren(folderNode);
        }

        var roots = new List<NoteTreeNode>();
        roots.AddRange(folderNodes.Values
            .Where(node => node.Folder?.ParentId is null)
            .OrderBy(node => node.Name, StringComparer.OrdinalIgnoreCase));
        roots.AddRange(rootNoteNodes
            .OrderByDescending(node => node.Note?.IsPinned == true)
            .ThenByDescending(node => node.Note?.UpdatedAt ?? DateTime.MinValue));

        if (filter.Length > 0)
        {
            PruneEmptyFolders(roots, matchedNoteIds);
        }

        RootNodes.Clear();
        foreach (var root in roots)
        {
            RootNodes.Add(root);
        }

        var preferred = preferredId is null
            ? EnumerateNodes(RootNodes).FirstOrDefault(node => node.IsNote)
            : EnumerateNodes(RootNodes).FirstOrDefault(node => node.Id == preferredId);
        if (preferred is not null)
        {
            preferred.IsSelected = true;
            SelectNode(preferred);
        }

        StatusSummary = filter.Length > 0
            ? $"搜索到 {matchedNoteIds.Count} 篇笔记"
            : $"共 {_document.Folders.Count} 个文件夹 · {_document.Notes.Count} 篇笔记 · Markdown 文件";
    }

    private void PruneEmptyFolders(List<NoteTreeNode> roots, HashSet<Guid> matchedNoteIds)
    {
        for (var index = roots.Count - 1; index >= 0; index--)
        {
            var node = roots[index];
            if (!node.IsFolder)
            {
                continue;
            }

            PruneFolder(node, matchedNoteIds);
            if (node.Children.Count == 0)
            {
                roots.RemoveAt(index);
            }
        }
    }

    private void PruneFolder(NoteTreeNode node, HashSet<Guid> matchedNoteIds)
    {
        for (var index = node.Children.Count - 1; index >= 0; index--)
        {
            var child = node.Children[index];
            if (child.IsFolder)
            {
                PruneFolder(child, matchedNoteIds);
                if (child.Children.Count == 0)
                {
                    node.Children.RemoveAt(index);
                }
            }
            else if (child.Note is not null && !matchedNoteIds.Contains(child.Note.Id))
            {
                node.Children.RemoveAt(index);
            }
        }
    }

    private static void SortChildren(NoteTreeNode node)
    {
        var ordered = node.Children
            .OrderByDescending(child => child.IsFolder)
            .ThenByDescending(child => child.Note?.IsPinned == true)
            .ThenByDescending(child => child.Note?.UpdatedAt ?? DateTime.MinValue)
            .ThenBy(child => child.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        node.Children.Clear();
        foreach (var child in ordered)
        {
            node.Children.Add(child);
        }
    }

    private static IEnumerable<NoteTreeNode> EnumerateNodes(IEnumerable<NoteTreeNode> roots)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var child in EnumerateNodes(root.Children))
            {
                yield return child;
            }
        }
    }

    private Guid? GetCurrentFolderId()
    {
        if (SelectedNode is null)
        {
            return null;
        }

        if (SelectedNode.IsFolder)
        {
            return SelectedNode.Id;
        }

        return SelectedNode.Note?.FolderId;
    }

    private HashSet<Guid> CollectFolderIds(Guid rootId)
    {
        var result = new HashSet<Guid> { rootId };
        var queue = new Queue<Guid>();
        queue.Enqueue(rootId);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            foreach (var child in _document.Folders.Where(folder => folder.ParentId == parent))
            {
                if (result.Add(child.Id))
                {
                    queue.Enqueue(child.Id);
                }
            }
        }

        return result;
    }

    private bool SaveCurrent(bool showToast)
    {
        if (_currentNote is null || !IsDirty)
        {
            return true;
        }

        try
        {
            _currentNote.Title = string.IsNullOrWhiteSpace(NoteTitle) ? "未命名笔记" : NoteTitle.Trim();
            _currentNote.Content = NoteContent;
            _currentNote.UpdatedAt = DateTime.Now;
            SaveDocument();
            IsDirty = false;
            if (SelectedNode is not null)
            {
                SelectedNode.Name = _currentNote.Title;
                SelectedNode.RefreshIcon();
            }

            UpdateNoteMeta();
            if (showToast)
            {
                _notifications.Success("笔记已保存为 .md 文件。");
            }

            return true;
        }
        catch (Exception ex)
        {
            _notifications.Error($"保存笔记失败：{ex.Message}");
            return false;
        }
    }

    private void SaveDocument()
    {
        try
        {
            _store.SaveImmediate(_document);
        }
        catch (Exception ex)
        {
            _notifications.Error($"写入笔记文件失败：{ex.Message}");
        }
    }

    private void QueuePreview()
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void UpdatePreview()
    {
        PreviewDocument = HasNoteSelection
            ? MarkdownRenderer.Render(NoteContent)
            : null;
    }

    private void UpdateNoteMeta()
    {
        if (_currentNote is null)
        {
            NoteMetaText = IsFolderSelected ? "当前选择的是文件夹" : "选择或新建一篇笔记";
            NoteStatsText = string.Empty;
            return;
        }

        NoteMetaText = $"最后修改：{_currentNote.UpdatedAt:yyyy-MM-dd HH:mm}" +
                       (IsDirty ? " · 未保存" : string.Empty);
        NoteStatsText = $"{NoteContent.Length} 字符 · {NoteContent.Count(ch => ch == '\n') + (NoteContent.Length == 0 ? 0 : 1)} 行";
    }
}
