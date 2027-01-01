using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using LineLens;
using Windows.Graphics.Imaging;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--source"])
            return new Application().Run(new SampleWindow { ShowActivated = true, Title = "LineLens · 本地测试视频" });
        if (args is ["--home-ready"]) return ViewingCheck.Startup();

        CheckRules();
        FollowCheck.CheckCoreAsync().GetAwaiter().GetResult();
        WordCheck.CheckRules();
        CardCheck.CheckRules();
        LearningCheck.CheckRules();
        StudyCheck.CheckAddresses();
        ViewingCheck.CheckBindings();
        UpdateCheck.RulesAsync().GetAwaiter().GetResult();
        if (args is ["--models"])
        {
            ModelCheck.RunAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--maimemo"])
        {
            MaiMemoCheck.RunAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--notebook"])
        {
            NotebookCheck.RunAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--study-replay", var input])
        {
            StudyEvaluation.Replay(input);
            return 0;
        }
        if (args is ["--study-eval", var output])
        {
            StudyEvaluation.RunAsync(output).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--study-eval", var file, var provider, var model])
        {
            StudyEvaluation.EvaluateAsync(file, provider, model).GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--study-fixture", "chat" or "responses", var capture])
        {
            StudyEvaluation.FixtureAsync(capture, args[1] == "chat").GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--cards"])
        {
            CardCheck.CheckRequestsAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (args is ["--learning"])
        {
            LearningCheck.CheckProtocolAsync().GetAwaiter().GetResult();
            LearningCheck.CheckLifetimeAsync().GetAwaiter().GetResult();
            return 0;
        }
        if (args.Length == 0) return 0;
        if (args is not (["--models-ui" or "--tour-ui"] or ["--models-ui" or "--tour-ui", _]
            or ["--mask"] or ["--mask", _] or ["--ocr"] or ["--ocr-eval", "create" or "system" or "tiny" or "en" or "small", _, "development" or "holdout"]
            or ["--live"] or ["--live", _] or ["--video"] or ["--browser", "chrome" or "edge"]
            or ["--notebook-scenes" or "--notebook-ui" or "--watch-ui" or "--controls-ui"] or ["--notebook-scenes" or "--notebook-ui" or "--watch-ui" or "--controls-ui", _]
            or ["--study"] or ["--study", _] or ["--image" or "--image-prefix", _, _] or ["--magpie"] or ["--discover"]
            or ["--words" or "--follow" or "--learning-ui" or "--learning-ui-local" or "--density" or "--cards-ui"]
            or ["--magpie" or "--words" or "--follow" or "--learning-ui" or "--density" or "--cards-ui", _] or ["--tray" or "--tray-local"]))
        {
            Console.Error.WriteLine("Models: --models | --models-ui [screenshot directory] | --tour-ui [screenshot directory] | --study-fixture chat|responses new.jsonl | --study-eval new.jsonl [preset-id model-id] (live model)");
            Console.Error.WriteLine("Checks [--ocr | --mask [screenshot directory] | --ocr-eval create|system|tiny|en|small directory development|holdout | --live [screenshot.png] | --video | --browser chrome|edge | --study [screenshot.png] | --image file.png expected | --image-prefix file.png prefix | --magpie [screenshot directory] | --discover | --words [screenshot directory] | --follow [screenshot directory] | --tray | --tray-local | --learning | --learning-ui [screenshot directory] | --learning-ui-local | --density [screenshot directory] | --cards | --cards-ui [screenshot directory] | --notebook | --notebook-ui [screenshot directory] | --maimemo | --watch-ui [screenshot directory] | --controls-ui [screenshot directory] | --home-ready | --study-replay existing.jsonl | --study-eval new.jsonl (live model)]");
            return 2;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Task? run = null;
        app.Startup += (_, _) =>
        {
            run = args[0] switch
            {
                "--tour-ui" => TourCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--models-ui" => ModelSettingsCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--ocr" => OcrCheck.CheckBundledAsync(),
                "--mask" => MaskCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--ocr-eval" => OcrCheck.RunAsync(args[1], args[2], args[3] == "holdout"),
                "--video" => VideoCheck.PlayAsync(),
                "--browser" => BrowserCheck.PlayAsync(args[1]),
                "--study" => StudyCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--image" or "--image-prefix" => CheckImageAsync(args[1], args[2], args[0] == "--image-prefix"),
                "--magpie" => StudyCheck.CheckMagpieAsync(args.ElementAtOrDefault(1)),
                "--words" => WordCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--cards-ui" => CardUiCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--notebook-ui" => NotebookUiCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--notebook-scenes" => NotebookUiCheck.Scenes(args.ElementAtOrDefault(1)),
                "--watch-ui" => ViewingCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--controls-ui" => ControlsCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--follow" => FollowCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--tray" => TrayCheck.RunAsync(),
                "--tray-local" => TrayCheck.RunAsync(registerShortcut: false),
                "--learning-ui" => LearningUiCheck.RunAsync(args.ElementAtOrDefault(1)),
                "--learning-ui-local" => LearningUiCheck.RunAsync(null, capture: false),
                "--density" => LearningUiCheck.DensityAsync(args.ElementAtOrDefault(1)),
                "--discover" => StudyCheck.CheckDiscoveryAsync(),
                _ => CheckWindowsAsync(args.ElementAtOrDefault(1))
            };
            run.ContinueWith(_ => app.Shutdown(), TaskScheduler.FromCurrentSynchronizationContext());
        };
        app.Run();
        run!.GetAwaiter().GetResult();
        return 0;
    }

    private static void Expect(string expected, string actual)
    {
        if (actual != expected)
            throw new InvalidOperationException($"Expected <{expected}>, got <{actual}>.");
    }

    private static async Task CheckImageAsync(string path, string expected, bool prefix)
    {
        using var input = File.OpenRead(path);
        using var stream = input.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var image = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        var actual = await CaptionOcr.ReadAsync(image, "", web: false, useSystem: false);
        if (prefix ? expected.Length == 0 || !actual.StartsWith(expected, StringComparison.Ordinal) : actual != expected)
            throw new InvalidOperationException($"Caption mismatch: expected {expected.Length} characters; got {actual.Length}.");
        Console.WriteLine($"PASS local image {image.PixelWidth}x{image.PixelHeight}: exact {(prefix ? "prefix" : "caption")} ({actual.Length} characters total)");
    }

    private static void CheckRules()
    {
        Expect("", Subtitles.EnglishRow("感觉就像是从瓶底爬出来"));
        Expect("Doesn't help much.", Subtitles.EnglishRow("‡ž‡ùAJıðŁÆÎ1†4#ÉJ Doesn't help much."));
        Expect("tens of thousands", Subtitles.EnglishRow("tens ¿of thousands"));
        Expect("", Subtitles.EnglishRow("01:24 / 23:04"));
        foreach (var code in new[] { "TIN6-518)", "TR6-518)", "RTS-94", "TING -51N", "TIG - 51N", "RTS -944", "ABC–123" })
            Expect("", Subtitles.EnglishRow(code));
        foreach (var line in new[] { "No!", "Call 911!", "We're on I-95.", "The plate is RTS-94.", "I'M 25." })
            Expect(line, Subtitles.EnglishRow(line));
        static Row Line(string text, int y, int x = 400) => new(text, new Rect(x, y, 200, 24));
        static string Read(params Row[] rows) => Subtitles.Select(rows, 1000, 200, "A walk in the park - Browser");
        Expect("We decided to call it a day.", Read(Line("it a day.", 96), Line("We decided to call", 58),
            Line("今天就到这里。", 134), Line("Settings", 162), Line("Watermark", 12, 10)));
        Expect("", Read(Line("Subscribe", 165), Line("A walk in the park", 130), Line("App | Video", 90)));
        Expect("Turn around!", Read(Line("Turn around!", 130), Line("Other words", 10)));
        Expect("Save me!", Read(Line("Save me!", 130)));
        var spoken = new Row("We should take the bridge.", new Rect(225, 430, 550, 32));
        var translationRow = new Row("我们应该走桥上。", new Rect(290, 380, 420, 42));
        var leftCredit = new Row("校对", new Rect(219, 320, 62, 38));
        var mask = SubtitleMask.Locate([spoken, translationRow, leftCredit], spoken.Text, 1000, 560);
        if (mask == null || mask.Value.Y * 560 < leftCredit.Box.Bottom)
            throw new InvalidOperationException("Unrelated side credit extended the wrapped subtitle");
        List<Row> splitDialogue = [new("Maybe", new Rect(455, 398, 90, 32)), spoken];
        if (Subtitles.RemoveCredits(splitDialogue, [translationRow with { Box = new Rect(290, 470, 420, 42) }], 1000, 600, 0))
            throw new InvalidOperationException("Short English lead-in was removed as a credit");
        Row[] page = [Line("A walk in the park", 540, 230), Line("Subscribe", 600, 230), Line("Up next", 310, 720)];
        static string Web(params Row[] rows) => Subtitles.Select(rows, 1000, 800, "A walk in the park - Browser", web: true);
        Expect("", Web(page));
        Expect("We decided to call it a day.", Web([.. page, Line("it a day.", 320, 230), Line("We decided to call", 280, 230)]));
        Expect("See you tomorrow.", Web(Line("See you tomorrow.", 635)));
        var first = new Row("We decided to call", new Rect(271, 450, 414, 28));
        var second = new Row("it a day.", new Rect(270, 484, 202, 31));
        var metadata = Line("Discover more videos", 655, 400);
        Expect("We decided to call it a day.", Web(first, second, metadata, Line("5:53 / 30:59", 510, 110)));
        Expect("We decided to call it a day.", Web(first, second, metadata, Line("A walk in the park", 540, 70)));
        Expect(first.Text, Web(first, second with { Box = new Rect(155, 484, 202, 31) }));
        Expect("", Read(Line("Off center", 130, 230)));
        var lead = new Row("Wait --", new Rect(170, 100, 90, 20));
        var sentence = new Row("Did we leave the light on?", new Rect(280, 100, 410, 26));
        Expect("Wait -- Did we leave the light on?", Read(sentence, lead));
        Expect(sentence.Text, Read(sentence, lead with { Text = "Settings" }));
        Expect(sentence.Text, Read(sentence, lead with { Box = new Rect(100, 100, 90, 20) }));
        Expect(sentence.Text, Read(sentence, lead with { Box = new Rect(170, 119, 90, 20) }));
        Expect("Wait -- Did we leave the light on?", Web(sentence, lead));
        Expect("", Web(Line("1.2M views 2 days ago", 520), Line("42K subscribers", 575)));
        Expect("Let's call it a day.", Web(Line("今天收工吧。\nLet's call it a day.", 315)));
        Expect("No!", Web(Line("No!\n不！", 315)));
        Expect("", Web(Line("我的频道 Channel", 315)));
        var combined = new Row("L3t5 Go", new Rect(150, 280, 360, 50));
        var translation = Line("现在走吧。", 280, 230);
        var separate = Line("Let's go.", 306, 230);
        List<Row> merged = [combined];
        SystemOcr.SeparateBilingual(merged, [translation, separate], [translation], 1000);
        if (merged.Single() != separate) throw new InvalidOperationException("English protection still spans both lines");
        merged = [combined];
        SystemOcr.SeparateBilingual(merged, [translation, Line("Outside", 340, 230)], [translation], 1000);
        if (merged.Single() != combined) throw new InvalidOperationException("Unrelated line used as English evidence");
        byte[] strokes = new byte[60 * 20];
        var hyphen = new Rect(12, 8, 10, 4);
        for (int y = 9; y <= 10; y++)
            Array.Fill(strokes, (byte)255, y * 60 + 13, 8);
        if (SystemOcr.HasSecondDash(hyphen, strokes, 60)) throw new InvalidOperationException("Doubled a single hyphen");
        for (int y = 9; y <= 10; y++)
            Array.Fill(strokes, (byte)255, y * 60 + 25, 8);
        if (!SystemOcr.HasSecondDash(hyphen, strokes, 60)) throw new InvalidOperationException("Missed a second hyphen");
        for (int y = 4; y < 16; y++) strokes[y * 60 + 29] = 255;
        if (SystemOcr.HasSecondDash(hyphen, strokes, 60)) throw new InvalidOperationException("Treated a letter as a hyphen");
        Console.WriteLine("PASS offline: cleanup, geometry, ordering, controls, page title and browser layout");
    }

    internal static VideoWindow Target(Window window) =>
        VideoWindow.Describe(new WindowInteropHelper(window).Handle)
            ?? throw new InvalidOperationException("Test window unavailable.");

    internal static async Task CheckFrameAsync(Window window, string name, string expected) =>
        Expect(expected, await ReadFrameAsync(Target(window), name));

    internal static async Task<string> ReadFrameAsync(VideoWindow target, string name)
    {
        var timer = Stopwatch.StartNew();
        using var image = await WindowCapture.SnapshotAsync(target);
        long capture = timer.ElapsedMilliseconds;
        var result = await CaptionOcr.ReadAsync(image, target.Title, target.IsBrowser, useSystem: false);
        Console.WriteLine($"{name} {image.PixelWidth}x{image.PixelHeight}: <{result}> " +
            $"(WGC {capture} ms, OCR {timer.ElapsedMilliseconds - capture} ms)");
        return result;
    }

    private static async Task CheckWindowsAsync(string? screenshot)
    {
        var sample = new SampleWindow();
        sample.Show();
        foreach (var (name, text, expected) in new[]
        {
            ("single", "See you tomorrow.", "See you tomorrow."),
            ("two lines", "We decided to call\nit a day.", "We decided to call it a day."),
            ("bilingual", "See you tomorrow.\n明天见。", "See you tomorrow."),
            ("Chinese above", "明天见。\nSee you tomorrow.", "See you tomorrow."),
            ("Chinese only", "感觉就像是从瓶底爬出来", ""),
            ("blank", "", ""),
            ("player controls", "Settings", "")
        })
        {
            sample.Captions.Text = text;
            await Task.Delay(350);
            await CheckFrameAsync(sample, name, expected);
        }

        sample.Close();
        await OutlinedCheck.RunAsync();
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), $"LineLens-{Guid.NewGuid():N}.dat"));
        var main = new MainWindow(store, null);
        main.Show();
        if (main.Capture.IsEnabled) throw new InvalidOperationException("No window should be preselected.");
        StudyCheck.Click(main.Sample);
        await Task.Delay(450);
        await main.ReadCaptionAsync();
        Console.WriteLine($"UI: {main.Result.Text} ({main.Status.Text})");
        Expect("We decided to call it a day.", main.Result.Text);
        if (screenshot != null) await ScreenshotAsync(main, screenshot);
        var selected = Application.Current.Windows.OfType<SampleWindow>().Single();
        selected.Title = "Changed test window";
        await main.ReadCaptionAsync();
        Expect("", main.Result.Text);
        if (!main.Status.Text.Contains("重新选择")) throw new InvalidOperationException(main.Status.Text);
        selected.Close();
        await main.ReadCaptionAsync();
        if (!main.Status.Text.Contains("重新选择")) throw new InvalidOperationException(main.Status.Text);
        Console.WriteLine("PASS changed/closed window: cleared result and requested reselection");
        main.Close();
        Console.WriteLine("PASS live: selected-window capture, OCR and WPF sample");
    }

    internal static async Task ScreenshotAsync(Window main, string path)
    {
        await Task.Delay(350);
        if (UiCapture.Offscreen)
        {
            var root = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(main, 0);
            UiCapture.Save(UiCapture.Render(root, main.Background), path);
            return;
        }
        using var image = await WindowCapture.SnapshotAsync(Target(main));
        using var output = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite);
        using var stream = output.AsRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(image);
        await encoder.FlushAsync();
    }
}
