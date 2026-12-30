using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineLens;
using Windows.Graphics.Imaging;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

internal static class UiCapture
{
    internal static bool Offscreen => Environment.GetEnvironmentVariable("LINELENS_WPF_CAPTURE") == "1";

    // WGC has no frames on an inactive desktop. Keep the owned sample and real OCR;
    // only substitute the WPF client pixels when explicitly requested by Checks.
    internal static FollowSession? Sample(SampleWindow video, string folder)
    {
        if (!Offscreen) return null;
        Console.WriteLine("WPF client rendering and sample OCR (no WGC or system input)");
        return new FollowSession(async (target, token) =>
        {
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
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width * dpi / 96),
            (int)Math.Ceiling(bounds.Height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    internal static void Save(BitmapSource image, string path)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Open(path, FileMode.CreateNew);
        png.Save(output);
    }
}
