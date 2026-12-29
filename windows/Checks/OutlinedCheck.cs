using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineLens;
using Windows.Graphics.Imaging;

internal static class OutlinedCheck
{
    public static async Task RunAsync()
    {
        const int height = 720;
        const string sentence = "We can still get there before the rain.";
        const string translation = "我们还能赶在下雨前到达。";
        const string shelf = "We left the clean cups on the shelf.";
        const string book = "They found the book near the window.";
        const string gate = "They just opened the gate.";
        const string suitcase = "I will carry your suitcase.";
        var failures = new List<string>();
        foreach (var (background, upper, lower, caption, upperSize, lowerSize, baseline) in new[]
        {
            ("bright", translation, sentence, sentence, 32, 26, 614),
            ("mixed", translation, sentence, sentence, 32, 26, 614),
            ("slope", translation, sentence, sentence, 32, 26, 614),
            ("stripes", translation, sentence, sentence, 32, 26, 614),
            ("partial stripes", translation, shelf, shelf, 32, 25, 614),
            ("left", translation, sentence, sentence, 32, 26, 614),
            ("left highlight", translation, sentence, sentence, 32, 26, 614),
            ("paired highlight", translation, book, book, 46, 28, 620),
            ("paired dark", translation, "Yes!", "Yes!", 46, 26, 620),
            ("interior highlight", "他们刚刚打开大门。", gate, gate, 46, 28, 620),
            ("isolated lead", "我来帮你拿行李。", suitcase, suitcase, 46, 28, 620),
            ("two English", "PLEASE WAIT", sentence, "PLEASE WAIT " + sentence, 46, 22, 608),
            ("English first", "See you tomorrow.", "明天见。", "See you tomorrow.", 46, 22, 608),
            ("Chinese only", translation, "明天见。", "", 46, 22, 608)
        })
        foreach (bool showCaption in new[] { true, false })
        {
            string expected = showCaption ? caption : "";
            bool paired = background is "paired highlight" or "paired dark" or "isolated lead";
            bool widePlaylist = background is "left" or "left highlight";
            int width = widePlaylist || paired ? 1440 : 1280, center = widePlaylist ? 480 : 500;
            var scene = new DrawingVisual();
            using (var dc = scene.RenderOpen())
            {
                dc.DrawRectangle(background == "bright" ? Brushes.LightSteelBlue : Brushes.Black,
                    null, new Rect(0, 0, width, height));
                if (background == "mixed" || widePlaylist)
                {
                    var light = new LinearGradientBrush(Colors.DimGray, Colors.LightGray, 25);
                    int left = background == "left" ? 200 : background == "left highlight" ? 320 : 425;
                    dc.DrawRectangle(light, null, new Rect(left, 550, 100, 90));
                }
                if (background == "slope")
                {
                    for (int y = 460; y < 585; y += 24)
                        dc.DrawRectangle(Brushes.WhiteSmoke, null, new Rect(0, y, 1000, 10));
                    dc.PushTransform(new RotateTransform(-3, 500, 625));
                    dc.DrawRectangle(Brushes.LightGray, null, new Rect(0, 570, 1000, 55));
                    dc.Pop();
                }
                if (background is "stripes" or "partial stripes")
                {
                    dc.DrawRectangle(Brushes.Gray, null, new Rect(0, 0, 1000, 670));
                    var highlight = new LinearGradientBrush(Colors.LightGray, Colors.WhiteSmoke, 90);
                    bool partial = background == "partial stripes";
                    for (int y = 496; y < 668; y += 40)
                        dc.DrawRectangle(highlight, null, new Rect(partial ? 320 : 0, y, partial ? 300 : 1000, 12));
                }
                dc.DrawRectangle(Brushes.Black, null, new Rect(1000, 0, width - 1000, height));
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 670, width, 50));
                if (background is "paired highlight" or "interior highlight" or "isolated lead")
                {
                    int x = background switch { "interior highlight" => 395, "isolated lead" => 310, _ => 300 };
                    dc.DrawRectangle(new LinearGradientBrush(Colors.DimGray, Colors.LightGray, 25),
                        null, new Rect(x, 555, 195, 120));
                }
                Draw("More from this album", 1140, 510, 19);
                Draw("Settings", 500, 695, 18);
                if (showCaption)
                {
                    Draw(upper, center, 570, upperSize);
                    Draw(lower, center, baseline, lowerSize);
                }

                void Draw(string value, int x, int y, int size)
                {
                    var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface("Segoe UI, Microsoft YaHei UI"), size, Brushes.White, 1);
                    var glyphs = text.BuildGeometry(new Point(x - text.Width / 2, y - text.Height / 2));
                    dc.DrawGeometry(null, new Pen(Brushes.Black, background == "bright" ? 4 : 2), glyphs);
                    dc.DrawGeometry(Brushes.White, null, glyphs);
                }
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(scene);
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            using var image = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                width, height, BitmapAlphaMode.Ignore);
            var result = await CaptionOcr.ReadAsync(image, "", web: false, useSystem: false);
            if (result != expected) failures.Add($"Outlined caption ({background}): <{result}> instead of <{expected}>");
        }
        if (failures.Count > 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
        Console.WriteLine("PASS outlined subtitles, unequal row heights, bilingual ordering, playlist and player controls");
    }
}
