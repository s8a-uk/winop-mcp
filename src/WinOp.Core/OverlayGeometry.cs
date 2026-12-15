using WinOp.Core.Contract;

namespace WinOp.Core;

// Geometry of the ring around the operated window and of the badge. Pure arithmetic; the windows are in Services
public static class OverlayGeometry
{
    public const int Thickness = 6;

    // Round-rect region in window coordinates (CreateRoundRectRgn arguments: l, t, r, b, ellipse width, ellipse height)
    public readonly record struct RoundRect(int L, int T, int R, int B, int Ellipse);

    // Window = frame bounds + Thickness on each side. Outer edge is corner radius + thickness; inner edge (the cut-out) is 1px inside the window.
    // The right and bottom edges were fitted by real pixels (2026-12-04)
    public readonly record struct Ring(Rect Window, RoundRect Outer, RoundRect Inner);

    // inside (a maximized window, whose frame is the monitor's work area): the ring is drawn within the frame, otherwise it is off-screen
    public static Ring RingFor(int l, int t, int r, int b, int radius, bool inside = false)
    {
        if (inside) { int iw = r - l, ih = b - t; return new(new(l, t, iw, ih), new(0, 0, iw + 1, ih + 1, 0), new(Thickness, Thickness, iw - Thickness, ih - Thickness, 0)); }
        int w = r - l + 2 * Thickness, h = b - t + 2 * Thickness;
        return new(new(l - Thickness, t - Thickness, w, h),
            new(0, 0, w + 1, h + 1, 2 * (radius + Thickness)),
            new(Thickness + 1, Thickness + 1, w - Thickness, h - Thickness, 2 * Math.Max(radius - 1, 0)));
    }

    // Opacity while fading out / in
    public static byte FadeAlpha(byte full, long elapsedMs, int fadeMs) => elapsedMs >= fadeMs ? (byte)0 : (byte)(full * (fadeMs - Math.Max(0, elapsedMs)) / fadeMs);
    public static byte FadeInAlpha(byte full, long elapsedMs, int fadeMs) => elapsedMs >= fadeMs ? full : (byte)(full * Math.Max(0, elapsedMs) / fadeMs);

    // Windows 11 corner radius (8px at 96 DPI, 4px for ROUNDSMALL). Square on Windows 10, maximized, and DONOTROUND.
    // cornerPreference: DWMWA_WINDOW_CORNER_PREFERENCE, 0 when it could not be read.
    // shortcut: if the OS does not round globally (e.g. a VM without a GPU), this is not detected and the corners are rounded anyway. Only a slight gap appears at the corners
    public static int CornerRadius(int osBuild, bool zoomed, int cornerPreference, uint dpi)
    {
        if (osBuild < 22000 || zoomed) return 0;
        var px = cornerPreference switch { 1 /*DONOTROUND*/ => 0, 3 /*ROUNDSMALL*/ => 4, _ => 8 };
        return (int)(px * dpi / 96);
    }

    // Badge at the bottom right of the main screen's work area (excluding the taskbar).
    // Window includes soft-shadow padding around Card (in window-local coordinates); Card sits `margin` px from the work-area edge.
    public readonly record struct Badge(Rect Window, Rect Card, int CornerRadius, int Dpi);

    public static Badge BadgeFor(Rect workArea, int dpi)
    {
        if (dpi == 0) dpi = 96;
        int S(int v) => v * dpi / 96;
        int cardW = S(384), cardH = S(78), margin = S(16);
        int padL = S(14), padT = S(10), padR = S(14), padB = S(18);
        int winW = cardW + padL + padR, winH = cardH + padT + padB;
        int winX = workArea.X + workArea.W - cardW - margin - padL;
        int winY = workArea.Y + workArea.H - cardH - margin - padT;
        return new(new(winX, winY, winW, winH), new(padL, padT, cardW, cardH), S(12), dpi);
    }
}
