using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.InteropServices.WindowsRuntime;
using WinOp.Core;
using WinOp.Core.Contract;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WinRT;

namespace WinOp.Services.Platform;

[GeneratedComInterface, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
partial interface IGraphicsCaptureItemInterop
{
    nint CreateForWindow(nint hwnd, in Guid iid);
}

record CaptureResult(byte[] Png, int Width, int Height, double Scale, int OriginX, int OriginY, (int L, int T, int R, int B) Rect, bool Minimized, bool AllBlack);

// Capture a window with WGC; owned windows (dialogs), which WGC refuses, with PrintWindow. The D3D device and ActivationFactory are reused. Captures run serially, one at a time
static unsafe partial class Capture
{
    [LibraryImport("combase.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int WindowsCreateString(string s, int len, out nint h);
    [LibraryImport("combase.dll")] private static partial int WindowsDeleteString(nint h);
    [LibraryImport("combase.dll")] private static partial int RoGetActivationFactory(nint cls, in Guid iid, out nint factory);
    [LibraryImport("d3d11.dll")] private static partial int D3D11CreateDevice(nint adapter, int type, nint sw, uint flags, nint levels, uint n, uint sdk, out nint dev, out int level, out nint ctx);
    [LibraryImport("d3d11.dll")] private static partial int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint insp);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint h, int i);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static partial nint SetWindowLongPtr(nint h, int i, nint v);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ShowWindow(nint h, int cmd);
    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint h, int attr, ref int v, int size);
    [StructLayout(LayoutKind.Sequential)] struct Placement { public int Length, Flags, ShowCmd; public int MinX, MinY, MaxX, MaxY; public WinRect Normal; } // WINDOWPLACEMENT
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowPlacement(nint h, ref Placement p);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPlacement(nint h, in Placement p);

    const int GWL_EXSTYLE = -20, SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7, DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    const nint WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20;

    static readonly StrategyBasedComWrappers cw = new();
    static readonly object gate = new();
    static IDirect3DDevice? device;
    static IGraphicsCaptureItemInterop? interop;

    // For --selfcheck: create the D3D device and interop used for capture
    public static void Init() { lock (gate) { device ??= CreateDevice(); interop ??= CreateInterop(); } }

    // beforeMinimized: a check that may refuse the minimized procedure (it changes the target window while it runs)
    public static CaptureResult Take(nint hwnd, int maxLongEdge, Action beforeMinimized)
    {
        lock (gate)
        {
            if (Windows.PidOf(hwnd) == 0) throw new WinOpException(ErrorCode.WindowNotFound, "no such window");
            if (!Windows.IsWindowVisible(hwnd)) throw new WinOpException(ErrorCode.NotSupported, "the window is not visible (hidden windows cannot be captured)");
            if (!Windows.IsIconic(hwnd)) return ShootFresh(hwnd, maxLongEdge, false);
            beforeMinimized();
            return TakeMinimized(hwnd, maxLongEdge);
        }
    }

    // A lost device (driver update, RDP, sleep) fails every capture until restart: make a new one and try once more
    static CaptureResult ShootFresh(nint hwnd, int maxLongEdge, bool minimized)
    {
        try { return Shoot(hwnd, maxLongEdge, minimized); }
        catch (Exception e) when (e.HResult is unchecked((int)0x887A0005) or unchecked((int)0x887A0007)) // DXGI_ERROR_DEVICE_REMOVED / _RESET
        {
            device?.Dispose();
            device = null;
            return Shoot(hwnd, maxLongEdge, minimized);
        }
    }

    // WGC emits no frames for a minimized window. Make it transparent, restore it temporarily, capture, then put back the minimized state, extended style and opacity.
    // While restored, WS_EX_TRANSPARENT lets clicks pass through and it does not appear on screen (seen on real hardware)
    static CaptureResult TakeMinimized(nint h, int maxLongEdge)
    {
        var ex = GetWindowLongPtr(h, GWL_EXSTYLE);
        var hadAlpha = GetLayeredWindowAttributes(h, out var key, out var alpha, out var flags);
        // A layered window drawn with UpdateLayeredWindow (WPF AllowsTransparency) has no attributes to read or put back: making it
        // transparent would leave it invisible for good
        if ((ex & WS_EX_LAYERED) != 0 && !hadAlpha) throw new WinOpException(ErrorCode.NotSupported, "this minimized window cannot be captured (per-pixel transparent window): restore it first");
        var place = new Placement { Length = sizeof(Placement) };
        var hadPlace = GetWindowPlacement(h, ref place);
        // shortcut: DWMWA_TRANSITIONS_FORCEDISABLED cannot be read, so 0 (the default) is put back; an app that set it itself loses that
        int on = 1, off = 0;
        DwmSetWindowAttribute(h, DWMWA_TRANSITIONS_FORCEDISABLED, ref on, 4);
        try
        {
            SetWindowLongPtr(h, GWL_EXSTYLE, ex | WS_EX_LAYERED | WS_EX_TRANSPARENT);
            SetLayeredWindowAttributes(h, 0, 0, 2 /*LWA_ALPHA*/);
            ShowWindow(h, SW_SHOWNOACTIVATE);
            Thread.Sleep(400);
            // If the target has higher privilege, ShowWindow is blocked by UIPI. Stop rather than return an image that could not be captured (title bar only)
            if (Windows.IsIconic(h)) throw new WinOpException(ErrorCode.BlockedByPrivilege, "the window is minimized and could not be restored for capture (higher privilege?)");
            return ShootFresh(h, maxLongEdge, true);
        }
        finally
        {
            ShowWindow(h, SW_SHOWMINNOACTIVE);
            // Put back the placement, so a window minimized from maximized still returns maximized (WPF_RESTORETOMAXIMIZED)
            if (hadPlace) { place.ShowCmd = SW_SHOWMINNOACTIVE; SetWindowPlacement(h, place); }
            Thread.Sleep(200);
            SetWindowLongPtr(h, GWL_EXSTYLE, ex);
            if (hadAlpha) SetLayeredWindowAttributes(h, key, alpha, flags);
            DwmSetWindowAttribute(h, DWMWA_TRANSITIONS_FORCEDISABLED, ref off, 4);
        }
    }

    static CaptureResult Shoot(nint hwnd, int maxLongEdge, bool minimized)
    {
        device ??= CreateDevice();
        interop ??= CreateInterop();
        GraphicsCaptureItem item;
        try
        {
            var ptr = interop.CreateForWindow(hwnd, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
            try { item = GraphicsCaptureItem.FromAbi(ptr); } finally { Marshal.Release(ptr); } // FromAbi does its own AddRef. If the returned reference is not released, the native item and handle leak on every capture
        }
        // E_INVALIDARG: WGC refuses owned windows such as dialogs (real hardware: the same #32770 box was captured once its owner was removed)
        catch (ArgumentException) { return Printed(hwnd, maxLongEdge, minimized); }
        catch (COMException e) { throw new WinOpException(ErrorCode.NotSupported, $"the window cannot be captured (0x{e.HResult:X8})"); }
        using var itemRef = ((IWinRTObject)item).NativeObject; // release the item's native reference right after capture (waiting for GC finalization lets handles pile up)
        if (item.Size.Width <= 0 || item.Size.Height <= 0) throw new WinOpException(ErrorCode.NotSupported, "the window has no area to capture");
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, item.Size);
        using var session = pool.CreateCaptureSession(item);
        #pragma warning disable CA1416 // cannot be set on older Windows, so wrap in try
        try { session.IsBorderRequired = false; } catch { }
#pragma warning restore CA1416
        try { session.IsCursorCaptureEnabled = false; } catch { }
        var got = new TaskCompletionSource<Direct3D11CaptureFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += (p, _) => { var f = p.TryGetNextFrame(); if (f != null && !got.TrySetResult(f)) f.Dispose(); };
        session.StartCapture();
        // Cancelled on timeout, so a frame arriving later fails TrySetResult and is disposed by the handler
        if (!got.Task.Wait(2000) && got.TrySetCanceled()) throw new WinOpException(ErrorCode.Timeout, "no frame arrived within 2 seconds");
        using var frame = got.Task.Result;
        var bounds = Windows.FrameBounds(hwnd); // Rectangle right after capture. In the minimized procedure, the one while restored
        using var surface = frame.Surface;
        using var sb = SoftwareBitmap.CreateCopyFromSurfaceAsync(surface, BitmapAlphaMode.Premultiplied).AsTask().GetAwaiter().GetResult();
        return Encode(sb, maxLongEdge, bounds, minimized);
    }

    static CaptureResult Encode(SoftwareBitmap sb, int maxLongEdge, (int L, int T, int R, int B) bounds, bool minimized)
    {
        var (w, h, scale) = CaptureMap.Fit(sb.PixelWidth, sb.PixelHeight, maxLongEdge);
        var allBlack = AllBlack(sb);
        using var stream = new InMemoryRandomAccessStream();
        var enc = BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask().GetAwaiter().GetResult();
        enc.SetSoftwareBitmap(sb);
        if (scale < 1.0)
        {
            enc.BitmapTransform.ScaledWidth = (uint)w;
            enc.BitmapTransform.ScaledHeight = (uint)h;
            enc.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
        }
        enc.FlushAsync().AsTask().GetAwaiter().GetResult();
        var png = new byte[stream.Size];
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        reader.LoadAsync((uint)stream.Size).AsTask().GetAwaiter().GetResult();
        reader.ReadBytes(png);
        return new(png, w, h, scale, bounds.L, bounds.T, bounds, minimized, allBlack);
    }

    [StructLayout(LayoutKind.Sequential)] struct Bih { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant; } // BITMAPINFOHEADER
    [StructLayout(LayoutKind.Sequential)] struct WinRect { public int L, T, R, B; }
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PrintWindow(nint h, nint dc, uint flags);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint h, out WinRect r);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, Bih* bmi, uint usage, out byte* bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint o);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint o);

    // The window drawn by PrintWindow (PW_RENDERFULLCONTENT), cut to the extended frame bounds so the image and origin match what WGC returns
    static CaptureResult Printed(nint hwnd, int maxLongEdge, bool minimized)
    {
        if (Windows.IsHung(hwnd)) throw new WinOpException(ErrorCode.HungWindow, "the window is not responding");
        var b = Windows.FrameBounds(hwnd);
        if (!GetWindowRect(hwnd, out var wr)) throw new WinOpException(ErrorCode.WindowNotFound, "no such window");
        int ww = wr.R - wr.L, wh = wr.B - wr.T;
        if (ww <= 0 || wh <= 0) throw new WinOpException(ErrorCode.NotSupported, "the window has no area to capture");
        int ox = Math.Clamp(b.L - wr.L, 0, ww), oy = Math.Clamp(b.T - wr.T, 0, wh);
        int w = Math.Min(b.R - b.L, ww - ox), h = Math.Min(b.B - b.T, wh - oy);
        if (w <= 0 || h <= 0) throw new WinOpException(ErrorCode.NotSupported, "the window has no area to capture");
        if ((long)w * h * 4 > int.MaxValue) throw new WinOpException(ErrorCode.NotSupported, "the window is too large to capture");
        var bih = new Bih { Size = sizeof(Bih), Width = ww, Height = -wh, Planes = 1, BitCount = 32 }; // top-down
        var dc = CreateCompatibleDC(0);
        byte* bits = null;
        var bmp = dc == 0 ? 0 : CreateDIBSection(dc, &bih, 0, out bits, 0, 0);
        if (bmp == 0) { if (dc != 0) DeleteDC(dc); throw new WinOpException(ErrorCode.Internal, "CreateDIBSection failed"); }
        var old = SelectObject(dc, bmp);
        void Free() { SelectObject(dc, old); DeleteObject(bmp); DeleteDC(dc); }
        // PrintWindow waits for the target to paint, holding the capture lock. A target that stops answering gets 5 s; the DC and
        // bitmap are freed when the call returns, if ever (it may still draw into them)
        var print = Task.Run(() => PrintWindow(hwnd, dc, 2 /*PW_RENDERFULLCONTENT*/));
        if (!print.Wait(5000)) { print.ContinueWith(_ => Free()); throw new WinOpException(ErrorCode.Timeout, "the window did not draw itself within 5 seconds (PrintWindow)"); }
        try
        {
            if (!print.Result) throw new WinOpException(ErrorCode.NotSupported, "the window cannot be captured (PrintWindow failed)");
            var px = new byte[w * h * 4];
            for (var y = 0; y < h; y++) new ReadOnlySpan<byte>(bits + ((long)(y + oy) * ww + ox) * 4, w * 4).CopyTo(px.AsSpan(y * w * 4, w * 4));
            using var sb = SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore); // GDI leaves alpha at 0
            return Encode(sb, maxLongEdge, b, minimized);
        }
        finally { Free(); }
    }

    // Pure black if every pixel's RGB is 0 (e.g. right after lock). Alpha is ignored
    // Read in place (IMemoryBufferByteAccess), not copied out twice (about 66 MB for 4K)
    static bool AllBlack(SoftwareBitmap sb)
    {
        using var buf = sb.LockBuffer(BitmapBufferAccessMode.Read);
        var plane = buf.GetPlaneDescription(0);
        using var reference = buf.CreateReference();
        var unk = ((IWinRTObject)reference).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unk, new Guid("5b0d3235-4dba-4d44-865e-8f1d0e4fd04d"), out var acc));
        try
        {
            byte* p; uint cap;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, byte**, uint*, int>)(*(void***)acc)[3])(acc, &p, &cap)); // GetBuffer
            if (p == null || plane.Height <= 0 || plane.Width <= 0 || plane.Stride < plane.Width * 4 ||
                (long)plane.StartIndex + (long)(plane.Height - 1) * plane.Stride + (long)plane.Width * 4 > cap) return false;
            for (var y = 0; y < plane.Height; y++)
            {
                var row = p + plane.StartIndex + (long)y * plane.Stride;
                for (var x = 0; x < plane.Width; x++)
                    if ((row[x * 4] | row[x * 4 + 1] | row[x * 4 + 2]) != 0) return false;
            }
            return true;
        }
        finally { Marshal.Release(acc); }
    }

    static IGraphicsCaptureItemInterop CreateInterop()
    {
        const string cls = "Windows.Graphics.Capture.GraphicsCaptureItem";
        Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out var hs));
        try
        {
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(hs, typeof(IGraphicsCaptureItemInterop).GUID, out var fac));
            try { return (IGraphicsCaptureItemInterop)cw.GetOrCreateObjectForComInstance(fac, CreateObjectFlags.None); }
            finally { Marshal.Release(fac); } // the wrapper holds its own reference
        }
        finally { WindowsDeleteString(hs); }
    }

    static IDirect3DDevice CreateDevice()
    {
        // Each step's reference is released; the WinRT device keeps what it needs (a lost device is made again)
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, 1, 0, 0x20 /*BGRA_SUPPORT*/, 0, 0, 7, out var dev, out _, out var ctx));
        nint dxgi = 0, insp = 0;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dev, new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"), out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out insp));
            return MarshalInterface<IDirect3DDevice>.FromAbi(insp);
        }
        finally
        {
            if (insp != 0) Marshal.Release(insp);
            if (dxgi != 0) Marshal.Release(dxgi);
            if (ctx != 0) Marshal.Release(ctx);
            Marshal.Release(dev);
        }
    }
}
