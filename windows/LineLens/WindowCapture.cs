using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace LineLens;

internal sealed class WindowCapture(VideoWindow target, bool useSystemOcr = false) : IDisposable
{
    private static readonly SemaphoreSlim CaptionSlot = new(1);
    private IDirect3DDevice? device;
    private Direct3D11CaptureFramePool? frames;
    private GraphicsCaptureItem? item;
    private GraphicsCaptureSession? session;
    private Windows.Graphics.SizeInt32 size;
    private string? lastCaption;
    private long lastFullRead;
    private TaskCompletionSource? ready;
    private readonly object frameLock = new();
    private Direct3D11CaptureFrame? latest;
    private ExceptionDispatchInfo? frameError;
    private bool keepLatest;
    private bool? browser;
    private volatile bool closed;

    public async Task<string> ReadCaptionAsync(CancellationToken cancellation) =>
        (await ReadFrameAsync(cancellation)).Text;

    public async Task<CaptionFrame> ReadFrameAsync(CancellationToken cancellation, bool mask = false,
        bool follow = true, System.Windows.Rect? manual = null, System.Windows.Rect? hint = null,
        Func<CaptionFrame, Task>? earlyMask = null, CancellationToken? saveStill = null)
    {
        if (mask && manual == null && !useSystemOcr) _ = CaptionOcr.PrepareAsync();
        // One-off reads and following share the same capture/OCR slot, never the same frame.
        await CaptionSlot.WaitAsync(cancellation);
        bool valid = false;
        try
        {
            var result = await Task.Run(async () =>
            {
                using var image = await TakeFrameAsync(cancellation, mask && manual == null);
                cancellation.ThrowIfCancellationRequested();
                // WGC may produce no new frame for an unchanged, paused video.
                if (image == null) return new CaptionFrame(lastCaption ??
                    throw new InvalidOperationException("未取得首帧，请重试。"), Fresh: false);
                bool web = browser ??= target.IsBrowser;
                CaptionFrame frame;
                if (mask)
                {
                    string? recent = lastFullRead != 0 && Environment.TickCount64 - lastFullRead < 300 ? lastCaption : null;
                    frame = await SubtitleMask.ReadAsync(image, target.Title, web, useSystemOcr,
                        follow, manual, hint, cancellation, earlyMask, recent, saveStill.HasValue);
                }
                else
                {
                    List<Row>? rows = saveStill.HasValue ? [] : null;
                    var text = await CaptionOcr.ReadAsync(image, target.Title, web, useSystemOcr, cancellation, rows,
                        anchorOnly: !web);
                    frame = new(text, Anchor: rows == null ? null : CaptionStill.Anchor(rows, text));
                }
                if (saveStill is not { } disabled || frame.Text.Length == 0 || frame.Text == lastCaption) return frame;
                return frame with { Still = CaptionStill.Capture(image, target.Title, web, frame.Anchor, disabled,
                    web ? null : target.ClientArea(image.PixelWidth, image.PixelHeight)) };
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            target.Validate();
            if (follow && result.Fresh && result.FullRead) lastFullRead = Environment.TickCount64;
            lastCaption = result.Text;
            valid = true;
            return result;
        }
        finally
        {
            try { if (!valid) Reset(); }
            finally { CaptionSlot.Release(); }
        }
    }

    public static async Task<SoftwareBitmap> SnapshotAsync(VideoWindow source, CancellationToken cancellation = default)
    {
        using var capture = new WindowCapture(source);
        return await capture.TakeFrameAsync(cancellation) ?? throw new InvalidOperationException("未取得首帧，请重试。");
    }

    private async Task<SoftwareBitmap?> TakeFrameAsync(CancellationToken cancellation, bool automatic = false)
    {
        if (!GraphicsCaptureSession.IsSupported())
            throw new NotSupportedException("此设备或当前会话不支持 Windows 窗口捕获。");

        target.Validate();
        if (closed) throw new TargetUnavailableException("视频窗口已关闭。", closed: true);
        if (item != null && (item.Size.Width != size.Width || item.Size.Height != size.Height))
            Reset();
        if (frames == null) await StartAsync(cancellation, automatic);
        using var frame = keepLatest ? TakeLatest() : frames!.TryGetNextFrame();
        if (frame == null) return null;
        target.Validate();
        if (frame.ContentSize.Width != size.Width || frame.ContentSize.Height != size.Height)
            throw new InvalidOperationException("未取得完整画面，请等窗口大小稳定后重试。");
        using var surface = frame.Surface;
        return await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface).AsTask(cancellation);
    }

    private async Task StartAsync(CancellationToken cancellation, bool automatic)
    {
        item = CreateItem(target.Handle);
        size = item.Size;
        if (size.Width < 2 || size.Height < 2)
            throw new InvalidOperationException("窗口太小，请放大后重试。");

        // A free-threaded pool owns native handles and is bound to exactly one WGC session.
        device = CreateDevice();
        keepLatest = automatic;
        frames = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized,
            automatic ? 3 : 1, size);
        session = frames.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        frames.FrameArrived += Received;
        item.Closed += Closed;
        session.StartCapture();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4), cancellation);
    }

    private Direct3D11CaptureFrame? TakeLatest()
    {
        lock (frameLock)
        {
            frameError?.Throw();
            var frame = latest;
            latest = null;
            return frame;
        }
    }

    private void Received(Direct3D11CaptureFramePool sender, object args)
    {
        // Keep one pending surface, not the first frame queued while OCR was busy.
        // The other two buffers let WGC produce while the consumer copies a frame.
        lock (frameLock)
        {
            if (frames != sender || frameError != null) return;
            try
            {
                if (keepLatest)
                {
                    var next = sender.TryGetNextFrame();
                    if (next == null) return;
                    latest?.Dispose();
                    latest = next;
                }
                ready?.TrySetResult();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
            {
                frameError = ExceptionDispatchInfo.Capture(ex);
                ready?.TrySetException(ex);
            }
        }
    }

    private void Closed(GraphicsCaptureItem sender, object args)
    {
        if (item != sender) return;
        closed = true;
        ready?.TrySetException(new TargetUnavailableException("视频窗口已关闭。", closed: true));
    }

    public void Dispose() => Reset();

    private void Reset()
    {
        Direct3D11CaptureFramePool? pool;
        lock (frameLock)
        {
            pool = frames;
            frames = null;
            latest?.Dispose();
            latest = null;
            frameError = null;
        }
        if (pool != null) pool.FrameArrived -= Received;
        if (item != null) item.Closed -= Closed;
        session?.Dispose();
        pool?.Dispose();
        device?.Dispose();
        session = null;
        device = null;
        item = null;
        lastCaption = null;
        lastFullRead = 0;
        ready = null;
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint window, in Guid iid);
    }

    private static GraphicsCaptureItem CreateItem(nint hwnd)
    {
        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interop = factory.AsInterface<IGraphicsCaptureItemInterop>();
        var item = interop.CreateForWindow(hwnd, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
        try { return GraphicsCaptureItem.FromAbi(item); }
        finally { Marshal.Release(item); }
    }

    private static IDirect3DDevice CreateDevice()
    {
        const uint hardware = 1, bgraSupport = 0x20, sdkVersion = 7;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, hardware, 0, bgraSupport, 0, 0, sdkVersion,
            out var device, 0, 0));
        nint dxgi = 0, inspectable = 0;
        try
        {
            var iid = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C"); // IDXGIDevice
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            if (inspectable != 0) Marshal.Release(inspectable);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(device);
        }
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(nint adapter, uint driverType, nint software, uint flags,
        nint featureLevels, uint levels, uint sdkVersion, out nint device, nint featureLevel, nint context);
    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
}
