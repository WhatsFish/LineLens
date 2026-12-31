using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace LineLens;

public partial class FirstRun : UserControl
{
    private sealed record Scene(string Line, string Translation, string Phrase, string Meaning, string[] Detail,
        string Word, string[] Definition, Dictionary<string, string[]> Words);

    private readonly Scene scene;
    private readonly StudyCard phrase;
    private readonly bool returning;
    private Notebook bookmarks = new(null);
    private CancellationTokenSource? playback;
    internal event Action? Exit, Connect, Local;

    internal FirstRun(bool returning, bool hasModel)
    {
        InitializeComponent();
        this.returning = returning;
        ReturnHome.Visibility = returning ? Visibility.Visible : Visibility.Collapsed;
        LocalFollow.Visibility = hasModel ? Visibility.Collapsed : Visibility.Visible;
        using var stream = typeof(FirstRun).Assembly.GetManifestResourceStream("LineLens.scene.json")!;
        scene = JsonSerializer.Deserialize<Scene>(stream, JsonSerializerOptions.Web)!;
        scene.Words[scene.Word] = scene.Definition;
        phrase = Build(new("短语", scene.Phrase, scene.Meaning), scene.Detail);
        Source.Lookup += Lookup;
        Card.Heading.Lookup += Lookup;
        Card.ParentHeading.Lookup += Lookup;
        Loaded += (_, _) => TrySample.Focus();
    }

    private StudyCard Build(StudyTopic topic, IEnumerable<string> rows) =>
        new(scene.Translation, [topic], topic, rows.Select(row =>
        {
            var parts = row.Split('｜', 2);
            return new StudySection(parts[0], [parts[1]]);
        }).ToArray());

    private void ChooseModel(object sender, RoutedEventArgs e) => Connect?.Invoke();
    private void ChooseLocal(object sender, RoutedEventArgs e) => Local?.Invoke();
    private void GoBack(object sender, RoutedEventArgs e) => Back();
    private void ShowPhrase(object sender, RoutedEventArgs e) => Lookup(null);
    private async void Play(object sender, RoutedEventArgs e) => await PlayAsync(!SystemParameters.ClientAreaAnimation);

    internal async Task PlayAsync(bool reducedMotion)
    {
        Stop();
        Welcome.Visibility = Visibility.Collapsed;
        ReturnHome.Visibility = Visibility.Collapsed;
        Lesson.Visibility = Visibility.Visible;
        Scroll.ScrollToTop();
        Show(reducedMotion ? phrase : null);
        Source.Focus();
        if (reducedMotion) return;
        using var owner = new CancellationTokenSource();
        playback = owner;
        try
        {
            await Task.Delay(1200, owner.Token);
            for (int length = 2; length < scene.Translation.Length; length += 2)
            {
                owner.Token.ThrowIfCancellationRequested();
                Show(new(scene.Translation[..length], [], null, []));
                await Task.Delay(55, owner.Token);
            }
            for (int i = 0; i < phrase.Sections.Count; i++)
            {
                owner.Token.ThrowIfCancellationRequested();
                Show(phrase with { Sections = phrase.Sections.Take(i).ToArray() });
                await Task.Delay(180, owner.Token);
            }
            owner.Token.ThrowIfCancellationRequested();
            Show(phrase);
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested) { }
        finally { if (playback == owner) playback = null; }
    }

    private void Lookup(WordLookup.Target? target)
    {
        Stop();
        if (target == null) Show(phrase);
        else
        {
            var rows = scene.Words[target.Word];
            Show(Build(new("词汇", target.Word, rows[0]), rows.Skip(1)), target);
        }
    }

    private void Show(StudyCard? card, WordLookup.Target? target = null)
    {
        Source.Display(scene.Line.Replace(". ", ".\n"), target);
        Tip.Visibility = target == null ? Visibility.Visible : Visibility.Collapsed;
        ReturnPhrase.Visibility = target == null ? Visibility.Collapsed : Visibility.Visible;
        Waiting.Visibility = card == null ? Visibility.Visible : Visibility.Collapsed;
        Card.DisplayCard(card, scene.Line, "", target, target == null ? null : phrase);
        NotebookEntry Entry(StudyCard item) => NotebookEntry.Create(item.Selected!, scene.Line, scene.Translation,
            item.Sections, pending: false);
        Card.Star.Bind(bookmarks, card?.Selected == null ? null : Entry(target == null ? phrase : card));
        Card.ParentStar.Bind(bookmarks, target == null ? null : Entry(phrase));
    }

    internal void Stop() => playback?.Cancel();

    internal void Back()
    {
        if (Lesson.Visibility != Visibility.Visible) { Exit?.Invoke(); return; }
        Stop();
        bookmarks = new(null);
        Card.Star.Bind(null, null);
        Card.ParentStar.Bind(null, null);
        Lesson.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
        ReturnHome.Visibility = returning ? Visibility.Visible : Visibility.Collapsed;
        TrySample.Focus();
    }
}
