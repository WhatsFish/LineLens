using System.IO;
using Microsoft.ML.OnnxRuntime;
using Windows.Graphics.Imaging;

namespace LineLens;

internal static class CaptionOcr
{
    // Warm only on the viewing path. No window or frame is needed to load the model.
    private static readonly Lazy<PaddleOcr> Bundled = new(() => new PaddleOcr());
    private static readonly Lazy<Task> Preparation = new(() => Task.Run(() =>
    {
        try { _ = Bundled.Value; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or TypeInitializationException
            or EntryPointNotFoundException or IOException or InvalidDataException or UnauthorizedAccessException or OnnxRuntimeException)
        {
            // Lazy preserves the original exception for the first user-initiated read.
            System.Diagnostics.Trace.TraceWarning("Bundled OCR preparation failed: {0}", ex.GetType().Name);
        }
    }));

    internal static Task PrepareAsync() => Preparation.Value;

    public static Task<string> ReadAsync(SoftwareBitmap image, string title, bool web, bool useSystem,
        CancellationToken cancellation = default, List<Row>? frameRows = null, System.Windows.Rect? hint = null)
    {
        cancellation.ThrowIfCancellationRequested();
        if (useSystem) return SystemOcr.ReadAsync(image, title, web, cancellation, frameRows);
        try { return Task.FromResult(ReadBundled(image, title, web, cancellation, frameRows, hint)); }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or TypeInitializationException
            or EntryPointNotFoundException)
        {
            throw new NotSupportedException("无法加载内置识别组件。请完整解压并检查 VC++ x64 运行库，或在「本地取句」切换系统 OCR。", ex);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new NotSupportedException("内置字幕识别失败。请重新完整解压并重启，或在「本地取句」切换系统 OCR。", ex);
        }
    }

    private static string ReadBundled(SoftwareBitmap image, string title, bool web, CancellationToken cancellation,
        List<Row>? frameRows, System.Windows.Rect? hint)
    {
        try { return Bundled.Value.Read(image, title, web, cancellation, frameRows, hint); }
        catch (OnnxRuntimeException ex) { throw new InvalidDataException("OCR inference failed.", ex); }
    }
}
