using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HostsManage.Models;

namespace HostsManage.ViewModels;

public partial class NoteTreeNode : ObservableObject
{
    public Guid Id { get; init; }
    public bool IsFolder { get; init; }
    public NoteFolder? Folder { get; init; }
    public NoteEntry? Note { get; init; }
    public NoteTreeNode? Parent { get; set; }
    public ObservableCollection<NoteTreeNode> Children { get; } = new();

    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private bool isExpanded = true;

    [ObservableProperty]
    private bool isSelected;

    public string Icon => IsFolder ? "\uE8B7" : Note?.IsPinned == true ? "\uE840" : "\uE70B";
    public bool IsNote => !IsFolder;
    public string ChildCountText => IsFolder
        ? Children.Count == 0 ? string.Empty : $"{Children.Count}"
        : string.Empty;

    public void RefreshIcon() => OnPropertyChanged(nameof(Icon));
}
