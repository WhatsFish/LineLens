using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Windows.Media.SpeechSynthesis;

namespace LineLens;

public sealed class Pronunciation : StackPanel
{
    private static Pronunciation? active;
    private string expression = "";
    private CancellationTokenSource? pending;
    private SoundPlayer? player;
    private Window? owner;

    public Pronunciation()
    {
        Orientation = Orientation.Horizontal;
        IsVisibleChanged += (_, _) => { if (!IsVisible) Stop(); };
        Unloaded += (_, _) => Stop();
    }

    internal void Display(string text, bool word = false)
    {
        if (expression == text && (Children.Count == 2) == word) return;
        Stop();
        expression = text;
        Children.Clear();
        if (text.Length == 0) return;
        if (word) AddVoice("en-GB", "英", true);
        AddVoice("en-US", "美", word);
    }

    private void AddVoice(string language, string accent, bool label)
    {
        VoiceInformation? voice;
        try { voice = SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language == language); }
        catch (COMException) { voice = null; }
        string hint = voice == null ? $"请在 Windows 语言设置中安装{accent}式英语语音" : $"播放{accent}式发音：{expression}";
        var content = new TextBlock();
        if (label) content.Inlines.Add(new Run(accent + " "));
        content.Inlines.Add(new Run("\uE767") { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets") });
        var button = new Button
        {
            Content = content,
            FontSize = 14, Padding = new Thickness(5, 3, 5, 3), Margin = new Thickness(0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            ToolTip = hint, IsEnabled = voice != null
        };
        AutomationProperties.SetName(button, hint);
        ToolTipService.SetShowOnDisabled(button, true);
        if (voice != null) button.Click += (_, _) => Play(voice);
        Children.Add(button);
    }

    internal static async Task<MemoryStream> Synthesize(string text, VoiceInformation voice, CancellationToken token)
    {
        using var speech = new SpeechSynthesizer { Voice = voice };
        using var result = await speech.SynthesizeTextToStreamAsync(text).AsTask(token);
        using var stream = result.AsStreamForRead();
        var audio = new MemoryStream();
        await stream.CopyToAsync(audio, token);
        audio.Position = 0;
        return audio;
    }

    private async void Play(VoiceInformation voice)
    {
        active?.Stop();
        active = this;
        owner = Window.GetWindow(this);
        owner.StateChanged += OnWindowState;
        using var current = new CancellationTokenSource();
        pending = current;
        try
        {
            var audio = await Synthesize(expression, voice, current.Token);
            if (current.IsCancellationRequested) { audio.Dispose(); return; }
            player = new SoundPlayer(audio);
            player.Play();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException or TimeoutException
            or ArgumentException or UnauthorizedAccessException)
        {
            if (pending != current) return;
            Stop();
            MessageBox.Show(Window.GetWindow(this), "无法播放发音，请检查 Windows 英语语音和音频设备。",
                "LineLens", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { if (pending == current) pending = null; }
    }

    private void OnWindowState(object? sender, EventArgs e)
    {
        if (owner?.WindowState == WindowState.Minimized) Stop();
    }

    private void Stop()
    {
        if (active != this) return;
        active = null;
        if (owner != null) owner.StateChanged -= OnWindowState;
        owner = null;
        pending?.Cancel();
        pending = null;
        player?.Stop();
        player?.Stream?.Dispose();
        player?.Dispose();
        player = null;
    }
}
