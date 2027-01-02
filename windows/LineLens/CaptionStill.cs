using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoftwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap;

namespace LineLens;

internal sealed record SavedStill(Guid Id, string Source, byte[] Jpeg);

internal sealed record CaptionStill(string Source, Task<byte[]?> Jpeg, CancellationToken Disabled = default)
{
    public Guid Id { get; } = Guid.NewGuid();

    internal static Rect? Anchor(IEnumerable<Row> rows, string text)
    {
        var bounds = Rect.Empty;
        foreach (var row in rows)
        {
            var english = Subtitles.EnglishRow(row.Text);
            if (english.Length > 0 && text.Contains(english, StringComparison.OrdinalIgnoreCase)) bounds.Union(row.Box);
        }
        return bounds.IsEmpty ? null : bounds;
    }

    internal static CaptionStill? Capture(SoftwareBitmap image, string title, bool browser, Rect? anchor,
        CancellationToken disabled, Int32Rect? client = null)
    {
        if (disabled.IsCancellationRequested || browser && anchor == null) return null;
        var source = title.Trim();
        if (source.Length == 0 || source.Contains("://") || Path.IsPathRooted(source))
            source = browser ? "浏览器" : "视频窗口";
        if (source.Length > 140) source = source[..140];
        try
        {
            int width = image.PixelWidth, height = image.PixelHeight;
            var pixels = new byte[checked(width * height * 4)];
            image.CopyToBuffer(pixels.AsBuffer());
            return new(source, Task.Run(() => disabled.IsCancellationRequested ? null :
                Encode(pixels, width, height, anchor, browser, client)), disabled);
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or OverflowException or InvalidOperationException)
        {
            System.Diagnostics.Trace.TraceWarning("Still capture failed: {0}", ex.GetType().Name);
            return null;
        }
    }

    internal static byte[]? Encode(byte[] pixels, int width, int height, Rect? anchor, bool browser = false,
        Int32Rect? client = null)
    {
        try
        {
            BitmapSource frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
            if (browser)
            {
                if (anchor is not { } box) return null;
                var bottom = Math.Min(height, box.Bottom + height * .07);
                int w = (int)Math.Min(width * .96, (bottom - height * .15) * 16 / 9);
                if (w < 240) return null;
                int x = Math.Clamp((int)(box.Left + (box.Width - w) / 2), 0, width - w);
                int h = w * 9 / 16;
                frame = new CroppedBitmap(frame, new Int32Rect(x, (int)bottom - h, w, h));
            }
            else
            {
                var area = PlayerPicture.Find(pixels, width, client ?? new Int32Rect(0, 0, width, height), anchor);
                if (area.IsEmpty) return null;
                if (area.Width != width || area.Height != height) frame = new CroppedBitmap(frame, area);
            }
            double scale = 960d / Math.Max(frame.PixelWidth, frame.PixelHeight);
            if (scale < 1) frame = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            var sample = new TransformedBitmap(frame, new ScaleTransform(20d / frame.PixelWidth, 20d / frame.PixelHeight));
            var values = new byte[20 * 20 * 4];
            sample.CopyPixels(values, 80, 0);
            int visible = 0;
            for (int y = 4; y < 16; y++)
            for (int x = 2; x < 18; x++)
            {
                int i = (20 * y + x) * 4;
                if (values[i] > 12 || values[i + 1] > 12 || values[i + 2] > 12) visible++;
            }
            if (visible < 5) return null;
            var encoder = new JpegBitmapEncoder { QualityLevel = 76 };
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or IOException or NotSupportedException
            or InvalidOperationException or FileFormatException)
        {
            System.Diagnostics.Trace.TraceWarning("Still encoding failed: {0}", ex.GetType().Name);
            return null;
        }
    }
}
