using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace LineLens;

internal static class WindowCapture
{
    private static readonly SemaphoreSlim CaptionSlot = new(1);

    public static async Task<string> ReadCaptionAsync(VideoWindow target, CancellationToken cancellation)
    {
        // One-off reads and following share the same capture/OCR slot, never the same frame.
        await CaptionSlot.WaitAsync(cancellation);
        try
        {
            var text = await Task.Run(async () =>
            {
                target.Validate();
                using var image = await SnapshotAsync(target, cancellation);
                cancellation.ThrowIfCancellationRequested();
                return await SystemOcr.ReadAsync(image, target, cancellation);
            }, cancellation);
            cancellation.ThrowIfCancellationRequested();
            target.Validate();
            return text;
        }
        finally { CaptionSlot.Release(); }
    }

    public static async Task<SoftwareBitmap> SnapshotAsync(VideoWindow target, CancellationToken cancellation = default)
    {
        if (!GraphicsCaptureSession.IsSupported())
            throw new NotSupportedException("此设备或当前会话不支持 Windows 窗口捕获。");

        using var device = CreateDevice();
        target.Validate();
        var item = CreateItem(target.Handle);
        var size = item.Size;
        if (size.Width < 2 || size.Height < 2)
            throw new InvalidOperationException("窗口太小，请放大后重试。");

        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += (_, _) => ready.TrySetResult();
        item.Closed += (_, _) => ready.TrySetException(new InvalidOperationException("视频窗口已关闭。"));
        session.StartCapture();
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(4), cancellation);
        using var frame = pool.TryGetNextFrame();
        target.Validate();
        if (frame == null || frame.ContentSize.Width != size.Width || frame.ContentSize.Height != size.Height)
            throw new InvalidOperationException("未取得完整画面，请等窗口大小稳定后重试。");
        return await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface).AsTask(cancellation);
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
