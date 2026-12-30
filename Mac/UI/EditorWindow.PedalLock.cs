// Our own (odd/tasks/agent-gateway.md S5): the editor holds the pedal lock while it is connected and neither connects
// nor auto-connects while the agent gateway holds it.
namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    /// <summary>The shared lock file (tests point it at a temp file).</summary>
    internal PedalLock PedalLock { get; set; } = new();

    internal bool IsLive => live is not null;
    internal Task ConnectForTestAsync(bool automatic) => ToggleLiveAsync(automatic);
    internal Task AutoConnectForTestAsync() => TryAutoConnectAsync();
    internal void ReleasePedalLockForTest() => PedalLock.Release();

    /// <summary>The status text when another live process holds the pedal; null when it is free (nothing taken).</summary>
    /// <summary>S16: while agent mode is on the app leaves the pedal to the agent, the same as when the gateway holds it.</summary>
    string? PedalBusy() => agentMode is { IsOn: true } ? MacText.T(PedalLock.BusyByAgent)
        : PedalLock.ForeignHolder() is { } holder ? MacText.T(PedalLock.BusyText(holder)) : null;

    /// <summary>Takes the pedal before connecting; the status text when another process holds it.</summary>
    string? AcquirePedal()
    {
        if (PedalLock.TryAcquire(PedalLock.App, out var holder)) return null;
        ConnectionLog.Write($"connect refused: pedal held by {holder?.Owner} (pid {holder?.Pid})", null);
        return MacText.T(PedalLock.BusyText(holder!));
    }
}
