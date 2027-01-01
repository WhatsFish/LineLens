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
    private string parentPage = "";
    private Caption? historySelection;
    private CaptionStill? readingStill;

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
            Standby.Home.Click += (_, _) =>
            {
                RestoreWindow();
                if (returnToNotebook) OpenNotebook();
            };
            Standby.Expand.Click += (_, _) =>
            {
                RestoreWindow();
                notebookWindow?.Hide();
                returnToNotebook = false;
                if (Preview != null) CloseLesson();
                else if (Tour != null) CloseTour();
                else if (Configuring)
                {
                    BackFromSettings(this, new RoutedEventArgs());
                    return;
                }
                if (!Configuring && !Follow.UseSystemOcr && Follow.ManualBox == null) _ = CaptionOcr.PrepareAsync();
                Page.ScrollToTop();
            };
            Standby.Study.Click += (_, _) => OnShortcut(foreground);
            Standby.Follow.Click += (_, _) => OnFollowShortcut(Follow.Live ? null : foreground());
            Standby.Mask.Click += (_, _) => OnMaskShortcut();
            Standby.MaskOptions.Click += MaskOptions;
            Standby.Dismiss.Click += (_, _) => { standbyHidden = true; Standby.Hide(); };
            Standby.Closed += (_, _) => { Standby = null; standbyHidden = true; };
        }
        bool ready = StudyKey.Visibility == Visibility.Visible && FollowKey.Visibility == Visibility.Visible &&
            MaskError.Visibility != Visibility.Visible;
        Standby.HomeLabel.Text = Tour != null ? "入门" : Configuring ? "设置" : ready ? "就绪" : "改键";
        Standby.Study.IsEnabled = Standby.Follow.IsEnabled = !Configuring;
        Standby.Indicator.Fill = (Brush)Standby.FindResource(ready ? "Mint" : "Amber");
        Standby.Home.ToolTip = returnToNotebook ? "恢复单词本" : Tour != null ? "恢复入门体验" :
            Configuring ? "恢复设置" : ready ? "恢复 LineLens" : "返回主页更改视频快捷键";
        var action = LocalMode ? "查词" : "精读";
        Standby.Study.Content = StudyKey.Visibility == Visibility.Visible ? $"{action}  {ShortcutLabel.Text}" : action;
        Standby.Follow.Content = FollowKey.Visibility == Visibility.Visible ? $"跟看  {FollowHint.Text}" : "跟看";
        Standby.Mask.IsEnabled = !Configuring || Follow.MaskTarget != null;
        Standby.MaskOptions.IsEnabled = !Configuring;
        Standby.Mask.Content = "遮中文" +
            (MaskHint.Text.Length == 0 ? "" : $"  {MaskHint.Text}");
        Standby.Mask.ToolTip = Follow.MaskTarget == null ? "开启中文字幕遮挡" : $"关闭{Follow.MaskLabel}";
        Standby.Mask.SetResourceReference(ForegroundProperty, Follow.MaskTarget == null ? "Ink" : "Mint");
        Standby.MaskOptions.SetResourceReference(ForegroundProperty, Follow.MaskTarget == null ? "Secondary" : "Mint");
        Standby.Show();
    }

    private void ShowTargetError(string message)
    {
        if (Standby is { IsVisible: true } bar)
        {
            bar.ShowNotice(message);
            return;
        }
        RestoreWindow();
        ShowError(message);
    }

    private NotebookEntry? Entry(bool pending) => Entry(studySession?.Card, pending, studySession?.Request.WordIndex);

    private NotebookEntry? Entry(StudyCard? card, bool pending, int? wordIndex = null)
    {
        if (card?.Selected is not { Meaning.Length: > 0 } selected) return null;
        return NotebookEntry.Create(selected, Result.Text.Trim(), card.Translation, card.Sections, pending, wordIndex);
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
            BindPermission(card.Permission);
            card.PreviewKeyDown += HandleKey;
            card.Full.Click += (_, _) => RestoreWindow();
            card.OpenBook.Click += (_, _) => { RestoreWindow(); OpenNotebook(); };
            card.CopyLocal.Click += Copy;
            card.Paste.Click += (_, _) =>
            {
                RestoreWindow();
                Result.Focus();
                Result.Paste();
                if (string.IsNullOrWhiteSpace(Result.Text)) ShowError("未能粘贴文字，请在输入框中粘贴英文台词。");
            };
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
        view.SourceLine.Lookup += LookupWord;
        view.Heading.Lookup += LookupWord;
        view.ParentHeading.Lookup += LookupWord;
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

    private async void LookupWord(WordLookup.Target target)
    {
        if (studySession?.Selection == target && !studySession.Retry) return;
        if (!WordLookup.Tokens(Result.Text.Trim()).Contains(target))
        {
            ShowError("原句已变化，请重新选择单词。");
            return;
        }
        await RunAsync(null, true, new(target.Word, WordIndex: target.Index));
    }

    private void EditSource(object sender, RoutedEventArgs e)
    {
        CancelOperation();
        ClearAnswer();
        Notice("");
        Result.Focus();
        Result.CaretIndex = Result.Text.Length;
    }

    private void CloseReading()
    {
        var card = Reading;
        Reading = null;
        card?.Close();
    }

    private void RefreshReading() =>
        Reading?.Update(Result.Text, Status.Text, Status.Foreground == FindResource("Warning"), operation != null,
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
        selectedPage = parentPage;
        DisplayCard();
        Notice(studySession.Local ? "" : studySession.Retry ? "已返回未完成的讲解，可重试。" : "已返回原讲解", showOnHome: studySession.Retry);
    }

    private void DisplayCard()
    {
        var card = studySession?.Card;
        bool opening = card != null && Answer.Visibility != Visibility.Visible;
        string line = Result.Text.Trim();
        bool preview = card != null || studySession?.Selection != null && operation != null;
        SourcePreview.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        Result.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        if (preview) SourceLine.Display(studySession?.Example == true ? StudyLesson.DisplayLine : line, studySession?.Selection);
        Answer.Display(studySession, line, selectedPage);
        var entry = Entry(operation != null || studySession?.Retry == true);
        var parent = Entry(studySession?.DisplayParent, studySession?.ParentPending == true);
        CaptionStill? Picture() => Follow.SaveStills && Result.Text.Trim() == line ? readingStill : null;
        Answer.Star.Bind(Book, entry, Picture);
        Answer.ParentStar.Bind(Book, parent, Picture);
        Reading?.Explanation.Star.Bind(Book, entry, Picture);
        Reading?.Explanation.ParentStar.Bind(Book, parent, Picture);
        if (opening) Page.ScrollToTop();
        if (Reading != null) Reading.Local = studySession?.Local == true;
        Reading?.Explanation.Display(studySession, line, selectedPage);
        Reading?.ShowAnswer(card != null);
        Back.Content = studySession?.Parent?.Selected?.Kind is "短语" or "搭配" or "句式" ? $"返回{studySession.Parent.Selected.Kind}" : "返回整句";
        if (Reading != null) Reading.Back.Content = Back.Content;
        notes = operation == null && studySession?.Retry == false && card != null &&
            !(studySession.Local && card.Selected == null && card.Translation.Length == 0) ? card.Notes(line) : "";
        UpdateActions();
        RefreshReading();
    }
}
