using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
        var sample = await SubtitleMask.ReadAsync(first, Title, false, false, false, null, null, default);
        Require(sample.Tile != null, "Missing short mask");
        using var blank = Frame(6);
        var manual = await SubtitleMask.ReadAsync(blank, Title, false, false, false, fixedBox, null, default);
        Require(manual.Tile?.Box == fixedBox && manual.Text == "", "Manual depends on OCR");
        await CheckLifetime(sample, manual);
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

    private static async Task CheckDisplay(Func<int, SoftwareBitmap> frame)
    {
        var source = new SampleWindow();
        source.Show();
        var target = Program.Target(source);
        var overlay = new MaskOverlay();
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
                await overlay.Dispatcher.InvokeAsync(overlay.UpdateLayout, DispatcherPriority.ApplicationIdle);
                var root = (FrameworkElement)overlay.Content;
                var pixels = UiCapture.Render(root, null);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Require(pixels.PixelWidth > 0 && pixels.PixelHeight > 0, "No rasterized tile");
            }
            times.Sort();
            Console.WriteLine($"BGRA copy to WPF overlay raster n=24 median={(times[11] + times[12]) / 2:F1} p95={times[22]:F1} ms");
        }
        finally { overlay.Close(); source.Close(); }
    }

    private static void SavePair(string directory, string name, BitmapSource image, MaskTile tile, Rect area)
    {
        var drawing = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(drawing, BitmapScalingMode.NearestNeighbor);
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawImage(image, new Rect(0, 0, 1280, 720));
            dc.DrawImage(tile.Pixels, area);
        }
        var after = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
        after.Render(drawing);
        UiCapture.Save(image, Path.Combine(directory, $"{name}-before.png"));
        UiCapture.Save(after, Path.Combine(directory, $"{name}-after.png"));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint hwnd, int index);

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
            var overlay = Application.Current.Windows.OfType<MaskOverlay>().Single();
            int style = GetWindowLong(new WindowInteropHelper(overlay).Handle, -20);
            Require((style & 0x08080020) == 0x08080020 && !overlay.IsActive, "Mask not layered, passive and click-through");
            var clock = Stopwatch.StartNew();
            double hidden = 0;
            overlay.IsVisibleChanged += (_, _) => { if (!overlay.IsVisible) hidden = clock.Elapsed.TotalMilliseconds; };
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
            session.SetMask(target, true, manual.Tile!.Box);
            input.Writer.TryWrite(manual);
            await Until(() => session.VisibleMask, "fixed mask");
            await Task.Delay(360);
            Require(session.VisibleMask, "Manual expired");
            source.Left += 48;
            await Until(() => !session.VisibleMask, "movement");
            input.Writer.TryWrite(manual);
            await Until(() => session.VisibleMask, "manual restored");
            session.StopMask();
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
