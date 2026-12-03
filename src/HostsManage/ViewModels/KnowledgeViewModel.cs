using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HostsManage.Models;
using HostsManage.Services;

namespace HostsManage.ViewModels;

public partial class KnowledgeViewModel : PageViewModel
{
    private readonly KnowledgeBaseService _knowledgeBase;
    private readonly INotificationService _notifications;
    private readonly List<KnowledgeArticle> _allArticles = new();
    private bool _loaded;

    [ObservableProperty]
    private ObservableCollection<KnowledgeArticle> filteredArticles = new();

    [ObservableProperty]
    private KnowledgeArticle? selectedArticle;

    [ObservableProperty]
    private KnowledgeCategoryFilter? selectedFilter;

    [ObservableProperty]
    private string searchText = string.Empty;

    [ObservableProperty]
    private string resultSummary = "正在加载知识库...";

    [ObservableProperty]
    private bool hasResults;

    [ObservableProperty]
    private bool showEmptyState;

    public KnowledgeViewModel(KnowledgeBaseService knowledgeBase, INotificationService notifications)
    {
        _knowledgeBase = knowledgeBase;
        _notifications = notifications;
        FilterOptions = new ObservableCollection<KnowledgeCategoryFilter>
        {
            new("all", "全部")
        };
        selectedFilter = FilterOptions[0];
    }

    public override string Title => "Nginx 知识库";
    public override string Subtitle => "常用命令、配置示例与进阶实践，可搜索、复制、随时查阅";
    public override string Glyph => "\uE82D";

    public ObservableCollection<KnowledgeCategoryFilter> FilterOptions { get; }

    public override Task RefreshAsync()
    {
        if (_loaded)
        {
            return Task.CompletedTask;
        }

        _loaded = true;
        try
        {
            var categories = _knowledgeBase.Load();
            foreach (var category in categories)
            {
                FilterOptions.Add(new KnowledgeCategoryFilter(category.Id, category.Title));
                _allArticles.AddRange(category.Articles);
            }

            ApplyFilter();
        }
        catch (Exception ex)
        {
            ResultSummary = "知识库加载失败";
            _notifications.Error($"加载 Nginx 知识库失败：{ex.Message}");
        }

        return Task.CompletedTask;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedFilterChanged(KnowledgeCategoryFilter? value) => ApplyFilter();

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
    }

    [RelayCommand]
    private void CopyCode(KnowledgeSection? section)
    {
        if (section is null || !section.HasCode)
        {
            return;
        }

        CopyToClipboard(section.Code, "代码已复制到剪贴板。");
    }

    [RelayCommand]
    private void CopyArticle()
    {
        if (SelectedArticle is null)
        {
            return;
        }

        CopyToClipboard(SelectedArticle.BuildCopyText(), $"已复制《{SelectedArticle.Title}》全文。");
    }

    private void CopyToClipboard(string text, string successMessage)
    {
        try
        {
            Clipboard.SetText(text);
            _notifications.Success(successMessage);
        }
        catch (Exception ex)
        {
            _notifications.Error($"复制失败：{ex.Message}");
        }
    }

    private void ApplyFilter()
    {
        var keyword = SearchText.Trim();
        var filterId = SelectedFilter?.Id ?? "all";

        var query = _allArticles.AsEnumerable();
        if (!string.Equals(filterId, "all", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(article => string.Equals(article.CategoryId, filterId, StringComparison.OrdinalIgnoreCase));
        }

        if (keyword.Length > 0)
        {
            query = query.Where(article =>
                article.SearchText.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        var result = query.ToList();
        FilteredArticles.Clear();
        foreach (var article in result)
        {
            FilteredArticles.Add(article);
        }

        HasResults = result.Count > 0;
        ShowEmptyState = result.Count == 0;
        ResultSummary = result.Count == 0
            ? "没有匹配的知识条目"
            : $"找到 {result.Count} 篇 · {result.Sum(article => article.CodeCount)} 个示例";

        var previousId = SelectedArticle?.Id;
        var next = previousId is not null
            ? result.FirstOrDefault(article => string.Equals(article.Id, previousId, StringComparison.Ordinal))
            : null;
        SelectedArticle = next ?? result.FirstOrDefault();
    }
}
