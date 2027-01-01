using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace LineLens;

internal static class StudyLesson
{
    private sealed record Highlight(string Heading, string[] Detail);
    private sealed record Scene(string Line, string Translation, string Phrase, string Meaning, string[] Detail,
        Highlight[] Highlights, string Word, string[] Definition, Dictionary<string, string[]> Words);
    private static readonly Scene scene;
    internal static string Line => scene.Line;
    internal static string DisplayLine => Line.Replace(", but ", ",\nbut ");
    internal static string Translation => scene.Translation;
    internal static string Word => scene.Word;
    internal static readonly StudyCard[] Cards;

    static StudyLesson()
    {
        using var stream = typeof(StudyLesson).Assembly.GetManifestResourceStream("LineLens.lesson.json")!;
        scene = JsonSerializer.Deserialize<Scene>(stream, JsonSerializerOptions.Web)!;
        scene.Words[scene.Word] = scene.Definition;
        var highlights = scene.Highlights.Prepend(new($"短语｜{scene.Phrase}｜{scene.Meaning}", scene.Detail)).ToArray();
        var topics = highlights.Select(h =>
        {
            var parts = h.Heading.Split('｜');
            return new StudyTopic(parts[0], parts[1], parts[^1]) { Label = parts[^2] };
        }).ToArray();
        Cards = highlights.Select((h, i) => new StudyCard(Translation, topics, topics[i], Sections(h.Detail))).ToArray();
    }

    private static StudySection[] Sections(IEnumerable<string> rows) => rows.Select(row =>
    {
        var parts = row.Split('｜', 2);
        return new StudySection(parts[0], [parts[1]]);
    }).ToArray();

    internal static StudyCard Lookup(string word)
    {
        var rows = scene.Words[word];
        return new(Translation, Cards[0].Topics, new("词汇", word, rows[0]), Sections(rows.Skip(1)));
    }
}

public partial class OfflineLesson : UserControl
{
    private Notebook bookmarks = new(null);
    private CancellationTokenSource? playback;
    private StudyCard selected = StudyLesson.Cards[0];
    internal event Action? Exit, Connect, ReturnHome;

    public OfflineLesson()
    {
        InitializeComponent();
        Card.PronunciationRow.HorizontalAlignment = HorizontalAlignment.Left;
        Card.Choices.Margin = new Thickness(-3, 3, -3, 12);
        Source.Lookup += Lookup;
        Card.Heading.Lookup += Lookup;
        Card.ParentHeading.Lookup += Lookup;
        Card.PageChanged += page => Show(selected, page: page);
        Card.Chosen += topic =>
        {
            Stop();
            selected = StudyLesson.Cards.Single(c => c.Selected == topic);
            Show(selected);
        };
        Unloaded += (_, _) => Stop();
    }

    private void GoBack(object sender, RoutedEventArgs e) => Exit?.Invoke();
    private void ContinueLesson(object sender, RoutedEventArgs e) => (ReturnHome ?? Connect)?.Invoke();
    private void ShowPhrase(object sender, RoutedEventArgs e) { Stop(); Show(selected); }
    internal void Stop() => playback?.Cancel();

    internal async Task PlayAsync(bool reducedMotion, WordLookup.Target? target = null)
    {
        Stop();
        bookmarks = new(null);
        selected = StudyLesson.Cards[0];
        Scroll.ScrollToTop();
        Source.Focus();
        if (target != null) { Lookup(target); return; }
        if (reducedMotion) { Show(selected); return; }
        Show(null);
        using var owner = new CancellationTokenSource();
        playback = owner;
        try
        {
            await Task.Delay(380, owner.Token);
            for (int length = 2; length < selected.Translation.Length; length += 3)
            {
                owner.Token.ThrowIfCancellationRequested();
                Show(new(selected.Translation[..length], [], null, []));
                await Task.Delay(30, owner.Token);
            }
            owner.Token.ThrowIfCancellationRequested();
            Show(selected with { Sections = [] });
            for (int i = 0; i < selected.Sections.Count; i++)
            {
                await Task.Delay(65, owner.Token);
                var section = selected.Sections[i];
                var text = section.Rows.Single().Replace("**", "");
                for (int count = 6; count < text.Length + 6; count += 6)
                {
                    owner.Token.ThrowIfCancellationRequested();
                    var partial = count >= text.Length ? section : new StudySection(section.Title, [text[..count]]);
                    Show(selected with { Sections = [.. selected.Sections.Take(i), partial] });
                    await Task.Delay(30, owner.Token);
                }
            }
            owner.Token.ThrowIfCancellationRequested();
            Show(selected);
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
        finally { if (playback == owner) playback = null; }
    }

    private void Lookup(WordLookup.Target target)
    {
        Stop();
        Show(StudyLesson.Lookup(target.Word), target);
    }

    private void Show(StudyCard? card, WordLookup.Target? target = null, string page = "")
    {
        Source.Display(StudyLesson.DisplayLine, target);
        Tip.Visibility = target == null ? Visibility.Visible : Visibility.Collapsed;
        ReturnPhrase.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        ReturnPhrase.Content = selected.Selected!.Kind == "词汇" ? "返回整句" : $"返回{selected.Selected.Kind}";
        Waiting.Visibility = card == null ? Visibility.Visible : Visibility.Collapsed;
        Card.DisplayCard(card, StudyLesson.Line, page, target, target == null ? null : selected);
        NotebookEntry Entry(StudyCard item) => NotebookEntry.Create(item.Selected!, StudyLesson.Line,
            StudyLesson.Translation, item.Sections, pending: false, wordIndex: item == selected ? null : target?.Index);
        Card.Star.Bind(bookmarks, card?.Selected == null ? null : Entry(target == null ? selected : card));
        Card.ParentStar.Bind(bookmarks, target == null ? null : Entry(selected));
    }
}
