using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LineLens;

public partial class MainWindow
{
    internal ReadingWindow? Reading { get; private set; }
    private StudySession? studySession;
    private string selectedPage = "";
    private Caption? historySelection;

    private void UpdateStandby()
    {
        if (quitting || standbyHidden || !IsVisible || WindowState != WindowState.Minimized ||
            Reading != null || FollowPanel != null || foreground == null)
        {
            Standby?.Hide();
            return;
        }
        if (Standby == null)
        {
            Standby = new StandbyWindow();
            Standby.Home.Click += (_, _) => RestoreWindow();
            Standby.Study.Click += (_, _) => OnShortcut(foreground);
            Standby.Follow.Click += (_, _) => OnFollowShortcut(foreground());
            Standby.Dismiss.Click += (_, _) => { standbyHidden = true; Standby.Hide(); };
            Standby.Closed += (_, _) => { Standby = null; standbyHidden = true; };
        }
        bool ready = StudyKey.Visibility == Visibility.Visible && FollowKey.Visibility == Visibility.Visible;
        Standby.Home.Content = ready ? "●  就绪" : "●  改键";
        Standby.Home.ToolTip = ready ? "打开 LineLens" : "返回主页更改视频快捷键";
        Standby.Study.Content = StudyKey.Visibility == Visibility.Visible ? $"精读  {ShortcutLabel.Text}" : "精读";
        Standby.Follow.Content = FollowKey.Visibility == Visibility.Visible ? $"跟看  {FollowHint.Text}" : "跟看";
        Standby.Show();
    }

    private NotebookEntry? Entry(bool pending)
    {
        if (studySession?.Card is not { Selected: { Meaning.Length: > 0 } selected } card) return null;
        return NotebookEntry.Create(selected, Result.Text.Trim(), card.Translation, card.Sections, pending);
    }

    private async void CompleteBookmark(NotebookEntry detail)
    {
        try { await Book.CompleteAsync(detail); }
        catch (StudyException ex) { ShowError(ex.Message); }
    }

    private void PresentReading(VideoWindow target)
    {
        var origin = Standby is { IsVisible: true } bar ? new Point(bar.Left, bar.Top) : (Point?)null;
        Standby?.Hide();
        Topmost = false;
        if (IsVisible) WindowState = WindowState.Minimized;
        if (Reading == null)
        {
            var card = new ReadingWindow(target, FollowPanel);
            Reading = card;
            if (origin is { } position)
                card.SourceInitialized += (_, _) => { card.Left = position.X; card.Top = position.Y; };
            BindCard(card.Explanation);
            card.PreviewKeyDown += HandleKey;
            card.Full.Click += (_, _) => RestoreWindow();
            card.Dismiss.Click += Dismiss;
            card.Cancel.Click += Cancel;
            card.Copy.Click += Copy;
            card.Lookup.Click += (_, _) => Dispatcher.InvokeAsync(() =>
            {
                if (Reading == card && Lookup.IsEnabled) OpenWords();
            });
            card.Back.Click += (_, _) => RestoreSentence();
            card.Retry.Click += RetryStudy;
            card.Previous.Click += ChoosePrevious;
            card.Closed += (_, _) =>
            {
                if (Reading != card) return;
                Reading = null;
                ReturnToVideo();
            };
            card.Show();
        }
        else if (Reading.Previous.ContextMenu is { IsOpen: true } menu) menu.IsOpen = false;
        Reading.Activate();
    }

    private void BindCard(StudyView view)
    {
        view.Chosen += async topic =>
        {
            if (studySession?.Card is not { } card || !card.Topics.Contains(topic)) return;
            if (topic.Expression == card.Selected?.Expression)
            {
                if (studySession.Retry && operation == null) await RunAsync(null, true, studySession.Request);
                return;
            }
            await RunAsync(null, true, new(Topic: topic));
        };
        view.PageChanged += page =>
        {
            selectedPage = page;
            DisplayCard();
        };
    }

    private void CloseReading()
    {
        var card = Reading;
        Reading = null;
        card?.Close();
    }

    private void RefreshReading() =>
        Reading?.Update(Result.Text, Status.Text, Status.Foreground == Brushes.Firebrick, operation != null,
            Lookup.IsEnabled, CopyNotes.IsEnabled, studySession?.CanRestore == true,
            historySelection != null && !string.IsNullOrEmpty(historyContext), studySession?.Request.Word.Length > 0);

    private void StudyPrevious(object sender, RoutedEventArgs e)
    {
        if (historySelection != null && Follow.History.Preceding(historySelection).LastOrDefault() is { } caption)
            StudyCaption(caption, inEditor: true);
    }

    private void ChoosePrevious(object sender, RoutedEventArgs e)
    {
        if (historySelection == null) return;
        var anchor = (Button)sender;
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = PlacementMode.Bottom };
        foreach (var caption in Follow.History.Preceding(historySelection).Reverse())
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = caption.Text, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis },
                ToolTip = caption.Text
            };
            item.Click += (_, _) => StudyCaption(caption, inEditor: anchor == Previous);
            menu.Items.Add(item);
        }
        anchor.ContextMenu = menu;
        menu.Closed += (_, _) => anchor.ContextMenu = null;
        menu.IsOpen = true;
    }

    private void GoBack(object sender, RoutedEventArgs e) => RestoreSentence();

    private void RestoreSentence()
    {
        if (studySession?.CanRestore != true) return;
        CancelOperation();
        studySession.Restore();
        selectedPage = "";
        DisplayCard();
        Notice("已返回整句", showOnHome: false);
    }

    private void DisplayCard()
    {
        var card = studySession?.Card;
        bool opening = card != null && Answer.Visibility != Visibility.Visible;
        Answer.Display(card, selectedPage);
        var entry = Entry(operation != null || studySession?.Retry == true);
        Answer.Star.Bind(Book, entry);
        Reading?.Explanation.Star.Bind(Book, entry);
        if (opening) Page.ScrollToTop();
        Reading?.Explanation.Display(card, selectedPage);
        Reading?.ShowAnswer(card != null);
        notes = operation == null && studySession?.Retry == false && card != null ? card.Notes(Result.Text.Trim()) : "";
        UpdateActions();
        RefreshReading();
    }
}
