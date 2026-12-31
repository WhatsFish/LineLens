using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineLens;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using BitmapDecoder = Windows.Graphics.Imaging.BitmapDecoder;
using BitmapFrame = System.Windows.Media.Imaging.BitmapFrame;

internal static class OcrCheck
{
    private const int Width = 1280, Height = 720;
    private const string Title = "A walk over the river - Browser";
    internal record Scene(string Id, string Text, string Background = "night", int Size = 30,
        string Translation = "", bool Web = false, bool Below = false, bool Negative = false)
    {
        public string Truth => Negative ? "" : Text.Replace('\n', ' ');
    }

    private static readonly Scene[] Development =
    [
        new("clear", "We're still on track."),
        new("clock", "Gate 8 closes at 9:15.", "pale"),
        new("decimal", "It's 3.5 miles from here.", "pale"),
        new("rain", "Hold on! That's my ticket.", "stripes"),
        new("rent", "The rent went up by 12%.", "stripes"),
        new("minus", "It was -15 outside.", "city"),
        new("small", "Is this locker 41 or 47?", "night", 16),
        new("short", "No!", "city", 26),
        new("plate-in-line", "The plate is LQ-217.", "city"),
        new("wide", "You should have told us before you took the last train.", "city"),
        new("sample", "We decided to call\nit a day.", "night", 32),
        new("two", "If the light turns green,\nwe can take the next exit.", "city"),
        new("english-bottom", "Please pass the salt.", "pale", 25, "请把盐递给我。"),
        new("english-top", "The train leaves at noon.", "city", 28, "火车中午出发。", Below: true),
        new("paired", "I will bring my own lunch.", "stripes", 23, "我会自己带午饭。"),
        new("browser", "How long have we been here?", "city", 26, Web: true),
        new("left", "We had to catch the early train\nat six.", "night", 26, Web: true),
        new("right", "Thanks!", "night", 24, Web: true),
        new("roll1", "We packed our bags\nand left the house", "city"),
        new("roll2", "and left the house\nbefore the first bus", "city"),
        new("roll3", "before the first bus\narrived at the corner.", "city"),
        new("blank", ""),
        new("glare", "", "stripes"),
        new("street", "", "city"),
        new("chinese", "", "city", Translation: "我们明天再来吧。"),
        new("plate", "LQ-217", "pale", Negative: true),
        new("controls", "Settings", Negative: true),
        new("badge", "", "badge"),
        new("page", "", "night", Web: true),
        new("timer", "7:12 / 35:45", "city", Web: true, Negative: true)
    ];

    private static readonly Scene[] Holdout =
    [
        new("ask", "Did you call Dr. Lee?", "dusk", 28),
        new("quick", "Run!", "pale", 36),
        new("amount", "We still owe them $24.80.", "dusk", 27),
        new("times", "Meet me at 7:45, not 7:15.", "stripes", 27),
        new("narrow", "Don't leave the keys inside.", "night", 19),
        new("bilingual", "Let's make a fresh start.", "dusk", 24, "我们重新开始吧。"),
        new("upper", "Can I have another minute?", "pale", 29, "再给我一分钟好吗？", Below: true),
        new("left", "There are plenty of reasons\nto stay.", "dusk", 27, Web: true),
        new("page-dialogue", "I forgot my wallet.", "night", 24, Web: true),
        new("roll1", "After we crossed\nthe old wooden bridge", "dusk", 28),
        new("roll2", "the old wooden bridge\nwe stopped to watch", "dusk", 28),
        new("roll3", "we stopped to watch\nthe boats go by.", "dusk", 28),
        new("quiet", "", "dusk"),
        new("lights", "", "pale"),
        new("chinese", "", "dusk", Translation: "她从车站过来。"),
        new("plate", "BK-746", "dusk", Negative: true),
        new("share", "Share", "night", Web: true, Negative: true),
        new("badge", "", "badge")
    ];

    internal static BitmapSource Draw(Scene scene, bool holdout, int index)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(scene.Background == "pale" ? Brushes.LightSteelBlue : Brushes.MidnightBlue,
                null, new Rect(0, 0, Width, Height));
            if (scene.Background == "stripes")
                for (int x = -360; x < Width; x += 79)
                    dc.DrawLine(new Pen(Brushes.Gainsboro, 32), new Point(x, 0), new Point(x + 360, Height));
            if (scene.Background is "city" or "dusk")
            {
                var random = new Random(holdout ? 912 : 731);
                dc.DrawRectangle(new LinearGradientBrush(Colors.SlateGray, Colors.DarkOrange, 40), null, new Rect(0, 0, Width, Height));
                for (int x = 0; x < Width; x += 75)
                {
                    int roof = random.Next(230, 560);
                    dc.DrawRectangle(Brushes.DarkSlateGray, null, new Rect(x, roof, 71, Height - roof));
                    for (int y = roof + 7; y < Height; y += 32)
                        dc.DrawRectangle(random.Next(4) == 0 ? Brushes.Wheat : Brushes.DimGray, null, new Rect(x + 4, y, 45, 18));
                }
            }
            void Line(string value, int x, int y, int size, bool left = false)
            {
                var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface(holdout ? "Arial, Microsoft YaHei UI" : "Segoe UI, Microsoft YaHei UI"),
                    size, Brushes.White, 1);
                var glyphs = text.BuildGeometry(new Point(left ? x : x - text.Width / 2, y - text.Height / 2));
                dc.DrawGeometry(null, new Pen(Brushes.Black, Math.Max(2, size * 0.13)), glyphs);
                dc.DrawGeometry(scene.Background == "stage" && y < 540 && x < 880 ? Brushes.Yellow : Brushes.White, null, glyphs);
            }
            if (scene.Web)
            {
                if (scene.Background == "stage")
                {
                    dc.DrawRectangle(Brushes.Firebrick, null, new Rect(0, 0, 880, 542));
                    Line("1.2M views 2 days ago", 438, 650, 20);
                }
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 542, Width, 178));
                Line("A walk over the river", 65, 589, 26, true);
                Line("River Films", 65, 651, 20, true);
                Line("Watch next", 1110, 442, 24);
                Line("3:14 / 21:32", 110, 555, 16);
            }
            if (scene.Background == "badge") Line("STAGE LIVE", 115, 515, 27);
            // Verify media seeks against a scene id outside both OCR bands.
            for (int bit = 0; bit < 6; bit++)
                dc.DrawRectangle((index & (1 << bit)) != 0 ? Brushes.White : Brushes.Black, null, new Rect(32 * bit, 0, 32, 32));
            int center = scene.Web ? 438 : 640;
            int bottom = scene.Web ? 494 : 647;
            int spacing = scene.Id == "tight" ? 32 : 46;
            var translation = scene.Translation.Split('\n');
            for (int i = 0; i < translation.Length; i++)
                if (translation[i].Length > 0)
                    Line(translation[i], center, bottom - (scene.Below ? 0 : spacing) - (translation.Length - 1 - i) * spacing, 36);
            var lines = scene.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Length > 0)
                    Line(lines[i], scene.Id == "left" ? 240 : center,
                        bottom - (lines.Length - 1 - i) * (scene.Size + 8) - (scene.Below ? spacing : 0),
                        scene.Size, scene.Id == "left");
        }
        var bitmap = new RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static async Task GenerateAsync(Scene[] scenes, string directory, bool holdout)
    {
        Directory.CreateDirectory(directory);
        var composition = new MediaComposition();
        var duration = TimeSpan.FromSeconds(2);
        foreach (var scene in scenes)
        {
            var path = Path.Combine(directory, scene.Id + ".png");
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(Draw(scene, holdout, composition.Clips.Count + 1)));
            using (var output = File.Open(path, FileMode.CreateNew)) png.Save(output);
            var file = await StorageFile.GetFileFromPathAsync(path);
            composition.Clips.Add(await MediaClip.CreateFromImageFileAsync(file, duration));
        }
        var folder = await StorageFolder.GetFolderFromPathAsync(directory);
        var movie = await folder.CreateFileAsync("scenes.mp4");
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
        profile.Video.Bitrate = 1_800_000;
        var status = await composition.RenderToFileAsync(movie, MediaTrimmingPreference.Precise, profile);
        if (status != TranscodeFailureReason.None) throw new InvalidOperationException($"Video encoding: {status}");
        var encoded = new MediaComposition();
        encoded.Clips.Add(await MediaClip.CreateFromFileAsync(movie));
        for (int i = 0; i < scenes.Length; i++)
        {
            using var stream = await encoded.GetThumbnailAsync(duration * (i + 0.5), Width, Height, VideoFramePrecision.NearestFrame);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var frame = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
            if (frame.PixelWidth != Width || frame.PixelHeight != Height) throw new InvalidDataException("Frame dimensions changed.");
            var pixels = new byte[Width * Height * 4];
            frame.CopyToBuffer(pixels.AsBuffer());
            int marker = 0;
            for (int bit = 0; bit < 6; bit++)
                if (pixels[(Width * 16 + 32 * bit + 16) * 4] > 128) marker |= 1 << bit;
            if (marker != i + 1) throw new InvalidDataException($"Expected scene {i + 1}, got {marker}.");
            File.WriteAllBytes(Path.Combine(directory, scenes[i].Id + ".bgra"), pixels);
        }
        Console.WriteLine($"Created {scenes.Length} synthetic PNG + H.264 pairs in {directory}");
    }

    public static async Task CheckBundledAsync()
    {
        await OutlinedCheck.RunAsync();
        await CheckStageAsync(false);
        var buffer = new byte[Width * Height * 4];
        async Task<string> ReadAsync(Scene scene, CancellationToken token)
        {
            Draw(scene, false, 0).CopyPixels(buffer, Width * 4, 0);
            using var frame = SoftwareBitmap.CreateCopyFromBuffer(buffer.AsBuffer(), BitmapPixelFormat.Bgra8, Width, Height, BitmapAlphaMode.Ignore);
            return await Task.Run(() => CaptionOcr.ReadAsync(frame, Title, scene.Web, useSystem: false, token), token);
        }
        foreach (var scene in Development.Where(s => s.Id is "rent" or "left" or "page" or "plate" or "sample"))
        {
            var text = await ReadAsync(scene, default);
            if (text != scene.Truth) throw new InvalidOperationException($"{scene.Id}: <{text}> instead of <{scene.Truth}>.");
        }
        var rolling = new Queue<Scene>(Development.Where(s => s.Id.StartsWith("roll", StringComparison.Ordinal)));
        var session = new FollowSession((_, token) => rolling.TryDequeue(out var scene)
            ? ReadAsync(scene, token) : Task.FromResult(""));
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dat"));
        var main = new MainWindow(store, null, follow: session);
        var recorded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Changed += () =>
        {
            if (rolling.Count == 0 || !session.Live) recorded.TrySetResult();
        };
        try
        {
            if (session.UseSystemOcr) throw new InvalidOperationException("Bundled reader should be the default.");
            foreach (bool enable in new[] { true, false })
            {
                main.SystemReader.IsChecked = enable;
                main.SystemReader.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                if (session.UseSystemOcr != enable) throw new InvalidOperationException("OCR switch not shared with follow.");
            }
            session.Start(new VideoWindow(1, 1, Title));
            await recorded.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if (session.History.Lines.Count != 1 || session.Learning.Used ||
                session.History.Current?.Text != "We packed our bags and left the house before the first bus arrived at the corner.")
                throw new InvalidOperationException("Rolling recognition failed to preserve one complete local sentence.");
        }
        finally
        {
            session.Stop();
            await session.Completion;
            main.Close();
        }
        Console.WriteLine("PASS bundled OCR: fragments, web captions, distractions, two lines and rolling history");
    }

    internal const string StageLine = "You should have told us before you took the last train.";

    internal static async Task<string> StageAsync(bool system, bool blank, bool below, CancellationToken token,
        List<Row>? rows = null, bool small = false, bool tight = false)
    {
        var scene = new Scene(tight ? "tight" : "stage", blank ? "" : StageLine, "stage", 28, blank ? "" : "你应该早点告诉我们。",
            Web: true, Below: below);
        BitmapSource bitmap = Draw(scene, false, 0);
        if (small) bitmap = new TransformedBitmap(bitmap, new ScaleTransform(.5, .5));
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        var bytes = new byte[width * height * 4];
        bitmap.CopyPixels(bytes, width * 4, 0);
        using var frame = SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8,
            width, height, BitmapAlphaMode.Ignore);
        return await Task.Run(() => CaptionOcr.ReadAsync(frame, Title, true, system, token, rows), token);
    }

    private static async Task CheckStageAsync(bool system)
    {
        foreach (var (blank, below, small, tight) in new[] { (false, false, false, false), (false, true, false, false),
                     (false, false, true, false), (false, true, true, false), (true, false, false, false), (true, false, true, false),
                     (false, false, true, true), (false, true, true, true) })
        {
            var rows = new List<Row>();
            string text = await StageAsync(system, blank, below, default, rows, small, tight);
            double scale = small ? .5 : 1;
            int top = tight ? 462 : 448;
            bool chinese = rows.Any(r => Math.Abs(r.Y / scale - (below ? 494 : top)) < 15 && Subtitles.IsChineseRow(r.Text));
            bool english = rows.Any(r => Math.Abs(r.Y / scale - (below ? top : 494)) < 15 && r.Text.Contains("train"));
            Console.WriteLine($"Stage system={system}, blank={blank}, below={below}, small={small}, tight={tight}: " +
                $"<{text}> Chinese={chinese}, English={english}");
            if (blank || !system || chinese)
                StudyCheck.Require(text == (blank ? "" : StageLine), "Stage text mismatch");
            if (!blank && !system) StudyCheck.Require(chinese && english, "Incorrect frame coordinates");
        }
    }

    private static async Task<SoftwareBitmap> LoadAsync(string path, string encoding)
    {
        if (encoding == "bgra")
            return SoftwareBitmap.CreateCopyFromBuffer(File.ReadAllBytes(path).AsBuffer(), BitmapPixelFormat.Bgra8, Width, Height, BitmapAlphaMode.Ignore);
        using var stream = File.OpenRead(path).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
    }

    public static async Task RunAsync(string mode, string directory, bool holdout)
    {
        var scenes = holdout ? Holdout : Development;
        directory = Path.GetFullPath(Path.Combine(directory, holdout ? "holdout" : "development"));
        if (mode == "create")
        {
            await GenerateAsync(scenes, directory, holdout);
            return;
        }
        using var warm = await LoadAsync(Path.Combine(directory, scenes[0].Id + ".png"), "png");
        var init = Stopwatch.GetTimestamp();
        using var model = mode is "tiny" or "en" ? new PaddleOcr(mode) : null;
        Task<string> ReadAsync(SoftwareBitmap image, bool web) => model == null
            ? CaptionOcr.ReadAsync(image, Title, web, mode == "system")
            : Task.FromResult(model.Read(image, Title, web, default));
        await ReadAsync(warm, false);
        Console.WriteLine($"First frame incl. load: {Stopwatch.GetElapsedTime(init).TotalMilliseconds:F2} ms");
        if (mode is "system" or "small") await CheckStageAsync(mode == "system");
        using var process = Process.GetCurrentProcess();
        TimeSpan cpu = TimeSpan.Zero;
        long allocated = 0;
        for (int pass = 0; pass < 3; pass++)
        foreach (var encoding in new[] { "png", "bgra" })
        {
            var history = new CaptionHistory();
            foreach (var scene in scenes)
            {
                string path = Path.Combine(directory, scene.Id + "." + encoding);
                using var frame = await LoadAsync(path, encoding);
                var before = process.TotalProcessorTime;
                var bytes = GC.GetTotalAllocatedBytes();
                var start = Stopwatch.GetTimestamp();
                var result = await ReadAsync(frame, scene.Web);
                var elapsed = Stopwatch.GetElapsedTime(start);
                allocated += GC.GetTotalAllocatedBytes() - bytes;
                cpu += process.TotalProcessorTime - before;
                Console.WriteLine($"OCR\t{encoding}\t{scene.Id}\t{elapsed.TotalMilliseconds:F2}\t{scene.Truth}\t{result}");
                if (scene.Id.StartsWith("roll", StringComparison.Ordinal))
                    history.Record(result, DateTimeOffset.UnixEpoch + TimeSpan.FromMilliseconds(500 * (scene.Id[^1] - '0')));
            }
            Console.WriteLine($"History {encoding}: {string.Join(" | ", history.Lines.Select(line => line.Text))}");
        }
        int count = 6 * scenes.Length;
        Console.WriteLine($"Per frame: process CPU {cpu.TotalMilliseconds / count:F2} ms, managed allocations {allocated / count} bytes");
    }
}
