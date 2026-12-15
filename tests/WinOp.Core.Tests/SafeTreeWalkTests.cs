using WinOp.Core;
using Xunit;

public class SafeTreeWalkTests
{
    const int Me = 1, Other = 2;

    // The tree shape is stated explicitly with Parent / First / Next. The sibling chain can disagree with parent/child (reproduces the leaked tree)
    sealed class N(string name, int pid = Me, nint hwnd = 0)
    {
        public string Name = name; public int Pid = pid; public nint Hwnd = hwnd;
        public N? Parent, First, Next;
        public N Add(N child, bool setParent = true)
        {
            if (setParent) child.Parent = this;
            if (First == null) First = child; else { var l = First; while (l.Next != null) l = l.Next; l.Next = child; }
            return this;
        }
    }

    sealed class Nav : ITreeNav<N>
    {
        public HashSet<string> NextCalledOn = [];
        public N? FirstChild(N n) => n.First;
        public N? NextSibling(N n) { NextCalledOn.Add(n.Name); return n.Next; }
        public N? Parent(N n) => n.Parent;
        public bool Same(N a, N b) => ReferenceEquals(a, b);
        public int ProcessId(N n) => n.Pid;
        public nint WindowHandle(N n) => n.Hwnd;
    }

    static string[] Names(WalkResult<N> r) => r.Nodes.Select(n => n.Element.Name).ToArray();

    [Fact]
    public void NormalTreeKeepsOrderAndDepth()
    {
        var root = new N("r", hwnd: 10); var a = new N("a"); var b = new N("b"); var a1 = new N("a1");
        root.Add(a).Add(b); a.Add(a1);
        var r = SafeTreeWalk.Walk(new Nav(), root, 100);
        Assert.Equal(["r", "a", "a1", "b"], Names(r));
        Assert.Equal([0, 1, 2, 1], r.Nodes.Select(n => n.Depth).ToArray());
        Assert.Equal(0, r.Rejected); Assert.Equal(Truncation.None, r.Truncated);
    }

    [Fact]
    public void ForeignChildIsRejectedAndLaterSiblingsAreNotFollowed()
    {
        // the combo's first child is a window of another process whose parent is the desktop. Its siblings (including our own window) follow
        var root = new N("r", hwnd: 10); var combo = new N("combo"); var after = new N("after");
        var desk = new N("desk", Other);
        var f1 = new N("f1", Other, 50) { Parent = desk }; var f2 = new N("f2", Other, 51) { Parent = desk };
        combo.Add(f1, setParent: false); f1.Next = f2; f2.Next = root;
        root.Add(combo).Add(after);
        var nav = new Nav();
        var r = SafeTreeWalk.Walk(nav, root, 100);
        Assert.Equal(["r", "combo", "after"], Names(r));
        Assert.Equal(1, r.Rejected);
        Assert.DoesNotContain("f1", nav.NextCalledOn);
        Assert.All(r.Nodes, n => Assert.Equal(Me, n.Element.Pid));
    }

    [Fact]
    public void CycleBackToVisitedWindowTerminates()
    {
        var root = new N("r", hwnd: 10); var a = new N("a", hwnd: 11);
        root.Add(a);
        a.Add(root, setParent: false); // a's child is root (the parent stays root)
        var r = SafeTreeWalk.Walk(new Nav(), root, 100);
        Assert.Equal(["r", "a"], Names(r));
        Assert.Equal(1, r.Rejected);
    }

    [Fact]
    public void SameWindowReachedTwiceUnderItsRealParentIsSkipped()
    {
        var root = new N("r", hwnd: 10); var a = new N("a", hwnd: 11);
        var dup = new N("dup", hwnd: 11);
        root.Add(a).Add(dup); // the same window (hwnd 11) appears twice as a sibling
        var r = SafeTreeWalk.Walk(new Nav(), root, 100);
        Assert.Equal(["r", "a"], Names(r));
        Assert.Equal(1, r.Rejected);
    }

    [Fact]
    public void SameProcessPopupWithMismatchedParentIsAcceptedOnceAndSiblingsCut()
    {
        var root = new N("r", hwnd: 10); var combo = new N("combo"); var after = new N("after");
        var desk = new N("desk", Other);
        var popup = new N("popup", Me, 60) { Parent = desk }; var popupItem = new N("item");
        popup.Add(popupItem);
        var foreign = new N("foreign", Other, 70) { Parent = desk };
        combo.Add(popup, setParent: false); popup.Next = foreign;
        root.Add(combo).Add(after);
        var nav = new Nav();
        var r = SafeTreeWalk.Walk(nav, root, 100);
        Assert.Equal(["r", "combo", "popup", "item", "after"], Names(r));
        Assert.Equal(0, r.Rejected);
        Assert.DoesNotContain("popup", nav.NextCalledOn);

        // even if the same popup appears again via another path, the second one is not accepted
        var combo2 = new N("combo2"); var again = new N("popup", Me, 60) { Parent = desk };
        combo2.Add(again, setParent: false); root.Add(combo2);
        var r2 = SafeTreeWalk.Walk(new Nav(), root, 100);
        Assert.Single(r2.Nodes, n => n.Element.Name == "popup");
        Assert.Equal(1, r2.Rejected);
    }

    [Fact]
    public void DepthIsLimited()
    {
        var root = new N("n0", hwnd: 1); var cur = root;
        for (int i = 1; i <= 60; i++) { var n = new N($"n{i}"); cur.Add(n); cur = n; }
        var r = SafeTreeWalk.Walk(new Nav(), root, 1000);
        Assert.Equal(SafeTreeWalk.MaxDepth, r.Nodes.Max(n => n.Depth));
        Assert.Equal(Truncation.None, r.Truncated);
    }

    [Fact]
    public void MaxElementsTruncates()
    {
        var root = new N("r", hwnd: 1);
        for (int i = 0; i < 20; i++) root.Add(new N($"c{i}"));
        var r = SafeTreeWalk.Walk(new Nav(), root, 5);
        Assert.Equal(5, r.Nodes.Count);
        Assert.Equal(Truncation.MaxElements, r.Truncated);
    }

    [Fact]
    public void DeadlineTruncatesWithPartialResult()
    {
        var root = new N("r", hwnd: 1);
        for (int i = 0; i < 20; i++) root.Add(new N($"c{i}"));
        int calls = 0;
        var r = SafeTreeWalk.Walk(new Nav(), root, 100, () => ++calls > 3);
        Assert.Equal(4, r.Nodes.Count); // root + 3 children
        Assert.Equal(Truncation.Deadline, r.Truncated);
    }
}
