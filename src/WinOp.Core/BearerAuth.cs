using System.Security.Cryptography;
using System.Text;

namespace WinOp.Core;

// Authorization header check: SHA-256 of both sides, compared in fixed time
public sealed class BearerAuth(string token)
{
    readonly byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));

    public bool Accepts(string authorizationHeader)
    {
        var given = SHA256.HashData(Encoding.UTF8.GetBytes(authorizationHeader.StartsWith("Bearer ", StringComparison.Ordinal) ? authorizationHeader[7..] : ""));
        return CryptographicOperations.FixedTimeEquals(given, hash);
    }
}
