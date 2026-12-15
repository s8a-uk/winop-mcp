using System.Runtime.InteropServices;
using WinOp.Core;
using static WinOp.Core.SnapshotFormat;

namespace WinOp.Services.Platform;

// Supplements UIA snapshot with Win32 messages for classic TreeView / ComboBox / ListBox controls.
// Read-only (TVM_GETITEMW and TVM_GETNEXTITEM do not change the expanded state). lParam is not requested. Messages use SMTO_ABORTIFHUNG + 1 second
static unsafe partial class Win32Read
{
    const int MaxItems = 500, MaxDepth = 40;

    [LibraryImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] private static partial nint SendMessageTimeout(nint h, uint msg, nuint w, nint l, uint flags, uint timeoutMs, out nuint result);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")] private static partial int GetWindowLong(nint h, int index);
    [LibraryImport("kernel32.dll")] private static partial nint VirtualAllocEx(nint p, nint addr, nuint size, uint type, uint protect);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool VirtualFreeEx(nint p, nint addr, nuint size, uint type);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool WriteProcessMemory(nint p, nint addr, byte* buf, nuint n, out nuint done);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool ReadProcessMemory(nint p, nint addr, byte* buf, nuint n, out nuint done);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool IsWow64Process2(nint p, out ushort processMachine, out ushort nativeMachine);
    [LibraryImport("oleacc.dll")] private static partial nint GetProcessHandleFromHwnd(nint h);

    // null for classes out of scope (Classify.Win32 matches WinForms class names too)
    public static List<string>? Read(nint hwnd, int indent, Func<bool> expired) => Classify.Win32(Windows.Class(hwnd)) switch
    {
        Classify.Win32Kind.Tree => Tree(hwnd, indent, expired),
        Classify.Win32Kind.Combo => Combo(hwnd, indent, expired),
        Classify.Win32Kind.List => List(hwnd, indent, expired),
        _ => null,
    };

    static bool Send(nint h, uint msg, nint w, nint l, out nint r)
    {
        var ok = SendMessageTimeout(h, msg, (nuint)w, l, 2 /*SMTO_ABORTIFHUNG*/, 1000, out var x) != 0;
        r = (nint)x;
        return ok;
    }

    static List<string> Note(int indent, string s) => [Win32Line(indent, s)];

    const int MaxComboText = 100000, ComboMargin = 65536;

    static List<string> Combo(nint h, int indent, Func<bool> expired)
    {
        if (RemoteStructs.ComboOwnerDrawNoStrings((uint)GetWindowLong(h, -16))) return Note(indent, "combo items not read (owner-draw without strings)");
        // CB_GETLBTEXT takes no buffer size, so a window that grows its text between the length and the text can write past ours.
        // Skip below-Medium (Low / Untrusted) or unreadable windows; others get a spare margin
        if (Privilege.BelowMedium(Windows.PidOf(h))) return Note(indent, "combo items not read (below-medium integrity window)");
        if (!Send(h, 0x146 /*CB_GETCOUNT*/, 0, 0, out var count) || count < 0 || count > int.MaxValue) return Note(indent, "combo items not read (no response)");
        if (!Send(h, 0x147 /*CB_GETCURSEL*/, 0, 0, out var sel)) sel = -1; // no answer is "unknown" (-1), not item 0
        var items = new List<string>();
        var n = (int)Math.Min(count, MaxItems);
        var buf = n > 0 ? new char[MaxComboText + ComboMargin] : [];
        for (int i = 0; i < n && !expired(); i++)
        {
            string s = "?";
            if (Send(h, 0x149 /*CB_GETLBTEXTLEN*/, i, 0, out var len) && len is >= 0 and < MaxComboText)
            {
                fixed (char* b = buf)
                    if (Send(h, 0x148 /*CB_GETLBTEXT*/, i, (nint)b, out var got) && got >= 0) s = new string(b, 0, (int)Math.Min(got, len));
            }
            items.Add(s);
        }
        return [ComboLine(indent, (int)sel, items, (int)count)];
    }

    static List<string> List(nint h, int indent, Func<bool> expired)
    {
        if (!RemoteStructs.ListOwnerDrawNoStrings((uint)GetWindowLong(h, -16))) return []; // a ListBox that has strings is readable via UIA
        if (!Send(h, 0x18B /*LB_GETCOUNT*/, 0, 0, out var count) || count < 0 || count > int.MaxValue) return Note(indent, "list items not read (no response)");
        var data = new List<long>();
        var n = (int)Math.Min(count, MaxItems);
        for (int i = 0; i < n && !expired(); i++)
            if (Send(h, 0x199 /*LB_GETITEMDATA*/, i, 0, out var d)) data.Add(d);
        return [ListItemDataLine(indent, data, (int)count)];
    }

    // 0 = 64-bit (x64 layout usable), 1 = 32-bit, 2 = cannot determine
    static int Bitness(uint pid)
    {
        var p = Privilege.OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
        if (p == 0) return 2;
        try { return !IsWow64Process2(p, out var m, out _) ? 2 : m == 0x14C /*I386*/ ? 1 : 0; }
        finally { CloseHandle(p); }
    }

    static List<string> Tree(nint h, int indent, Func<bool> expired)
    {
        var pid = Windows.PidOf(h);
        switch (Bitness(pid))
        {
            case 1: return Note(indent, "tree items not read (32-bit process: TVITEM layout not supported in this version)");
            case 2: return Note(indent, "tree items not read (cannot determine the process bitness)");
        }
        var proc = Privilege.OpenProcess(0x8 | 0x10 | 0x20 /*VM_OPERATION|VM_READ|VM_WRITE*/, false, pid);
        if (proc == 0) proc = GetProcessHandleFromHwnd(h); // a way to read an administrator's window from uiAccess
        if (proc == 0) return Note(indent, "tree items not read (cannot open the process memory)");
        var mem = VirtualAllocEx(proc, 0, 4096, 0x3000, 0x04);
        var freeMem = true;
        try
        {
            if (mem == 0) return Note(indent, "tree items not read (cannot allocate remote memory)");
            var items = new List<(int Depth, string Text, TreeState State)>();
            bool trunc = false, fail = false;

            nint Next(uint flag, nint item) { if (!Send(h, 0x110A /*TVM_GETNEXTITEM*/, (nint)flag, item, out var r)) { fail = true; return 0; } return r; }

            (string, bool)? ReadItem(nint item)
            {
                var buf = new byte[2048]; // TVITEMW at the start, string buffer at +1024
                RemoteStructs.BuildTvItem(item, mem + 1024, 511).CopyTo(buf, 0);
                nuint n;
                fixed (byte* b = buf)
                {
                    if (!WriteProcessMemory(proc, mem, b, 2048, out n)) { fail = true; return null; }
                    if (!Send(h, 0x113E /*TVM_GETITEMW*/, 0, mem, out _)) { freeMem = false; fail = true; return null; } // on no response, do not free since the target may write later
                    if (!ReadProcessMemory(proc, mem, b, 2048, out n)) { fail = true; return null; }
                }
                return (RemoteStructs.ReadUtf16Z(buf, 1024, 511), RemoteStructs.TvItemExpanded(buf));
            }

            void Walk(nint item, int depth)
            {
                for (; item != 0 && !fail; item = Next(1 /*TVGN_NEXT*/, item))
                {
                    if (items.Count >= MaxItems || expired()) { trunc = true; return; }
                    if (ReadItem(item) is not var (text, expanded)) return;
                    var child = Next(4 /*TVGN_CHILD*/, item);
                    items.Add((depth, text, child == 0 ? TreeState.Leaf : expanded ? TreeState.Expanded : TreeState.Collapsed));
                    if (child != 0 && depth + 1 < MaxDepth) Walk(child, depth + 1);
                    if (trunc) return;
                }
            }
            Walk(Next(0 /*TVGN_ROOT*/, 0), 0);

            var lines = new List<string> { Win32Line(indent, $"tree items={items.Count}" + (trunc ? " (truncated)" : "") + (fail ? " (read failed part-way)" : "")) };
            lines.AddRange(items.Select(i => TreeItemLine(indent, i.Depth, i.Text, i.State)));
            return lines;
        }
        finally
        {
            if (mem != 0 && freeMem) VirtualFreeEx(proc, mem, 0, 0x8000);
            CloseHandle(proc);
        }
    }
}
