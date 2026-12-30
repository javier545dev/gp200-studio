// Our own (odd/tasks/agent-gateway.md S16-S17, T4 verification D1-D5): who approves a write. The app's agent mode
// approves it without the dialog only through a grant fetched over the app's private socket from a peer verified to be
// the GP200 app (Studio/Device/AgentGrantChannel.cs); no file is ever trusted. Anything else (no mode, wrong peer, a grant
// that does not cover the tool or every touched slot, a write that cannot be undone, a plan with warnings, no time left)
// asks the human in the dialog, or refuses. A grant approval is checked again right before the write.
namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    internal enum Approval { Refused, Dialog, Grant }

    AgentGrantClient? grants;

    /// <summary>The app's grant, served next to the pedal lock both processes share (tests replace the peer verifier).</summary>
    internal AgentGrantClient Grants
    {
        get => grants ??= new AgentGrantClient(AgentGrantChannel.DirectoryNextTo(pedalLock.Path));
        set => grants = value;
    }

    /// <summary>The clock for the per-call approval budget (tests replace it).</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>When the current tool call arrived (before waiting for the previous one).</summary>
    long callStarted;

    /// <summary>The shortest dialog worth showing; with less time left in the call's budget it is not shown.</summary>
    internal const int MinimumDialogSeconds = 5;

    /// <summary>D5: seconds of the call's budget (<see cref="OsascriptApprover.Seconds"/>, from its arrival) still left.</summary>
    int SecondsLeft() => OsascriptApprover.Seconds - (int)Math.Ceiling(Time.GetElapsedTime(callStarted).TotalSeconds);

    /// <summary>Why a grant cannot approve this write before even asking the app (null when it may).</summary>
    static string? NotForGrant(bool undoable, bool warned) =>
        !undoable ? "no se puede deshacer" : warned ? "el plan tiene avisos que la persona debe ver" : null;

    /// <summary>
    /// How the write was approved: by a valid grant (no dialog) or by the human's "Aplicar"; Refused otherwise.
    /// Only undoable writes without warnings can be approved by a grant; <paramref name="slots"/> are the preset slots
    /// the write touches (none for drums, IR, settings). The approval is journaled in <paramref name="folder"/>.
    /// </summary>
    async Task<Approval> ApproveAsync(string tool, IReadOnlyCollection<int> slots, bool undoable, bool warned, string folder, ApprovalRequest request, CancellationToken cancel)
    {
        string? refusal = NotForGrant(undoable, warned) ?? await Grants.RefusalAsync(tool, slots, cancel);
        if (refusal is null && !cancel.IsCancellationRequested)
        {
            journal.MarkApproval(folder, AgentGrants.ApprovedByGrant);
            ConnectionLog.Write($"gateway {tool}: {AgentGrants.ApprovedByGrant} journal {folder}", null);
            return Approval.Grant;
        }
        ConnectionLog.Write($"gateway {tool}: dialog ({refusal})", null);
        int left = SecondsLeft();
        if (left < MinimumDialogSeconds) return Approval.Refused;
        bool approved = await approver.ApproveAsync(request with { Seconds = Math.Min(left, OsascriptApprover.Seconds) }, cancel);
        if (approved && !cancel.IsCancellationRequested) journal.MarkApproval(folder, AgentGrants.ApprovedInDialog);
        return approved ? Approval.Dialog : Approval.Refused;
    }

    /// <summary>D4: right before writing, a grant approval must still hold; null when it does (or the human approved).</summary>
    async Task<string?> GrantWithdrawnAsync(Approval approval, string tool, IReadOnlyCollection<int> slots, CancellationToken cancel) =>
        approval == Approval.Grant ? await Grants.RefusalAsync(tool, slots, cancel) : null;

    /// <summary>The refusal text when nobody approved: the human's no, or no time left in the call's budget.</summary>
    static string NotApproved(string position) =>
        $"La persona no aprobó la escritura en {position} (Cancelar o sin respuesta en {OsascriptApprover.Seconds} s desde que llegó la llamada).";
}
