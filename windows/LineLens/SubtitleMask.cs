using System.Buffers;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;

namespace LineLens;

internal sealed record MaskTile(Rect Box, BitmapSource Pixels);
internal sealed record CaptionFrame(string Text, MaskTile? Tile = null, bool Fresh = true, bool Tracked = false,
    bool FullRead = true, Rect? Anchor = null, CaptionStill? Still = null);

// OCR rows are in capture pixels. Persist only top-left unit coordinates across frames.
internal static class SubtitleMask
{
    internal static Rect Map(Rect box, Rect window) => new(window.Left + box.Left * window.Width,
        window.Top + box.Top * window.Height, box.Width * window.Width, box.Height * window.Height);

    internal static Rect? Selection(Point first, Point last, Size size)
    {
        var box = Rect.Intersect(new Rect(first, last), new Rect(size));
        if (box.Width < 12 || box.Height < 4) return null;
        return new Rect(box.X / size.Width, box.Y / size.Height, box.Width / size.Width, box.Height / size.Height);
    }

    internal static Rect? Locate(List<Row> rows, string text, int width, int height)
    {
        if (text.Length == 0) return null;
        var english = rows.Where(r => Subtitles.EnglishRow(r.Text).Length > 0).ToArray();
        var anchors = english.Where(r => text.Contains(Subtitles.EnglishRow(r.Text), StringComparison.OrdinalIgnoreCase)).ToArray();
        var chinese = rows.Where(r => r.Box.Height / height >= .012 &&
            r.Text.Count(c => c is >= '\u3400' and <= '\u9fff') * 2 >= Math.Max(1, r.Text.Count(char.IsLetter)) &&
            !Regex.IsMatch(r.Text, @"[A-Za-z]{3,}"))
            .Select(r => SeparateCredit(r, anchors, height))
            .Where(r => r.Box.Height / height <= .105).ToArray();
        double Offset(Row a, Row b) => Math.Min(Math.Abs(a.X - b.X), Math.Abs(a.Box.Left - b.Box.Left)) / width;
        // Paddle's padded Chinese detection can overlap the adjacent English box at 360p.
        // Compare baselines against the mean height, then clip to every English edge below.
        double Distance(Row a, Row b) => Math.Abs(a.Y - b.Y) * 2 / (a.Box.Height + b.Box.Height);
        bool Nearby(Row a, Row b) => Offset(a, b) < .095 && Distance(a, b) is >= .72 and <= 2.5 &&
            Math.Min(a.Box.Height, b.Box.Height) >= .42 * Math.Max(a.Box.Height, b.Box.Height);
        var best = (from c in chinese from a in anchors where Nearby(a, c)
                    orderby Offset(a, c) * 8 + Math.Abs(Distance(a, c) - 1.25) select c).FirstOrDefault();
        if (best.Box.Height <= 0) return null;
        var region = best.Box;
        foreach (var line in chinese)
        {
            if (Nearby(best, line) && Distance(best, line) < 1.7 &&
                Math.Min(best.Box.Right, line.Box.Right) - Math.Max(best.Box.Left, line.Box.Left) >=
                    .5 * Math.Min(best.Box.Width, line.Box.Width) &&
                !english.Any(e => e.Box.IntersectsWith(Rect.Union(best.Box, line.Box))))
                region.Union(line.Box);
        }
        var padded = Rect.Inflate(region, width * .009, best.Box.Height * .15);
        if (region == best.Box && best.Box.Height > height * .075)
        {
            // On large outlined rows the detector's own margin already spans
            // nearby credits. Do not add a second margin above the glyphs.
            padded = new Rect(padded.X, region.Top, padded.Width, padded.Bottom - region.Top);
        }
        padded.Intersect(new Rect(0, 0, width, height));
        foreach (var line in english.Where(e => padded.IntersectsWith(e.Box)))
        {
            double top = line.Y < best.Y ? line.Box.Bottom : padded.Top;
            double bottom = line.Y < best.Y ? padded.Bottom : line.Box.Top;
            if (bottom - top < region.Height * .85) return null;
            padded = new Rect(padded.X, top, padded.Width, bottom - top);
        }
        return new Rect(padded.X / width, padded.Y / height, padded.Width / width, padded.Height / height);
    }

    // When detection fuses a short credit above a wide Han line, the box can
    // be twice the glyph height. Only recover the lower baseline if its glyph
    // pitch and the independently recognized English line agree.
    private static Row SeparateCredit(Row row, Row[] anchors, int height)
    {
        int count = row.Text.Count(c => c is >= '\u3400' and <= '\u9fff');
        if (count < 5) return row;
        double pitch = row.Box.Width / count;
        if (row.Box.Height <= height * .105 || row.Box.Height / pitch is < 1.35 or > 2.8) return row;
        foreach (var anchor in anchors)
        {
            if (anchor.Y <= row.Y || Math.Abs(anchor.X - row.X) > pitch * 2 ||
                anchor.Box.Height / pitch is < .6 or > 1.4 || Math.Abs(anchor.Box.Top - row.Box.Bottom) > pitch * .5)
                continue;
            double bottom = Math.Min(row.Box.Bottom, anchor.Box.Top);
            double top = row.Box.Height >= 1.75 * pitch ? bottom - pitch : row.Box.Top;
            return row with { Box = new Rect(row.Box.X, top, row.Box.Width, bottom - top) };
        }
        return row;
    }

    internal static async Task<CaptionFrame> ReadAsync(SoftwareBitmap image, string title, bool web, bool system,
        bool follow, Rect? manual, Rect? hint, CancellationToken token, Func<CaptionFrame, Task>? earlyMask = null,
        string? recent = null, bool saveStill = false)
    {
        string text = "";
        Rect? box = manual;
        if (manual == null || follow)
        {
            var rows = new List<Row>();
            // A previous Chinese position must not limit follow's English search.
            if (!system && manual == null && hint is { } near)
            {
                text = await CaptionOcr.ReadAsync(image, title, web, system, token, rows, near);
                box = Locate(rows, text, image.PixelWidth, image.PixelHeight);
                if (box is { } hit && Math.Abs(hit.Y - near.Y) < near.Height * 1.25 &&
                    hit.Height / near.Height is > .6 and < 1.6 && Math.Abs(hit.X + hit.Width / 2 - near.X - near.Width / 2) < .09)
                {
                    var tracked = new CaptionFrame(text, Mosaic(image, hit), Tracked: true, FullRead: false,
                        Anchor: web || saveStill ? CaptionStill.Anchor(rows, text) : null);
                    // Only skip the second pass for a verbatim match to a recent full reading.
                    if (!follow || text == recent) return tracked;
                    if (earlyMask != null) await earlyMask(tracked);
                    token.ThrowIfCancellationRequested();
                    rows.Clear();
                    var full = await CaptionOcr.ReadAsync(image, title, web, system, token, web || saveStill ? rows : null,
                        anchorOnly: !web);
                    return tracked with { Text = full, FullRead = true, Anchor = web || saveStill ? CaptionStill.Anchor(rows, full) : null };
                }
                rows.Clear();
                box = null;
            }
            text = await CaptionOcr.ReadAsync(image, title, web, system, token, rows);
            box ??= Locate(rows, text, image.PixelWidth, image.PixelHeight);
            token.ThrowIfCancellationRequested();
            return new(text, box is { } region ? Mosaic(image, region) : null, Anchor: web || saveStill ? CaptionStill.Anchor(rows, text) : null);
        }
        token.ThrowIfCancellationRequested();
        return new(text, box is { } area ? Mosaic(image, area) : null);
    }

    private static MaskTile Mosaic(SoftwareBitmap image, Rect box)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var area = Map(box, new Rect(0, 0, w, h));
        int block = Math.Max(8, (int)Math.Min(h * .025, area.Height * .55));
        int cols = Math.Max(1, (int)area.Width / block), rows = Math.Max(1, (int)area.Height / block);
        var pixels = new byte[cols * rows * 4];
        int length = checked(w * h * 4);
        var source = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            image.CopyToBuffer(source.AsBuffer(0, length));
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < cols; x++)
            {
                int b = 0, g = 0, r = 0, count = 0;
                int right = Math.Min(w, (int)(area.X + area.Width * (x + 1) / cols));
                int bottom = Math.Min(h, (int)(area.Y + area.Height * (y + 1) / rows));
                for (int j = (int)(area.Y + area.Height * y / rows); j < bottom; j += 2)
                for (int i = (int)(area.X + area.Width * x / cols); i < right; i += 2)
                {
                    int index = (j * w + i) * 4;
                    b += source[index]; g += source[index + 1]; r += source[index + 2]; count++;
                }
                if (count == 0) continue;
                int offset = (y * cols + x) * 4;
                pixels[offset] = (byte)(b / count);
                pixels[offset + 1] = (byte)(g / count);
                pixels[offset + 2] = (byte)(r / count);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(source, clearArray: true); }
        var tile = BitmapSource.Create(cols, rows, 96, 96, PixelFormats.Bgr32, null, pixels, cols * 4);
        tile.Freeze();
        return new(box, tile);
    }
}
