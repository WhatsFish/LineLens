using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace LineLens;

public partial class MainWindow : Window
{
    private VideoWindow? selected;
    private SampleWindow? sample;
    private readonly SettingsStore store;
    private readonly Func<VideoWindow?>? foreground;
    private ModelSettings? settings;
    private StudyShortcut? shortcut;
    private CancellationTokenSource? operation;
    private CancellationTokenSource? discovery;
    private string[] models = [];
    private bool configuring;

    [STAThread]
    public static void Main() => new Application().Run(new MainWindow());

    public MainWindow() : this(SettingsStore.ForUser(), VideoWindow.Foreground, ModelSettings.MagpieAddress) { }

    internal MainWindow(SettingsStore store, Func<VideoWindow?>? foreground, string? magpieAddress = null)
    {
        this.store = store;
        this.foreground = foreground;
        InitializeComponent();
        try
        {
            settings = store.Load();
            if (settings == null && magpieAddress != null)
                Loaded += async (_, _) => await DiscoverAsync(magpieAddress);
        }
        catch (StudyException ex) { ShowError(ex.Message); }
        UpdateModel();
        if (foreground != null) SourceInitialized += (_, _) => RegisterShortcut(alternate: false);
        Closed += (_, _) => sample?.Close();
    }

    private async Task DiscoverAsync(string address)
    {
        using var current = new CancellationTokenSource();
        discovery = current;
        ModelName.Text = "正在连接本机 Magpie…";
        try
        {
            var ids = await Tutor.ModelsAsync(ModelSettings.Magpie(address: address), current.Token);
            if (current.IsCancellationRequested) return;
            models = ids;
            settings = ModelSettings.Magpie(Tutor.PreferredModel(ids), address);
            UpdateModel();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (StudyException ex)
        {
            if (current.IsCancellationRequested) return;
            ModelName.Text = "Magpie 未连接 · 仍可本地识别";
            ConnectionError.Text = $"{ex.Message} 确认本机 Magpie 已启动，在「模型设置」中刷新或手填。";
            ConnectionError.Visibility = Visibility.Visible;
        }
        finally { discovery = null; }
    }

    internal bool UsesAlternate { get; private set; }

    private void RegisterShortcut(bool alternate)
    {
        string keys = alternate ? "Shift+Ctrl+Alt+L" : "Ctrl+Alt+L";
        try
        {
            shortcut = new StudyShortcut((HwndSource)PresentationSource.FromVisual(this), OnShortcut, alternate);
            ShortcutLabel.Text = $"{keys}  ·  前台取句精读";
            UsesAlternate = alternate;
        }
        catch (Win32Exception ex) when (!alternate && ex.NativeErrorCode == 1409)
        {
            RegisterShortcut(alternate: true);
        }
        catch (Win32Exception ex)
        {
            ShortcutLabel.Text = "快捷键不可用 · 可手动选窗";
            ShortcutError.Text = ex.NativeErrorCode == 1409 ? "两组快捷键均已被占用，仍可手动识别或粘贴台词。" : $"无法注册 {keys}（{ex.NativeErrorCode}）。";
            ShortcutError.Visibility = Visibility.Visible;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        shortcut?.Dispose();
        discovery?.Cancel();
        CancelOperation();
    }

    private async void OnShortcut()
    {
        if (configuring) return;
        var target = foreground?.Invoke();
        if (target == null)
        {
            if (operation == null)
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                ShowError("请先切换到视频窗口再按快捷键，不能捕获桌面或本应用。");
            }
            return;
        }

        CancelOperation();
        Select(target);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Topmost = true;
        Activate();
        await RunAsync(target, study: true);
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        ReturnToVideo();
    }

    private void Dismiss(object sender, RoutedEventArgs e) => ReturnToVideo();

    private void ReturnToVideo()
    {
        CancelOperation();
        Topmost = false;
        WindowState = WindowState.Minimized;
        selected?.Activate();
    }

    private void Configure(object sender, RoutedEventArgs e)
    {
        configuring = true;
        try
        {
            var dialog = new SettingsWindow(store, settings, models) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            discovery?.Cancel();
            models = dialog.Models;
            settings = dialog.Value;
            UpdateModel();
            Notice(settings == null ? "已清除设置，仅本地识别。" : "已启用模型。保存设置不会发送台词。");
        }
        finally { configuring = false; }
    }

    private void UpdateModel()
    {
        ConnectionError.Visibility = Visibility.Collapsed;
        string provider = settings?.Provider == Provider.Custom ? "兼容服务" : settings?.Provider.ToString() ?? "";
        ModelName.Text = settings == null ? "尚未配置模型" : $"{provider}  ·  {settings.Model}";
        Privacy.Text = settings == null
            ? "未配置模型时只在本机识别，不会发送台词。"
            : "取句快捷键或「AI 精读」会发送当前原句，可能收费。截图始终留在本机。";
        if (operation != null) return;
        Answer.Document.Blocks.Clear();
        Answer.Document.Blocks.Add(new Paragraph(new Run(settings == null
            ? "打开「模型设置」连接服务。也可以先试用本地字幕识别。"
            : "在视频窗口按取句快捷键自动精读，或编辑原句后点「AI 精读」。")) { Foreground = Brushes.SlateGray });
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
        Answer.Document.Blocks.Clear();
        Notice("已选定窗口。点击「识别字幕」截取当前画面。");
        Capture.IsEnabled = true;
    }

    private void LineChanged(object sender, TextChangedEventArgs e)
    {
        if (operation != null) return;
        Answer.Document.Blocks.Clear();
        Study.IsEnabled = !string.IsNullOrWhiteSpace(Result.Text);
        Notice(Study.IsEnabled ? "原句已编辑，尚未发送。" : "可手动输入或粘贴英文台词。");
    }

    private async void ReadCaption(object sender, RoutedEventArgs e) => await ReadCaptionAsync();

    internal Task ReadCaptionAsync() => selected == null ? Task.CompletedTask : RunAsync(selected, study: false);

    private async void Submit(object sender, RoutedEventArgs e) => await RunAsync(null, study: true);

    private void Cancel(object sender, RoutedEventArgs e) => CancelOperation();

    private void CancelOperation()
    {
        if (operation == null) return;
        var previous = operation;
        operation = null;
        previous.Cancel();
        Answer.Document.Blocks.Clear();
        SetBusy(false);
        Notice("已取消，可以修改原句后重试。");
    }

    private void SetBusy(bool busy)
    {
        SourceButton.IsEnabled = Sample.IsEnabled = Settings.IsEnabled = !busy;
        Capture.IsEnabled = !busy && selected != null;
        Result.IsReadOnly = busy;
        Study.IsEnabled = !busy && !string.IsNullOrWhiteSpace(Result.Text);
        Study.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        Stop.Visibility = Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RunAsync(VideoWindow? target, bool study)
    {
        CancelOperation();
        using var current = new CancellationTokenSource();
        var token = current.Token;
        var service = settings;
        operation = current;
        SetBusy(true);
        Answer.Document.Blocks.Clear();
        var timer = Stopwatch.StartNew();
        string stage = "截取窗口";
        try
        {
            if (target != null)
            {
                Result.Clear();
                Notice($"正在{stage}…");
                using var image = await WindowCapture.SnapshotAsync(target, token);
                token.ThrowIfCancellationRequested();
                stage = "本地识别英文字幕";
                Notice($"正在{stage}…");
                var text = await SystemOcr.ReadAsync(image, target, token);
                token.ThrowIfCancellationRequested();
                target.Validate();
                Result.Text = text;
                if (text.Length == 0)
                    throw new StudyException("未找到英文字幕，画面可能受保护。请重试或粘贴台词。");
                Notice($"本地识别完成 · {timer.ElapsedMilliseconds} ms · 未发送");
            }
            if (!study) return;
            if (service == null)
                throw new StudyException("未发送。请等待本机模型就绪或打开「模型设置」，再点「AI 精读」。");

            stage = "精读";
            Notice("正在翻译并分析台词…");
            var answer = await Tutor.ExplainAsync(service, Result.Text.Trim(), token, partial =>
            {
                if (operation != current || token.IsCancellationRequested) return;
                Notice("正在生成讲解…");
                DisplayAnswer(partial);
            });
            token.ThrowIfCancellationRequested();
            DisplayAnswer(answer);
            Notice("精读完成 · 可修改原句后重新精读");
        }
        catch (Exception ex) when (ex is OperationCanceledException or COMException or Win32Exception
                                   or InvalidOperationException or UnauthorizedAccessException or NotSupportedException
                                   or ArgumentException or TimeoutException or StudyException)
        {
            if (token.IsCancellationRequested) return;
            Answer.Document.Blocks.Clear();
            ShowError(ex switch
            {
                StudyException => ex.Message,
                OperationCanceledException => $"{stage}超时或中断，请稍后重试。",
                TimeoutException => "捕获超时。请还原窗口并检查画面是否受保护。",
                _ => $"{stage}失败：{ex.Message} (0x{ex.HResult:X8})"
            });
        }
        finally
        {
            if (operation == current)
            {
                operation = null;
                SetBusy(false);
            }
        }
    }

    private void DisplayAnswer(string answer)
    {
        Answer.Document.Blocks.Clear();
        var lines = answer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            var text = lines[i].Trim('*', '#', ' ');
            bool heading = i == 1 && text.IndexOfAny(['｜', '|']) >= 0 ||
                text.TrimEnd('：', ':') is "词形与用法" or "构词与词源" or "近义与反义" or "同根词"
                    or "其他难词" or "搭配与用法" or "关键结构" or "延伸学习";
            Answer.Document.Blocks.Add(new Paragraph(new Run(text))
            {
                Margin = new Thickness(0, heading ? 6 : 0, 0, 6),
                FontSize = i == 0 ? 20 : 15,
                Foreground = heading ? Brushes.Teal : Answer.Foreground,
                FontWeight = i == 0 || heading ? FontWeights.SemiBold : FontWeights.Normal
            });
        }
        Answer.ScrollToHome();
    }

    private void Notice(string message)
    {
        Status.Foreground = Brushes.DarkSlateGray;
        Status.Text = message;
    }

    private void ShowError(string message)
    {
        Status.Foreground = Brushes.Firebrick;
        Status.Text = message;
    }
}
