using System.Runtime.InteropServices;
using WinOp.Core;

namespace WinOp.Services.Platform;

static partial class Privilege
{
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool OpenProcessToken(nint p, uint a, out nint t);
    [LibraryImport("advapi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetTokenInformation(nint t, int c, nint b, int l, out int r);
    [LibraryImport("advapi32.dll")] private static partial nint GetSidSubAuthority(nint sid, uint i);
    [LibraryImport("advapi32.dll")] private static partial nint GetSidSubAuthorityCount(nint sid);
    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] internal static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(nint h);

    // Returns: integrity level, uiAccess, TokenElevationType (1=default 2=full 3=limited)
    public static (string Integrity, bool UiAccess, string ElevationType) Self()
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x8 /*TOKEN_QUERY*/, out var tok)) throw new InvalidOperationException("OpenProcessToken failed");
        var buf = Marshal.AllocHGlobal(256);
        try
        {
            var il = IntegrityRank(tok, buf) ?? throw new InvalidOperationException("TokenIntegrityLevel unreadable");
            // A failed call leaves buf as it was, so its contents are read only after a success
            var ui = GetTokenInformation(tok, 26 /*TokenUIAccess*/, buf, 256, out _) && Marshal.ReadInt32(buf) != 0;
            var et = !GetTokenInformation(tok, 18 /*TokenElevationType*/, buf, 256, out _) ? "unknown"
                : Marshal.ReadInt32(buf) switch { 1 => "default", 2 => "full", 3 => "limited", var n => $"unknown({n})" };
            return (Classify.IntegrityName(il), ui, et);
        }
        finally { Marshal.FreeHGlobal(buf); CloseHandle(tok); }
    }

    // null if unreadable (never read an uninitialized buffer as a SID)
    static uint? IntegrityRank(nint tok, nint buf)
    {
        if (!GetTokenInformation(tok, 25 /*TokenIntegrityLevel*/, buf, 256, out _)) return null;
        var sid = Marshal.ReadIntPtr(buf);
        if (sid == 0) return null;
        var subCount = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
        if (subCount == 0) return null;
        return (uint)Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(subCount - 1)));
    }

    // True when a target window is below Medium integrity (Low / Untrusted) or unreadable (fail closed),
    // so raw unsized Win32 messages (e.g. CB_GETLBTEXT) are not sent to sandboxed/untrusted windows.
    // Medium-integrity processes under the same user are already inside the accepted single-user boundary (SECURITY.md).
    public static bool BelowMedium(uint pid) => RankOf(pid) is not { } t || t < 0x2000 /*SECURITY_MANDATORY_MEDIUM_RID*/;

    // Integrity rank of a process (0: this one). null if unreadable
    static uint? RankOf(uint pid)
    {
        var proc = pid == 0 ? GetCurrentProcess() : OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
        if (proc == 0) return null;
        var buf = Marshal.AllocHGlobal(256);
        nint tok = 0;
        try { return OpenProcessToken(proc, 0x8, out tok) ? IntegrityRank(tok, buf) : null; }
        finally { Marshal.FreeHGlobal(buf); if (tok != 0) CloseHandle(tok); if (pid != 0) CloseHandle(proc); }
    }

    // Target's integrity (or "unknown" if unreadable), whether it can be read (limited if higher than us) and whether input may go to it (also with uiAccess); Classify.Access
    public static (string Integrity, bool FullAccess, bool Input) Target(uint pid)
    {
        var self = Self();
        var proc = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
        if (proc == 0) return ("unknown", false, false);
        var buf = Marshal.AllocHGlobal(256);
        nint tok = 0;
        try
        {
            if (!OpenProcessToken(proc, 0x8, out tok) || IntegrityRank(tok, buf) is not { } rank) return ("unknown", false, false);
            var name = Classify.IntegrityName(rank);
            var (read, input) = Classify.Access(self.Integrity, self.UiAccess, name);
            return (name, read, input);
        }
        finally { Marshal.FreeHGlobal(buf); if (tok != 0) CloseHandle(tok); CloseHandle(proc); }
    }
}
