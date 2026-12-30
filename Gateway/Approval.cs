// Our own (odd/tasks/agent-gateway.md S3-S4): the human approves every pedal write in a native macOS dialog. Only an
// explicit "Aplicar" approves; "Cancelar", closing it, no answer in 120 s or any failure to show it is a no.
using System.Diagnostics;
using System.Text;

namespace Gp200.Replica.Gateway;

internal sealed record ApprovalRequest(string Title, string Message);

internal interface IApprover
{
    Task<bool> ApproveAsync(ApprovalRequest request);
}

internal sealed class OsascriptApprover(Func<string[], TimeSpan, Task<(int Exit, string Output)>>? run = null) : IApprover
{
    internal const int Seconds = 120;
    internal const string Apply = "Aplicar", Cancel = "Cancelar";

    public async Task<bool> ApproveAsync(ApprovalRequest request)
    {
        try
        {
            var (exit, output) = await (run ?? RunAsync)(Arguments(request), TimeSpan.FromSeconds(Seconds + 15));
            return Approved(exit, output);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write("gateway approval dialog failed", error);
            return false;
        }
    }

    internal static string[] Arguments(ApprovalRequest request) =>
        ["-e", $"display dialog \"{Quote(request.Message)}\" with title \"{Quote(request.Title)}\" buttons {{\"{Cancel}\", \"{Apply}\"}} default button \"{Cancel}\" with icon caution giving up after {Seconds}"];

    /// <summary>AppleScript string literal: backslashes and quotes escaped.</summary>
    static string Quote(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    internal static bool Approved(int exit, string output) =>
        exit == 0 && output.Contains($"button returned:{Apply}", StringComparison.Ordinal) && output.Contains("gave up:false", StringComparison.Ordinal);

    static async Task<(int, string)> RunAsync(string[] arguments, TimeSpan timeout)
    {
        var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("osascript no arrancó.");
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            string output = await process.StandardOutput.ReadToEndAsync(cancel.Token);
            await process.WaitForExitAsync(cancel.Token);
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return (-1, "");
        }
    }
}
