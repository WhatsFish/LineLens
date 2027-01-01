using System.Diagnostics;
using System.IO;
using LineLens;

internal static class BrowserCheck
{
    public static async Task PlayAsync(string browser)
    {
        var relative = browser == "chrome" ? @"Google\Chrome\Application\chrome.exe" : @"Microsoft\Edge\Application\msedge.exe";
        var roots = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.LocalApplicationData };
        var exe = roots.Select(root => Path.Combine(Environment.GetFolderPath(root), relative)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException($"Cannot find {browser}.");
        var folder = Directory.CreateTempSubdirectory("LineLens-Web-");
        try
        {
            await VideoCheck.CreateVideoAsync(folder.FullName, "We decided to call\nit a day.", "");
            var page = Path.Combine(folder.FullName, "watch.html");
            string token = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(page, $$"""
                <!doctype html>
                <meta charset="utf-8">
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; media-src file:; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
                <style>
                  body { margin: 2vw; color: white; background: #17191c; font: 20px 'Segoe UI' }
                  main { display: grid; grid-template-columns: 62vw 1fr; gap: 3vw }
                  video { width: 100%; display: block }
                  section { text-align: center }
                  h1 { font-size: 29px }
                  aside p { padding: 36px 18px; background: #394655 }
                </style>
                <main>
                  <section>
                    <video autoplay muted loop src="subtitles.mp4"></video>
                    <h1>A quiet walk through the city</h1>
                    <div>Subscribe</div>
                  </section>
                  <aside>Up next
                    <p>Discover the old market</p><p>Morning on the river</p>
                    <p>Behind the scenes</p><p>More from this channel</p>
                  </aside>
                </main>
                <script>
                  const video = document.querySelector('video');
                  function frame(_, info) {
                    const stage = info.mediaTime < 4 ? 'lines' : 'blank';
                    if (info.mediaTime % 4 > 0.3)
                      document.title = `A quiet walk through the city - {{token}} - ${stage}`;
                    video.requestVideoFrameCallback(frame);
                  }
                  video.requestVideoFrameCallback(frame);
                </script>
                """);
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                ArgumentList =
                {
                    $"--user-data-dir={Path.Combine(folder.FullName, "profile")}", "--guest", "--no-first-run",
                    "--no-default-browser-check", "--disable-sync", "--disable-extensions", "--disable-background-mode",
                    "--disable-background-networking", "--disable-component-update", "--proxy-server=127.0.0.1:9",
                    // Chromium can suspend video frame callbacks while another test window covers the page.
                    "--disable-backgrounding-occluded-windows", "--disable-features=CalculateNativeWinOcclusion",
                    "--host-resolver-rules=MAP * ~NOTFOUND", "--window-size=1260,990", "--new-window", new Uri(page).AbsoluteUri
                }
            };
            using var process = Process.Start(start) ?? throw new InvalidOperationException($"Cannot start {browser}.");
            try
            {
                var lines = await ReadAsync("lines");
                var blank = await ReadAsync("blank");
                if (lines != "We decided to call it a day." || blank != "")
                    throw new InvalidOperationException("Expected the two caption lines followed by no subtitle.");
                Console.WriteLine($"PASS {browser}: left player, page title and recommendations");

                async Task<string> ReadAsync(string stage)
                {
                    var timer = Stopwatch.StartNew();
                    while (!process.HasExited && timer.Elapsed < TimeSpan.FromSeconds(20))
                    {
                        await Task.Delay(100);
                        process.Refresh();
                        if (process.MainWindowHandle != 0 && VideoWindow.Describe(process.MainWindowHandle) is { } target
                            && target.ProcessId == process.Id && target.Title.Contains($"{token} - {stage}"))
                        {
                            var frame = await new FollowSession().ReadOnceAsync(target, default);
                            if (stage == "lines")
                            {
                                if (frame.Anchor == null || frame.Still == null || await frame.Still.Jpeg is not { } jpeg)
                                    throw new InvalidOperationException("Missing browser still or OCR anchor");
                                var bitmap = System.Windows.Media.Imaging.BitmapFrame.Create(new MemoryStream(jpeg));
                                StudyCheck.Require(bitmap.PixelWidth <= 960 && Math.Abs(bitmap.PixelWidth * 9 - bitmap.PixelHeight * 16) <= 20,
                                    "Browser crop bounds");
                                Console.WriteLine($"{browser}: anchored JPEG {bitmap.PixelWidth}x{bitmap.PixelHeight}");
                            }
                            else StudyCheck.Require(frame.Still == null, "Saved blank browser frame");
                            return frame.Text;
                        }
                    }
                    throw new TimeoutException($"No controlled {browser} video frame for {stage}.");
                }
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.CloseMainWindow();
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
