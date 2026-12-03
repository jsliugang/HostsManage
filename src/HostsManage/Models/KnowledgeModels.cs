using System.Text;
using System.Text.Json.Serialization;

namespace HostsManage.Models;

public sealed class KnowledgeBaseDocument
{
    public List<KnowledgeCategory> Categories { get; set; } = new();
}

public sealed class KnowledgeCategory
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<KnowledgeArticle> Articles { get; set; } = new();

    [JsonIgnore]
    public int ArticleCount => Articles.Count;
}

public sealed class KnowledgeArticle
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();
    public List<KnowledgeSection> Sections { get; set; } = new();

    [JsonIgnore]
    public string CategoryId { get; set; } = string.Empty;

    [JsonIgnore]
    public string CategoryTitle { get; set; } = string.Empty;

    [JsonIgnore]
    public string TagText => Tags.Count == 0 ? string.Empty : string.Join("  ·  ", Tags);

    [JsonIgnore]
    public int CodeCount => Sections.Count(section => section.HasCode);

    [JsonIgnore]
    public string CodeCountText => $"{CodeCount} 个示例";

    [JsonIgnore]
    public string SearchText { get; set; } = string.Empty;

    public string BuildCopyText()
    {
        var builder = new StringBuilder();
        builder.AppendLine(Title);
        if (!string.IsNullOrWhiteSpace(Summary))
        {
            builder.AppendLine(new string('-', 48));
            builder.AppendLine(Summary);
        }

        foreach (var section in Sections)
        {
            builder.AppendLine();
            if (!string.IsNullOrWhiteSpace(section.Heading))
            {
                builder.AppendLine($"## {section.Heading}");
            }

            if (!string.IsNullOrWhiteSpace(section.Body))
            {
                builder.AppendLine(section.Body);
            }

            if (section.HasCode)
            {
                builder.AppendLine("```" + (section.Language ?? string.Empty));
                builder.AppendLine(section.Code);
                builder.AppendLine("```");
            }

            if (!string.IsNullOrWhiteSpace(section.Note))
            {
                builder.AppendLine($"注意：{section.Note}");
            }
        }

        return builder.ToString().TrimEnd();
    }
}

public sealed class KnowledgeSection
{
    public string Heading { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasCode => !string.IsNullOrWhiteSpace(Code);

    [JsonIgnore]
    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
}

public sealed record KnowledgeCategoryFilter(string Id, string Title);
