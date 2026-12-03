using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace HostsManage.Services;

/// <summary>
/// 轻量 Markdown 渲染器，用于运维笔记的实时预览。
/// 支持标题、段落、粗体/斜体、行内代码、代码块、列表、引用、分隔线和链接。
/// </summary>
public static class MarkdownRenderer
{
    private static readonly Regex InlineRegex = new(
        @"(`[^`]+`|\*\*[^*]+\*\*|\*[^*]+\*|~~[^~]+~~|\[[^\]]+\]\([^)]+\))",
        RegexOptions.Compiled);

    public static FlowDocument Render(string markdown)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Microsoft YaHei UI"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
            PagePadding = new Thickness(20, 16, 20, 24),
            LineHeight = 22
        };

        var lines = (markdown ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n')
            .ToList();

        if (lines.All(string.IsNullOrWhiteSpace))
        {
            document.Blocks.Add(new Paragraph(new Run("（空白笔记）"))
            {
                Foreground = Brushes.Gray,
                FontStyle = FontStyles.Italic
            });
            return document;
        }

        var index = 0;
        while (index < lines.Count)
        {
            var raw = lines[index];
            var line = raw.TrimEnd();

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                var language = line.Trim().Trim('`').Trim();
                index++;
                var code = new List<string>();
                while (index < lines.Count && !lines[index].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    code.Add(lines[index]);
                    index++;
                }

                if (index < lines.Count)
                {
                    index++;
                }

                document.Blocks.Add(BuildCodeBlock(string.Join(Environment.NewLine, code), language));
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                index++;
                continue;
            }

            var heading = Regex.Match(line, @"^(#{1,6})\s+(.*)$");
            if (heading.Success)
            {
                var level = heading.Groups[1].Value.Length;
                var paragraph = new Paragraph
                {
                    FontWeight = FontWeights.SemiBold,
                    FontSize = level switch { 1 => 26, 2 => 22, 3 => 18, 4 => 16, 5 => 14, _ => 13 },
                    Margin = new Thickness(0, level <= 2 ? 14 : 10, 0, 6)
                };
                AddInlines(paragraph, heading.Groups[2].Value);
                document.Blocks.Add(paragraph);
                index++;
                continue;
            }

            if (Regex.IsMatch(line, @"^\s{0,3}(-{3,}|\*{3,}|_{3,})\s*$"))
            {
                document.Blocks.Add(new Paragraph
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Margin = new Thickness(0, 10, 0, 10)
                });
                index++;
                continue;
            }

            if (Regex.IsMatch(line, @"^\s*[-*+]\s+"))
            {
                var list = new List { MarkerStyle = TextMarkerStyle.Disc, Margin = new Thickness(16, 2, 0, 8) };
                while (index < lines.Count)
                {
                    var item = Regex.Match(lines[index], @"^\s*[-*+]\s+(.*)$");
                    if (!item.Success)
                    {
                        break;
                    }

                    var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                    AddListItemContent(paragraph, item.Groups[1].Value);
                    list.ListItems.Add(new ListItem(paragraph));
                    index++;
                }

                document.Blocks.Add(list);
                continue;
            }

            if (Regex.IsMatch(line, @"^\s*\d+\.\s+"))
            {
                var list = new List { MarkerStyle = TextMarkerStyle.Decimal, Margin = new Thickness(16, 2, 0, 8) };
                while (index < lines.Count)
                {
                    var item = Regex.Match(lines[index], @"^\s*\d+\.\s+(.*)$");
                    if (!item.Success)
                    {
                        break;
                    }

                    var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                    AddListItemContent(paragraph, item.Groups[1].Value);
                    list.ListItems.Add(new ListItem(paragraph));
                    index++;
                }

                document.Blocks.Add(list);
                continue;
            }

            if (line.TrimStart().StartsWith(">", StringComparison.Ordinal))
            {
                var quote = new List<string>();
                while (index < lines.Count && lines[index].TrimStart().StartsWith(">", StringComparison.Ordinal))
                {
                    quote.Add(Regex.Replace(lines[index], @"^\s*>\s?", string.Empty));
                    index++;
                }

                var paragraph = new Paragraph
                {
                    BorderBrush = new SolidColorBrush(Color.FromRgb(20, 184, 166)),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(10, 4, 8, 4),
                    Margin = new Thickness(0, 4, 0, 8),
                    Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                    FontStyle = FontStyles.Italic
                };
                for (var i = 0; i < quote.Count; i++)
                {
                    if (i > 0)
                    {
                        paragraph.Inlines.Add(new LineBreak());
                    }

                    AddInlines(paragraph, quote[i]);
                }

                document.Blocks.Add(paragraph);
                continue;
            }

            // 普通段落：连续的非空、非块级行合并为一个段落。
            var paragraphLines = new List<string> { line };
            index++;
            while (index < lines.Count &&
                   !string.IsNullOrWhiteSpace(lines[index]) &&
                   !IsBlockStart(lines[index]))
            {
                paragraphLines.Add(lines[index].TrimEnd());
                index++;
            }

            var normal = new Paragraph { Margin = new Thickness(0, 0, 0, 8) };
            for (var i = 0; i < paragraphLines.Count; i++)
            {
                if (i > 0)
                {
                    normal.Inlines.Add(new LineBreak());
                }

                AddInlines(normal, paragraphLines[i]);
            }

            document.Blocks.Add(normal);
        }

        return document;
    }

    private static bool IsBlockStart(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("#", StringComparison.Ordinal) ||
               trimmed.StartsWith("```", StringComparison.Ordinal) ||
               trimmed.StartsWith(">", StringComparison.Ordinal) ||
               Regex.IsMatch(line, @"^\s*[-*+]\s+") ||
               Regex.IsMatch(line, @"^\s*\d+\.\s+") ||
               Regex.IsMatch(line, @"^\s{0,3}(-{3,}|\*{3,}|_{3,})\s*$");
    }

    private static void AddListItemContent(Paragraph paragraph, string text)
    {
        var task = Regex.Match(text, @"^\[([ xX])\]\s+(.*)$");
        if (task.Success)
        {
            var done = task.Groups[1].Value is "x" or "X";
            paragraph.Inlines.Add(new Run(done ? "☑ " : "☐ ")
            {
                Foreground = new SolidColorBrush(done
                    ? Color.FromRgb(15, 118, 110)
                    : Color.FromRgb(148, 163, 184)),
                FontWeight = FontWeights.SemiBold
            });
            AddInlines(paragraph, task.Groups[2].Value);
            return;
        }

        AddInlines(paragraph, text);
    }

    private static Paragraph BuildCodeBlock(string code, string language)
    {
        var paragraph = new Paragraph
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 4, 0, 10),
            LineHeight = 19
        };
        if (!string.IsNullOrWhiteSpace(language))
        {
            paragraph.Inlines.Add(new Run(language)
            {
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                FontSize = 10
            });
            paragraph.Inlines.Add(new LineBreak());
        }

        paragraph.Inlines.Add(new Run(code));
        return paragraph;
    }

    private static void AddInlines(Paragraph paragraph, string text)
    {
        var position = 0;
        foreach (Match match in InlineRegex.Matches(text))
        {
            if (match.Index > position)
            {
                paragraph.Inlines.Add(new Run(text[position..match.Index]));
            }

            var token = match.Value;
            if (token.StartsWith('`') && token.EndsWith('`') && token.Length >= 2)
            {
                paragraph.Inlines.Add(new Run(token[1..^1])
                {
                    FontFamily = new FontFamily("Consolas"),
                    Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                    Foreground = new SolidColorBrush(Color.FromRgb(190, 24, 93))
                });
            }
            else if (token.StartsWith("**", StringComparison.Ordinal) && token.EndsWith("**", StringComparison.Ordinal))
            {
                paragraph.Inlines.Add(new Run(token[2..^2]) { FontWeight = FontWeights.Bold });
            }
            else if (token.StartsWith("~~", StringComparison.Ordinal) && token.EndsWith("~~", StringComparison.Ordinal))
            {
                paragraph.Inlines.Add(new Run(token[2..^2]) { TextDecorations = TextDecorations.Strikethrough });
            }
            else if (token.StartsWith('*') && token.EndsWith('*') && token.Length >= 2)
            {
                paragraph.Inlines.Add(new Run(token[1..^1]) { FontStyle = FontStyles.Italic });
            }
            else if (token.StartsWith('[') && token.Contains("]("))
            {
                var close = token.IndexOf("](", StringComparison.Ordinal);
                var label = token[1..close];
                var url = token[(close + 2)..^1];
                var hyperlink = new Hyperlink(new Run(label))
                {
                    Foreground = new SolidColorBrush(Color.FromRgb(13, 148, 136)),
                    TextDecorations = TextDecorations.Underline
                };
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                {
                    hyperlink.NavigateUri = uri;
                    hyperlink.RequestNavigate += (_, e) =>
                    {
                        try
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = e.Uri.AbsoluteUri,
                                UseShellExecute = true
                            });
                        }
                        catch
                        {
                            // 忽略无法打开链接的情况，不影响笔记预览。
                        }
                    };
                }

                paragraph.Inlines.Add(hyperlink);
            }
            else
            {
                paragraph.Inlines.Add(new Run(token));
            }

            position = match.Index + match.Length;
        }

        if (position < text.Length)
        {
            paragraph.Inlines.Add(new Run(text[position..]));
        }
    }
}
