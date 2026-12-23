using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace LineLens;

internal static class SystemOcr
{
    public static Task<string> ReadAsync(SoftwareBitmap image, VideoWindow target, CancellationToken cancellation = default) =>
        ReadAsync(image, target.Title, target.IsBrowser, cancellation);

    internal static async Task<string> ReadAsync(SoftwareBitmap image, string title, bool web, CancellationToken cancellation = default)
    {
        var english = OcrEngine.TryCreateFromLanguage(new Language("en-US"))
            ?? throw new InvalidOperationException("无法启动英文 OCR。请检查 Windows 英语（美国）语言包和应用包身份。");
        int width = image.PixelWidth, height = (int)Math.Ceiling(image.PixelHeight * (web ? 0.80 : 0.39));
        if (width > OcrEngine.MaxImageDimension || height > OcrEngine.MaxImageDimension)
            throw new InvalidOperationException("画面超过系统 OCR 尺寸限制，请缩小视频窗口。");

        using var gray = SoftwareBitmap.Convert(image, BitmapPixelFormat.Gray8, BitmapAlphaMode.Ignore);
        var pixels = new byte[width * image.PixelHeight];
        gray.CopyToBuffer(pixels.AsBuffer());
        int offset = pixels.Length - width * height;
        using var band = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(offset, width * height),
            BitmapPixelFormat.Gray8, width, height, BitmapAlphaMode.Ignore);
        var rows = await RecognizeAsync(english, band, cancellation, web ? default : pixels.AsMemory(offset));
        var captions = new List<Row>();
        bool retry = false;
        foreach (var row in rows)
        {
            var ink = Contrast(row.Box, pixels, offset, width, height);
            if (ink == Ink.DarkBackground) captions.Add(row);
            if (ink == Ink.Outline && row.X / width is > 0.25 and < 0.68 && row.Box.Height >= height * 0.033)
                retry = true;
        }
        await RemoveChineseAsync(captions, band, cancellation);
        var original = Subtitles.Select(captions, width, height, title, web);
        if (web || (!retry && original.Length > 0)) return original;

        // A bright scene can hide an entire outlined caption or split it into unrelated fragments.
        // Reread the whole band, but validate the lettering against its original pixels.
        var mask = new byte[width * height];
        for (int i = 0; i < mask.Length; i++)
            mask[i] = pixels[i + offset] >= 195 ? (byte)0 : (byte)255;
        using var binary = SoftwareBitmap.CreateCopyFromBuffer(mask.AsBuffer(), BitmapPixelFormat.Gray8,
            width, height, BitmapAlphaMode.Ignore);
        var recovered = new List<Row>();
        foreach (var row in await RecognizeAsync(english, binary, cancellation, pixels.AsMemory(offset)))
        {
            if (Contrast(row.Box, pixels, offset, width, height) == Ink.Outline)
                recovered.Add(row with { Outlined = true });
        }
        await RemoveChineseAsync(recovered, binary, cancellation);
        var text = Subtitles.Select(recovered, width, height, title);
        return text.Length == 0 ? original : text;
    }

    private static async Task RemoveChineseAsync(List<Row> captions, SoftwareBitmap band, CancellationToken cancellation)
    {
        // English-only OCR can turn a separate Chinese subtitle into plausible Latin words.
        if (captions.Count > 0 && OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")) is { } chinese)
        {
            // A stray Han glyph in an otherwise Latin line is not evidence of a Chinese subtitle.
            var han = (await RecognizeAsync(chinese, band, cancellation))
                .Where(r => Subtitles.IsChineseRow(r.Text)).ToArray();
            captions.RemoveAll(r => han.Any(h => Math.Abs(h.Y - r.Y) < r.Box.Height * 0.55 &&
                h.Box.IntersectsWith(r.Box)));
        }
    }

    private static async Task<List<Row>> RecognizeAsync(OcrEngine engine, SoftwareBitmap bitmap, CancellationToken cancellation,
        ReadOnlyMemory<byte> original = default)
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
            if (box.IsEmpty) continue;
            var text = line.Text;
            if (!original.IsEmpty && text.EndsWith(" -", StringComparison.Ordinal) && line.Words[^1].Text == "-")
            {
                var r = line.Words[^1].BoundingRect;
                if (HasSecondDash(new Rect(r.X, r.Y, r.Width, r.Height), original.Span, bitmap.PixelWidth))
                    text += "-";
            }
            rows.Add(new Row(text, box));
        }
        return rows;
    }

    // Windows OCR sometimes returns only the first hyphen of a dialogue break.
    // Require a second, separated stroke of comparable width, not the start of a letter.
    internal static bool HasSecondDash(Rect mark, ReadOnlySpan<byte> pixels, int stride)
    {
        int width = (int)mark.Width, top = (int)mark.Top, bottom = (int)mark.Bottom;
        int start = (int)mark.Right, limit = Math.Min(stride, start + 2 * width);
        if (width < 4 || width < mark.Height * 1.6 || top < 1 || bottom + 1 >= pixels.Length / stride) return false;
        int matches = 0;
        for (int y = top; y < bottom; y++)
        {
            int x = start;
            while (x < limit && pixels[y * stride + x] < 195) x++;
            if (x == start || x - start > width) continue;
            int left = x;
            while (x < limit && pixels[y * stride + x] >= 195) x++;
            if (x == limit || x - left < width * 0.6 || x - left > width * 1.3) continue;
            int middle = (left + x) / 2;
            if (pixels[(top - 1) * stride + middle] < 195 && pixels[(bottom + 1) * stride + middle] < 195)
                matches++;
        }
        return matches >= Math.Max(1, (bottom - top) / 3);
    }

    private enum Ink { None, DarkBackground, Outline }

    private static Ink Contrast(Rect box, byte[] pixels, int offset, int width, int height)
    {
        int dark = 0, bright = 0, edged = 0, count = 0;
        for (int y = Math.Max(0, (int)box.Top); y < Math.Min(height, box.Bottom); y++)
        for (int x = Math.Max(0, (int)box.Left); x < Math.Min(width, box.Right); x++)
        {
            int i = offset + y * width + x;
            int value = pixels[i];
            if (value < 110) dark++;
            if (value > 195)
            {
                bright++;
                if (x >= 2 && x < width - 2 && y >= 2 && y < height - 2 &&
                    (pixels[i - 2] < 110 || pixels[i + 2] < 110 ||
                     pixels[i - 2 * width] < 110 || pixels[i + 2 * width] < 110)) edged++;
            }
            count++;
        }
        if (bright > count * 0.025 && dark > count * 0.41) return Ink.DarkBackground;
        return edged > count * 0.04 && edged > bright * 0.4 ? Ink.Outline : Ink.None;
    }
}
