namespace WinOp.Core;

// Store for snapshot refs (e1, e2 ...). Numbers are serial across the whole server (they keep increasing across snapshots and windows, and never overlap).
// A ref is valid only for that window's latest snapshot. Holds only the most recent max entries overall and only within ttl.
// Thread safety is the caller's (UIA thread). The clock can be replaced (for tests).
// firstRef: starting number for continuing from where it left off when the UIA thread is rebuilt (so old refs do not hit new elements)
public sealed class RefStore<T>(int max = 4, TimeSpan? ttl = null, Func<DateTime>? now = null, int firstRef = 1) where T : class
{
    sealed record Entry(string Id, nint Hwnd, DateTime At, int First, IReadOnlyList<T> Elements);
    readonly List<Entry> entries = [];
    readonly TimeSpan life = ttl ?? TimeSpan.FromMinutes(2);
    readonly Func<DateTime> clock = now ?? (() => DateTime.UtcNow);
    int counter;
    int next = firstRef;

    // Number assigned to elements[0] by the next Add. The caller writes rows with this number first, and must not let another Add in before its Add
    public int NextRef => next;

    // elements[0] is e{NextRef}. Returns the new snapshot's id (s1, s2 ...)
    public string Add(nint hwnd, IReadOnlyList<T> elements)
    {
        Expire();
        entries.RemoveAll(e => e.Hwnd == hwnd);
        var id = $"s{++counter}";
        entries.Add(new(id, hwnd, clock(), next, elements));
        next += elements.Count;
        if (entries.Count > max) entries.RemoveRange(0, entries.Count - max);
        return id;
    }

    // Numbers are unique across the server, so a ref alone determines (hwnd, element). true only if it is in that hwnd's latest snapshot and within its lifetime
    public bool TryGet(string? @ref, out nint hwnd, out T element)
    {
        hwnd = 0; element = null!;
        Expire();
        if (string.IsNullOrEmpty(@ref) || @ref.Length < 2 || @ref[0] != 'e' || !int.TryParse(@ref.AsSpan(1), out var i)) return false;
        var e = entries.Find(x => i >= x.First && i < x.First + x.Elements.Count);
        if (e == null) return false;
        hwnd = e.Hwnd; element = e.Elements[i - e.First];
        return true;
    }

    public void Clear() => entries.Clear();

    void Expire() { var t = clock() - life; entries.RemoveAll(e => e.At < t); }
}
