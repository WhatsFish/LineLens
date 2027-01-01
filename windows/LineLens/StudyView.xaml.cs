using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LineLens;

public partial class StudyView : UserControl
{
    private StudyCard? card;
    private string page = "";
    private bool Dark => panelBody != null;
    internal bool DarkTheme { get; set; }
    private StackPanel? panelBody;
    internal ScrollViewer? DetailScroll { get; private set; }
    private Brush Accent => (Brush)FindResource(Dark ? "Mint" : "Accent");
    internal event Action<StudyTopic>? Chosen;
    internal event Action<string>? PageChanged;

    public StudyView() => InitializeComponent();

    // The home already owns a page scroller. Only the compact window needs
    // a separate detail viewport and a fallback for very short work areas.
    internal void UsePanelLayout()
    {
        var action = (Style)FindResource("HeadingAction");
        foreach (var (heading, voice, star) in new[] { (Heading, PhraseVoice, Star), (ParentHeading, ParentVoice, ParentStar) })
        {
            heading.Margin = new Thickness(-2, 2, 0, 0);
            voice.Resources[typeof(Button)] = action;
            voice.Margin = new Thickness(6, 0, 0, 0);
            star.Style = action;
            star.Margin = new Thickness(6, 0, 0, 0);
        }
        SourceLine.Visibility = Visibility.Visible;
        Layout.Children.Remove(Sections);
        panelBody = new StackPanel { Children = { Sections } };
        DetailScroll = new ScrollViewer
        {
            Content = panelBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        };
        Grid.SetRow(DetailScroll, 1);
        Layout.Children.Add(DetailScroll);
    }

    internal void PinOverview(bool pin)
    {
        if (panelBody == null || pin == Layout.Children.Contains(Overview)) return;
        if (pin)
        {
            panelBody.Children.Remove(Overview);
            Layout.Children.Insert(0, Overview);
        }
        else
        {
            Layout.Children.Remove(Overview);
            panelBody.Children.Insert(0, Overview);
        }
    }

    private Brush Badge(string kind) => (kind, Dark || DarkTheme) switch
    {
        ("词汇", _) => Accent,
        ("搭配", true) => Brushes.Plum,
        ("搭配", false) => Brushes.DarkSlateBlue,
        ("句式", true) => Dark ? (Brush)FindResource("Amber") : Brushes.PeachPuff,
        ("句式", false) => Brushes.SaddleBrown,
        (_, true) => Dark ? (Brush)FindResource("Cyan") : Brushes.SkyBlue,
        _ => Brushes.Teal
    };

    private void SelectStyle(Button button, bool selected)
    {
        button.Foreground = selected ? Accent : Foreground;
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        button.Background = selected
            ? new SolidColorBrush(((SolidColorBrush)Accent).Color) { Opacity = Dark ? .16 : .13 }
            : Dark || DarkTheme ? new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)) : Brushes.WhiteSmoke;
        AutomationProperties.SetItemStatus(button, selected ? "已选中" : "");
    }

    private Button Choice(StudyTopic topic)
    {
        var row = new DockPanel();
        var color = Badge(topic.Kind);
        row.Children.Add(new Border
        {
            Background = new SolidColorBrush(((SolidColorBrush)color).Color) { Opacity = .13 },
            CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 1, 4, 1),
            Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = topic.Kind, Foreground = color, FontSize = 11 }
        });
        row.Children.Add(new TextBlock
        {
            Text = topic.Label, TextWrapping = TextWrapping.Wrap, MaxHeight = 36, LineHeight = 18,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        });
        var button = new Button
        {
            Tag = topic, Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(3, 2, 3, 2), Padding = new Thickness(7, 4, 7, 4), FontSize = 13,
            ToolTip = $"{topic.Kind} · {topic.Expression} · {(topic.Meaning.Length == 0 ? "点选后查词" : topic.Meaning)}"
        };
        AutomationProperties.SetName(button, $"{topic.Kind} {topic.Label}");
        button.Click += (_, _) => Chosen?.Invoke(topic);
        return button;
    }

    internal void Display(StudySession? session, string line, string selectedPage)
    {
        DisplayCard(session?.Card, line, selectedPage, session?.Selection, session?.DisplayParent, session?.Local == true);
        PronunciationRow.HorizontalAlignment = session?.Local == true ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        OfflineHint.Visibility = session is { Local: true, Selection: null, Card.Translation.Length: 0 }
            ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void DisplayCard(StudyCard? next, string line, string selectedPage, WordLookup.Target? selection, StudyCard? parentCard,
        bool local = false)
    {
        bool reset = card?.Selected?.Expression != next?.Selected?.Expression || page != selectedPage;
        card = next;
        page = selectedPage;
        Visibility = card == null ? Visibility.Collapsed : Visibility.Visible;
        if (reset || card == null) DetailScroll?.ScrollToTop();
        Translation.Text = card?.Translation ?? "";
        bool formatted = StudyMarkup.HasMarkup(Translation.Text);
        Translation.Visibility = Translation.Text.Length == 0 || formatted ? Visibility.Collapsed : Visibility.Visible;
        FormattedTranslation.Visibility = formatted ? Visibility.Visible : Visibility.Collapsed;
        if (formatted)
        {
            var block = StudyMarkup.Text(Translation.Text, 17);
            block.Foreground = Foreground;
            block.FontWeight = FontWeights.SemiBold;
            FormattedTranslation.Content = block;
        }
        else FormattedTranslation.Content = null;
        var topics = card?.Topics is { Count: > 1 } choices ? choices : [];
        if (!Choices.Children.Cast<Button>().Select(b => b.Tag).SequenceEqual(topics))
        {
            Choices.Children.Clear();
            foreach (var topic in topics) Choices.Children.Add(Choice(topic));
        }
        Choices.Visibility = topics.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (Button button in Choices.Children)
            SelectStyle(button, ((StudyTopic)button.Tag).Expression == (parentCard ?? card)?.Selected?.Expression);
        var current = card?.Selected;
        if (Dark) SourceLine.Display(line, selection);
        var parent = parentCard?.Selected;
        ParentRow.Visibility = parent?.Kind is "短语" or "搭配" or "句式" ? Visibility.Visible : Visibility.Collapsed;
        ParentRow.BorderThickness = new Thickness(0, 0, 0, local ? 0 : 1);
        ParentHeading.Display(parent == null || local ? "" : line, local ? null : selection, parent);
        ParentVoice.Display(!local && parent?.Kind is ("短语" or "搭配") ? parent.Label : "");
        PhraseVoice.Display(current?.Kind is "短语" or "搭配" ? current.Label : "");
        WordVoices.Display(current?.Kind == "词汇" ? current.Label : "", word: true);
        Heading.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        Heading.Display(current == null ? "" : line, null, current);
        Form.Text = string.Join("  ", card?.Sections.FirstOrDefault(s => s.Title == "音标与词性")?.Rows ?? []);
        Form.Visibility = Form.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var sections = card?.Sections.Where(s => s.Title != "音标与词性").ToArray() ?? [];
        string[] pages = current?.Kind == "词汇" ? new[] { "释义与用法", "词形与词源", "辨析与例句" }
            .Where(p => sections.Any(s => s.Page == p)).ToArray() : [];
        string? active = pages.Contains(page) ? page : pages.FirstOrDefault();
        Pages.Visibility = pages.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (!Pages.Children.Cast<Button>().Select(b => b.Content).SequenceEqual(pages))
        {
            Pages.Children.Clear();
            foreach (string name in pages)
            {
                var tab = new Button { Content = name, FontSize = 13, Padding = new Thickness(2, 4, 2, 4),
                    Margin = new Thickness(2, 0, 2, 0) };
                tab.Click += (_, _) => PageChanged?.Invoke(name);
                Pages.Children.Add(tab);
            }
        }
        foreach (Button tab in Pages.Children) SelectStyle(tab, Equals(tab.Content, active));
        Sections.Children.Clear();
        if (card?.Plain.Length > 0) AddRow(card.Plain);
        foreach (var section in sections.Where(s => active == null || s.Page == active).OrderBy(s => s.Title != "一句话记住"))
        {
            Sections.Children.Add(new TextBlock { Text = section.Title, FontWeight = FontWeights.SemiBold,
                Foreground = Accent, Margin = new Thickness(0, 10, 0, 3) });
            foreach (var row in section.Rows) AddRow(row);
        }
    }

    private void AddRow(string text)
    {
        if (StudyMarkup.HasMarkup(text))
        {
            var formatted = StudyMarkup.Text(text);
            formatted.Foreground = Foreground;
            Sections.Children.Add(formatted);
            return;
        }
        var line = new TextBox
        {
            Text = text, Style = (Style)FindResource("Selectable"), TextWrapping = TextWrapping.Wrap,
            FontSize = 15, Margin = new Thickness(-2, 0, 0, 2)
        };
        TextBlock.SetLineHeight(line, 23);
        Sections.Children.Add(line);
    }
}
