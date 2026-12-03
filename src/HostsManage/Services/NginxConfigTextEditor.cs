using System.Text;

namespace HostsManage.Services;

public sealed record NginxTextEditResult(bool Success, string Text, string Message)
{
    public static NginxTextEditResult Ok(string text, string message = "") => new(true, text, message);
    public static NginxTextEditResult Fail(string message) => new(false, string.Empty, message);
}

/// <summary>
/// 负责在 nginx.conf 的 http 块内加入 HostsManage 的 include。
/// 只做最小、可逆的文本编辑，并在写入前由调用方执行 nginx -t 验证。
/// </summary>
public static class NginxConfigTextEditor
{
    private const string IncludeFilePattern = "*.conf";

    public static bool ContainsManagedInclude(string configText)
    {
        if (string.IsNullOrWhiteSpace(configText))
        {
            return false;
        }

        return configText
            .Split('\n')
            .Select(line => line.Trim())
            .Any(line => line.StartsWith("include", StringComparison.OrdinalIgnoreCase) &&
                         line.Contains("hostsmanage.d", StringComparison.OrdinalIgnoreCase) &&
                         line.Contains(".conf", StringComparison.OrdinalIgnoreCase));
    }

    public static NginxTextEditResult EnsureInclude(string configText, string managedSitesDirectory)
    {
        if (ContainsManagedInclude(configText))
        {
            return NginxTextEditResult.Ok(configText, "include 已存在。");
        }

        var openBrace = FindHttpOpenBrace(configText);
        if (openBrace < 0)
        {
            return NginxTextEditResult.Fail("在 nginx.conf 中未找到 http { ... } 配置块。");
        }

        var closeBrace = FindMatchingBrace(configText, openBrace);
        if (closeBrace < 0)
        {
            return NginxTextEditResult.Fail("nginx.conf 的 http 配置块缺少闭合大括号。");
        }

        var newLine = TextFileFormat.DetectNewLine(configText);
        var lineStart = configText.LastIndexOf('\n', closeBrace);
        lineStart = lineStart < 0 ? 0 : lineStart + 1;

        var includePath = (managedSitesDirectory.Replace('\\', '/').TrimEnd('/') + "/" + IncludeFilePattern)
            .Replace("\"", "\\\"");
        var indent = DetectIndent(configText, lineStart);
        var insertion = new StringBuilder();
        if (lineStart > 0)
        {
            insertion.Append(newLine);
        }

        insertion.Append(indent).Append("# >>> HostsManage managed sites >>>").Append(newLine);
        insertion.Append(indent).Append("include \"").Append(includePath).Append("\";").Append(newLine);
        insertion.Append(indent).Append("# <<< HostsManage managed sites <<<").Append(newLine);

        var updated = configText[..lineStart] + insertion + configText[lineStart..];
        return NginxTextEditResult.Ok(updated, "已添加 HostsManage include。");
    }

    private static int FindHttpOpenBrace(string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            SkipNonCode(text, ref index);
            if (index >= text.Length)
            {
                break;
            }

            if (char.IsLetter(text[index]) || text[index] == '_')
            {
                var start = index;
                while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] is '_' or '-'))
                {
                    index++;
                }

                var token = text[start..index];
                if (string.Equals(token, "http", StringComparison.OrdinalIgnoreCase))
                {
                    var cursor = index;
                    SkipWhitespace(text, ref cursor);
                    if (cursor < text.Length && text[cursor] == '{')
                    {
                        return cursor;
                    }
                }

                continue;
            }

            index++;
        }

        return -1;
    }

    private static int FindMatchingBrace(string text, int openBrace)
    {
        var depth = 0;
        var index = openBrace;
        while (index < text.Length)
        {
            var c = text[index];
            if (c == '#' && !IsInsideQuotedState(text, index))
            {
                var newLine = text.IndexOf('\n', index);
                index = newLine < 0 ? text.Length : newLine + 1;
                continue;
            }

            if (c is '\'' or '"')
            {
                index = SkipQuoted(text, index);
                continue;
            }

            if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }

            index++;
        }

        return -1;
    }

    private static void SkipNonCode(string text, ref int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            if (text[index] == '#')
            {
                var newLine = text.IndexOf('\n', index);
                index = newLine < 0 ? text.Length : newLine + 1;
                continue;
            }

            if (text[index] is '\'' or '"')
            {
                index = SkipQuoted(text, index);
                continue;
            }

            break;
        }
    }

    private static int SkipQuoted(string text, int quoteIndex)
    {
        var quote = text[quoteIndex];
        var index = quoteIndex + 1;
        while (index < text.Length)
        {
            if (text[index] == '\\')
            {
                index += 2;
                continue;
            }

            if (text[index] == quote)
            {
                return index + 1;
            }

            index++;
        }

        return text.Length;
    }

    private static bool IsInsideQuotedState(string text, int index)
    {
        var single = false;
        var doubleQuote = false;
        for (var i = 0; i < index; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] == '\'' && !doubleQuote)
            {
                single = !single;
            }
            else if (text[i] == '"' && !single)
            {
                doubleQuote = !doubleQuote;
            }
        }

        return single || doubleQuote;
    }

    private static void SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }
    }

    private static string DetectIndent(string text, int lineStart)
    {
        var end = lineStart;
        while (end < text.Length && text[end] is ' ' or '\t')
        {
            end++;
        }

        var indent = text[lineStart..end];
        return string.IsNullOrEmpty(indent) ? "    " : indent + "    ";
    }
}
