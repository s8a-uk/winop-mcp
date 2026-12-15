using System.Net;
using System.Net.Sockets;

namespace WinOp.Core;

// The WSL host adapter address to listen on
public static class WslAdapter
{
    public sealed record Adapter(string Name, bool Up, IReadOnlyList<IPAddress> Addresses);

    // The first IPv4 address (not link-local) of an up adapter whose name starts with "vEthernet (WSL". null if none
    public static string? Pick(IEnumerable<Adapter> adapters) => adapters
        .Where(n => n.Name.StartsWith("vEthernet (WSL", StringComparison.Ordinal) && n.Up)
        .SelectMany(n => n.Addresses)
        // not 169.254.0.0/16 (APIPA), which the adapter may carry for a moment before HNS gives it its 172.x.x.1
        .Where(a => a.AddressFamily == AddressFamily.InterNetwork && a.GetAddressBytes() is not [169, 254, ..])
        .Select(a => a.ToString()).FirstOrDefault();
}
