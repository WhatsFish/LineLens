using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace LineLens;

internal static class SystemOcr
{
    private static readonly byte[] HighlightCurve = Enumerable.Range(0, 256)
        .Select(value => (byte)(255 * Math.Pow(value / 255.0, 6))).ToArray();
    private static readonly byte[] GlareCurve = Enumerable.Range(0, 256)
        .Select(value => (byte)Math.Max(0, (value - 215) * 5)).ToArray();
    private static readonly byte[] OutlineMask = Enumerable.Range(0, 256)
        .Select(value => value >= 195 ? (byte)0 : (byte)255).ToArray();

    internal static async Task<string> ReadAsync(SoftwareBitmap image, string title, bool web,
        CancellationToken cancellation = default, List<Row>? frameRows = null, bool anchorOnly = false)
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
        var retry = Ink.None;
        var mixed = Rect.Empty;
        foreach (var row in rows)
        {
            var ink = Contrast(row.Box, pixels, offset, width, height);
            if (ink is Ink.DarkBackground or Ink.Mixed || (!web && ink == Ink.MixedOutline)) captions.Add(row);
            if (row.X / width is > 0.25 and < 0.68 && row.Box.Height >= height * 0.033)
            {
                if (ink >= Ink.Outline && ink > retry) retry = ink;
                if (ink == Ink.Mixed) mixed.Union(row.Box);
            }
        }
        int bandTop = image.PixelHeight - height;
        var chinese = await RemoveChineseAsync(captions, band, cancellation, frameRows != null && !anchorOnly, web);
        bool removedCredit = Subtitles.RemoveCredits(captions, chinese, width, image.PixelHeight, bandTop);
        frameRows?.AddRange(chinese.Select(row => row.InFrame(bandTop)));
        frameRows?.AddRange(captions.Select(row => row.InFrame(bandTop)));
        if (removedCredit) return Subtitles.Select(captions, width, height, title, web, landmarks: rows);
        string? extended = null;
        if (!web && FindLowerLine(pixels.AsSpan(offset), width, height, retry != Ink.None) is { } pair &&
            !captions.Any(row => row.Box.IntersectsWith(pair.Upper) && Subtitles.EnglishRow(row.Text).Length > 0))
        {
            var local = await ReadLowerLineAsync(english, pixels.AsMemory(offset), width, height,
                pair.Lower, title, pair.PrefixOnly, !mixed.IsEmpty, cancellation);
            // A weaker match can restore an observed prefix, never rewrite the rest.
            if (pair.PrefixOnly) extended = local;
            // Thresholding can distort punctuation even when all letters are clear.
            else if (local.Length > 0 && !captions.Any(row => row.Text != local &&
                row.Text.Where(c => !char.IsPunctuation(c)).SequenceEqual(local.Where(c => !char.IsPunctuation(c)))))
                return local;
        }
        var original = Subtitles.Select(captions, width, height, title, web, landmarks: rows);
        if (web)
        {
            // At small sizes, descenders can bleed into the Chinese line below.
            // Re-read only an isolated, paired English line, never the page or sidebar.
            var upper = captions.Find(row => row.Text == original && row.Box.Height <= 15 &&
                chinese.Any(han => Math.Abs(han.X - row.X) < width * .05 &&
                    han.Y - row.Y > row.Box.Height && han.Y - row.Y < row.Box.Height * 2.2));
            if (upper.Box.Width > 0 && original.Length > 0)
            {
                var corrected = await ReadSmallLineAsync(english, pixels.AsMemory(offset), width, height, upper, cancellation);
                if (frameRows != null && corrected != original)
                {
                    int index = frameRows.LastIndexOf(upper.InFrame(bandTop));
                    if (index >= 0) frameRows[index] = frameRows[index] with { Text = corrected };
                }
                return corrected;
            }
            return original;
        }
        if (retry == Ink.None && mixed.IsEmpty && original.Length > 0)
        {
            // Check only a single reading. Joined fragments already account for nearby strokes.
            int index = captions.FindIndex(row => row.Text == original);
            if (index < 0 || !Incomplete(captions[index].Box, pixels.AsSpan(offset), width, reach: 3))
                return CompletePrefix(original, extended);
            mixed = captions[index].Box;
        }

        // On a mostly dark scene a highlight can corrupt only part of a line.
        // Keep its full width to recover lost words; missing or outlined lines need the whole band.
        int top = 0, bottom = height;
        if (retry == Ink.None && original.Length > 0)
        {
            top = Math.Max(0, (int)(mixed.Top - mixed.Height));
            bottom = Math.Min(height, (int)(mixed.Bottom + mixed.Height));
        }
        int retryOffset = offset + top * width, retryHeight = bottom - top;
        var source = pixels.AsMemory(retryOffset, retryHeight * width);
        async Task<List<Row>> ReadCandidatesAsync(SoftwareBitmap bitmap)
        {
            var result = new List<Row>();
            foreach (var row in await RecognizeAsync(english, bitmap, cancellation, source))
            {
                if (retryHeight < height && (row.Y + top < mixed.Top || row.Y + top > mixed.Bottom)) continue;
                var ink = Contrast(row.Box, pixels, retryOffset, width, retryHeight);
                // A recovered line can cross from a dark patch onto a highlight. Keep both
                // parts for playlist-aware joining without admitting isolated dark controls.
                if (ink is Ink.Mixed or Ink.Outline or Ink.MixedOutline or Ink.Glare ||
                    (ink == Ink.DarkBackground && row.X / width is > 0.25 and < 0.68 && row.Text.Contains(' ')))
                    result.Add(row with { Outlined = true });
            }
            var translations = await RemoveChineseAsync(result, bitmap, cancellation);
            Subtitles.RemoveCredits(result, translations, width, image.PixelHeight, bandTop + top);
            return result;
        }

        string Select(List<Row> lines) => Subtitles.Select(
            lines.Select(row => row with { Box = Rect.Offset(row.Box, 0, top) }), width, height, title);
        using var enhanced = Enhance(source.Span, width, retryHeight, retry);
        var recovered = await ReadCandidatesAsync(enhanced);
        var text = Select(recovered);
        if (recovered is [var line] && line.X / width is > 0.25 and < 0.68 &&
            line.Box.Height >= height * 0.033 && Incomplete(line.Box, source.Span, width))
        {
            using var strokes = IsolateStrokes(source.Span, width, retryHeight);
            var alternatives = await ReadCandidatesAsync(strokes);
            alternatives.RemoveAll(row => Math.Abs(row.Y - line.Y) >= line.Box.Height * 0.5 ||
                !row.Box.IntersectsWith(line.Box) || Incomplete(row.Box, source.Span, width));
            if (alternatives.Count == 1 && Select(alternatives) is { Length: > 0 } alternate)
                text = alternate;
        }
        // A retry can lose punctuation or clip the end without correcting any of the original text.
        if (text.Length < original.Length * 0.8 || original.StartsWith(text, StringComparison.Ordinal))
            text = original;
        return CompletePrefix(text, extended);
    }

    private static string CompletePrefix(string text, string? extended) =>
        extended != null && text.Length > 0 && extended.EndsWith(" " + text, StringComparison.Ordinal) ? extended : text;

    // A smaller line below a centered translation can be split or missed entirely by full-band OCR.
    private static (Rect Upper, Rect Lower, bool PrefixOnly)? FindLowerLine(
        ReadOnlySpan<byte> pixels, int width, int height, bool outlined)
    {
        int size = 0;
        var above = Rect.Empty;
        int minimum = Math.Max(4, width / 200);
        for (int y = 2; y < height - 2; y++)
        {
            int strokes = 0;
            for (int x = 2; x < width * 2 / 3 && strokes < minimum; x++)
                if (IsStroke(pixels, y * width + x, width)) strokes++;
            if (strokes >= minimum)
            {
                size++;
                continue;
            }
            if (size >= height * 0.033)
            {
                var line = StrokeBounds(pixels, width, y - size, size);
                if (!line.IsEmpty && !above.IsEmpty && above.Height > size * 1.5)
                {
                    double gap = line.Top - above.Bottom;
                    double shift = Math.Abs(above.Left + above.Right - line.Left - line.Right) / 2;
                    if (!outlined && gap < size && shift < size) return (above, line, false);
                    if (gap < above.Height && shift < above.Height / 2 && HasIsolatedLead(line, pixels, width))
                        return (above, line, true);
                }
                above = line;
            }
            size = 0;
        }
        return null;
    }

    private static Rect StrokeBounds(ReadOnlySpan<byte> pixels, int width, int top, int height)
    {
        int left = -1, right = -1;
        var line = Rect.Empty;
        for (int x = 2; x < width - 2; x++)
        {
            int count = 0;
            for (int y = top; y < top + height; y++)
                if (IsStroke(pixels, y * width + x, width) && ++count == 2) break;
            if (count < 2) continue;
            if (left < 0 || x - right > 2 * height) left = x;
            right = x;
            if (right - left > line.Width) line = new Rect(left, top, right - left, height);
        }
        return line.Width >= 2 * height && (line.Left + line.Right) / (2 * width) is > 0.25 and < 0.68
            ? line : Rect.Empty;
    }

    private static async Task<string> ReadLowerLineAsync(OcrEngine english, ReadOnlyMemory<byte> pixels,
        int width, int height, Rect line, string title, bool prefixOnly, bool mixed, CancellationToken cancellation)
    {
        int pad = (int)line.Height;
        int left = Math.Max(0, (int)line.Left - 2 * pad), right = Math.Min(width, (int)line.Right + 2 * pad);
        int top = Math.Max(0, (int)line.Top - pad), bottom = Math.Min(height, (int)line.Bottom + pad);
        int w = right - left, h = bottom - top;
        var crop = new byte[w * h];
        for (int y = 0; y < h; y++)
            pixels.Span.Slice((top + y) * width + left, w).CopyTo(crop.AsSpan(y * w));
        using var enhanced = Enhance(crop, w, h, Ink.Outline);
        var rows = await RecognizeAsync(english, enhanced, cancellation, crop);
        await RemoveChineseAsync(rows, enhanced, cancellation);
        if (rows is not [var row] || Incomplete(row.Box, crop, w) ||
            Math.Abs(row.Box.Left + left - line.Left) > 2 * pad ||
            Math.Abs(row.Box.Right + left - line.Right) > 2 * pad) return "";
        string Select(Row candidate) => Subtitles.Select(
            [candidate with { Box = Rect.Offset(candidate.Box, left, top), Outlined = true }], width, height, title);
        var result = Select(row);
        if (!mixed && !prefixOnly) return result;
        var fallback = prefixOnly ? "" : result;
        if (result.Length == 0 || 2 * Math.Max(w, h) > OcrEngine.MaxImageDimension)
            return fallback;

        // A hard mask can fuse adjacent glyphs. Only trust a different soft reading
        // when the same text is observed at two scales on the same baseline.
        for (int i = 0; i < crop.Length; i++) crop[i] = HighlightCurve[crop[i]];
        var soft = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, crop, w);
        soft.Freeze();

        async Task<string> ScaledAsync(double scale)
        {
            if (await ScaleLineAsync(english, soft, scale, cancellation) is not { } candidate) return "";
            var box = candidate.Box;
            if (Math.Abs(box.Left - row.Box.Left) > pad || Math.Abs(box.Right - row.Box.Right) > pad ||
                !box.IntersectsWith(row.Box)) return "";
            return Select(candidate);
        }

        // Resampling can close an apostrophe or split a letter into punctuation.
        static IEnumerable<char> Marks(string s) => s.TrimEnd('.', ',', '?', '!').Where(c => !char.IsLetter(c) && c != ' ');
        var alternate = await ScaledAsync(1.5);
        if (alternate != fallback && alternate.Length >= result.Length && Marks(alternate).SequenceEqual(Marks(result)) &&
            alternate == await ScaledAsync(prefixOnly ? 2 : 1))
            return alternate;
        return fallback;
    }

    private static bool HasIsolatedLead(Rect line, ReadOnlySpan<byte> pixels, int width)
    {
        int start = (int)line.Left, gap = start;
        for (int x = start; x < line.Right; x++)
        {
            bool stroke = false;
            for (int y = (int)line.Top; y < line.Bottom && !stroke; y++)
                stroke = IsStroke(pixels, y * width + x, width);
            if (!stroke) continue;
            if (x - gap >= line.Height / 2) return true;
            gap = x + 1;
            if (gap - start > line.Height / 3) return false;
        }
        return false;
    }

    private static SoftwareBitmap Enhance(ReadOnlySpan<byte> source, int width, int height, Ink retry)
    {
        // Keep the original outline mask for clear edges. On pale surfaces isolate white cores;
        // on mixed backgrounds suppress midtones while retaining antialiased strokes.
        var curve = retry switch
        {
            Ink.Outline => OutlineMask,
            Ink.Glare => GlareCurve,
            _ => HighlightCurve
        };
        var mask = new byte[source.Length];
        for (int i = 0; i < source.Length; i++)
            mask[i] = curve[source[i]];
        return SoftwareBitmap.CreateCopyFromBuffer(mask.AsBuffer(), BitmapPixelFormat.Gray8, width, height,
            BitmapAlphaMode.Ignore);
    }

    // Check for lettering outside the reported row, or a box extending into empty background.
    private static bool Incomplete(Rect box, ReadOnlySpan<byte> source, int width, int reach = 2)
    {
        int height = (int)box.Height;
        int top = Math.Max(2, (int)box.Top), bottom = Math.Min((int)box.Bottom, source.Length / width - 2);
        foreach (int edge in new[] { (int)box.Left, (int)box.Right })
        {
            int inside = 0, outside = 0;
            for (int x = Math.Max(2, edge - reach * height); x < Math.Min(width - 2, edge + reach * height); x++)
            {
                int strokes = 0;
                for (int y = top; y < bottom; y++)
                {
                    int i = y * width + x;
                    if (IsStroke(source, i, width) && ++strokes == 2)
                        break;
                }
                if (strokes < 2) continue;
                if (x < box.Left || x >= box.Right) outside++;
                else inside++;
            }
            if (outside > height / 2 || (box.Width > 4 * height && inside < 2)) return true;
        }
        return false;
    }

    // Keep soft edges only around white stroke cores, not bright strips of scenery.
    private static SoftwareBitmap IsolateStrokes(ReadOnlySpan<byte> source, int width, int height)
    {
        var mask = new byte[source.Length];
        for (int y = 2; y < height - 2; y++)
        for (int x = 2; x < width - 2; x++)
        {
            int i = y * width + x;
            int peak = source[i];
            if (peak <= 145) continue;
            for (int d = 1; d <= 2; d++)
                peak = Math.Max(peak, Math.Max(Math.Max(source[i - d], source[i + d]),
                    Math.Max(source[i - d * width], source[i + d * width])));
            mask[i] = (byte)Math.Clamp(Math.Min((source[i] - 145) * 3, (peak - 240) * 20), 0, 255);
        }
        return SoftwareBitmap.CreateCopyFromBuffer(mask.AsBuffer(), BitmapPixelFormat.Gray8, width, height,
            BitmapAlphaMode.Ignore);
    }

    private static async Task<Row[]> RemoveChineseAsync(List<Row> captions, SoftwareBitmap band,
        CancellationToken cancellation, bool includeUnpaired = false, bool web = false)
    {
        // English-only OCR can turn a separate Chinese subtitle into plausible Latin words.
        if ((captions.Count > 0 || includeUnpaired) && OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN")) is { } chinese)
        {
            // A stray Han glyph in an otherwise Latin line is not evidence of a Chinese subtitle.
            var rows = await RecognizeAsync(chinese, band, cancellation);
            var han = rows.Where(r => Subtitles.IsChineseRow(r.Text)).ToArray();
            if (web && han.Length != 0) SeparateBilingual(captions, rows, han, band.PixelWidth);
            captions.RemoveAll(r => han.Any(h => Math.Abs(h.Y - r.Y) < r.Box.Height * 0.55 &&
                h.Box.IntersectsWith(r.Box)));
            return han;
        }
        return [];
    }

    // English OCR sometimes spans both baselines. A second pass must resolve both
    // rows inside the original box before we narrow the protected English region.
    internal static void SeparateBilingual(List<Row> captions, List<Row> rows, Row[] han, int width)
    {
        for (int i = 0; i < captions.Count; i++)
        {
            var merged = captions[i];
            bool Inside(Row row) => row.Box.Height < merged.Box.Height * .8 &&
                merged.Box.Contains(row.X, row.Y) && Math.Abs(merged.X - row.X) < width * .05;
            if (han.Where(Inside).ToArray() is not [var translation]) continue;
            var english = rows.Where(row => Inside(row) &&
                Math.Abs(row.Y - translation.Y) >= Math.Max(row.Box.Height, translation.Box.Height) * .7 &&
                Subtitles.EnglishRow(row.Text).Length != 0).ToArray();
            if (english is [var line]) captions[i] = line;
        }
    }

    private static async Task<Row?> ScaleLineAsync(OcrEngine english, BitmapSource source, double scale,
        CancellationToken cancellation)
    {
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        var bytes = new byte[scaled.PixelWidth * scaled.PixelHeight];
        scaled.CopyPixels(bytes, scaled.PixelWidth, 0);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Gray8,
            scaled.PixelWidth, scaled.PixelHeight, BitmapAlphaMode.Ignore);
        var lines = await RecognizeAsync(english, bitmap, cancellation);
        if (lines is not [var candidate]) return null;
        var box = candidate.Box;
        box.Scale(1 / scale, 1 / scale);
        return candidate with { Box = box };
    }

    private static async Task<string> ReadSmallLineAsync(OcrEngine english, ReadOnlyMemory<byte> pixels, int width,
        int height, Row row, CancellationToken cancellation)
    {
        var box = Rect.Intersect(Rect.Inflate(row.Box, 6, 3), new Rect(0, 0, width, height));
        int w = (int)box.Width, h = (int)box.Height;
        if (4 * w > OcrEngine.MaxImageDimension) return row.Text;
        var crop = new byte[w * h];
        for (int y = 0; y < h; y++)
            pixels.Span.Slice(((int)box.Top + y) * width + (int)box.Left, w).CopyTo(crop.AsSpan(y * w));
        var source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray8, null, crop, w);
        source.Freeze();
        static string Stem(string value) => value.TrimEnd('.', ',', '?', '!');
        string original = Stem(row.Text);
        if (await ScaleLineAsync(english, source, 3, cancellation) is not { } first) return row.Text;
        string text = Stem(first.Text);
        if (text == original || text.Length < original.Length || Subtitles.EnglishRow(text) != text ||
            !text.Where(c => !char.IsLetter(c)).SequenceEqual(original.Where(c => !char.IsLetter(c)))) return row.Text;
        // Scaling can change the last punctuation mark. Preserve it and all observed digits.
        return await ScaleLineAsync(english, source, 4, cancellation) is { } second && Stem(second.Text) == text
            ? text + row.Text[original.Length..] : row.Text;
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

    // Outlined variants are ordered by retry priority when several rows share a band.
    private enum Ink { None, DarkBackground, Mixed, Outline, MixedOutline, Glare }

    private static bool IsStroke(ReadOnlySpan<byte> pixels, int i, int width) =>
        pixels[i] > 240 && pixels[i] - NeighborLow(pixels, i, width) > 110;

    private static int NeighborLow(ReadOnlySpan<byte> pixels, int i, int width) =>
        Math.Min(Math.Min(pixels[i - 2], pixels[i + 2]), Math.Min(pixels[i - 2 * width], pixels[i + 2 * width]));

    private static Ink Contrast(Rect box, byte[] pixels, int offset, int width, int height)
    {
        int dark = 0, bright = 0, edged = 0, midtones = 0, white = 0, outlined = 0, maskInk = 0, count = 0;
        for (int y = Math.Max(0, (int)box.Top); y < Math.Min(height, box.Bottom); y++)
        for (int x = Math.Max(0, (int)box.Left); x < Math.Min(width, box.Right); x++)
        {
            int i = offset + y * width + x;
            int value = pixels[i];
            if (value < 110) dark++;
            if (value > 195) bright++;
            if (OutlineMask[value] == 0) maskInk++;
            if (value > 240) white++;
            if (value >= 85 && x >= 2 && x < width - 2 && y >= 2 && y < height - 2)
            {
                int low = NeighborLow(pixels, i, width);
                if (value > 195 && low < 110) edged++;
                if (value > 240 && value - low > 110) outlined++;
                if (value <= 195 && low >= 60) midtones++;
            }
            count++;
        }
        // Midtones away from dark stroke edges indicate a patch of scenery behind the text.
        if (bright > count * 0.025 && dark > count * 0.41)
            return midtones > count * 0.01 && midtones < count * 0.3 ? Ink.Mixed : Ink.DarkBackground;

        // Isolate white cores only if most of the row would be ink in the outline mask.
        // On intermittent highlights, keep the antialiased strokes instead.
        if (bright > count * 0.3 && outlined > count * 0.04 && outlined > white * 0.4)
            return maskInk > count / 2 ? Ink.Glare : Ink.MixedOutline;
        return edged > count * 0.04 && edged > bright * 0.4 ? Ink.Outline : Ink.None;
    }
}
