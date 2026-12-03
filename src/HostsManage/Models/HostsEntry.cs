using System.Text.Json.Serialization;
using PropertyChanged;

namespace HostsManage.Models;

/// <summary>
/// 一条 hosts 映射。由 PropertyChanged.Fody 自动注入属性变更通知。
/// </summary>
[AddINotifyPropertyChangedInterface]
public sealed class HostsEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string IpAddress { get; set; } = "127.0.0.1";

    /// <summary>一个或多个主机名，使用空格分隔。</summary>
    public string HostNames { get; set; } = string.Empty;

    public string Comment { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    [JsonIgnore]
    [DoNotNotify]
    public string OriginalLine { get; set; } = string.Empty;

    [JsonIgnore]
    [DoNotNotify]
    public List<string> LeadingLines { get; set; } = new();

    [JsonIgnore]
    [DoNotNotify]
    public int LineNumber { get; set; }

    [JsonIgnore]
    [DoNotNotify]
    public bool IsModified { get; set; } = true;

    /// <summary>加载后的冲突或格式提示，不写入 hosts 文件。</summary>
    [JsonIgnore]
    public string Warning { get; set; } = string.Empty;

    [JsonIgnore]
    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    [JsonIgnore]
    public string StatusText => IsEnabled ? "已启用" : "已停用";

    [JsonIgnore]
    public string ToggleText => IsEnabled ? "停用" : "启用";

    [JsonIgnore]
    public string CommentDisplay => string.IsNullOrWhiteSpace(Comment) ? "—" : Comment;

    [JsonIgnore]
    public IReadOnlyList<string> HostNameList =>
        HostNames.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);

    public HostsEntry Clone(bool keepIdentity = false)
    {
        var clone = new HostsEntry
        {
            Id = keepIdentity ? Id : Guid.NewGuid(),
            IpAddress = IpAddress,
            HostNames = HostNames,
            Comment = Comment,
            IsEnabled = IsEnabled,
            OriginalLine = OriginalLine,
            LeadingLines = new List<string>(LeadingLines),
            LineNumber = LineNumber,
            IsModified = IsModified,
            Warning = Warning
        };
        return clone;
    }
}
