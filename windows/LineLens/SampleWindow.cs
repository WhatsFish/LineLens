using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LineLens;

internal sealed class SampleWindow : Window
{
    internal TextBlock Captions { get; } = new()
    {
        Text = "We decided to call\nit a day.",
        TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 42),
        Foreground = Brushes.White,
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
        FontSize = 32,
        FontWeight = FontWeights.SemiBold
    };

    public SampleWindow()
    {
        Title = "LineLens · 示例视频窗口";
        Width = 720;
        Height = 445;
        ShowActivated = false;
        Background = new LinearGradientBrush(Color.FromRgb(36, 93, 96), Color.FromRgb(12, 28, 40), 90);
        Content = new Grid
        {
            Children =
            {
                new TextBlock
                {
                    Text = "LINELENS    /    本地字幕示例",
                    Foreground = Brushes.Honeydew,
                    FontSize = 16,
                    Margin = new Thickness(26)
                },
                Captions
            }
        };
    }
}
