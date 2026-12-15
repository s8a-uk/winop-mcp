using System.Runtime.InteropServices;

namespace WinOp.Services.Platform;

// Whether the Windows display language is Japanese. CultureInfo is not used (InvariantGlobalization is on)
static partial class UiLanguage
{
    [LibraryImport("kernel32.dll")] private static partial ushort GetUserDefaultUILanguage();

    public static readonly bool Japanese = (GetUserDefaultUILanguage() & 0x3FF) == 0x11; // LANG_JAPANESE
}
