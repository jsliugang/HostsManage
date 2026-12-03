using System.Reflection;
using System.Text;
using System.Text.Json;
using HostsManage.Models;

namespace HostsManage.Services;

/// <summary>
/// 从程序集内嵌资源加载 Nginx 知识库。
/// 内容整合自语雀 Nginx 系列文档，并补充 Windows 本地开发实践。
/// </summary>
public sealed class KnowledgeBaseService
{
    private const string ResourceSuffix = "nginx-knowledge.json";

    public IReadOnlyList<KnowledgeCategory> Load()
    {
        var assembly = typeof(KnowledgeBaseService).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(ResourceSuffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            return Array.Empty<KnowledgeCategory>();
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return Array.Empty<KnowledgeCategory>();
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var json = reader.ReadToEnd();
        var document = JsonSerializer.Deserialize<KnowledgeBaseDocument>(
            json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (document is null)
        {
            return Array.Empty<KnowledgeCategory>();
        }

        foreach (var category in document.Categories)
        {
            foreach (var article in category.Articles)
            {
                article.CategoryId = category.Id;
                article.CategoryTitle = category.Title;
                article.SearchText = BuildSearchText(article);
            }
        }

        return document.Categories;
    }

    private static string BuildSearchText(KnowledgeArticle article)
    {
        var builder = new StringBuilder();
        builder.Append(article.Title).Append(' ')
            .Append(article.Summary).Append(' ')
            .Append(string.Join(' ', article.Tags));
        foreach (var section in article.Sections)
        {
            builder.Append(' ').Append(section.Heading)
                .Append(' ').Append(section.Body)
                .Append(' ').Append(section.Code);
        }

        return builder.ToString();
    }
}
