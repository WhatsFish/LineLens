using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace LineLens;

internal static class SystemOcr
{
    public static async Task<string> ReadAsync(SoftwareBitmap image, VideoWindow target, CancellationToken cancellation = default)
    {
        var english = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
            ?? throw new InvalidOperationException("无法启动英文 OCR。请检查 Windows 英语（美国）语言包和应用包身份。");
        bool web = target.IsBrowser;
        int width = image.PixelWidth, height = (int)Math.Ceiling(image.PixelHeight * (web ? 0.80 : 0.39));
        if (width > OcrEngine.MaxImageDimension || height > OcrEngine.MaxImageDimension)
            throw new InvalidOperationException("画面超过系统 OCR 尺寸限制，请缩小视频窗口。");

        using var gray = SoftwareBitmap.Convert(image, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);
        var pixels = new byte[width * image.PixelHeight];
        gray.CopyToBuffer(pixels.AsBuffer());
        int offset = pixels.Length - width * height;
        using var band = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(offset, width * height),
            BitmapPixelFormat.Gray8, width, height, BitmapAlphaMode.Ignore);
        var rows = await RecognizeAsync(english, band, cancellation);
        var captions = rows.Where(r => HasContrast(r.Box, pixels, offset, width, height)).ToList();

        // English-only OCR can turn a separate Chinese subtitle into plausible Latin words.
        if (captions.Count > 0 && OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")) is { } chinese)
        {
            var han = (await RecognizeAsync(chinese, band, cancellation)).Where(r => Subtitles.HasHan(r.Text)).ToArray();
            captions.RemoveAll(r => han.Any(h => Math.Abs(h.Y - r.Y) < r.Box.Height * 0.55 &&
                h.Box.IntersectsWith(r.Box)));
        }
        return Subtitles.Select(captions, width, height, target.Title, web);
    }

    private static async Task<List<Row>> RecognizeAsync(OcrEngine engine, SoftwareBitmap bitmap, CancellationToken cancellation)
    {
        var result = await engine.RecognizeAsync(bitmap).AsTask(cancellation);
        var rows = new List<Row>();
        foreach (var line in result.Lines)
        {
            var box = Rect.Empty;
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;
                box.Union(new Rect(r.X, r.Y, r.Width, r.Height));
            }
            if (!box.IsEmpty) rows.Add(new Row(line.Text, box));
        }
        return rows;
    }

    private static bool HasContrast(Rect box, byte[] pixels, int offset, int width, int height)
    {
        int dark = 0, bright = 0, count = 0;
        for (int y = Math.Max(0, (int)box.Top); y < Math.Min(height, box.Bottom); y++)
        for (int x = Math.Max(0, (int)box.Left); x < Math.Min(width, box.Right); x++)
        {
            int value = pixels[offset + y * width + x];
            if (value < 110) dark++;
            if (value > 195) bright++;
            count++;
        }
        return bright > count * 0.025 && dark > count * 0.41;
    }
}
