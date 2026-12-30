using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace LineLens;

public partial class NotebookWindow : Window
{
    private readonly Notebook book;
    private readonly MaiMemoSync sync;
    private NotebookEntry? editing;

    internal NotebookWindow(Notebook book, MaiMemoSync sync)
    {
        InitializeComponent();
        this.book = book;
        this.sync = sync;
        Kind.ItemsSource = new[] { "全部", "词汇", "短语", "搭配", "句式", "语境" };
        Kind.SelectedIndex = 0;
        Kind.SelectionChanged += (_, _) => RefreshItems();
        Query.TextChanged += (_, _) => RefreshItems();
        Items.SelectionChanged += (_, _) => ShowDetail();
        book.Changed += RefreshItems;
        sync.Changed += RefreshSync;
        Closed += (_, _) => { book.Changed -= RefreshItems; sync.Changed -= RefreshSync; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (editing == null) Close();
            else FinishEdit();
            e.Handled = true;
        };
        RefreshItems();
        RefreshSync();
    }

    private void ShowMemo(object sender, RoutedEventArgs e) => new MaiMemoWindow(sync) { Owner = this }.ShowDialog();

    private async void RecoverSync(object sender, RoutedEventArgs e)
    {
        if (sync.Busy) return;
        if (sync.Expired) ShowMemo(sender, e);
        else await sync.SyncAsync(false);
    }

    private void ReturnToStudy(object sender, RoutedEventArgs e)
    {
        Hide();
        Owner?.Activate();
    }

    private void RefreshSync()
    {
        bool canRecover = sync.Connected || sync.ReadFailed || sync.Expired;
        Memo.Content = canRecover ? "墨墨背单词" : "连接墨墨";
        Recover.Visibility = canRecover ? Visibility.Visible : Visibility.Collapsed;
        Recover.Content = sync.Expired ? "更新令牌" : "立即同步";
        Recover.IsEnabled = !sync.Busy;
        Feedback.Text = sync.Busy ? "正在同步墨墨…" : sync.Message;
        Items.Items.Refresh();
        if (Items.SelectedItem is NotebookEntry item) ShowMeta(item);
    }

    private void RowLoaded(object sender, RoutedEventArgs e) => SetRowStatus((TextBlock)sender);
    private void RowChanged(object sender, DependencyPropertyChangedEventArgs e) => SetRowStatus((TextBlock)sender);
    private void SetRowStatus(TextBlock label)
    {
        label.Text = label.DataContext is NotebookEntry item ? sync.Status(item) : "";
        label.Visibility = label.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowMeta(NotebookEntry item)
    {
        var status = sync.Status(item);
        Meta.Text = $"{item.Kind} · {item.Created.LocalDateTime:d}" + (status == "" ? "" : $"\n{status}");
    }

    private void RefreshItems()
    {
        if (editing != null) return;
        var selected = (Items.SelectedItem as NotebookEntry)?.Id;
        var results = book.Entries.Where(item => (Kind.SelectedIndex == 0 || Equals(item.Kind, Kind.SelectedItem)) &&
            item.Matches(Query.Text.Trim())).ToArray();
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Count.Text = $"{results.Length} 项";
        Items.ItemsSource = results;
        Items.SelectedItem = results.FirstOrDefault(e => e.Id == selected) ?? results.FirstOrDefault();
        Empty.Text = book.Entries.Count == 0 ? "还没有收藏。精读、查词或查看学习小结时，点 ☆ 保存。" : "没有匹配的收藏。";
        Empty.Visibility = results.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowDetail();
    }

    private void ShowDetail()
    {
        if (editing != null) return;
        Delete.IsEnabled = Items.SelectedItems.Count > 0;
        Delete.Content = Items.SelectedItems.Count > 1 ? $"删除所选 ({Items.SelectedItems.Count})" : "删除所选";
        Detail.Visibility = Items.SelectedItem == null ? Visibility.Collapsed : Visibility.Visible;
        if (Items.SelectedItem is not NotebookEntry item) return;
        ShowMeta(item);
        Preview.Children.Clear();
        void Add(string text, double size = 15, bool bold = false)
        {
            if (text.Length == 0) return;
            var box = StudyMarkup.Text(text, size);
            box.Margin = new Thickness(-2, 0, 7, 7);
            box.Foreground = Foreground;
            if (bold) box.FontWeight = FontWeights.SemiBold;
            Preview.Children.Add(box);
        }
        var heading = new DockPanel();
        if (item.Eligible)
        {
            var voices = new Pronunciation { VerticalAlignment = VerticalAlignment.Top };
            voices.Display(item.Expression, item.Kind == "词汇");
            DockPanel.SetDock(voices, Dock.Right);
            heading.Children.Add(voices);
        }
        var expression = StudyMarkup.Text(item.Expression, 22);
        expression.FontWeight = FontWeights.SemiBold;
        expression.Foreground = Foreground;
        heading.Children.Add(expression);
        Preview.Children.Add(heading);
        Add(item.Meaning, 17, true);
        Add(item.Sentence, 16);
        Add(item.Translation);
        if (item.Note.Length > 0) { Add("我的笔记", 14, true); Add(item.Note); }
        if (item.Pending) Add("已保存当时的内容，详解尚未完成。", 13);
        foreach (var section in item.Sections)
        {
            Add(section.Title, 14, true);
            Add(string.Join('\n', section.Rows));
        }
        Scroll.ScrollToTop();
    }

    private async void EditItem(object sender, RoutedEventArgs e)
    {
        if (editing != null)
        {
            var updated = editing with { Expression = Expression.Text.Trim(), Meaning = Meaning.Text.Trim(),
                Sentence = Sentence.Text.Trim(), Translation = Translation.Text.Trim(), Note = Note.Text,
                WordIndex = editing.Sentence == Sentence.Text.Trim() ? editing.WordIndex : null };
            if (!book.Entries.Any(item => item.Id == updated.Id)) { Feedback.Text = "这条收藏已被删除。"; FinishEdit(); return; }
            await Perform(async () => { await book.SaveAsync(updated); FinishEdit(); Feedback.Text = "已保存。"; });
            return;
        }
        if (Items.SelectedItem is not NotebookEntry item) return;
        editing = item;
        Expression.Text = item.Expression;
        Meaning.Text = item.Meaning;
        Sentence.Text = item.Sentence;
        Translation.Text = item.Translation;
        Note.Text = item.Note;
        Edit.Content = "保存";
        Cancel.Visibility = Editor.Visibility = Visibility.Visible;
        Preview.Visibility = Visibility.Collapsed;
        Items.IsEnabled = Query.IsEnabled = Kind.IsEnabled = Delete.IsEnabled = Files.IsEnabled = false;
        Scroll.ScrollToTop();
    }

    private void CancelEdit(object sender, RoutedEventArgs e) => FinishEdit();
    private void FinishEdit()
    {
        editing = null;
        Edit.Content = "编辑";
        Cancel.Visibility = Editor.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
        Items.IsEnabled = Query.IsEnabled = Kind.IsEnabled = Files.IsEnabled = true;
        RefreshItems();
    }

    private void SelectAll(object sender, RoutedEventArgs e)
    {
        if (editing == null) Items.SelectAll();
    }

    private async void DeleteSelected(object sender, RoutedEventArgs e)
    {
        var ids = Items.SelectedItems.Cast<NotebookEntry>().Select(item => item.Id).ToHashSet();
        if (ids.Count > 0 && MessageBox.Show(this, $"删除所选的 {ids.Count} 条收藏及笔记？", "单词本",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
            await Perform(() => book.RemoveAsync(ids));
    }

    private void ShowFiles(object sender, RoutedEventArgs e)
    {
        Files.ContextMenu.PlacementTarget = Files;
        Files.ContextMenu.IsOpen = true;
    }

    private async void Export(object sender, RoutedEventArgs e)
    {
        string format = (string)((MenuItem)sender).Tag;
        var entries = format == "json" ? book.Entries.ToArray() :
            (Items.SelectedItems.Count > 1 ? Items.SelectedItems : Items.Items).Cast<NotebookEntry>().ToArray();
        if (entries.Length == 0) { Feedback.Text = "没有可导出的收藏。"; return; }
        var dialog = new SaveFileDialog { FileName = $"LineLens-Notebook.{format}", Filter = $"{format}|*.{format}" };
        if (dialog.ShowDialog(this) != true) return;
        await Perform(async () =>
        {
            string content = await Task.Run(() => format switch
            {
                "txt" => NotebookExchange.Anki(entries), "csv" => NotebookExchange.Csv(entries),
                _ => NotebookExchange.Backup(entries)
            });
            string temp = dialog.FileName + "." + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllTextAsync(temp, content);
                File.Move(temp, dialog.FileName, true);
            }
            finally { File.Delete(temp); }
            Feedback.Text = $"已导出 {entries.Length} 条收藏。";
        });
    }

    private async void Restore(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "LineLens 备份|*.json" };
        if (dialog.ShowDialog(this) != true) return;
        await Perform(async () =>
        {
            int count = await book.RestoreAsync(await File.ReadAllTextAsync(dialog.FileName));
            Feedback.Text = $"已合并 {count} 条新收藏，保留已有内容。";
        });
    }

    private async Task Perform(Func<Task> operation)
    {
        IsEnabled = false;
        try { await operation(); }
        catch (Exception ex) when (ex is StudyException or IOException or UnauthorizedAccessException)
        { Feedback.Text = ex is StudyException ? ex.Message : "文件读写失败，请检查路径和权限。"; }
        finally { IsEnabled = true; }
    }
}
