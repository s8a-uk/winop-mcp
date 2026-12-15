using System.Text;

namespace WinOp;

// Writes only the tool name, duration and error code. Tokens, element contents and typed text are never passed in
static class Log
{
    static readonly object gate = new();
    static readonly string path = Path.Combine(Paths.Root, "log", "winop.log");

    public static void Write(string line)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Resident for months: keep one previous file of 5 MB
                if (new FileInfo(path) is { Exists: true, Length: > 5 * 1024 * 1024 }) File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}\n", new UTF8Encoding(false));
            }
        }
        catch { } // a logging failure must not stop the tool
    }
}

static class Paths
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "winop-mcp");
}
