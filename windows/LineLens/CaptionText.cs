using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LineLens;

internal sealed class CaptionText : TextBlock
{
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
        int end = 0;
        foreach (var span in spans.Select(s => (s.Quote, s.Kind, Match: StudyPoint.Match(row.Text, s.Quote)))
                     .Where(s => s.Match.Success).Select(s => (s.Quote, s.Kind, Start: s.Match.Index))
                     .OrderBy(s => s.Start).ThenByDescending(s => s.Quote.Length))
        {
            if (span.Start < end) continue;
            if (span.Start > end) Inlines.Add(new Run(row.Text[end..span.Start]));
            end = span.Start + span.Quote.Length;
            var run = new Run(row.Text[span.Start..end]);
            run.SetResourceReference(TextElement.ForegroundProperty, span.Kind switch
            {
                "短语" => "Cyan", "句式" => "Amber", _ => "Mint"
            });
            if (span.Kind.Length == 0) run.TextDecorations = System.Windows.TextDecorations.Underline;
            else run.FontWeight = FontWeights.Bold;
            Inlines.Add(run);
        }
        if (end < row.Text.Length) Inlines.Add(new Run(row.Text[end..]));
    }
}
