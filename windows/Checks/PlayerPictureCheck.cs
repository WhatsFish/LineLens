using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineLens;
using static StudyCheck;
using Windows.Graphics.Imaging;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

internal static class PlayerPictureCheck
{
    private const string Line = "Meet me at sunset.";

    internal static async Task RunAsync(string folder, string? output)
    {
        var book = new Notebook(Path.Combine(folder, "player.sqlite"));
        await Check("playlist", 1280, 760, new(0, 145, 800, 450), 800);
        await Check("no-anchor", 1100, 664, new(0, 98, 744, 446), 744, noAnchor: true);
        await Check("controls", 880, 560, new(0, 32, 880, 462), 880);
        await Check("cinema", 960, 640, new(0, 120, 960, 400), 960, fullscreen: true);
        await Check("classic", 960, 540, new(120, 0, 720, 540), 960, fullscreen: true);
        await Check("dark", 800, 600, new(0, 0, 800, 600), 800, fullscreen: true, dark: true);
        await Check("dark-bars", 920, 610, new(0, 90, 920, 414), 920, dark: true);
        await Check("client", 810, 583, new(5, 36, 800, 540), 810, fullscreen: true);
        await Check("browser", 1000, 700, new(0, 100, 800, 450), 800, browser: true);

        async Task Check(string name, int width, int height, Int32Rect movie, int playerWidth,
            bool fullscreen = false, bool dark = false, bool noAnchor = false, bool browser = false)
        {
            var visual = new DrawingVisual();
            double middle = movie.X + movie.Width / 2d;
            double baseline = movie.Y + movie.Height - 42;
            using (var dc = visual.RenderOpen())
            {
                void Label(string text, double x, double y, double size)
                {
                    var type = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI Semibold"), size, Brushes.White, 1);
                    dc.DrawText(type, new Point(x - type.Width / 2, y - type.Height / 2));
                }
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
                if (!fullscreen)
                {
                    var chrome = new SolidColorBrush(Color.FromRgb(33, 34, 37));
                    dc.DrawRectangle(chrome, null, new Rect(0, 0, width, 32));
                    Label("Sample Player  •  Evening", 112, 16, 14);
                    dc.DrawRectangle(chrome, null, new Rect(0, height - 66, width, 66));
                    dc.DrawRectangle(Brushes.Gold, null, new Rect(0, height - 60, playerWidth * .61, 3));
                    Label("▶     01:24 / 03:12", 115, height - 30, 17);
                    if (playerWidth < width)
                    {
                        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(58, 59, 62)), null,
                            new Rect(playerWidth, 32, width - playerWidth, height - 32));
                        Label("PLAYLIST", playerWidth + 65, 59, 16);
                        for (int i = 1; i <= 6; i++) Label($"0{i}    Evening walk", playerWidth + 90, 76 + i * 30, 15);
                    }
                }
                var area = new Rect(movie.X, movie.Y, movie.Width, movie.Height);
                dc.PushClip(new RectangleGeometry(area));
                var sky = dark ? new LinearGradientBrush(Color.FromRgb(4, 6, 9), Color.FromRgb(15, 19, 27), 70) :
                    new LinearGradientBrush(Colors.SteelBlue, Colors.SandyBrown, 90);
                dc.DrawRectangle(sky, null, area);
                dc.DrawEllipse(dark ? Brushes.SlateGray : Brushes.PeachPuff, null,
                    new Point(middle + 130, area.Top + area.Height * .36), 47, 47);
                dc.DrawEllipse(dark ? new SolidColorBrush(Color.FromRgb(3, 4, 6)) : Brushes.DarkSlateGray, null,
                    new Point(middle - 180, area.Bottom + 90), movie.Width, movie.Height * .65);
                Label(Line, middle, baseline, 30);
                dc.Pop();
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var bytes = new byte[width * height * 4];
            bitmap.CopyPixels(bytes, width * 4, 0);
            using var image = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
            Rect? anchor = noAnchor ? null : new Rect(middle - 140, baseline - 18, 280, 36);
            if (name == "playlist")
            {
                var rows = new List<Row>();
                var text = await CaptionOcr.ReadAsync(image, "Sample Player", false, false, default, rows, anchorOnly: true);
                anchor = CaptionStill.Anchor(rows, text);
                Require(text == Line && anchor != null, $"Local OCR anchor: {text}");
                var masked = await SubtitleMask.ReadAsync(image, "Sample Player", false, false, true, null, null, default, saveStill: true);
                Require(masked.Anchor == anchor && masked.Text == text, "Mask changed local anchor");
                if (output != null) UiCapture.Save(bitmap, Path.Combine(output, "player-before.png"));
            }
            var still = CaptionStill.Capture(image, "Sample Player", browser, anchor, default, name == "client" ? movie : null)!;
            var entry = NotebookEntry.Create(new("词汇", "sunset", "日落"), $"{name}: {Line}");
            await book.SaveAsync(entry, still);
            var saved = await book.LoadStillAsync(still.Id) ?? throw new InvalidOperationException($"Missing {name}");
            using var input = new MemoryStream(saved.Jpeg);
            var decoded = BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            int w = decoded.PixelWidth, h = decoded.PixelHeight;
            Console.WriteLine($"{name}: saved JPEG {w}x{h}");
            if (browser) Require(w == 835 && h == 469, "Browser anchor regression");
            else
            {
                Require(w == movie.Width && h == movie.Height, $"Wrong movie bounds: {name}");
                var rgb = new FormatConvertedBitmap(decoded, PixelFormats.Bgr32, null, 0);
                var strip = new byte[w * 40 * 4];
                rgb.CopyPixels(new Int32Rect(0, h - 62, w, 40), strip, w * 4, 0);
                Require(Enumerable.Range(0, w * 40).Count(i => strip[i * 4] > 225) > 200, "Subtitle clipped");
            }
            if (name != "playlist") return;
            if (output != null) UiCapture.Save(decoded, Path.Combine(output, "player-after.png"));
            Require(CaptionStill.Capture(image, "Browser", true, null, default) == null &&
                CaptionStill.Capture(image, "Player", false, anchor, new CancellationToken(true)) == null, "Capture guard");
            // A textured pane with no trustworthy flat boundary must not be included as a fallback.
            for (int y = 0; y < height; y++)
                Array.Fill(bytes, (byte)(120 + y % 120), (y * width + playerWidth) * 4, (width - playerWidth) * 4);
            Require(CaptionStill.Encode(bytes, width, height, anchor) == null &&
                CaptionStill.Encode(bytes, width, height, null) == null, "Uncertain sidebar leaked");
        }
    }
}
