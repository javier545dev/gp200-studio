// Our own (odd/tasks/agent-gateway.md S1): entry point of the agent gateway. stdout carries only MCP messages, so
// everything else the process prints goes to stderr.
using System.Text;

namespace Gp200.Replica.Gateway;

internal static class Program
{
    /// <summary>Upstream messages (UiText) in the same language as the gateway's own.</summary>
    internal const string Language = "es";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length > 0)
        {
            Console.Error.WriteLine("Uso: Gp200.Gateway (servidor MCP por stdio, sin opciones).");
            return 2;
        }
        UiText.Language = Language;
        OsascriptApprover.Seconds = OsascriptApprover.SecondsFrom(Environment.GetEnvironmentVariable(OsascriptApprover.SecondsVariable));
        var protocol = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        Console.SetOut(Console.Error);
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var pedalLock = new PedalLock();
        var tools = new GatewayTools(new UsbPedalLink(), pedalLock, new OsascriptApprover(), GatewayPaths.User, () => DateTime.Now);
        ConnectionLog.Write($"gateway started (pid {Environment.ProcessId})", null);
        try
        {
            await new McpServer(tools).RunAsync(input, protocol, CancellationToken.None);
            return 0;
        }
        catch (Exception error)
        {
            ConnectionLog.Write("gateway stopped by an error", error);
            Console.Error.WriteLine(error);
            return 1;
        }
        finally
        {
            pedalLock.Release();
            ConnectionLog.Write("gateway stopped", null);
        }
    }
}
