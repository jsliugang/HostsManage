using System.Text;
using HostsManage.Services;

namespace HostsManage.Models;

/// <summary>
/// hosts 文件的内存表示。每个映射保留它前面的原始注释/空行，
/// 因此保存时不会破坏用户已有的文件头和注释布局。
/// </summary>
public sealed class HostsDocument
{
    public string FilePath { get; init; } = string.Empty;
    public List<HostsEntry> Entries { get; init; } = new();
    public List<string> TrailingLines { get; init; } = new();
    public TextFileFormat Format { get; set; } = TextFileFormat.Default;
    public string ContentHash { get; set; } = string.Empty;
    public DateTime LastWriteTimeUtc { get; set; }
    public int OriginalEntryCount { get; set; }

    public IEnumerable<string> GetHostNames(bool onlyEnabled = false)
    {
        foreach (var entry in Entries)
        {
            if (onlyEnabled && !entry.IsEnabled)
            {
                continue;
            }

            foreach (var hostName in entry.HostNameList)
            {
                yield return hostName;
            }
        }
    }

    /// <summary>生成要写回磁盘的完整文本。</summary>
    public string BuildText()
    {
        var lines = new List<string>();
        foreach (var entry in Entries)
        {
            lines.AddRange(entry.LeadingLines);
            lines.Add(HostsParser.BuildLine(entry));
        }

        lines.AddRange(TrailingLines);

        var builder = new StringBuilder();
        for (var index = 0; index < lines.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(Format.NewLine);
            }

            builder.Append(lines[index]);
        }

        if (Format.EndsWithNewLine && lines.Count > 0)
        {
            builder.Append(Format.NewLine);
        }

        return builder.ToString();
    }

    /// <summary>保存成功后更新内存基线，避免未修改行被重新格式化。</summary>
    public void AcceptChanges()
    {
        for (var index = 0; index < Entries.Count; index++)
        {
            var entry = Entries[index];
            entry.OriginalLine = HostsParser.BuildLine(entry, preserveOriginal: false);
            entry.LineNumber = index + 1;
            entry.IsModified = false;
        }

        OriginalEntryCount = Entries.Count;
        LastWriteTimeUtc = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.UtcNow;
    }
}
