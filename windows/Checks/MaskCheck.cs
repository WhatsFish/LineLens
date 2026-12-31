using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LineLens;
using Windows.Graphics.Imaging;
using static StudyCheck;

internal static class MaskCheck
{
    private const string Title = "A walk over the river - Browser";
    private const string Line = "Let's call it a day.";
    private static readonly OcrCheck.Scene[] Scenes =
    [
        new("short", Line, Translation: "明天见。"),
        new("wide", Line, Translation: "我们从日出就一直忙到现在。"),
        new("lower", Line, Translation: "今天就到这里吧。", Below: true),
        new("wrapped", Line, Translation: "今天就到这里吧。\n明天再接着做吧。"),
        new("stage", OcrCheck.StageLine, "stage", 28, "你应该早点告诉我们。", Web: true),
        new("english", Line),
        new("blank", ""),
        new("page", "", "stage", Web: true)
    ];

    internal static async Task RunAsync(string? directory)
    {
        if (directory != null && Directory.EnumerateFileSystemEntries(directory).Any())
            throw new IOException("Choose an empty directory.");
        var fixedBox = SubtitleMask.Selection(new(900, 950), new(100, 850), new(1000, 1000));
        Require(fixedBox == new Rect(.1, .85, .8, .1) &&
            SubtitleMask.Map(fixedBox.Value, new(-1600, -200, 1600, 900)) == new Rect(-1440, 565, 1280, 90) &&
            SubtitleMask.Selection(new(), new(10, 3), new(500, 400)) == null, "Manual mapping");
        // Selection uses DIPs; DWM supplies physical pixels even when the window straddles displays.
        var selection = SubtitleMask.Selection(new(80, 400), new(720, 450), new(800, 500));
        Require(selection is { } region &&
            SubtitleMask.Map(region, new(-800, 0, 800, 500)) == new Rect(-720, 400, 640, 50) &&
            SubtitleMask.Map(region, new(-360, -120, 1200, 750)) == new Rect(-240, 480, 960, 75) &&
            SubtitleMask.Map(region, new(40, 20, 800, 500)) == new Rect(120, 420, 640, 50),
            "Fixed selection drifted across simulated 100% / 150% / 100% displays");
        var images = Scenes.Select(scene => OcrCheck.Draw(scene, false, 0)).ToArray();
        var inputs = images.Select(image =>
        {
            var bytes = new byte[1280 * 720 * 4];
            image.CopyPixels(bytes, 1280 * 4, 0);
            return bytes;
        }).ToArray();
        SoftwareBitmap Frame(int i) => SoftwareBitmap.CreateCopyFromBuffer(inputs[i].AsBuffer(),
            BitmapPixelFormat.Bgra8, 1280, 720, BitmapAlphaMode.Ignore);
        using var first = Frame(0);
        long cold = Stopwatch.GetTimestamp();
        await CaptionOcr.PrepareAsync();
        double load = Stopwatch.GetElapsedTime(cold).TotalMilliseconds;
        long prepared = Stopwatch.GetTimestamp();
        var sample = await SubtitleMask.ReadAsync(first, Title, false, false, false, null, null, default);
        Console.WriteLine($"Cold model preparation {load:F1} ms; prepared first tile {Stopwatch.GetElapsedTime(prepared).TotalMilliseconds:F1} ms");
        Require(sample.Tile != null, "Missing short mask");
        using var wider = Frame(1);
        bool early = false;
        var followed = await SubtitleMask.ReadAsync(wider, Title, false, false, true, null, sample.Tile!.Box, default,
            tracked =>
            {
                early = tracked.Tracked && tracked.Tile?.Box.Width > sample.Tile.Box.Width * 2;
                return Task.CompletedTask;
            });
        Require(early && followed.FullRead && followed.Text == Line, "Delayed tracking or incomplete shared frame");
        var unchanged = await SubtitleMask.ReadAsync(wider, Title, false, false, true, null, followed.Tile!.Box,
            default, recent: Line);
        Require(!unchanged.FullRead && unchanged.Tracked, "Repeated full pass on a confirmed caption");
        if (directory != null)
        {
            var fixedArea = new Rect(382, 570, 515, 58);
            var box = SubtitleMask.Selection(fixedArea.BottomRight, fixedArea.TopLeft, new(1280, 720));
            var still = await SubtitleMask.ReadAsync(first, Title, false, false, false, box, null, default);
            SavePair(directory, "fixed", images[1], still.Tile!, fixedArea);
        }
        using var blank = Frame(6);
        var manual = await SubtitleMask.ReadAsync(blank, Title, false, false, false, fixedBox, null, default);
        Require(manual.Tile?.Box == fixedBox && manual.Text == "", "Manual depends on OCR");
        await CheckLifetime(sample, manual);
        await CheckOrder(manual.Tile!);
        await CheckChanges(Frame);
        await CheckDisplay(Frame);
        foreach (bool system in new[] { false, true })
        {
            if (system && Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")) == null)
            {
                Console.WriteLine("SKIP system: no en-US OCR engine");
                continue;
            }
            await CaptionOcr.ReadAsync(first, Title, false, system);
            await CheckStage(system);
            if (!system || Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("zh-Hans-CN")))
            {
                await CheckCredits(system, false, directory);
                await CheckCredits(system, true, null);
            }
            Rect? hint = null;
            int exact = 0, masks = 0;
            for (int i = 0; i < Scenes.Length; i++)
            {
                using var frame = Frame(i);
                var scene = Scenes[i];
                var result = await SubtitleMask.ReadAsync(frame, Title, scene.Web, system, false, null, hint, default);
                Console.WriteLine($"{scene.Id} system={system}: <{result.Text}> {result.Tile?.Box} tracked={result.Tracked}");
                if (scene.Truth == result.Text && result.Text != "") exact++;
                if (scene.Truth == "") Require(result.Text == "", "False dialogue");
                if (scene.Translation == "") Require(result.Tile == null, "False mask");
                else if (!system) Require(result.Tile != null, $"Missing {scene.Id} mask");
                if (result.Tile is not { } tile) continue;
                masks++;
                var area = SubtitleMask.Map(tile.Box, new(0, 0, 1280, 720));
                int y = scene.Web ? 494 : 647;
                int english = scene.Below ? y - 46 : y;
                int chinese = scene.Below ? y : y - 46;
                Require(area.Contains(scene.Web ? 438 : 640, chinese) &&
                    (area.Bottom <= english - 13 || area.Top >= english + 13), "Mask covered English or missed Chinese");
                if (scene.Id == "wide" && hint != null) Require(tile.Box.Width > hint.Value.Width * 2, "Stale width");
                if (scene.Id == "wrapped") Require(area.Top < chinese - 55, "Missed wrapped Chinese");
                hint = tile.Box;
                if (directory != null && !system) SavePair(directory, scene.Id, images[i], tile, area);
            }
            Console.WriteLine($"system={system} exact={exact}/6 masks={masks}/5 false positives=0/2");
            if (!system) Require(exact == 6 && masks == 5, "Bundled scene regression");
            foreach (string mode in system ? new[] { "text", "full" } : new[] { "text", "full", "hint" })
            {
                var times = new List<double>();
                using var process = Process.GetCurrentProcess();
                var cpu = process.TotalProcessorTime;
                var wall = Stopwatch.StartNew();
                int tracked = 0, hits = 0;
                for (int n = 0; n < 24; n++)
                {
                    int i = n % 3;
                    var start = Stopwatch.GetTimestamp();
                    using var frame = Frame(i);
                    if (mode == "text")
                    {
                        if (await CaptionOcr.ReadAsync(frame, Title, false, system) == Line) hits++;
                    }
                    else
                    {
                        var result = await SubtitleMask.ReadAsync(frame, Title, false, system, false, null,
                            mode == "hint" ? hint : null, default);
                        if (result.Tile != null) { hits++; hint = result.Tile.Box; }
                        if (result.Tracked) tracked++;
                    }
                    times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                }
                process.Refresh();
                double usage = (process.TotalProcessorTime - cpu).TotalMilliseconds / wall.Elapsed.TotalMilliseconds;
                times.Sort();
                Console.WriteLine($"{system}/{mode} n=24 hits={hits} tracked={tracked} " +
                    $"median={(times[11] + times[12]) / 2:F1} p95={times[22]:F1} ms cores={usage:F2} workingMiB={process.WorkingSet64 >> 20}");
                if (!system) Require(hits == 24 && (mode != "hint" || tracked > 0), "Tracking regression");
            }
        }
    }

    private static async Task CheckCredits(bool system, bool web, string? directory)
    {
        const int width = 1280, height = 540;
        const string dialogue = "We can still catch the last train if we hurry.";
        var pixels = new byte[width * height * 4];
        var timings = new List<double>();
        int hits = 0, falseMasks = 0, falseText = 0, tracked = 0;
        foreach (bool below in new[] { false, true })
        {
            Rect? hint = null;
            foreach (var (id, name, side, captions) in new[]
            {
                ("plain", false, false, true), ("side", false, true, true), ("both", true, true, true),
                ("cast", true, false, true), ("return", false, false, true), ("end", true, true, false),
                ("name", true, false, false), ("team", false, true, false), ("empty", false, false, false)
            })
            {
                int han = below ? 426 : 383, english = below ? 383 : 426;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, width, height));
                    dc.DrawRectangle(new LinearGradientBrush(Colors.SlateGray, Colors.MidnightBlue, 55),
                        null, new Rect(0, 20, 1240, 407));
                    void Line(string value, int x, int y, int size, Brush brush)
                    {
                        var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                            new Typeface("Segoe UI, Microsoft YaHei UI"), size, brush, 1);
                        var shape = text.BuildGeometry(new Point(x - text.Width / 2, y - text.Height / 2));
                        dc.DrawGeometry(null, new Pen(Brushes.Black, 4), shape);
                        dc.DrawGeometry(brush, null, shape);
                    }
                    if (side) Line("字幕校对  晨星", 162, 304, 35, Brushes.LightSkyBlue);
                    if (name) Line("Morgan Rivers", 615, 351, 42, below ? Brushes.PaleGreen : Brushes.Khaki);
                    if (captions)
                    {
                        Line("要是现在出发我们还能赶上末班车", 615, han, 39, Brushes.White);
                        Line(dialogue, 615, english, 32, Brushes.White);
                    }
                }
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.CopyPixels(pixels, width * 4, 0);
                using var image = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8,
                    width, height, BitmapAlphaMode.Ignore);
                foreach (var near in new Rect?[] { null, hint })
                {
                    long start = Stopwatch.GetTimestamp();
                    var result = await SubtitleMask.ReadAsync(image, "", web, system, false, null, near, default);
                    timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    var box = result.Tile == null ? Rect.Empty : SubtitleMask.Map(result.Tile.Box, new(0, 0, width, height));
                    bool covered = box.Contains(new Rect(330, han - 14, 570, 28)) &&
                        (below ? box.Top >= english + 11 : box.Bottom <= english - 11) && box.Top > 351;
                    if (captions && covered && result.Text == dialogue) hits++;
                    if (result.Tracked) tracked++;
                    if (!captions && result.Tile != null) falseMasks++;
                    if (!captions && result.Text.Length > 0) falseText++;
                    if (!system && directory != null && id == "both" && near == null && result.Tile != null)
                        SavePair(directory, below ? "credits-lower" : "credits", bitmap, result.Tile, box);
                    if (result.Tile != null) hint = result.Tile.Box;
                    if (captions && (!covered || result.Text != dialogue) || !captions && result.Text.Length > 0)
                        Console.WriteLine($"Credits system={system} below={below} {id} near={near != null}: {result.Text} box={box}");
                }
            }
        }
        timings.Sort();
        Console.WriteLine($"Credits system={system} web={web} hits={hits}/20 falseMasks={falseMasks}/16 falseText={falseText}/16 " +
            $"tracked={tracked} median={(timings[17]+timings[18])/2:F1} p95={timings[34]:F1}");
        Require(hits == 20 && falseMasks == 0 && falseText == 0 && (system || tracked > 0), "Credit interference");
    }

    private static async Task CheckStage(bool system)
    {
        if (system && !Windows.Media.Ocr.OcrEngine.IsLanguageSupported(new Windows.Globalization.Language("zh-Hans-CN")))
        {
            Console.WriteLine("SKIP bilingual system coordinates: no zh-Hans-CN OCR");
            return;
        }
        foreach (var (small, tight) in new[] { (false, false), (true, false), (true, true) })
        foreach (bool below in new[] { false, true })
        {
            var rows = new List<Row>();
            var text = await OcrCheck.StageAsync(system, false, below, default, rows, small, tight);
            int w = small ? 640 : 1280, h = small ? 360 : 720;
            var box = SubtitleMask.Locate(rows, text, w, h);
            Console.WriteLine($"Stage system={system} small={small} tight={tight} below={below} mask={box}");
            int top = tight ? 462 : 448;
            if (box == null) Console.WriteLine(string.Join("; ", rows));
            Require(text == OcrCheck.StageLine && box is { } area &&
                area.Contains(438d / 1280, (below ? 494d : top) / 720) &&
                (below ? area.Top >= (top + 10d) / 720 : area.Bottom <= 484d / 720), "Stage boundary");
        }
    }

    private static async Task CheckChanges(Func<int, SoftwareBitmap> frame)
    {
        var source = new SampleWindow();
        source.Show();
        int index = 0, reads = 0;
        long acquired = 0;
        Rect? hint = null;
        var session = new FollowSession(readFrame: async (_, token) =>
        {
            int current = index;
            reads++;
            acquired = Stopwatch.GetTimestamp();
            var previous = hint;
            return await Task.Run(async () =>
            {
                using var image = frame(current);
                return await SubtitleMask.ReadAsync(image, Title, false, false, false, null, previous, token);
            }, token);
        });
        var times = new List<double>();
        var work = new List<double>();
        var target = Program.Target(source);
        try
        {
            long start = Stopwatch.GetTimestamp();
            session.SetMask(target, true);
            while (!session.VisibleMask && Stopwatch.GetElapsedTime(start).TotalSeconds < 3) await Task.Delay(1);
            Require(session.VisibleMask, "First frame not covered");
            Console.WriteLine($"Warm toggle to first visible HWND {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms");
            for (int n = 0; n < 24; n++)
            {
                hint = session.Hint(Stopwatch.GetTimestamp());
                await Task.Delay(n % 4 * 9);
                start = Stopwatch.GetTimestamp();
                index = (index + 1) % 3;
                while (true)
                {
                    var box = session.Hint(Stopwatch.GetTimestamp());
                    if (box != null && (index == 0 ? box.Value.Width < .18 :
                        index == 1 ? box.Value.Width > .3 : box.Value.Y > .85)) break;
                    Require(Stopwatch.GetElapsedTime(start).TotalSeconds < 3, "Missed changed subtitle");
                    await Task.Delay(1);
                }
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                work.Add(Stopwatch.GetElapsedTime(acquired).TotalMilliseconds);
            }
            times.Sort();
            work.Sort();
            Console.WriteLine($"Change to HWND n=24 reads={reads} median={(times[11]+times[12])/2:F1} p95={times[22]:F1} " +
                $"sample to HWND median={(work[11]+work[12])/2:F1} p95={work[22]:F1} ms");
        }
        finally { session.StopMask(); await session.Completion; source.Close(); }
    }

    private static async Task CheckDisplay(Func<int, SoftwareBitmap> frame)
    {
        var source = new SampleWindow();
        source.Show();
        var target = Program.Target(source);
        using var overlay = new MaskOverlay();
        var times = new List<double>();
        try
        {
            Rect? hint = null;
            for (int i = 0; i < 24; i++)
            {
                long start = Stopwatch.GetTimestamp();
                var bounds = MaskOverlay.Bounds(target);
                var result = await Task.Run(async () =>
                {
                    using var image = frame(i % 3);
                    return await SubtitleMask.ReadAsync(image, Title, false, false, false, null, hint, default);
                });
                Require(result.Tile != null, "Exposure: missing tile");
                hint = result.Tile!.Box;
                overlay.Display(target, bounds, result.Tile);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Require(overlay.IsVisible, "No rasterized tile");
            }
            times.Sort();
            Console.WriteLine($"BGRA copy to layered HWND submission n=24 median={(times[11] + times[12]) / 2:F1} p95={times[22]:F1} ms");
        }
        finally { source.Close(); }
    }

    private static void SavePair(string directory, string name, BitmapSource image, MaskTile tile, Rect area)
    {
        var drawing = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.NearestNeighbor);
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
            dc.DrawImage(tile.Pixels, area);
        }
        var after = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        after.Render(drawing);
        UiCapture.Save(image, Path.Combine(directory, $"{name}-before.png"));
        UiCapture.Save(after, Path.Combine(directory, $"{name}-after.png"));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    private static async Task CheckOrder(MaskTile tile)
    {
        var source = new SampleWindow { Left = 90, Top = 90 };
        source.Show();
        var target = Program.Target(source);
        var bounds = MaskOverlay.Bounds(target);
        using var overlay = new MaskOverlay();
        var dialog = new Window { Left = 50, Top = 50, Width = 900, Height = 600, Title = "Covering dialog", ShowActivated = false };
        void Raise(nint hwnd) => Require(SetWindowPos(hwnd, 0, 0, 0, 0, 0, 0x13), "Raise failed");
        bool Above(nint a, nint b)
        {
            for (int i = 0; i < 256 && b != 0; i++)
            {
                b = GetWindow(b, 3);
                if (b == a) return true;
            }
            return false;
        }
        try
        {
            Raise(target.Handle);
            foreach (bool pin in new[] { false, true })
            {
                int behind = 0;
                for (int i = 0; i < 12; i++)
                {
                    overlay.Pin(target, bounds, tile.Box, tile, pin ? target.Handle : 0);
                    Raise(target.Handle);
                    await Task.Delay(10);
                    if (!Above(overlay.Handle, target.Handle)) behind++;
                }
                Console.WriteLine($"Simulated player raises pinned={pin}: behind={behind}/12 at requested 10ms");
                if (pin) Require(behind == 0, "Fixed mask fell behind player");
            }
            // An activating dialog can return focus to an unrelated window above the sample on Hide.
            dialog.Show();
            var cover = new WindowInteropHelper(dialog).Handle;
            Raise(cover);
            overlay.Pin(target, bounds, tile.Box, tile, target.Handle);
            Require(Above(cover, overlay.Handle) && Above(overlay.Handle, target.Handle) &&
                (GetWindowLong(overlay.Handle, -20) & 8) == 0, "Fixed layer covered dialog");
            dialog.Height = 100;
            dialog.UpdateLayout();
            overlay.Pin(target, bounds, tile.Box, tile, target.Handle);
            Require(Above(overlay.Handle, cover) && (GetWindowLong(overlay.Handle, -20) & 8) != 0,
                "Non-overlapping dialog prevented re-pin");
            dialog.Height = 600;
            dialog.UpdateLayout();
            overlay.Pin(target, bounds, tile.Box, tile, target.Handle);
            Require(Above(cover, overlay.Handle) && Above(overlay.Handle, target.Handle), "Returning dialog was obscured");
            dialog.Hide();
            overlay.Pin(target, bounds, tile.Box, tile, target.Handle);
            Require((GetWindowLong(overlay.Handle, -20) & 8) != 0, "Did not re-pin after dialog");
            overlay.Pin(target, bounds, tile.Box, tile, 0);
            Require((GetWindowLong(overlay.Handle, -20) & 8) == 0, "Mask stayed above other applications");
        }
        finally { dialog.Close(); source.Close(); }
    }

    private static async Task CheckLifetime(CaptionFrame sample, CaptionFrame manual)
    {
        var source = new SampleWindow();
        source.Show();
        var target = Program.Target(source);
        var input = Channel.CreateUnbounded<CaptionFrame>();
        int reads = 0;
        var session = new FollowSession(readFrame: async (_, token) =>
        {
            reads++;
            return await input.Reader.ReadAsync(token);
        });
        session.MaskFailed += message => Console.WriteLine(message);
        try
        {
            session.SetMask(target, true, choose: true);
            Require(Application.Current.Windows.OfType<Window>().Any(w => w.Title == "框选中文字幕" && w.IsVisible),
                "Missing selection surface");
            session.StopMask();
            Require(!Application.Current.Windows.OfType<Window>().Any(w => w.Title == "框选中文字幕"), "Stale selection surface");
            session.SetMask(target, true);
            input.Writer.TryWrite(sample);
            await Until(() => session.VisibleMask, "standalone mask");
            var overlay = session.OverlayWindow!;
            int style = GetWindowLong(overlay.Handle, -20);
            Require((style & 0x08080020) == 0x08080020, "Mask not layered, passive and click-through");
            var clock = Stopwatch.StartNew();
            double hidden = 0;
            overlay.Hidden += () => hidden = clock.Elapsed.TotalMilliseconds;
            input.Writer.TryWrite(new(""));
            await Until(() => reads >= 2, "blank frame");
            Require(session.VisibleMask && session.History.Lines.Count == 0 && !session.Learning.Enabled, "Blank/standalone isolation");
            await Until(() => !session.VisibleMask, "independent expiry while stalled");
            Console.WriteLine($"Blank + stalled OCR: observed visible to hidden {hidden:F1} ms");
            Require(hidden is > 0 and <= 300 && session.Hint(Stopwatch.GetTimestamp() + Stopwatch.Frequency * 2) == null, "Renewed blank");
            input.Writer.TryWrite(sample);
            await Until(() => session.VisibleMask, "rediscovery");
            input.Writer.TryWrite(new(Line));
            clock.Restart();
            await Until(() => !session.VisibleMask, "English-only frame");
            Console.WriteLine($"English-only queued to hidden {hidden:F1} ms");
            Require(hidden < 250, "English-only waited for expiry");
            session.Start(target);
            int previous = reads;
            input.Writer.TryWrite(sample);
            await Until(() => session.VisibleMask && session.History.Lines.Count == 1, "shared frame");
            Require(reads == previous + 1, "Duplicate reads");
            session.Stop();
            Require(session.MaskTarget == target && !session.Live, "Independent lifetime");
            int snapshots = reads;
            clock.Restart();
            session.SetMask(target, true, manual.Tile!.Box);
            Require(session.VisibleMask && reads == snapshots, "Backing waited for snapshot");
            Console.WriteLine($"Fixed selection to opaque HWND {clock.Elapsed.TotalMilliseconds:F2} ms");
            input.Writer.TryWrite(manual);
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            session.SetMask(target, true, choose: true);
            var picker = Application.Current.Windows.OfType<Window>().Single(w => w.Title == "框选中文字幕");
            picker.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(picker),
                Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
            Require(!picker.IsVisible && session.VisibleMask && session.ManualBox == manual.Tile.Box, "Escape lost selection");
            foreach (var caption in new[] { "The first line.", "Another line.", "", "Last line." })
            {
                source.Captions.Text = caption;
                await Task.Delay(135);
                Require(session.VisibleMask && reads == snapshots + 1, "Fixed mode captured again or expired");
            }
            source.Left += 48;
            source.Width += 128;
            await Task.Delay(160);
            Require(session.VisibleMask && reads == snapshots + 1, "Movement recaptured fixed region");
            var expected = SubtitleMask.Map(manual.Tile.Box, MaskOverlay.Bounds(target));
            Require(GetWindowRect(session.OverlayWindow!.Handle, out var actual) && Math.Abs(actual.Left - expected.Left) < 2 &&
                Math.Abs(actual.Right - expected.Right) < 2 && Math.Abs(actual.Top - expected.Top) < 2 &&
                Math.Abs(actual.Bottom - expected.Bottom) < 2, "Fixed region did not scale");
            source.Hide();
            await Until(() => !session.VisibleMask, "fixed hide");
            source.Show();
            await Until(() => session.VisibleMask, "fixed restore");
            Require(reads == snapshots + 1, "Restore took another snapshot");
            Console.WriteLine($"Fixed standalone captures: {reads - snapshots} (changes, blank, resize, hide/restore)");
            session.Start(target);
            input.Writer.TryWrite(sample);
            await Until(() => session.History.Current != null, "fixed mode follow English");
            session.Stop();
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            Require(session.VisibleMask && session.ManualBox == manual.Tile.Box, "Stopping follow lost fixed mask");
            session.StopMask();
            session.ToggleMask(target, true);
            Require(session.ManualBox == manual.Tile.Box && session.VisibleMask, "Shortcut did not restore selection");
            session.StopMask();
            session.ChangeSource(new VideoWindow(0, 0, "Other source"));
            session.ToggleMask(target, true);
            Require(session.ManualBox == null, "Selection restored after source change");
            session.StopMask();
            session.Start(target);
            session.SetMask(target, true, manual.Tile.Box);
            int before = reads;
            await Until(() => reads > before, "shared fixed read");
            session.Stop();
            input.Writer.TryWrite(manual);
            await session.Completion.WaitAsync(TimeSpan.FromSeconds(2));
            Require(reads == before + 1 && session.VisibleMask && session.History.Lines.Count == 0,
                "Stopping follow during first texture duplicated capture or recorded a late result");
            source.Title += " changed";
            await Until(() => session.MaskTarget == null, "fixed mask source change");
            source.Title = target.Title;
            session.Start(target);
            session.SetMask(target, false);
            input.Writer.TryWrite(sample);
            await Until(() => session.VisibleMask, "temporary mask");
            session.Stop();
            Require(session.MaskTarget == null && !session.VisibleMask, "Temporary persisted");
            var late = new TaskCompletionSource<CaptionFrame>();
            var stale = new FollowSession(readFrame: (_, _) => late.Task);
            stale.SetMask(target, true);
            await Task.Delay(60);
            stale.StopMask();
            late.SetResult(sample);
            await stale.Completion;
            Require(!stale.VisibleMask && stale.History.Lines.Count == 0, "Late frame rendered");
            var another = new SampleWindow();
            another.Show();
            var delayed = new TaskCompletionSource<CaptionFrame>();
            var switching = new FollowSession(readFrame: (window, token) =>
                window == target ? delayed.Task : Task.FromCanceled<CaptionFrame>(new CancellationToken(true)));
            switching.SetMask(target, true);
            await Task.Delay(50);
            var draining = switching.Completion;
            switching.Start(Program.Target(another));
            delayed.SetResult(sample);
            await draining;
            Require(switching.MaskTarget == null && !switching.VisibleMask && switching.History.Lines.Count == 0,
                "Late frame survived source switch");
            switching.Stop();
            await switching.Completion;
            another.Close();
            var denied = new FollowSession(readFrame: (_, _) => throw new UnauthorizedAccessException());
            denied.SetMask(target, true);
            await denied.Completion;
            Require(denied.MaskTarget == null, "Denied capture kept mask");
            session.SetMask(target, true);
            source.Hide();
            await Until(() => session.MaskTarget == null, "hidden window");
            Console.WriteLine("PASS native overlay styles, stalled expiry, English clearing, shared read, movement, hide and late stop");
        }
        finally
        {
            session.StopMask();
            session.Stop();
            await session.Completion;
            source.Close();
        }
    }
}
