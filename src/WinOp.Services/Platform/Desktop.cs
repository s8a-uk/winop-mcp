using System.Runtime.InteropServices;
using WinOp.Core.Contract;

namespace WinOp.Services.Platform;

static partial class Desktop
{
    [LibraryImport("user32.dll")] private static partial nint OpenInputDesktop(uint f, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] private static unsafe partial bool GetUserObjectInformationW(nint h, int idx, char* buf, int len, out int needed);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseDesktop(nint h);

    // Name of the input desktop. "unavailable" if it cannot be opened (secure desktop or locked)
    public static string InputName()
    {
        var h = OpenInputDesktop(0, false, 0x0001 /*DESKTOP_READOBJECTS*/);
        if (h == 0) return "unavailable";
        try
        {
            var buf = new char[256];
            unsafe { fixed (char* p = buf) return GetUserObjectInformationW(h, 2 /*UOI_NAME*/, p, buf.Length * 2, out _) ? new string(buf).TrimEnd('\0') : "unavailable"; }
        }
        finally { CloseDesktop(h); }
    }

    // Entry of every operation except status. Stops if the input desktop is not the normal user desktop ("Default")
    public static void Require()
    {
        if (!string.Equals(InputName(), "Default", StringComparison.OrdinalIgnoreCase))
            throw new WinOpException(ErrorCode.SecureDesktopOrLocked, "input desktop is unavailable (secure desktop or locked)");
    }
}
