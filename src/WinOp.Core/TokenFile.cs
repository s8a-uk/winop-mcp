using System.Security.Cryptography;

namespace WinOp.Core;

// The bearer token file. Read on every start; if absent or empty, 32 random bytes as lowercase hex are written. Never displayed or logged
public static class TokenFile
{
    public static string LoadOrCreate(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        for (var attempt = 0; ; attempt++)
        {
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            if (File.Exists(path))
            {
                if (File.ReadAllText(path).Trim() is { Length: > 0 } t) return t;
                // Empty: another start may have just created it and not written it yet. Still empty after 250 ms: replace it
                if (attempt < 5) { Thread.Sleep(50); continue; }
                File.WriteAllText(path, token);
                return token;
            }
            // CreateNew, so two first starts at once cannot each keep a token of their own: the loser reads the winner's
            try
            {
                using var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                f.Write(System.Text.Encoding.ASCII.GetBytes(token));
                return token;
            }
            catch (IOException) when (File.Exists(path)) { }
        }
    }
}
