using WinOp.Core;
using Xunit;

public class CaptureMapTests
{
    [Fact]
    public void FitNeverUpscales() => Assert.Equal((800, 600, 1.0), CaptureMap.Fit(800, 600, 1568));

    [Fact]
    public void FitShrinksLongEdge()
    {
        var (w, h, s) = CaptureMap.Fit(1886, 2068, 1568);
        Assert.Equal(1568, h);
        Assert.Equal(1430, w); // 1886 * 1568 / 2068 = 1430.0
        Assert.Equal(1568.0 / 2068, s, 3);
    }

    [Theory]
    [InlineData(100, 800, 600, 320, 240)]   // clamped to the lower bound 320
    [InlineData(99999, 8000, 2000, 3840, 960)] // clamped to the upper bound 3840
    public void FitClampsEdge(int req, int w, int h, int ew, int eh)
    {
        var r = CaptureMap.Fit(w, h, req);
        Assert.Equal((ew, eh), (r.Width, r.Height));
    }

    [Fact]
    public void ToScreenMapsAndRejectsOutside()
    {
        var c = new CaptureInfo("c1", 1, 100, 200, 0.5, 400, 300, 100, 200, 900, 800, DateTime.UtcNow);
        Assert.Equal((300, 440), CaptureMap.ToScreen(c, 100, 120));
        Assert.Null(CaptureMap.ToScreen(c, 400, 0));
        Assert.Null(CaptureMap.ToScreen(c, -1, 0));
    }

    [Fact]
    public void KeepsEightAndExpiresAfterTwoMinutes()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var m = new CaptureMap(now: () => t);
        var ids = Enumerable.Range(0, 9).Select(i => m.Add(1, 0, 0, 1, 10, 10, (0, 0, 10, 10)).Id).ToList();
        Assert.False(m.TryGet(ids[0], out _));
        Assert.True(m.TryGet(ids[8], out var c));
        Assert.Equal(1, (int)c.Hwnd);
        t += TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1);
        Assert.False(m.TryGet(ids[8], out _));
    }
}
