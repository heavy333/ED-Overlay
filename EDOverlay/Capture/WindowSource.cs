using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;
using EDOverlay.Vision;

namespace EDOverlay.Capture;

// Capture a single top-level HWND through Windows Graphics Capture. No desktop capture,
// global hooks or access to the game's address space. The native capture border is respected.
internal sealed class WindowSource : IDisposable
{
    private const DirectXPixelFormat Format = DirectXPixelFormat.B8G8R8A8UIntNormalized;
    private GraphicsCaptureItem item;
    private readonly IDirect3DDevice device;
    private Direct3D11CaptureFramePool pool;
    private GraphicsCaptureSession session;
    private SizeInt32 size;
    private byte[]? bytes;
    private volatile bool closed;
    public bool Closed => closed;
    public nint Window { get; }
    internal WindowSource(nint hwnd)
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("Windows Graphics Capture unavailable.");
        Window = hwnd;
        item = CreateItem(hwnd);
        size = item.Size;
        CheckSize(size);
        device = CreateDevice();
        try
        {
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, Format, 2, size);
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            item.Closed += ItemClosed;
            session.StartCapture();
        }
        catch
        {
            item.Closed -= ItemClosed;
            session?.Dispose(); pool?.Dispose(); device.Dispose();
            throw;
        }
    }

    private void ItemClosed(GraphicsCaptureItem sender, object args) => closed = true;

    private static void CheckSize(SizeInt32 value)
    {
        if (value.Width <= 0 || value.Height <= 0 || (long)value.Width * value.Height > 40_000_000)
            throw new InvalidOperationException("Unsupported capture size.");
    }

    // The returned buffer is reused until the next read. Callers must copy a frame before
    // sending it to the recognition thread. The queue is drained so old scroll frames are dropped.
    internal async Task<Pixels?> ReadAsync()
    {
        if (closed) return null;
        Direct3D11CaptureFrame? frame = null;
        try
        {
            for (int i = 0; i < 2; i++)
            {
                var next = pool.TryGetNextFrame();
                if (next == null) break;
                frame?.Dispose();
                frame = next;
            }
            if (frame == null) return null;
            var actual = frame.ContentSize;
            if (size.Width != actual.Width || size.Height != actual.Height)
            {
                frame.Dispose(); frame = null;
                CheckSize(actual);
                size = actual;
                // A static surface may never repaint after a resize. Start a fresh session
                // so the first frame at the new size does not depend on a future repaint.
                item.Closed -= ItemClosed;
                session.Dispose();
                pool.Dispose();
                item = CreateItem(Window);
                item.Closed += ItemClosed;
                pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, Format, 2, size);
                session = pool.CreateCaptureSession(item);
                session.IsCursorCaptureEnabled = false;
                session.StartCapture();
                bytes = null;
                return null;
            }
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            if (bitmap.PixelWidth != size.Width || bitmap.PixelHeight != size.Height ||
                bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8) return null;
            bytes ??= GC.AllocateUninitializedArray<byte>(checked(size.Width * size.Height * 4));
            bitmap.CopyToBuffer(bytes.AsBuffer());
            return new(size.Width, size.Height, bytes);
        }
        finally { frame?.Dispose(); }
    }

    public void Dispose()
    {
        closed = true;
        item.Closed -= ItemClosed;
        session.Dispose();
        pool.Dispose();
        device.Dispose();
    }

    // IGraphicsCaptureItemInterop extends IUnknown. Its first method is CreateForWindow.
    private static unsafe GraphicsCaptureItem CreateItem(nint hwnd)
    {
        var interop = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
        var wanted = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", interop);
        var ptr = factory.ThisPtr;
        var create = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)ptr)[3];
        nint result = 0;
        Marshal.ThrowExceptionForHR(create(ptr, hwnd, &wanted, &result));
        try { return MarshalInterface<GraphicsCaptureItem>.FromAbi(result); }
        finally { Marshal.Release(result); }
    }

    private static IDirect3DDevice CreateDevice()
    {
        nint d3d = 0, context = 0, dxgi = 0, abi = 0;
        try
        {
            int hr = D3D11CreateDevice(0, 1, 0, 0x20, 0, 0, 7, out d3d, out _, out context);
            if (hr < 0) Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 5, 0, 0x20, 0, 0, 7, out d3d, out _, out context));
            var iid = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in iid, out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out abi));
            return MarshalInterface<IDirect3DDevice>.FromAbi(abi);
        }
        finally
        {
            if (abi != 0) Marshal.Release(abi);
            if (dxgi != 0) Marshal.Release(dxgi);
            if (context != 0) Marshal.Release(context);
            if (d3d != 0) Marshal.Release(d3d);
        }
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(nint adapter, int type, nint software, uint flags, nint levels,
        uint count, uint sdk, out nint device, out int selectedLevel, out nint context);
    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
}
