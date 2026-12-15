using WinOp.Core;
using WinOp.Core.Contract;
using WinOp.Services.Platform.Uia;

namespace WinOp.Services.Platform;

// A point given as a ref or as capture_id + x + y.
// The window is known now; the screen point only after Guard (it may restore a minimized window)
static class PointResolver
{
    // what names the drag end ("to_") in the messages
    public static (nint Hwnd, Func<(int X, int Y)> At) Resolve(PointTarget target, UiaElements elements, CaptureMap captures, string what = "")
    {
        switch (target)
        {
            case PointTarget.ByRef r:
                // The window only, without touching the element (a minimized UWP app drops its elements until it is restored)
                return (elements.WindowOf(r.Ref), () => { var (_, sx, sy) = elements.Center(r.Ref); return (sx, sy); });
            case PointTarget.ByCapture p:
                if (!captures.TryGet(p.CaptureId, out var c)) throw new WinOpException(ErrorCode.StaleCapture, "unknown or expired capture_id");
                return (c.Hwnd, () =>
                {
                    if (Windows.FrameBounds(c.Hwnd) != (c.RectL, c.RectT, c.RectR, c.RectB)) throw new WinOpException(ErrorCode.StaleCapture, "the window moved or resized since the screenshot");
                    return CaptureMap.ToScreen(c, p.X, p.Y) ?? throw new WinOpException(ErrorCode.NotSupported, $"({what}x, {what}y) is outside the image");
                });
            default:
                throw new ArgumentException("unknown point target", nameof(target));
        }
    }

    // The screen point, refused if another window is on top there. The app's own open drop-down or menu counts as the window (a snapshot gives refs inside it)
    public static (int X, int Y) Visible((nint Hwnd, Func<(int X, int Y)> At) p)
    {
        var (sx, sy) = p.At();
        // Off every monitor first (part of a window past the screen edge, a gap between monitors): no window is "on top" there
        if (!Windows.OnMonitor(sx, sy)) throw new WinOpException(ErrorCode.NotSupported, $"({sx},{sy}) is not on any monitor (part of the window is off screen)");
        var (at, root) = (Windows.RootAt(sx, sy), Windows.Root(p.Hwnd));
        if (at != root && !Windows.IsOwnPopup(at, root)) throw new WinOpException(ErrorCode.Occluded, $"another window is on top at ({sx},{sy})");
        return (sx, sy);
    }
}
