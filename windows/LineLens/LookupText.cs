using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace LineLens;

// Keep native text selection. An unmodified click must start and end on the same word.
public sealed class LookupText : RichTextBox
{
    private readonly Span term = new() { FontFamily = new FontFamily("Georgia, Cambria, Microsoft YaHei UI") };
    private readonly Span gloss = new();
    private readonly List<Run> words = [];
    private Run? pressed;
    private Run? keyboard;
    private Run? hovered;
    private WordLookup.Target? selected;
    private (string Line, StudyTopic? Topic)? content;
    internal event Action<WordLookup.Target>? Lookup;
    internal string Text => new TextRange(term.ContentStart, term.ContentEnd).Text;
    internal string Gloss => new TextRange(gloss.ContentStart, gloss.ContentEnd).Text;

    public LookupText()
    {
        IsReadOnly = true;
        IsDocumentEnabled = false;
        Document.PagePadding = new Thickness(0);
        Document.Blocks.Clear();
        Document.Blocks.Add(new Paragraph { Margin = new Thickness(0), Inlines = { term, gloss } });
        AutomationProperties.SetHelpText(this, "用左右方向键选择单词，按 Enter 查词。拖选文字可复制。");
    }

    internal void Display(string line, WordLookup.Target? selection, StudyTopic? topic = null)
    {
        if (selected == selection && content == (line, topic)) return;
        selected = selection;
        if (content != (line, topic))
        {
            content = (line, topic);
            pressed = keyboard = hovered = null;
            words.Clear();
            term.Inlines.Clear();
            string text = topic?.Label ?? line;
            term.FontSize = topic == null || line.Length == 0 ? FontSize : 20;
            int start = 0;
            foreach (var hit in WordLookup.Hits(line, topic))
            {
                if (hit.Start > start) term.Inlines.Add(new Run(text[start..hit.Start]));
                var run = new Run(text.Substring(hit.Start, hit.Length)) { Tag = hit.Target, Cursor = Cursors.Hand };
                term.Inlines.Add(run);
                words.Add(run);
                start = hit.Start + hit.Length;
            }
            if (start < text.Length) term.Inlines.Add(new Run(text[start..]));
            StudyMarkup.Fill(gloss.Inlines, topic?.Meaning is { Length: > 0 } meaning ? "  " + meaning : "");
            IsTabStop = words.Count != 0;
        }
        Highlight();
    }

    private void Highlight()
    {
        foreach (var word in words)
        {
            bool active = word == hovered || word == keyboard || word.Tag.Equals(selected);
            if (active == (word.Background != null)) continue;
            word.TextDecorations = active ? TextDecorations.Underline : null;
            word.Background = active ? new SolidColorBrush(Color.FromArgb(66, 35, 186, 163)) : null;
        }
    }

    internal Run? HitAt(Point point)
    {
        var position = GetPositionFromPoint(point, snapToText: false);
        if (position?.Parent is not Run { Tag: WordLookup.Target } run) return null;
        return run;
    }

    internal void ReleaseWord(Run? start, Point end)
    {
        if (start?.Tag is WordLookup.Target target && Selection.IsEmpty && Keyboard.Modifiers == ModifierKeys.None &&
            HitAt(end) == start) Lookup?.Invoke(target);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        pressed = e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None ? HitAt(e.GetPosition(this)) : null;
        keyboard = null;
        Highlight();
        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var start = pressed;
        pressed = null;
        base.OnPreviewMouseLeftButtonUp(e);
        ReleaseWord(start, e.GetPosition(this));
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        var next = HitAt(e.GetPosition(this));
        if (hovered == next) return;
        hovered = next;
        Highlight();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = null;
        Highlight();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        keyboard = null;
        Highlight();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && words.Count > 0)
        {
            if (e.Key is Key.Left or Key.Right)
            {
                int next = keyboard == null ? (e.Key == Key.Right ? 0 : words.Count - 1)
                    : Math.Clamp(words.IndexOf(keyboard) + (e.Key == Key.Right ? 1 : -1), 0, words.Count - 1);
                keyboard = words[next];
                keyboard.BringIntoView();
                Highlight();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && keyboard?.Tag is WordLookup.Target target)
            {
                e.Handled = true;
                if (!e.IsRepeat) Lookup?.Invoke(target);
            }
        }
        if (!e.Handled) base.OnPreviewKeyDown(e);
    }
}
