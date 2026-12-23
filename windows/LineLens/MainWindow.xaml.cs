using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineLens;

public partial class MainWindow : Window
{
    private VideoWindow? selected;
    private SampleWindow? sample;

    [STAThread]
    public static void Main() => new Application().Run(new MainWindow());

    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => sample?.Close();
    }

    private void ChooseSource(object sender, RoutedEventArgs e)
    {
        try
        {
            var menu = new ContextMenu { PlacementTarget = SourceButton, Placement = PlacementMode.Bottom };
            foreach (var window in VideoWindow.Available())
            {
                var label = new TextBlock { Text = window.ToString(), MaxWidth = 520, TextTrimming = TextTrimming.CharacterEllipsis };
                var item = new MenuItem { Header = label, ToolTip = window.ToString() };
                item.Click += (_, _) => Select(window);
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0)
                menu.Items.Add(new MenuItem { Header = "请先打开或还原视频窗口。", IsEnabled = false });
            menu.IsOpen = true;
        }
        catch (Win32Exception ex)
        {
            ShowError($"无法列出窗口：{ex.Message}");
        }
    }

    private void ShowSample(object sender, RoutedEventArgs e)
    {
        if (sample == null)
        {
            sample = new SampleWindow
            {
                Left = Math.Max(SystemParameters.WorkArea.Left, Left - 732),
                Top = Top
            };
            sample.Closed += (_, _) => sample = null;
            sample.Show();
        }
        sample.WindowState = WindowState.Normal;
        var target = VideoWindow.Describe(new WindowInteropHelper(sample).Handle);
        if (target == null)
        {
            ShowError("无法打开示例窗口，请重新打开示例。");
            return;
        }
        Select(target);
        Activate();
    }

    private void Select(VideoWindow target)
    {
        selected = target;
        SourceLabel.Text = target.Title;
        SourceButton.ToolTip = target.ToString();
        Result.Clear();
        Status.Foreground = Brushes.DarkSlateGray;
        Status.Text = "已选定窗口。点击「识别字幕」截取当前画面。";
        Capture.IsEnabled = true;
    }

    private async void ReadCaption(object sender, RoutedEventArgs e) => await ReadCaptionAsync();

    internal async Task ReadCaptionAsync()
    {
        if (selected == null) return;
        SourceButton.IsEnabled = Sample.IsEnabled = Capture.IsEnabled = false;
        Result.Clear();
        Status.Foreground = Brushes.DarkSlateGray;
        var timer = Stopwatch.StartNew();
        string stage = "截取窗口";
        try
        {
            Status.Text = $"正在{stage}…";
            using var image = await WindowCapture.SnapshotAsync(selected);
            stage = "识别英文字幕";
            Status.Text = $"正在{stage}…";
            var text = await SystemOcr.ReadAsync(image, selected);
            Result.Text = text;
            Status.Text = text.Length == 0
                ? "未找到英文字幕。请检查画面中是否有清晰的浅色字幕，或视频是否受保护。"
                : $"已识别  ·  {timer.ElapsedMilliseconds} ms  ·  可选中文本复制";
        }
        catch (TimeoutException)
        {
            ShowError("捕获超时。请还原窗口并检查画面是否受保护。");
        }
        catch (Exception ex) when (ex is COMException or Win32Exception or InvalidOperationException or UnauthorizedAccessException
                                   or NotSupportedException or ArgumentException)
        {
            ShowError($"{stage}失败：{ex.Message} (0x{ex.HResult:X8})");
        }
        finally
        {
            SourceButton.IsEnabled = Sample.IsEnabled = Capture.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        Status.Foreground = Brushes.Firebrick;
        Status.Text = message;
    }
}
