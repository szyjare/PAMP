using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace PAMP;

/// <summary>
/// Lekki, bezosobowy konwerter GitHub Flavored Markdown (GFM) na dokument WPF <see cref="FlowDocument"/>.
/// Obsługuje nagłówki, listy zagnieżdżone, tabele, bloki kodu, cytaty, linie poziome oraz formatowanie inline.
/// </summary>
public static partial class MarkdownRenderer
{
    private static readonly FontFamily BodyFont = new("Segoe UI Variable Text, Segoe UI, sans-serif");
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, Courier New, monospace");

    private static readonly Brush CodeInlineBg = CreateFrozenBrush(Color.FromArgb(36, 128, 128, 128));
    private static readonly Brush CodeBlockBg = CreateFrozenBrush(Color.FromArgb(26, 128, 128, 128));
    private static readonly Brush TableHeaderBg = CreateFrozenBrush(Color.FromArgb(28, 128, 128, 128));
    private static readonly Brush TableAltRowBg = CreateFrozenBrush(Color.FromArgb(10, 128, 128, 128));

    [GeneratedRegex(@"<!--[\s\S]*?-->")]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"^(#{1,4})\s+(.+?)\s*#*$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^(\s*)([-*+])\s+(.*)$")]
    private static partial Regex BulletListRegex();

    [GeneratedRegex(@"^(\s*)(\d+)\.\s+(.*)$")]
    private static partial Regex OrderedListRegex();

    [GeneratedRegex(@"^\s*([-*_])(?:\s*\1){2,}\s*$")]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^\s*\|?(?:\s*:?-{2,}:?\s*\|)+\s*:?-{2,}:?\s*\|?\s*$")]
    private static partial Regex TableSeparatorRegex();

    // Tokeny inline: [tekst](url), `kod`, **bold**, __bold__, *italic*, ~~strike~~, bare https://...
    [GeneratedRegex(
        @"\[(?<linkText>[^\]]+)\]\((?<linkUrl>https?://[^\s)]+)\)" +
        @"|`(?<code>[^`]+)`" +
        @"|\*\*(?<bold>[^*]+)\*\*|__(?<bold2>[^_]+)__" +
        @"|\*(?<italic>[^*\s][^*]*?)\*" +
        @"|~~(?<strike>[^~]+)~~" +
        @"|(?<autoUrl>https?://[^\s<>()]+)",
        RegexOptions.Compiled)]
    private static partial Regex InlineTokenRegex();

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    public static FlowDocument Render(string? markdown)
    {
        var doc = new FlowDocument
        {
            FontFamily = BodyFont,
            FontSize = 12.5,
            LineHeight = 19,
            PagePadding = new Thickness(4, 2, 22, 6)
        };
        doc.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");

        if (string.IsNullOrWhiteSpace(markdown))
            return doc;

        string cleaned = HtmlCommentRegex().Replace(markdown, "").Replace("\r\n", "\n");
        string[] lines = cleaned.Split('\n');

        int i = 0;
        while (i < lines.Length)
        {
            string line = lines[i];

            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            // 1. Blok kodu ```
            if (line.TrimStart().StartsWith("```"))
            {
                i++;
                var codeLines = new List<string>();
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```"))
                {
                    codeLines.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length) i++; // pomiń zamykające ```

                doc.Blocks.Add(CreateCodeBlock(string.Join("\n", codeLines)));
                continue;
            }

            // 2. Linia pozioma --- / ***
            if (HorizontalRuleRegex().IsMatch(line))
            {
                doc.Blocks.Add(CreateHorizontalRule());
                i++;
                continue;
            }

            // 3. Nagłówek # .. ####
            var headingMatch = HeadingRegex().Match(line.TrimEnd());
            if (headingMatch.Success)
            {
                int level = headingMatch.Groups[1].Value.Length;
                string titleText = headingMatch.Groups[2].Value;
                doc.Blocks.Add(CreateHeading(titleText, level, isFirstBlock: doc.Blocks.Count == 0));
                i++;
                continue;
            }

            // 4. Tabela GFM (wiersz nagłówkowy + linia separatora |---|)
            if (line.Contains('|') && i + 1 < lines.Length && TableSeparatorRegex().IsMatch(lines[i + 1]))
            {
                var tableLines = new List<string> { line };
                i += 2; // pomiń nagłówek i separator
                while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && lines[i].Contains('|'))
                {
                    tableLines.Add(lines[i]);
                    i++;
                }

                doc.Blocks.Add(CreateTable(tableLines));
                continue;
            }

            // 5. Cytat / blok informacyjny (> ...)
            if (line.TrimStart().StartsWith(">"))
            {
                var quoteParts = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith(">"))
                {
                    string q = lines[i].TrimStart();
                    q = q.Length > 1 && q[1] == ' ' ? q[2..] : q[1..];
                    quoteParts.Add(q);
                    i++;
                }

                doc.Blocks.Add(CreateBlockquote(string.Join(" ", quoteParts)));
                continue;
            }

            // 6. Lista wypunktowana (- / * / +)
            var bulletMatch = BulletListRegex().Match(line);
            if (bulletMatch.Success)
            {
                int indent = bulletMatch.Groups[1].Value.Length / 2;
                doc.Blocks.Add(CreateListItemParagraph("•", bulletMatch.Groups[3].Value, indent));
                i++;
                continue;
            }

            // 7. Lista numerowana (1. ...)
            var orderedMatch = OrderedListRegex().Match(line);
            if (orderedMatch.Success)
            {
                int indent = orderedMatch.Groups[1].Value.Length / 2;
                string numMarker = $"{orderedMatch.Groups[2].Value}.";
                doc.Blocks.Add(CreateListItemParagraph(numMarker, orderedMatch.Groups[3].Value, indent));
                i++;
                continue;
            }

            // 8. Zwykły akapit (łączymy sąsiednie linie zwykłego tekstu)
            var paraLines = new List<string>();
            while (i < lines.Length && !IsBlockBoundary(lines[i], lines, i))
            {
                paraLines.Add(lines[i].TrimEnd());
                i++;
            }

            if (paraLines.Count > 0)
            {
                var p = new Paragraph
                {
                    Margin = new Thickness(0, 0, 0, 8),
                    LineHeight = 19
                };
                AddInlines(p.Inlines, string.Join(" ", paraLines));
                doc.Blocks.Add(p);
            }
            else
            {
                i++;
            }
        }

        return doc;
    }

    private static bool IsBlockBoundary(string line, string[] allLines, int index)
    {
        if (string.IsNullOrWhiteSpace(line)) return true;
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("```") || trimmed.StartsWith(">")) return true;
        if (HorizontalRuleRegex().IsMatch(line)) return true;
        if (HeadingRegex().IsMatch(line.TrimEnd())) return true;
        if (BulletListRegex().IsMatch(line) || OrderedListRegex().IsMatch(line)) return true;
        if (line.Contains('|') && index + 1 < allLines.Length && TableSeparatorRegex().IsMatch(allLines[index + 1])) return true;
        return false;
    }

    private static Paragraph CreateHeading(string text, int level, bool isFirstBlock)
    {
        double fontSize = level switch
        {
            1 => 16.5,
            2 => 14.5,
            3 => 13,
            _ => 12.5
        };

        var p = new Paragraph
        {
            FontSize = fontSize,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, isFirstBlock ? 0 : 10, 0, 6),
            LineHeight = fontSize + 6
        };
        p.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");

        if (level <= 2)
        {
            p.Padding = new Thickness(0, 0, 0, 4);
            p.BorderThickness = new Thickness(0, 0, 0, 1);
            p.SetResourceReference(Block.BorderBrushProperty, "CardBorderBrush");
        }

        AddInlines(p.Inlines, text);
        return p;
    }

    private static Block CreateHorizontalRule()
    {
        var border = new Border
        {
            Height = 1,
            Margin = new Thickness(0, 6, 0, 8)
        };
        border.SetResourceReference(Border.BackgroundProperty, "CardBorderBrush");
        return new BlockUIContainer(border) { Margin = new Thickness(0) };
    }

    private static Paragraph CreateCodeBlock(string code)
    {
        var p = new Paragraph(new Run(code))
        {
            FontFamily = CodeFont,
            FontSize = 11.5,
            Background = CodeBlockBg,
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 4, 0, 8),
            BorderThickness = new Thickness(1),
            LineHeight = 17
        };
        p.SetResourceReference(Block.BorderBrushProperty, "CardBorderBrush");
        return p;
    }

    private static Paragraph CreateBlockquote(string text)
    {
        var p = new Paragraph
        {
            Margin = new Thickness(0, 2, 0, 8),
            Padding = new Thickness(10, 2, 0, 2),
            BorderThickness = new Thickness(3, 0, 0, 0),
            LineHeight = 19
        };
        p.SetResourceReference(Block.BorderBrushProperty, "AccentBrush");
        p.SetResourceReference(TextElement.ForegroundProperty, "TextSecondaryBrush");
        AddInlines(p.Inlines, text);
        return p;
    }

    private static Paragraph CreateListItemParagraph(string marker, string text, int indentLevel)
    {
        double leftMargin = 16 + (Math.Min(indentLevel, 3) * 16);
        var p = new Paragraph
        {
            Margin = new Thickness(leftMargin, 0, 0, 4),
            TextIndent = -14,
            LineHeight = 19
        };
        var markerRun = new Run(marker + " ")
        {
            FontWeight = FontWeights.SemiBold
        };
        markerRun.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        p.Inlines.Add(markerRun);
        AddInlines(p.Inlines, text);
        return p;
    }

    private static Table CreateTable(List<string> rows)
    {
        var parsedRows = rows.Select(ParseTableRow).ToList();
        int colCount = parsedRows.Max(r => r.Count);

        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 4, 0, 10),
            BorderThickness = new Thickness(1, 1, 0, 0)
        };
        table.SetResourceReference(Table.BorderBrushProperty, "CardBorderBrush");

        for (int c = 0; c < colCount; c++)
        {
            table.Columns.Add(new TableColumn());
        }

        var rowGroup = new TableRowGroup();
        for (int r = 0; r < parsedRows.Count; r++)
        {
            bool isHeader = r == 0;
            var tr = new TableRow();
            if (isHeader)
            {
                tr.Background = TableHeaderBg;
            }
            else if (r % 2 == 0)
            {
                tr.Background = TableAltRowBg;
            }

            var cells = parsedRows[r];
            for (int c = 0; c < colCount; c++)
            {
                string cellText = c < cells.Count ? cells[c] : "";
                var p = new Paragraph
                {
                    Margin = new Thickness(0),
                    FontSize = 12,
                    LineHeight = 17,
                    FontWeight = isHeader ? FontWeights.SemiBold : FontWeights.Normal
                };
                AddInlines(p.Inlines, cellText);

                var cell = new TableCell(p)
                {
                    Padding = new Thickness(8, 5, 8, 5),
                    BorderThickness = new Thickness(0, 0, 1, 1)
                };
                cell.SetResourceReference(TableCell.BorderBrushProperty, "CardBorderBrush");
                tr.Cells.Add(cell);
            }

            rowGroup.Rows.Add(tr);
        }

        table.RowGroups.Add(rowGroup);
        return table;
    }

    private static List<string> ParseTableRow(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.StartsWith('|')) trimmed = trimmed[1..];
        if (trimmed.EndsWith('|')) trimmed = trimmed[..^1];
        return trimmed.Split('|').Select(cell => cell.Trim()).ToList();
    }

    private static void AddInlines(InlineCollection inlines, string text, bool isBold = false, bool isItalic = false, bool allowLinks = true)
    {
        int lastIdx = 0;
        foreach (Match m in InlineTokenRegex().Matches(text))
        {
            if (m.Index > lastIdx)
            {
                inlines.Add(CreateStyledRun(text[lastIdx..m.Index], isBold, isItalic));
            }

            if (m.Groups["linkText"].Success)
            {
                if (allowLinks)
                    AddHyperlink(inlines, m.Groups["linkText"].Value, m.Groups["linkUrl"].Value, isBold, isItalic);
                else
                    inlines.Add(CreateStyledRun(m.Groups["linkText"].Value, isBold, isItalic));
            }
            else if (m.Groups["code"].Success)
            {
                var codeRun = new Run(" " + m.Groups["code"].Value + " ")
                {
                    FontFamily = CodeFont,
                    FontSize = 11.5,
                    Background = CodeInlineBg
                };
                inlines.Add(codeRun);
            }
            else if (m.Groups["bold"].Success || m.Groups["bold2"].Success)
            {
                string inner = m.Groups["bold"].Success ? m.Groups["bold"].Value : m.Groups["bold2"].Value;
                AddInlines(inlines, inner, isBold: true, isItalic: isItalic, allowLinks: allowLinks);
            }
            else if (m.Groups["italic"].Success)
            {
                AddInlines(inlines, m.Groups["italic"].Value, isBold: isBold, isItalic: true, allowLinks: allowLinks);
            }
            else if (m.Groups["strike"].Success)
            {
                var run = CreateStyledRun(m.Groups["strike"].Value, isBold, isItalic);
                run.TextDecorations = TextDecorations.Strikethrough;
                inlines.Add(run);
            }
            else if (m.Groups["autoUrl"].Success)
            {
                string rawUrl = m.Groups["autoUrl"].Value;
                string cleanUrl = rawUrl.TrimEnd('.', ',', ';', ':', '!');
                string trailing = rawUrl[cleanUrl.Length..];
                if (allowLinks)
                    AddHyperlink(inlines, cleanUrl, cleanUrl, isBold, isItalic);
                else
                    inlines.Add(CreateStyledRun(cleanUrl, isBold, isItalic));
                if (!string.IsNullOrEmpty(trailing))
                {
                    inlines.Add(CreateStyledRun(trailing, isBold, isItalic));
                }
            }

            lastIdx = m.Index + m.Length;
        }

        if (lastIdx < text.Length)
        {
            inlines.Add(CreateStyledRun(text[lastIdx..], isBold, isItalic));
        }
    }

    private static Run CreateStyledRun(string text, bool isBold, bool isItalic)
    {
        var run = new Run(text);
        if (isBold) run.FontWeight = FontWeights.SemiBold;
        if (isItalic) run.FontStyle = FontStyles.Italic;
        return run;
    }

    private static void AddHyperlink(InlineCollection inlines, string displayText, string url, bool isBold, bool isItalic)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            inlines.Add(CreateStyledRun(displayText, isBold, isItalic));
            return;
        }

        var link = new Hyperlink
        {
            NavigateUri = uri,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        link.SetResourceReference(TextElement.ForegroundProperty, "AccentBrush");
        link.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch { }
        };
        AddInlines(link.Inlines, displayText, isBold, isItalic, allowLinks: false);
        inlines.Add(link);
    }
}
