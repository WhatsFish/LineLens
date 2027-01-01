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
    private bool selecting;
    internal bool Dark { get; private set; }

    internal void ApplyTheme(bool dark)
    {
        Dark = dark;
        MaiMemoSettings.ApplyTheme(Resources, dark);
        foreach (var dialog in OwnedWindows.OfType<MaiMemoWindow>()) dialog.ApplyTheme(dark);
        if (Items.SelectedItem != null) ShowDetail();
    }

    internal NotebookWindow(Notebook book, MaiMemoSync sync)
    {
        InitializeComponent();
        ApplyTheme(false);
        this.book = book;
        this.sync = sync;
        Kind.ItemsSource = new[] { "全部", "词汇", "短语", "搭配", "句式", "语境" };
        Kind.SelectedIndex = 0;
        Kind.SelectionChanged += (_, _) => { Items.UnselectAll(); RefreshItems(); };
        Query.TextChanged += (_, _) => { Items.UnselectAll(); RefreshItems(); };
        Items.SelectionChanged += (_, _) => ShowDetail();
        book.Changed += RefreshItems;
        sync.Changed += RefreshSync;
        Closed += (_, _) => { book.Changed -= RefreshItems; sync.Changed -= RefreshSync; };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            if (editing != null) FinishEdit();
            else if (selecting) ToggleSelection(this, e);
            else if (Items.SelectedItem != null) BackToList(this, e);
            else Close();
            e.Handled = true;
        };
        RefreshItems();
        RefreshSync();
    }

    private void ShowMemo(object sender, RoutedEventArgs e) => new MaiMemoWindow(sync) { Owner = this }.ShowDialog();

    private async void RecoverSync(object sender, RoutedEventArgs e)
    {
        if (sync.Busy) return;
        await sync.CheckAccessAsync(interactive: true);
    }

    private void BackToList(object sender, RoutedEventArgs e)
    {
        Items.UnselectAll();
        Items.Focus();
    }

    private void ClearQuery(object sender, RoutedEventArgs e) => Query.Clear();

    private void ToggleSelection(object sender, RoutedEventArgs e)
    {
        selecting = !selecting;
        Items.UnselectAll();
        Items.SelectionMode = selecting ? SelectionMode.Multiple : SelectionMode.Single;
        Select.Content = selecting ? "完成" : "选择";
        Bulk.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
        ShowDetail();
        RefreshSync();
    }

    private void RefreshSync()
    {
        bool canRecover = sync.Connected || sync.ReadFailed || sync.Expired;
        Memo.Content = sync.Expired ? "更新墨墨令牌" : canRecover ? "墨墨背单词" : "连接墨墨";
        Paused.Visibility = Recover.Visibility = !selecting && sync.ReadFailed ? Visibility.Visible : Visibility.Collapsed;
        Recover.IsEnabled = !sync.Busy;
        Feedback.Text = selecting || sync.ReadFailed ? "" : sync.Verifying ? "正在验证令牌…" : sync.Busy ? "正在同步墨墨…" :
            sync.Message.Length > 0 ? sync.Message : !canRecover && book.Entries.Count > 0 ?
            "连接墨墨，将收藏的生词加入学习计划。" : $"已收藏 {book.Entries.Count} 项";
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
        var selected = Items.SelectedItems.Cast<NotebookEntry>().Select(entry => entry.Id).ToHashSet();
        var results = book.Entries.Where(item => (Kind.SelectedIndex == 0 || Equals(item.Kind, Kind.SelectedItem)) &&
            item.Matches(Query.Text.Trim())).ToArray();
        Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Clear.Visibility = Query.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Select.IsEnabled = selecting || results.Length > 0;
        Count.Text = $"{results.Length} 项";
        Items.ItemsSource = results;
        foreach (var item in results.Where(e => selected.Contains(e.Id)))
        {
            if (selecting) Items.SelectedItems.Add(item);
            else Items.SelectedItem = item;
        }
        Empty.Text = book.Entries.Count == 0 ? "还没有收藏\n点台词中的单词，再点释义旁的 ☆，就能把它和原句一起保存在这里。" : "没有匹配的收藏\n换个关键词或类型试试。";
        Empty.Visibility = results.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowDetail();
    }

    private void ShowDetail()
    {
        if (editing != null) return;
        Delete.IsEnabled = Items.SelectedItems.Count > 0;
        Delete.Content = $"删除 {Items.SelectedItems.Count}";
        ListPage.Visibility = selecting || Items.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = ListPage.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        DetailFeedback.Text = "";
        if (selecting || Items.SelectedItem is not NotebookEntry item) return;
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
            await Perform(async () => { await book.SaveAsync(updated); FinishEdit(); DetailFeedback.Text = "已保存。"; });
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
        Back.IsEnabled = false;
        Scroll.ScrollToTop();
    }

    private void CancelEdit(object sender, RoutedEventArgs e) => FinishEdit();
    private void FinishEdit()
    {
        editing = null;
        Edit.Content = "编辑";
        Cancel.Visibility = Editor.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
        Back.IsEnabled = true;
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
            await Perform(async () => { await book.RemoveAsync(ids); ToggleSelection(sender, e); });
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
            (selecting ? Items.SelectedItems : Items.Items).Cast<NotebookEntry>().ToArray();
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
        { (editing == null ? Feedback : DetailFeedback).Text = ex is StudyException ? ex.Message : "文件读写失败，请检查路径和权限。"; }
        finally { IsEnabled = true; }
    }
}
