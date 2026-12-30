// Our own (odd/tasks/agent-gateway.md S16): who approves a write. A valid grant from the app's agent mode approves it
// without the dialog; anything else (no grant, a grant that does not cover the tool or every touched slot, a write that
// cannot be undone, a stale or unreadable grant) asks the human in the dialog as before. The journal records which.
namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    /// <summary>The start time of a live process (tests replace it); see <see cref="AgentGrants.ProcessStartOf"/>.</summary>
    internal Func<int, long?> ProcessStart { get; set; } = AgentGrants.ProcessStartOf;

    /// <summary>The app's grant, next to the pedal lock both processes share.</summary>
    string GrantPath => AgentGrants.PathNextTo(pedalLock.Path);

    /// <summary>
    /// True when the write may go ahead: by a valid grant (no dialog) or by the human's "Aplicar". Undoable writes only
    /// can be approved by a grant; <paramref name="slots"/> are the preset slots the write touches (none for drums,
    /// IR, settings). The approval is journaled in <paramref name="folder"/>.
    /// </summary>
    async Task<bool> ApproveAsync(string tool, IReadOnlyCollection<int> slots, bool undoable, string folder, ApprovalRequest request, CancellationToken cancel)
    {
        string? refusal = undoable ? AgentGrants.Refusal(GrantPath, tool, slots, ProcessStart) : "no se puede deshacer";
        if (refusal is null && !cancel.IsCancellationRequested)
        {
            journal.MarkApproval(folder, AgentGrants.ApprovedByGrant);
            ConnectionLog.Write($"gateway {tool}: {AgentGrants.ApprovedByGrant} journal {folder}", null);
            return true;
        }
        bool approved = await approver.ApproveAsync(request, cancel);
        if (approved && !cancel.IsCancellationRequested) journal.MarkApproval(folder, AgentGrants.ApprovedInDialog);
        return approved;
    }
}
