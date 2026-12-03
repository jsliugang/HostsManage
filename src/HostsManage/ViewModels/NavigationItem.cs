namespace HostsManage.ViewModels;

public sealed class NavigationItem
{
    public NavigationItem(string glyph, string title, string description, PageViewModel page)
    {
        Glyph = glyph;
        Title = title;
        Description = description;
        Page = page;
    }

    public string Glyph { get; }
    public string Title { get; }
    public string Description { get; }
    public PageViewModel Page { get; }
}
