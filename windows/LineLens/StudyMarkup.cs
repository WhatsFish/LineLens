using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LineLens;

internal static class StudyMarkup
{
    // Inline content only. Never navigate a model-provided link or load a resource.
    private static readonly Regex Token = new(
        @"\\([*_`~\\])|`([^`\r\n]+)`|\*\*([^*\r\n]+)\*\*|__([^_\r\n]+)__|(?<!\*)\*([^*\r\n]+)\*|(?<!\w)_([^_\r\n]+)_(?!\w)|~~([^~\r\n]+)~~|\[([^\]\r\n]+)\]\([^)\r\n]+\)",
        RegexOptions.CultureInvariant);

    public static bool HasMarkup(string text) => Token.IsMatch(text);

    public static void Fill(InlineCollection output, string text)
    {
        output.Clear();
        int offset = 0;
        foreach (Match match in Token.Matches(text))
        {
            if (match.Index > offset) output.Add(new Run(text[offset..match.Index]));
            var group = match.Groups.Cast<Group>().Skip(1).First(g => g.Success);
            var run = new Run(group.Value);
            if (match.Groups[2].Success) run.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
            if (match.Groups[3].Success || match.Groups[4].Success) run.FontWeight = FontWeights.Bold;
            if (match.Groups[5].Success || match.Groups[6].Success) run.FontStyle = FontStyles.Italic;
            if (match.Groups[7].Success) run.TextDecorations = TextDecorations.Strikethrough;
            output.Add(run);
            offset = match.Index + match.Length;
        }
        if (offset < text.Length) output.Add(new Run(text[offset..]));
    }

    public static RichTextBox Text(string value, double size = 15)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0), LineHeight = size + 8 };
        Fill(paragraph.Inlines, value);
        return new RichTextBox(new FlowDocument(paragraph) { PagePadding = new Thickness(0) })
        {
            IsReadOnly = true, IsDocumentEnabled = false, IsTabStop = false, FontSize = size,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, BorderThickness = new Thickness(0),
            Background = Brushes.Transparent, Margin = new Thickness(-2, 0, 0, 2)
        };
    }
}
