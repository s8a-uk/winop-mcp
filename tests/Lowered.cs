using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Starts a command from an elevated (High) process with the token a UAC-filtered administrator gets: administrator groups deny-only,
// privileges removed, Medium integrity label; same user, session and desktop. CI runners run elevated with no split token, so this is
// how CI gets a normal-privilege process. Compiled by run-lowered.ps1 with Add-Type (Windows PowerShell 5.1)
public static class Lowered
{
    [StructLayout(LayoutKind.Sequential)] struct SidAndAttributes { public IntPtr Sid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential)] struct TokenMandatoryLabel { public SidAndAttributes Label; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo { public int cb; public string Reserved, Desktop, Title; public int X, Y, W, H, CountX, CountY, Fill, Flags; public short Show, Reserved2; public IntPtr Reserved3, StdIn, StdOut, StdErr; }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInformation { public IntPtr Process, Thread; public int Pid, Tid; }

    [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool CreateRestrictedToken(IntPtr token, uint flags, uint nDisable, IntPtr disable, uint nDelete, IntPtr delete, uint nRestrict, IntPtr restrict, out IntPtr newToken);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSidToSid(string sid, out IntPtr psid);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr sd, IntPtr size);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetSecurityDescriptorDacl(IntPtr sd, out bool present, out IntPtr dacl, out bool defaulted);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr token, int cls, ref TokenMandatoryLabel label, int size);
    [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr token, int cls, ref IntPtr dacl, int size);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CreateProcessAsUser(IntPtr token, string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref StartupInfo si, out ProcessInformation pi);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetHandleInformation(IntPtr h, uint mask, uint flags);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h, out int code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static Exception Fail(string what) { return new Exception(what + " failed: " + Marshal.GetLastWin32Error()); }

    static IntPtr MediumToken()
    {
        IntPtr token, restricted, medium, sd, dacl; bool present, defaulted;
        // TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ASSIGN_PRIMARY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID
        if (!OpenProcessToken(GetCurrentProcess(), 0x0002 | 0x0008 | 0x0001 | 0x0080 | 0x0100, out token)) throw Fail("OpenProcessToken");
        if (!CreateRestrictedToken(token, 0x4 /*LUA_TOKEN*/ | 0x1 /*DISABLE_MAX_PRIVILEGE*/, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, IntPtr.Zero, out restricted)) throw Fail("CreateRestrictedToken");
        CloseHandle(token);
        if (!ConvertStringSidToSid("S-1-16-8192", out medium)) throw Fail("ConvertStringSidToSid");
        var label = new TokenMandatoryLabel { Label = new SidAndAttributes { Sid = medium, Attributes = 0x20 /*SE_GROUP_INTEGRITY*/ } };
        if (!SetTokenInformation(restricted, 25 /*TokenIntegrityLevel*/, ref label, Marshal.SizeOf(label) + 12)) throw Fail("SetTokenInformation(IntegrityLevel)");
        // The default DACL names Administrators, now deny-only: without this the new process could not open its own token
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor("D:(A;;GA;;;" + user + ")(A;;GA;;;SY)", 1, out sd, IntPtr.Zero)) throw Fail("ConvertStringSecurityDescriptorToSecurityDescriptor");
        GetSecurityDescriptorDacl(sd, out present, out dacl, out defaulted);
        if (!SetTokenInformation(restricted, 6 /*TokenDefaultDacl*/, ref dacl, IntPtr.Size)) throw Fail("SetTokenInformation(DefaultDacl)");
        return restricted;
    }

    // Runs cmd with stdout and stderr going to logPath. wait: returns the exit code; otherwise returns the pid at once
    public static int Run(string cmd, string logPath, bool wait)
    {
        var token = MediumToken();
        using (var log = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
        {
            var h = log.SafeFileHandle.DangerousGetHandle();
            if (!SetHandleInformation(h, 1 /*HANDLE_FLAG_INHERIT*/, 1)) throw Fail("SetHandleInformation");
            var si = new StartupInfo { cb = Marshal.SizeOf(typeof(StartupInfo)), Desktop = "winsta0\\default", Flags = 0x100 /*STARTF_USESTDHANDLES*/, StdOut = h, StdErr = h };
            ProcessInformation pi;
            if (!CreateProcessAsUser(token, null, cmd, IntPtr.Zero, IntPtr.Zero, true, 0x08000000 /*CREATE_NO_WINDOW*/, IntPtr.Zero, null, ref si, out pi)) throw Fail("CreateProcessAsUser");
            CloseHandle(token); CloseHandle(pi.Thread);
            if (!wait) { CloseHandle(pi.Process); return pi.Pid; }
            WaitForSingleObject(pi.Process, 0xFFFFFFFF);
            int code; GetExitCodeProcess(pi.Process, out code); CloseHandle(pi.Process);
            return code;
        }
    }
}
