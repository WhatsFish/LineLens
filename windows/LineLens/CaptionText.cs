using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LineLens;

internal sealed class CaptionText : TextBlock
{
    public bool ShowEnding { get; set; }

    public CaptionText()
    {
        SizeChanged += (_, e) =>
        {
            if (ShowEnding && e.WidthChanged && Reading != null) RenderReading();
        };
    }

    public static readonly DependencyProperty ReadingProperty = DependencyProperty.Register(nameof(Reading),
        typeof(CaptionDisplay), typeof(CaptionText), new PropertyMetadata(null, (o, _) => ((CaptionText)o).RenderReading()));

    public CaptionDisplay? Reading
    {
        get => (CaptionDisplay?)GetValue(ReadingProperty);
        set => SetValue(ReadingProperty, value);
    }

    private void RenderReading()
    {
        Inlines.Clear();
        if (Reading is not { } row)
        {
            Text = "等待画面中的英文字幕";
            return;
        }
        var spans = row.Points.Select(point => (Quote: point.Quote, Kind: point.Kind)).ToList();
        if (row.Hint != null) spans.Add((row.Hint, ""));
        var matches = spans.Select(s => (s.Kind, Match: StudyPoint.Match(row.Text, s.Quote)))
            .Where(s => s.Match.Success).OrderBy(s => s.Match.Index).ThenByDescending(s => s.Match.Length).ToArray();
        int end = ShowEnding && ActualWidth > 0 ? VisibleStart(row.Text, matches) : 0;
        if (end > 0) Inlines.Add(new Run("… "));
        foreach (var (kind, match) in matches)
        {
            if (match.Index < end) continue;
            if (match.Index > end) Inlines.Add(new Run(row.Text[end..match.Index]));
            end = match.Index + match.Length;
            var run = new Run(match.Value);
            run.SetResourceReference(TextElement.ForegroundProperty, kind switch
            {
                "短语" => "Cyan", "句式" => "Amber", _ => "Mint"
            });
            if (kind.Length == 0) run.TextDecorations = System.Windows.TextDecorations.Underline;
            else run.FontWeight = FontWeights.Bold;
            Inlines.Add(run);
        }
        if (end < row.Text.Length) Inlines.Add(new Run(row.Text[end..]));
    }

    private int VisibleStart(string text, (string Kind, System.Text.RegularExpressions.Match Match)[] matches)
    {
        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool Fits(int start)
        {
            string prefix = start == 0 ? "" : "… ";
            var layout = new FormattedText(prefix + text[start..], CultureInfo.CurrentUICulture, FlowDirection,
                typeface, FontSize, Foreground, dpi) { MaxTextWidth = ActualWidth, LineHeight = LineHeight };
            foreach (var (kind, match) in matches)
                if (kind.Length != 0 && match.Index >= start)
                    layout.SetFontWeight(FontWeights.Bold, prefix.Length + match.Index - start, match.Length);
            return layout.Height <= LineHeight * 3 + 0.5;
        }
        if (Fits(0)) return 0;
        // WPF's built-in trimming keeps the beginning, which freezes a rolling sentence.
        var characters = StringInfo.ParseCombiningCharacters(text);
        int low = 0, high = characters.Length - 1;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (Fits(characters[mid])) high = mid;
            else low = mid + 1;
        }
        int cut = characters[low];
        int space = text.IndexOf(' ', Math.Max(0, cut - 1));
        return space < 0 ? cut : space + 1;
    }
}
