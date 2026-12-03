using System.Net;
using HostsManage.Models;

namespace HostsManage.Services;

public static class HostsParser
{
    public const string DisabledPrefix = "# HostsManage [disabled] ";

    public static HostsDocument Parse(string text, TextFileFormat format, string filePath, string contentHash, DateTime lastWriteTimeUtc)
    {
        var lines = TextFileCodec.SplitLines(text, out _);
        var document = new HostsDocument
        {
            FilePath = filePath,
            Format = format,
            ContentHash = contentHash,
            LastWriteTimeUtc = lastWriteTimeUtc
        };

        var pending = new List<string>();
        for (var index = 0; index < lines.Count; index++)
        {
            var rawLine = lines[index];
            if (TryParseLine(rawLine, index + 1, out var entry))
            {
                entry.LeadingLines = new List<string>(pending);
                pending.Clear();
                document.Entries.Add(entry);
            }
            else
            {
                pending.Add(rawLine);
            }
        }

        document.TrailingLines.AddRange(pending);
        document.OriginalEntryCount = document.Entries.Count;
        return document;
    }

    public static bool TryParseLine(string rawLine, int lineNumber, out HostsEntry entry)
    {
        entry = null!;
        var trimmed = rawLine.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#'))
        {
            if (!trimmed.StartsWith(DisabledPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            var disabledContent = trimmed[DisabledPrefix.Length..].Trim();
            if (disabledContent.Length == 0)
            {
                return false;
            }

            if (!TryParseHostsContent(disabledContent, out var disabledIp, out var disabledHosts, out var disabledComment))
            {
                return false;
            }

            entry = new HostsEntry
            {
                IpAddress = disabledIp,
                HostNames = disabledHosts,
                Comment = disabledComment,
                IsEnabled = false,
                OriginalLine = rawLine,
                LineNumber = lineNumber,
                IsModified = false
            };
            return true;
        }

        if (!TryParseHostsContent(trimmed, out var ip, out var hosts, out var comment))
        {
            return false;
        }

        entry = new HostsEntry
        {
            IpAddress = ip,
            HostNames = hosts,
            Comment = comment,
            IsEnabled = true,
            OriginalLine = rawLine,
            LineNumber = lineNumber,
            IsModified = false
        };
        return true;
    }

    public static string BuildLine(HostsEntry entry, bool preserveOriginal = true)
    {
        if (preserveOriginal && !entry.IsModified && !string.IsNullOrEmpty(entry.OriginalLine))
        {
            return entry.OriginalLine;
        }

        var hostNames = string.Join(' ', entry.HostNameList);
        var content = string.IsNullOrWhiteSpace(entry.Comment)
            ? $"{entry.IpAddress}\t{hostNames}"
            : $"{entry.IpAddress}\t{hostNames} # {entry.Comment.Trim()}";

        return entry.IsEnabled ? content : DisabledPrefix + content;
    }

    private static bool TryParseHostsContent(string content, out string ip, out string hostNames, out string comment)
    {
        ip = string.Empty;
        hostNames = string.Empty;
        comment = string.Empty;

        var commentIndex = content.IndexOf('#');
        if (commentIndex >= 0)
        {
            comment = content[(commentIndex + 1)..].Trim();
            content = content[..commentIndex];
        }

        var tokens = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2)
        {
            return false;
        }

        if (!IPAddress.TryParse(tokens[0], out _))
        {
            return false;
        }

        var names = tokens.Skip(1)
            .Select(NormalizeLoadedHostName)
            .Where(static name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (names.Length == 0)
        {
            return false;
        }

        ip = tokens[0];
        hostNames = string.Join(' ', names);
        return true;
    }

    private static string NormalizeLoadedHostName(string value)
    {
        var result = value.Trim();
        if (result.EndsWith('.') && result.Length > 1)
        {
            result = result[..^1];
        }

        return result;
    }
}
