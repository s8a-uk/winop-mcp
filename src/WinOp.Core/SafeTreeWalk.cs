namespace WinOp.Core;

// Minimal interface for walking a tree. The implementation wrapping UIA's RawViewWalker + CompareElements is in src/WinOp.Services/Platform/Uia (UiaNav)
public interface ITreeNav<T> where T : class
{
    T? FirstChild(T n);
    T? NextSibling(T n);
    T? Parent(T n);
    bool Same(T a, T b);
    int ProcessId(T n);
    nint WindowHandle(T n); // 0 = has no window
}

public enum Truncation { None, MaxElements, Deadline }

public readonly record struct WalkNode<T>(T Element, int Depth);

public sealed record WalkResult<T>(List<WalkNode<T>> Nodes, int Rejected, Truncation Truncated);

// Workaround for a UIA leak seen on real hardware. Opening an old v5 combo box makes UIA leak the tree into the whole desktop.
// Check the parent before adding a child; accept a child with a different parent only if it is "in the same process and a window not yet visited", and do not walk its following siblings
public static class SafeTreeWalk
{
    public const int MaxDepth = 40;

    public static WalkResult<T> Walk<T>(ITreeNav<T> nav, T root, int maxElements, Func<bool>? deadlineExpired = null) where T : class
    {
        var nodes = new List<WalkNode<T>> { new(root, 0) };
        var visited = new HashSet<nint>();
        var rootHandle = nav.WindowHandle(root);
        if (rootHandle != 0) visited.Add(rootHandle);
        var rootPid = nav.ProcessId(root);
        int rejected = 0;
        var trunc = Truncation.None;

        void Visit(T e, int depth)
        {
            if (depth >= MaxDepth) return;
            for (var c = nav.FirstChild(e); c != null; c = nav.NextSibling(c))
            {
                if (nodes.Count >= maxElements) { trunc = Truncation.MaxElements; return; }
                if (deadlineExpired?.Invoke() == true) { trunc = Truncation.Deadline; return; }
                var h = nav.WindowHandle(c);
                var p = nav.Parent(c);
                if (p == null || !nav.Same(p, e))
                {
                    if (nav.ProcessId(c) == rootPid && (h == 0 || visited.Add(h))) { nodes.Add(new(c, depth + 1)); Visit(c, depth + 1); }
                    else rejected++;
                    return; // the siblings after this belong to a different tree
                }
                if (h != 0 && !visited.Add(h)) { rejected++; continue; }
                nodes.Add(new(c, depth + 1));
                Visit(c, depth + 1);
                if (trunc != Truncation.None) return;
            }
        }
        Visit(root, 0);
        return new(nodes, rejected, trunc);
    }
}
