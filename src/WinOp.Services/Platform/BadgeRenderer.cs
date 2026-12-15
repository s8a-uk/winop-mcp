using System.Runtime.InteropServices;
using WinOp.Core;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform;

// Renders the status badge onto a 32-bit premultiplied ARGB DIB using GDI+ and presents it via UpdateLayeredWindow.
// Per-pixel alpha gives anti-aliased rounded corners, a soft multi-layer drop shadow, crisp opaque text over a dark glass card,
// vector status indicators, and keycap pills for the pause hotkey — with no external dependencies and full NativeAOT compatibility.
static unsafe partial class BadgeRenderer
{
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Size { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] struct BlendFunction { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct RectF { public float X, Y, W, H; }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint hdc);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindow(nint hwnd, nint hdcDst, in Point pptDst, in Size psize, nint hdcSrc, in Point pptSrc, uint crKey, in BlendFunction pblend, uint dwFlags);
    [LibraryImport("user32.dll", EntryPoint = "UpdateLayeredWindow")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindowAlpha(nint hwnd, nint hdcDst, nint pptDst, nint psize, nint hdcSrc, nint pptSrc, uint crKey, in BlendFunction pblend, uint dwFlags);

    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint hdc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint hdc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint hdc, in BitmapInfoHeader pbmi, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint hdc, nint o);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint o);

    [LibraryImport("gdiplus.dll")] private static partial int GdiplusStartup(out nuint token, in GdiplusStartupInput input, nint output);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCreateBitmapFromScan0(int width, int height, int stride, int format, nint scan0, out nint bitmap);
    [LibraryImport("gdiplus.dll")] private static partial int GdipGetImageGraphicsContext(nint image, out nint graphics);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeleteGraphics(nint graphics);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDisposeImage(nint image);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetSmoothingMode(nint graphics, int mode);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetPixelOffsetMode(nint graphics, int mode);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetTextRenderingHint(nint graphics, int hint);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCreatePath(int brushMode, out nint path);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeletePath(nint path);
    [LibraryImport("gdiplus.dll")] private static partial int GdipAddPathArc(nint path, float x, float y, float w, float h, float startAngle, float sweepAngle);
    [LibraryImport("gdiplus.dll")] private static partial int GdipClosePathFigure(nint path);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCreateSolidFill(uint color, out nint brush);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCreateLineBrushFromRect(in RectF rect, uint color1, uint color2, int mode, int wrapMode, out nint brush);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeleteBrush(nint brush);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCreatePen1(uint color, float width, int unit, out nint pen);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeletePen(nint pen);
    [LibraryImport("gdiplus.dll")] private static partial int GdipFillPath(nint graphics, nint brush, nint path);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDrawPath(nint graphics, nint pen, nint path);
    [LibraryImport("gdiplus.dll")] private static partial int GdipFillEllipse(nint graphics, nint brush, float x, float y, float w, float h);
    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int GdipCreateFontFamilyFromName(string name, nint fontCollection, out nint family);
    [LibraryImport("gdiplus.dll")] private static partial int GdipGetGenericFontFamilySansSerif(out nint family);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeleteFontFamily(nint family);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCreateFont(nint family, float emSize, int style, int unit, out nint font);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeleteFont(nint font);
    [LibraryImport("gdiplus.dll")] private static partial int GdipStringFormatGetGenericTypographic(out nint format);
    [LibraryImport("gdiplus.dll")] private static partial int GdipCloneStringFormat(nint format, out nint newFormat);
    [LibraryImport("gdiplus.dll")] private static partial int GdipDeleteStringFormat(nint format);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetStringFormatFlags(nint format, int flags);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetStringFormatAlign(nint format, int align);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetStringFormatLineAlign(nint format, int align);
    [LibraryImport("gdiplus.dll")] private static partial int GdipSetStringFormatTrimming(nint format, int trimming);
    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GdipMeasureString(nint graphics, string text, int length, nint font, in RectF layoutRect, nint format, out RectF boundingBox, out int codepointsFitted, out int linesFilled);
    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GdipDrawString(nint graphics, string text, int length, nint font, in RectF layoutRect, nint format, nint brush);

    const int PixelFormat32bppPARGB = 0x000E200B;
    const int SmoothingModeAntiAlias = 4;
    const int PixelOffsetModeHighQuality = 2;
    const int TextRenderingHintAntiAliasGridFit = 3;
    const int FontStyleRegular = 0, FontStyleBold = 1;
    const int UnitPixel = 2;
    const int StringFormatFlagsNoWrap = 0x1000;
    const int StringAlignNear = 0, StringAlignCenter = 1;
    const int StringTrimmingEllipsisCharacter = 3;
    const uint UlwAlpha = 2;

    static nuint gdipToken;

    public static bool Init(Action<string> log)
    {
        if (gdipToken != 0) return true;
        var input = new GdiplusStartupInput { GdiplusVersion = 1 };
        var st = GdiplusStartup(out gdipToken, input, 0);
        if (st != 0) { log($"overlay GdiplusStartup failed {st}"); return false; }
        return true;
    }

    // Updates only the master opacity of the layered badge window without re-rendering the bitmap.
    public static void SetAlpha(nint hwnd, byte alpha)
    {
        var blend = new BlendFunction { Op = 0, Flags = 0, Alpha = alpha, Format = 1 /*AC_SRC_ALPHA*/ };
        UpdateLayeredWindowAlpha(hwnd, 0, 0, 0, 0, 0, 0, blend, UlwAlpha);
    }

    public static void Render(nint hwnd, OverlayGeometry.Badge geom, bool paused, string fontName, string title, string action, string elapsed, string hint, string[] keys, byte alpha)
    {
        int w = geom.Window.W, h = geom.Window.H;
        if (w <= 0 || h <= 0) return;

        var screenDc = GetDC(0);
        var memDc = CreateCompatibleDC(screenDc);
        var bmi = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = w, Height = -h, Planes = 1, BitCount = 32 };
        var dib = CreateDIBSection(memDc, bmi, 0 /*DIB_RGB_COLORS*/, out var bits, 0, 0);
        if (dib == 0 || bits == 0)
        {
            if (dib != 0) DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
            return;
        }
        var oldBmp = SelectObject(memDc, dib);
        try
        {
            if (GdipCreateBitmapFromScan0(w, h, w * 4, PixelFormat32bppPARGB, bits, out var bmp) == 0)
            {
                try
                {
                    if (GdipGetImageGraphicsContext(bmp, out var g) == 0)
                    {
                        try
                        {
                            GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
                            GdipSetPixelOffsetMode(g, PixelOffsetModeHighQuality);
                            GdipSetTextRenderingHint(g, TextRenderingHintAntiAliasGridFit);
                            Paint(g, geom, paused, fontName, title, action, elapsed, hint, keys);
                        }
                        finally { GdipDeleteGraphics(g); }
                    }
                }
                finally { GdipDisposeImage(bmp); }
            }

            var dst = new Point { X = geom.Window.X, Y = geom.Window.Y };
            var size = new Size { W = w, H = h };
            var src = new Point { X = 0, Y = 0 };
            var blend = new BlendFunction { Op = 0, Flags = 0, Alpha = alpha, Format = 1 /*AC_SRC_ALPHA*/ };
            UpdateLayeredWindow(hwnd, screenDc, dst, size, memDc, src, 0, blend, UlwAlpha);
        }
        finally
        {
            SelectObject(memDc, oldBmp);
            DeleteObject(dib);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    static void Paint(nint g, OverlayGeometry.Badge geom, bool paused, string fontName, string title, string action, string elapsed, string hint, string[] keys)
    {
        float s = geom.Dpi / 96f;
        float cx = geom.Card.X, cy = geom.Card.Y, cw = geom.Card.W, ch = geom.Card.H;
        float radius = geom.CornerRadius;

        // 1. Soft multi-layer drop shadow
        ReadOnlySpan<(float spread, float dy, byte a)> shadowLayers =
        [
            (10f, 4.5f, 8),
            (7.5f, 3.5f, 12),
            (5f, 2.5f, 18),
            (3f, 1.5f, 24),
            (1.2f, 0.8f, 30),
        ];
        foreach (var (spread, dy, a) in shadowLayers)
        {
            float sp = spread * s, oy = dy * s;
            FillRoundRect(g, cx - sp, cy - sp + oy, cw + sp * 2, ch + sp * 2, radius + sp * 0.85f, (uint)a << 24);
        }

        // 2. Card surface (clean dark glass gradient for high text legibility)
        var cardPath = CreateRoundRectPath(cx, cy, cw, ch, radius);
        try
        {
            var cardRect = new RectF { X = cx, Y = cy, W = cw, H = ch };
            uint topBg = paused ? 0xF5281218u : 0xF4181B22u;
            uint botBg = paused ? 0xF81A0B0Fu : 0xF7111319u;
            if (GdipCreateLineBrushFromRect(cardRect, topBg, botBg, 1 /*Vertical*/, 3 /*TileFlipXY*/, out var bgBrush) == 0)
            {
                GdipFillPath(g, bgBrush, cardPath);
                GdipDeleteBrush(bgBrush);
            }

            // Crisp 1px hairline border
            var borderPath = CreateRoundRectPath(cx + 0.5f, cy + 0.5f, cw - 1f, ch - 1f, Math.Max(1f, radius - 0.5f));
            try
            {
                DrawPath(g, borderPath, paused ? 0x78EF4444u : 0x28FFFFFFu, Math.Max(1f, s));
            }
            finally { GdipDeletePath(borderPath); }
        }
        finally { GdipDeletePath(cardPath); }

        // 3. Layout: Top = static zone (status + hotkey), Bottom = inset live panel (dynamic action + elapsed time)
        if (Fonts(fontName, s) is not { } f) return;
        var (headerFont, hintFont, keyFont, actionFont, pillFont) = (f.Header, f.Hint, f.Key, f.Action, f.Pill);
        var (fmtLeft, fmtEllipsis, fmtCenter) = (f.Left, f.Ellipsis, f.Center);

        {
            float padX = 12f * s;
            float leftEdge = cx + padX;
            float rightEdge = cx + cw - padX;

            // --- Top static bar ---
            float headerY = cy + 9f * s;
            float headerH = 19f * s;
            float headerMidY = headerY + headerH * 0.5f;

            // Compact status indicator on top-left
            float ix = leftEdge + 7f * s;
            if (paused)
            {
                FillCircle(g, ix, headerMidY, 6f * s, 0xFFEF4444u);
                float bw = 1.5f * s, bh = 5.2f * s, gap = 1.6f * s;
                FillRoundRect(g, ix - gap * 0.5f - bw, headerMidY - bh * 0.5f, bw, bh, 0.7f * s, 0xFFFFFFFFu);
                FillRoundRect(g, ix + gap * 0.5f, headerMidY - bh * 0.5f, bw, bh, 0.7f * s, 0xFFFFFFFFu);
            }
            else
            {
                FillCircle(g, ix, headerMidY, 6.5f * s, 0x26F59E0Bu);
                FillCircle(g, ix, headerMidY, 3.4f * s, 0xFFFBBF24u);
            }

            // Right-aligned static hotkey hint + keycap pills
            float keyH = 16f * s;
            float keyY = headerMidY - keyH * 0.5f;
            float keyPadX = 4.5f * s;
            float keyGap = 3f * s;
            float keyRadius = 3.5f * s;
            float hintW = MeasureWidth(g, hint, hintFont, fmtLeft);

            float keysTotalW = 0f;
            var keyWidths = new float[keys.Length];
            for (int i = 0; i < keys.Length; i++)
            {
                keyWidths[i] = MeasureWidth(g, keys[i], keyFont, fmtLeft) + keyPadX * 2;
                keysTotalW += keyWidths[i] + (i > 0 ? keyGap : 0f);
            }

            float hintX = rightEdge - keysTotalW - 6f * s - hintW;
            DrawText(g, hint, hintFont, fmtLeft, new RectF { X = hintX, Y = headerY, W = hintW + 4f * s, H = headerH }, paused ? 0xFFFCA5A5u : 0xFF94A3B8u);

            uint keyBg = paused ? 0x18FFFFFFu : 0x13FFFFFFu;
            uint keyBorder = paused ? 0x36FCA5A5u : 0x24FFFFFFu;
            uint keyText = paused ? 0xFFFFF1F2u : 0xFFCBD5E1u;
            float kx = rightEdge - keysTotalW;
            for (int i = 0; i < keys.Length; i++)
            {
                float kw = keyWidths[i];
                FillRoundRect(g, kx, keyY, kw, keyH, keyRadius, keyBg);
                StrokeRoundRect(g, kx + 0.5f, keyY + 0.5f, kw - 1f, keyH - 1f, Math.Max(1f, keyRadius - 0.5f), keyBorder, Math.Max(1f, 0.8f * s));
                DrawText(g, keys[i], keyFont, fmtCenter, new RectF { X = kx, Y = keyY, W = kw, H = keyH }, keyText);
                kx += kw + keyGap;
            }

            // Static title on top-left
            float titleX = leftEdge + 18f * s;
            float titleMaxW = Math.Max(0, hintX - 8f * s - titleX);
            DrawText(g, title, headerFont, fmtEllipsis, new RectF { X = titleX, Y = headerY, W = titleMaxW, H = headerH }, paused ? 0xFFFCA5A5u : 0xFFCBD5E1u);

            // --- Bottom inset live panel (dynamic content only) ---
            float boxX = leftEdge;
            float boxY = cy + 34f * s;
            float boxW = cw - padX * 2;
            float boxH = 33f * s;
            float boxR = 8f * s;

            FillRoundRect(g, boxX, boxY, boxW, boxH, boxR, paused ? 0x18EF4444u : 0x11FFFFFFu);
            StrokeRoundRect(g, boxX + 0.5f, boxY + 0.5f, boxW - 1f, boxH - 1f, Math.Max(1f, boxR - 0.5f), paused ? 0x5CEF4444u : 0x3EF59E0Bu, Math.Max(1f, 0.9f * s));

            // Accent vertical bar inside the live panel
            float barW = 3f * s, barH = 17f * s;
            FillRoundRect(g, boxX + 7f * s, boxY + (boxH - barH) * 0.5f, barW, barH, barW * 0.5f, paused ? 0xFFEF4444u : 0xFFFBBF24u);

            float actX = boxX + 17f * s;
            float actRight = boxX + boxW - 10f * s;

            if (!paused && elapsed.Length > 0)
            {
                float pillTextW = MeasureWidth(g, elapsed, pillFont, fmtLeft);
                float pillPadX = 8f * s;
                float pillW = pillTextW + pillPadX * 2;
                float pillH = 20f * s;
                float pillX = boxX + boxW - 7f * s - pillW;
                float pillY = boxY + (boxH - pillH) * 0.5f;

                FillRoundRect(g, pillX, pillY, pillW, pillH, pillH * 0.5f, 0x20F59E0Bu);
                StrokeRoundRect(g, pillX + 0.5f, pillY + 0.5f, pillW - 1f, pillH - 1f, Math.Max(1f, pillH * 0.5f - 0.5f), 0x42F59E0Bu, Math.Max(1f, 0.8f * s));
                DrawText(g, elapsed, pillFont, fmtCenter, new RectF { X = pillX, Y = pillY, W = pillW, H = pillH }, 0xFFFDE68Au);

                actRight = pillX - 8f * s;
            }

            float actW = Math.Max(0, actRight - actX);
            DrawText(g, action, actionFont, fmtEllipsis, new RectF { X = actX, Y = boxY, W = actW, H = boxH }, paused ? 0xFFFEF2F2u : 0xFFFFFFFFu);
        }
    }

    // Fonts and string formats are made once per font name and scale (a DPI change makes new ones), not on every repaint:
    // the badge repaints each second and on each call, and making a font family by name is the costly part. Only the overlay thread calls this
    sealed record FontSet(string Name, float Scale, nint Family, nint Header, nint Hint, nint Key, nint Action, nint Pill, nint Left, nint Ellipsis, nint Center);
    static FontSet? fonts;

    static FontSet? Fonts(string name, float s)
    {
        if (fonts is { } f && f.Name == name && f.Scale == s) return f;
        if (fonts is { } old)
        {
            foreach (var fmt in (nint[])[old.Center, old.Ellipsis, old.Left]) if (fmt != 0) GdipDeleteStringFormat(fmt);
            foreach (var font in (nint[])[old.Pill, old.Action, old.Key, old.Hint, old.Header]) if (font != 0) GdipDeleteFont(font);
            GdipDeleteFontFamily(old.Family);
            fonts = null;
        }
        var family = CreateFontFamily(name);
        if (family == 0) return null;
        GdipCreateFont(family, 11f * s, FontStyleBold, UnitPixel, out var header);
        GdipCreateFont(family, 10f * s, FontStyleRegular, UnitPixel, out var hint);
        GdipCreateFont(family, 9.5f * s, FontStyleBold, UnitPixel, out var key);
        GdipCreateFont(family, 13.5f * s, FontStyleBold, UnitPixel, out var action);
        GdipCreateFont(family, 11f * s, FontStyleBold, UnitPixel, out var pill);
        return fonts = new(name, s, family, header, hint, key, action, pill,
            CreateStringFormat(StringAlignNear, ellipsis: false), CreateStringFormat(StringAlignNear, ellipsis: true), CreateStringFormat(StringAlignCenter, ellipsis: false));
    }

    static nint CreateFontFamily(string name)
    {
        if (GdipCreateFontFamilyFromName(name, 0, out var fam) == 0 && fam != 0) return fam;
        if (name != "Segoe UI" && GdipCreateFontFamilyFromName("Segoe UI", 0, out fam) == 0 && fam != 0) return fam;
        return GdipGetGenericFontFamilySansSerif(out fam) == 0 ? fam : 0;
    }

    static nint CreateStringFormat(int align, bool ellipsis)
    {
        if (GdipStringFormatGetGenericTypographic(out var gen) != 0) return 0;
        if (GdipCloneStringFormat(gen, out var fmt) != 0) return 0;
        GdipSetStringFormatFlags(fmt, StringFormatFlagsNoWrap);
        GdipSetStringFormatAlign(fmt, align);
        GdipSetStringFormatLineAlign(fmt, StringAlignCenter);
        if (ellipsis) GdipSetStringFormatTrimming(fmt, StringTrimmingEllipsisCharacter);
        return fmt;
    }

    static float MeasureWidth(nint g, string text, nint font, nint fmt)
    {
        var layout = new RectF { X = 0, Y = 0, W = 2000, H = 200 };
        return GdipMeasureString(g, text, text.Length, font, layout, fmt, out var box, out _, out _) == 0 ? box.W : 0;
    }

    static void DrawText(nint g, string text, nint font, nint fmt, RectF rect, uint color)
    {
        if (GdipCreateSolidFill(color, out var brush) != 0) return;
        GdipDrawString(g, text, text.Length, font, rect, fmt, brush);
        GdipDeleteBrush(brush);
    }

    static nint CreateRoundRectPath(float x, float y, float w, float h, float r)
    {
        GdipCreatePath(0, out var path);
        r = Math.Min(r, Math.Min(w, h) * 0.5f);
        float d = Math.Max(0.1f, r * 2f);
        GdipAddPathArc(path, x, y, d, d, 180, 90);
        GdipAddPathArc(path, x + w - d, y, d, d, 270, 90);
        GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0, 90);
        GdipAddPathArc(path, x, y + h - d, d, d, 90, 90);
        GdipClosePathFigure(path);
        return path;
    }

    static void FillRoundRect(nint g, float x, float y, float w, float h, float r, uint color)
    {
        var path = CreateRoundRectPath(x, y, w, h, r);
        if (GdipCreateSolidFill(color, out var brush) == 0)
        {
            GdipFillPath(g, brush, path);
            GdipDeleteBrush(brush);
        }
        GdipDeletePath(path);
    }

    static void StrokeRoundRect(nint g, float x, float y, float w, float h, float r, uint color, float width)
    {
        var path = CreateRoundRectPath(x, y, w, h, r);
        DrawPath(g, path, color, width);
        GdipDeletePath(path);
    }

    static void DrawPath(nint g, nint path, uint color, float width)
    {
        if (GdipCreatePen1(color, width, UnitPixel, out var pen) != 0) return;
        GdipDrawPath(g, pen, path);
        GdipDeletePen(pen);
    }

    static void FillCircle(nint g, float cx, float cy, float r, uint color)
    {
        if (GdipCreateSolidFill(color, out var brush) != 0) return;
        GdipFillEllipse(g, brush, cx - r, cy - r, r * 2f, r * 2f);
        GdipDeleteBrush(brush);
    }
}
