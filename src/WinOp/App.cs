using System.Reflection;
using WinOp.Services;

namespace WinOp;

// Process-wide state of the MCP host. Service is set once by Program before the hosts start
static class App
{
    public static readonly string Version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
    public static volatile string[] Listen = [];
    public static WinOpService Service = null!;
}
