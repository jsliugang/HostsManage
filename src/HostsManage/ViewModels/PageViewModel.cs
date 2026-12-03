using CommunityToolkit.Mvvm.ComponentModel;

namespace HostsManage.ViewModels;

public abstract class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
    public abstract string Subtitle { get; }
    public abstract string Glyph { get; }

    public virtual Task RefreshAsync() => Task.CompletedTask;
}
