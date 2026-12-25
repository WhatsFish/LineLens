using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LineLens;

public partial class MainWindow
{
    internal ReadingWindow? Reading { get; private set; }
    private string sentenceAnswer = "";
    private string activeWord = "";
    private Caption? historySelection;

    private void PresentReading(VideoWindow target)
    {
        Topmost = false;
        if (IsVisible) WindowState = WindowState.Minimized;
        if (Reading == null)
        {
            var card = new ReadingWindow(target, FollowPanel);
            Reading = card;
            card.PreviewKeyDown += HandleKey;
            card.Full.Click += (_, _) => RestoreWindow();
            card.Dismiss.Click += Dismiss;
            card.Cancel.Click += Cancel;
            card.Copy.Click += Copy;
            card.Lookup.Click += ChooseWord;
            card.Back.Click += (_, _) => RestoreSentence();
            card.Retry.Click += async (_, _) => await RunAsync(null, study: true, focus: activeWord);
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

    private void CloseReading()
    {
        var card = Reading;
        Reading = null;
        card?.Close();
    }

    private void RefreshReading() =>
        Reading?.Update(Result.Text, Status.Text, Status.Foreground == Brushes.Firebrick, operation != null,
            Lookup.IsEnabled, CopyNotes.IsEnabled, activeWord.Length > 0 && sentenceAnswer.Length > 0,
            historySelection != null && !string.IsNullOrEmpty(historyContext), activeWord.Length > 0);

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
        if (sentenceAnswer.Length == 0) return;
        var answer = sentenceAnswer;
        CancelOperation();
        ClearAnswer();
        CompleteAnswer(answer, word: false);
        Notice("已返回整句 · 未重新发送", showOnHome: false);
    }

    private void CompleteAnswer(string answer, bool word)
    {
        if (!word) sentenceAnswer = answer;
        DisplayAnswer(answer, word);
        notes = $"{Result.Text.Trim()}\n\n{answer}";
        UpdateActions();
    }
}
