using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LineLens;

public sealed class BookmarkButton : Button
{
    private Notebook? book;
    private NotebookEntry? entry;
    private Func<CaptionStill?>? picture;

    public BookmarkButton()
    {
        SetResourceReference(StyleProperty, typeof(Button));
        Content = "☆";
        FontSize = 20;
        Padding = new Thickness(3, 0, 3, 0);
        Background = Brushes.Transparent;
        Loaded += (_, _) =>
        {
            if (book != null)
            {
                book.Changed -= Refresh;
                book.Changed += Refresh;
            }
            Refresh();
        };
        Unloaded += (_, _) => { if (book != null) book.Changed -= Refresh; };
        Click += Toggle;
    }

    internal void Bind(Notebook? source, NotebookEntry? item, Func<CaptionStill?>? picture = null)
    {
        if (book != source && IsLoaded)
        {
            if (book != null) book.Changed -= Refresh;
            if (source != null) source.Changed += Refresh;
        }
        book = source;
        entry = item;
        this.picture = picture;
        Refresh();
    }

    private void Refresh()
    {
        Visibility = book == null || entry == null ? Visibility.Collapsed : Visibility.Visible;
        if (entry == null || book == null) return;
        bool saved = book.Find(entry) != null;
        Content = saved ? "★" : "☆";
        if (saved) Foreground = Brushes.DarkOrange;
        else ClearValue(ForegroundProperty);
        ToolTip = saved ? "取消收藏" : $"加入单词本 · {entry.Expression}";
        AutomationProperties.SetName(this, (string)ToolTip);
    }

    private async void Toggle(object sender, RoutedEventArgs e)
    {
        if (book == null || entry == null || !IsEnabled) return;
        var item = entry;
        var store = book;
        IsEnabled = false;
        try
        {
            var saved = store.Find(item);
            if (saved == null) await store.SaveAsync(item, picture?.Invoke());
            else if (saved.Note.Length == 0 || MessageBox.Show(Window.GetWindow(this), "取消收藏也会删除个人笔记。确定删除？",
                "单词本", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes)
                await store.RemoveAsync(new HashSet<Guid> { saved.Id });
        }
        catch (StudyException ex) { MessageBox.Show(ex.Message, "单词本", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { IsEnabled = true; }
    }
}
