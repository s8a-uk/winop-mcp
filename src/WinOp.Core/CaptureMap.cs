namespace WinOp.Core;

// Coordinates of a captured image <-> physical screen coordinates, and the store for captureId (click uses it to map coordinates back to the screen)
public sealed record CaptureInfo(string Id, nint Hwnd, int OriginX, int OriginY, double Scale, int Width, int Height, int RectL, int RectT, int RectR, int RectB, DateTime At);

public sealed class CaptureMap(int max = 8, TimeSpan? ttl = null, Func<DateTime>? now = null)
{
    public const int MinEdge = 320, MaxEdge = 3840, DefaultEdge = 1568;

    readonly List<CaptureInfo> entries = [];
    readonly TimeSpan life = ttl ?? TimeSpan.FromMinutes(2);
    readonly Func<DateTime> clock = now ?? (() => DateTime.UtcNow);
    readonly object gate = new();
    int counter;

    // Shrinks only when the long edge exceeds maxLongEdge (clamped to 320-3840); never enlarges. Returns the image size and the actual scale (image / original)
    public static (int Width, int Height, double Scale) Fit(int width, int height, int maxLongEdge)
    {
        var edge = Math.Clamp(maxLongEdge, MinEdge, MaxEdge);
        var longest = Math.Max(width, height);
        if (longest <= edge) return (width, height, 1.0);
        var s = (double)edge / longest;
        var w = Math.Max(1, (int)Math.Round(width * s));
        var h = Math.Max(1, (int)Math.Round(height * s));
        return (w, h, (double)Math.Max(w, h) / longest);
    }

    // Screen coordinate = origin + image coordinate / scale. null if outside the image
    public static (int X, int Y)? ToScreen(CaptureInfo c, int imageX, int imageY) =>
        imageX < 0 || imageY < 0 || imageX >= c.Width || imageY >= c.Height ? null
            : (c.OriginX + (int)Math.Round(imageX / c.Scale), c.OriginY + (int)Math.Round(imageY / c.Scale));

    public CaptureInfo Add(nint hwnd, int originX, int originY, double scale, int width, int height, (int L, int T, int R, int B) rect)
    {
        lock (gate)
        {
            Expire();
            var c = new CaptureInfo($"c{++counter}", hwnd, originX, originY, scale, width, height, rect.L, rect.T, rect.R, rect.B, clock());
            entries.Add(c);
            if (entries.Count > max) entries.RemoveRange(0, entries.Count - max);
            return c;
        }
    }

    public bool TryGet(string id, out CaptureInfo info)
    {
        lock (gate)
        {
            Expire();
            info = entries.Find(e => e.Id == id)!;
            return info != null;
        }
    }

    void Expire() { var t = clock() - life; entries.RemoveAll(e => e.At < t); }
}
