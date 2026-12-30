using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LineLens;
using Windows.Graphics.Imaging;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

internal static class UiCapture
{
    internal static bool Offscreen => Environment.GetEnvironmentVariable("LINELENS_WPF_CAPTURE") == "1";

    // WGC has no frames on an inactive desktop. Keep the owned sample and real OCR;
    // only substitute the WPF client pixels when explicitly requested by Checks.
    internal static FollowSession? Sample(SampleWindow video, string folder) => Sample(() => video, folder);

    internal static FollowSession? Sample(Func<SampleWindow> resolve, string folder)
    {
        if (!Offscreen) return null;
        Console.WriteLine("WPF client rendering and sample OCR (no WGC or system input)");
        return new FollowSession(async (target, token) =>
        {
            var video = resolve();
            if (target != Program.Target(video)) throw new InvalidOperationException("Unexpected sample window");
            var bitmap = Render((FrameworkElement)video.Content, video.Background);
            int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
            var bytes = new byte[w * h * 4];
            bitmap.CopyPixels(bytes, w * 4, 0);
            using var frame = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8,
                w, h, BitmapAlphaMode.Ignore);
            return await Task.Run(() => CaptionOcr.ReadAsync(frame, target.Title, false, false, token), token);
        }, folder);
    }

    internal static RenderTargetBitmap Render(FrameworkElement root, Brush? background, double dpi = 96)
    {
        root.UpdateLayout();
        var bounds = new Rect(root.RenderSize);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(background, null, bounds);
            dc.DrawRectangle(new VisualBrush(root) { AutoLayoutContent = false, ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = bounds }, null, bounds);
        }
        return Rasterize(visual, bounds, dpi);
    }

    private static RenderTargetBitmap Rasterize(Visual visual, Rect bounds, double dpi)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * dpi / 96),
            (int)Math.Ceiling(bounds.Height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    internal static async Task Home(MainWindow main, string directory, string name)
    {
        var initial = VisualTreeHelper.GetDpi(main);
        try
        {
            foreach (int percent in new[] { 100, 150 })
            {
                double scale = percent / 100d;
                VisualTreeHelper.SetRootDpi(main, new DpiScale(scale, scale));
                main.InvalidateMeasure();
                await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
                StudyCheck.Require(VisualTreeHelper.GetDpi(main.Answer.Heading).PixelsPerDip == scale &&
                    main.Page.ScrollableWidth == 0 && main.Answer.Heading.IsVisible &&
                    main.Answer.Star.TranslatePoint(new Point(main.Answer.Star.ActualWidth, 0), main).X < main.ActualWidth,
                    "Home overflow or incorrect DPI");
                var root = (FrameworkElement)VisualTreeHelper.GetChild(main, 0);
                Save(Render(root, main.Background, 96 * scale), Path.Combine(directory, $"{name}-{percent}.png"));
                Console.WriteLine($"{name} {percent}%: {main.ActualWidth}x{main.ActualHeight} DIP, scroll={main.Page.ScrollableHeight:F0}");
            }
        }
        finally
        {
            VisualTreeHelper.SetRootDpi(main, initial);
            main.InvalidateMeasure();
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
        }
    }

    internal static async Task Playback(FollowWindow follow, ReadingWindow reading, string directory)
    {
        Window[] windows = [follow, reading];
        var initial = windows.Select(VisualTreeHelper.GetDpi).ToArray();
        Console.WriteLine($"WPF window DPI before simulation: {initial[0].PixelsPerInchX}, {initial[1].PixelsPerInchX}");
        try
        {
            foreach (int percent in new[] { 100, 150 })
            {
                double scale = percent / 100d;
                foreach (var window in windows)
                {
                    VisualTreeHelper.SetRootDpi(window, new DpiScale(scale, scale));
                    window.InvalidateMeasure();
                }
                await follow.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                var area = Rect.Empty;
                foreach (var window in windows)
                {
                    window.UpdateLayout();
                    var root = (FrameworkElement)window.Content;
                    StudyCheck.Require(VisualTreeHelper.GetDpi(root).PixelsPerDip == scale, "DPI did not reach content");
                    var frame = new Rect(window.Left, window.Top, root.ActualWidth, root.ActualHeight);
                    StudyCheck.Require(!frame.IntersectsWith(area), "Panels overlap after DPI layout");
                    area.Union(frame);
                }
                StudyCheck.Require(reading.Explanation.DetailScroll!.ScrollableWidth == 0 &&
                    reading.Footer.TranslatePoint(new Point(0, reading.Footer.ActualHeight), reading).Y <= reading.ActualHeight,
                    "Reading overflow after DPI layout");
                area.Inflate(14, 14);
                foreach (var tone in new[] { "light", "dark" })
                {
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen())
                    {
                        dc.DrawRectangle(tone == "light" ? Brushes.WhiteSmoke : Brushes.Black, null, new Rect(area.Size));
                        foreach (var window in windows)
                        {
                            var root = (FrameworkElement)window.Content;
                            var dest = new Rect(new Point(window.Left - area.Left, window.Top - area.Top), root.RenderSize);
                            dc.DrawRectangle(new VisualBrush(root) { AutoLayoutContent = false, ViewboxUnits = BrushMappingMode.Absolute,
                                Viewbox = new Rect(root.RenderSize) }, null, dest);
                        }
                    }
                    Save(Rasterize(visual, area, 96 * scale), Path.Combine(directory, $"pair-{tone}-{percent}.png"));
                }
                Console.WriteLine($"WPF {percent}%: follow {follow.ActualWidth}x{follow.ActualHeight}, reading {reading.ActualWidth}x{reading.ActualHeight} DIP");
            }
        }
        finally
        {
            for (int i = 0; i < windows.Length; i++) VisualTreeHelper.SetRootDpi(windows[i], initial[i]);
        }
    }

    internal static void Save(BitmapSource image, string path)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Open(path, FileMode.CreateNew);
        png.Save(output);
    }
}
