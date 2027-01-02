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

    internal static async Task<string?> VideoIssueAsync(bool system)
    {
        try
        {
            if (!Windows.Graphics.Capture.GraphicsCaptureSession.IsSupported())
                return "Windows 当前不支持窗口取帧。";
            if (system)
                return Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US")) == null
                    ? "系统英文 OCR 不可用，请检查英语（美国）语言包或切回内置识别。" : null;
            await PrepareAsync();
            return Bundled.IsValueCreated ? null : "内置识别加载失败，请检查安装文件和 VC++ x64 运行库，或切换系统 OCR。";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or NotSupportedException)
        { return "无法使用 Windows 窗口取帧或识别组件，请检查系统环境。"; }
    }

    public static Task<string> ReadAsync(SoftwareBitmap image, string title, bool web, bool useSystem,
        CancellationToken cancellation = default, List<Row>? frameRows = null, System.Windows.Rect? hint = null,
        bool anchorOnly = false)
    {
        cancellation.ThrowIfCancellationRequested();
        if (useSystem) return SystemOcr.ReadAsync(image, title, web, cancellation, frameRows, anchorOnly);
        try { return Task.FromResult(ReadBundled(image, title, web, cancellation, frameRows, hint, anchorOnly)); }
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
        List<Row>? frameRows, System.Windows.Rect? hint, bool anchorOnly)
    {
        try { return Bundled.Value.Read(image, title, web, cancellation, frameRows, hint, anchorOnly); }
        catch (OnnxRuntimeException ex) { throw new InvalidDataException("OCR inference failed.", ex); }
    }
}
