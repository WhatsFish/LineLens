using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;
using LineLens;

internal static class VideoCheck
{
    private static readonly string[] Lines = ["See you tomorrow.", "We decided to call\nit a day."];

    internal static Task<string> CreateVideoAsync(string folder, params string[] lines) =>
        CreateVideoAsync(folder, TimeSpan.FromSeconds(4), lines);

    internal static async Task<string> CreateVideoAsync(string folder, TimeSpan duration, string[] lines)
    {
        var composition = new MediaComposition();
        foreach (var line in lines)
        {
            var scene = new Grid { Background = Brushes.MidnightBlue };
            scene.Children.Add(new TextBlock
            {
                Text = line, FontFamily = new FontFamily("Segoe UI"), FontSize = 54,
                Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 84)
            });
            scene.Measure(new Size(1280, 720));
            scene.Arrange(new Rect(0, 0, 1280, 720));
            var bitmap = new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(scene);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            var path = Path.Combine(folder, $"{composition.Clips.Count}.png");
            using (var output = File.Create(path)) png.Save(output);
            var image = await StorageFile.GetFileFromPathAsync(path);
            composition.Clips.Add(await MediaClip.CreateFromImageFileAsync(image, duration));
        }
        var destination = await StorageFolder.GetFolderFromPathAsync(folder);
        var file = await destination.CreateFileAsync("subtitles.mp4");
        var failure = await composition.RenderToFileAsync(file, MediaTrimmingPreference.Precise,
            MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p));
        if (failure != TranscodeFailureReason.None)
            throw new InvalidOperationException($"MP4 encoding failed: {failure}");
        return file.Path;
    }

    public static async Task PlayAsync()
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-");
        var player = new MediaElement { LoadedBehavior = MediaState.Manual };
        var window = new Window { Content = player, Title = "LineLens MP4 check", Width = 960, Height = 580 };
        try
        {
            var path = await CreateVideoAsync(folder.FullName, Lines);
            window.Show();
            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.MediaOpened += (_, _) => opened.TrySetResult();
            player.MediaFailed += (_, e) => opened.TrySetException(e.ErrorException);
            player.Source = new Uri(path);
            player.Play();
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var timer = Stopwatch.StartNew();
            var follow = new FollowSession();
            var book = new Notebook(Path.Combine(folder.FullName, "test.sqlite"));
            for (int i = 0; i < Lines.Length; i++)
            {
                while (player.Position.TotalSeconds < 4 * i + 1)
                {
                    if (timer.Elapsed > TimeSpan.FromSeconds(12)) throw new TimeoutException("Playback stalled.");
                    await Task.Delay(50);
                }
                var frame = await follow.ReadOnceAsync(Program.Target(window), default);
                StudyCheck.Require(frame.Text == Lines[i].Replace('\n', ' ') && frame.Still != null, "Missing playback frame");
                follow.History.Record(frame.Text, DateTimeOffset.Now, still: frame.Still);
            }
            var first = follow.History.Lines.First();
            var entry = NotebookEntry.Create(new("词汇", "tomorrow", "明天"), first.Text);
            await book.SaveAsync(entry, first.Still);
            var saved = await book.LoadStillAsync(book.Stills[entry.Id]);
            var original = await first.Still!.Jpeg;
            var current = await follow.History.Current!.Still!.Jpeg;
            StudyCheck.Require(saved.HasValue && saved.Value.Source == window.Title &&
                original != null && current != null && saved.Value.Jpeg.SequenceEqual(original) &&
                !saved.Value.Jpeg.SequenceEqual(current), "Delayed star lost original frame");
            Console.WriteLine("PASS video: local MP4, delayed star retained the first of two distinct JPEG frames");
        }
        finally
        {
            player.Close();
            window.Close();
            folder.Delete(recursive: true);
        }
    }
}
