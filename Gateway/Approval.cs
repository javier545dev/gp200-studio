// Our own (odd/tasks/agent-gateway.md S3-S4, S17): the human approves every pedal write in a native macOS dialog. Only
// an explicit "Aplicar" approves; "Cancelar", closing it, no answer in time or any failure to show it is a no. The
// dialog gives up at 50 s by default (GP200_APPROVAL_SECONDS, 5-300) so it ends before an MCP client's 60 s timeout.
using System.Diagnostics;
using System.Text;

namespace Gp200.Replica.Gateway;

/// <summary>What the dialog shows; <paramref name="Seconds"/> limits its wait (T4 D5: what is left of the call's budget).</summary>
internal sealed record ApprovalRequest(string Title, string Message, int? Seconds = null);

internal interface IApprover
{
    /// <summary>True only for an explicit approval; <paramref name="cancel"/> (the agent cancelled) closes the dialog as a no.</summary>
    Task<bool> ApproveAsync(ApprovalRequest request, CancellationToken cancel = default);
}

internal sealed class OsascriptApprover(Func<string[], TimeSpan, CancellationToken, Task<(int Exit, string Output)>>? run = null) : IApprover
{
    internal const int DefaultSeconds = 50, KillMargin = 5;
    internal const string SecondsVariable = "GP200_APPROVAL_SECONDS";
    /// <summary>How long the dialog waits before giving up (set once at startup from <see cref="SecondsVariable"/>).</summary>
    internal static int Seconds { get; set; } = DefaultSeconds;
    internal const string Apply = "Aplicar", Cancel = "Cancelar";

    /// <summary>The configured wait: a whole number of seconds from 5 to 300, else the default.</summary>
    internal static int SecondsFrom(string? value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int seconds) && seconds is >= 5 and <= 300
            ? seconds : DefaultSeconds;

    public async Task<bool> ApproveAsync(ApprovalRequest request, CancellationToken cancel = default)
    {
        try
        {
            var (exit, output) = await (run ?? RunAsync)(Arguments(request), TimeSpan.FromSeconds(WaitOf(request) + KillMargin), cancel);
            return Approved(exit, output);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write("gateway approval dialog failed", error);
            return false;
        }
    }

    /// <summary>The dialog's wait: the request's limit when it has one (never above the configured seconds).</summary>
    internal static int WaitOf(ApprovalRequest request) => Math.Clamp(request.Seconds ?? Seconds, 1, Seconds);

    internal static string[] Arguments(ApprovalRequest request) =>
        ["-e", $"display dialog \"{Quote(request.Message)}\" with title \"{Quote(request.Title)}\" buttons {{\"{Cancel}\", \"{Apply}\"}} default button \"{Cancel}\" with icon caution giving up after {WaitOf(request)}"];

    /// <summary>AppleScript string literal: backslashes and quotes escaped.</summary>
    static string Quote(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");

    internal static bool Approved(int exit, string output) =>
        exit == 0 && output.Contains($"button returned:{Apply}", StringComparison.Ordinal) && output.Contains("gave up:false", StringComparison.Ordinal);

    static async Task<(int, string)> RunAsync(string[] arguments, TimeSpan timeout, CancellationToken agentCancel)
    {
        var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, StandardOutputEncoding = Encoding.UTF8 };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("osascript no arrancó.");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(agentCancel);
        cancel.CancelAfter(timeout);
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
