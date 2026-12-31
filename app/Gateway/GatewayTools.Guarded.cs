// Our own (odd/tasks/agent-gateway.md S12-S15): the guarded flow of every T3 write (bank operations, drum bank, IR and
// SnapTone uploads, footswitch and settings), the same order as GuardedWriteAsync for presets: read and plan with a
// short session, journal what is there now, ask the human with no USB session open, reconnect and refuse if the target
// changed meanwhile, write through the app's own path, read back, record the outcome. Undo goes through the same flow.
namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    /// <summary>
    /// What a T3 write will do, decided with the state just read. <see cref="Files"/> go into the journal before the
    /// human is asked (the state before, what is sent); <see cref="NoUndo"/> says why undo_last_write cannot restore it.
    /// </summary>
    sealed record ActionPlan(
        string Target, int Slot, string Position, string BeforeName, string NewName, IReadOnlyList<string> Lines,
        IReadOnlyDictionary<string, byte[]> Files, Func<string, ApprovalRequest> Ask,
        string? NoUndo = null, IReadOnlyList<int>? Slots = null, string? Warning = null);

    /// <summary>The readback: whether it confirms the write, why not, and files to keep in the journal.</summary>
    sealed record ActionCheck(bool Ok, string? Problem = null, IReadOnlyDictionary<string, byte[]>? Files = null);

    /// <summary>Runs the guarded flow with the lock held; returns the tool result (plan lines, journal, verified).</summary>
    async Task<object> GuardedActionAsync(string tool, string kind, string? undoOf, string source,
        Func<IPedalSession, Task<ActionPlan>> plan,
        Func<IPedalSession, Task<string?>> changed,
        Func<IPedalSession, Task> write,
        Func<IPedalSession, Task<ActionCheck>> verify,
        Func<ActionPlan, Dictionary<string, object?>>? extra,
        CancellationToken cancel,
        Func<IPedalSession, Task<DrumsStage?>>? drums = null)
    {
        ActionPlan p;
        DrumsStage? stage = null;
        await using (var session = await OpenAsync())
        {
            // S8a: the song's drums (or the ones an undo restores) are read first, so the plan's own warnings can use them, and become one more
            // line of this operation, journaled before anything is sent.
            if (drums is not null) stage = await drums(session);
            p = await plan(session);
            if (stage is not null)
            {
                var files = new Dictionary<string, byte[]>(p.Files);
                if (stage.Changes) files[BeforeDrumsFile] = DrumsFile(stage.Before);
                p = p with { Lines = [.. p.Lines, DrumsLine(stage)], Files = files };
            }
        }
        string folder = journal.BeginAction(kind, p.Target, p.Slot, p.Position, p.BeforeName, p.NewName, p.Files, source, now(), undoOf, tool, p.Lines, p.NoUndo, p.Slots);
        var request = p.Ask(folder);
        string message = request.Message;
        if (p.Lines.Count > 0)
        {
            string block = "Cambios:\n" + string.Join("\n", p.Lines.Select(line => "• " + line));
            int cut = message.IndexOf("\n\n", StringComparison.Ordinal);
            message = cut < 0 ? message + "\n\n" + block : message[..cut] + "\n\n" + block + message[cut..];
        }
        if (p.Warning is not null) message = p.Warning + "\n\n" + message;
        request = request with { Message = message };

        GatewayRefusal Stop(string status, string text, string? error = null)
        {
            journal.Finish(folder, status, now(), error: error);
            return new GatewayRefusal(text);
        }
        GatewayRefusal AgentCancelled() =>
            Stop(WriteJournal.Cancelled, $"El agente canceló la llamada antes de escribir en {p.Position}.{NothingSent} Diario: {folder}", "cancelada por el agente");

        // S16: only bank operations touch preset slots; drums, IR and settings are checked by action alone.
        IReadOnlyCollection<int> touched = p.Target == BankTarget ? p.Slots ?? [p.Slot] : [];
        // T4 D3: a plan warning is for the human: it forces the dialog.
        // A drum change is a global setting no slot grant covers: it always asks the human.
        var approval = await ApproveAsync(tool, touched, undoable: p.NoUndo is null, warned: p.Warning is not null || stage is { Changes: true }, folder, request, cancel);
        if (cancel.IsCancellationRequested) throw AgentCancelled();
        if (approval == Approval.Refused)
            throw Stop(WriteJournal.Cancelled, $"{NotApproved(p.Position)}{NothingSent} Diario: {folder}");

        IPedalSession session2;
        try { session2 = await OpenAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw Stop(WriteJournal.Cancelled, $"No se pudo reconectar con la pedalera después de la aprobación: {error.Message}.{NothingSent} Diario: {folder}", error.Message);
        }
        await using (session2)
        {
            try
            {
                if (await changed(session2) is { } what)
                    throw Stop(WriteJournal.Changed, $"{what} cambió mientras se pedía la aprobación; vuelve a pedir la escritura.{NothingSent} Diario: {folder}");
            }
            catch (GatewayRefusal refusal) when (WriteJournal.Read(folder).Status == WriteJournal.Pending)
            {
                throw Stop(WriteJournal.Cancelled, refusal.Message, refusal.Message);
            }
            catch (Exception error) when (error is not (GatewayRefusal or OutOfMemoryException))
            {
                throw Stop(WriteJournal.Cancelled, $"No se pudo releer {p.Position} antes de escribir: {error.Message}.{NothingSent} Diario: {folder}", error.Message);
            }
            if (cancel.IsCancellationRequested) throw AgentCancelled();
            if (await GrantWithdrawnAsync(approval, tool, touched, cancel) is { } withdrawn)
                throw Stop(WriteJournal.Cancelled, $"El permiso del modo agente ya no cubre la escritura en {p.Position} ({withdrawn}); vuelve a pedirla.{NothingSent} Diario: {folder}", "permiso retirado: " + withdrawn);
            journal.MarkWriting(folder);
            string undo = p.NoUndo ?? "undo_last_write lo deshace";
            try { await write(session2); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write($"gateway {tool} {p.Position}: {WriteJournal.Failed}", error);
                throw Stop(WriteJournal.Failed, $"La escritura en {p.Position} falló: {error.Message}. El estado previo está en {folder}" +
                    (p.NoUndo is null ? "; undo_last_write lo restaura." : $"; {p.NoUndo}."), error.Message);
            }
            ActionCheck check;
            try { check = await verify(session2); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write($"gateway {tool} {p.Position}: {WriteJournal.Unverified}", error);
                // A reader's refusal ends in "No se escribió nada" (true of its own read); after the write that would be false.
                string reason = error is GatewayRefusal ? error.Message.Replace(NothingSent, "").Trim().TrimEnd('.') : error.Message;
                throw Stop(WriteJournal.Unverified, $"Se escribió en {p.Position} pero no se pudo verificar: la lectura posterior falló ({reason}). Revisa la pedalera; el estado previo está en {folder}.", error.Message);
            }
            if (!check.Ok)
            {
                journal.Finish(folder, WriteJournal.Mismatch, now(), files: check.Files, error: check.Problem);
                ConnectionLog.Write($"gateway {tool} {p.Position}: {WriteJournal.Mismatch} journal {folder}", null);
                throw new GatewayRefusal($"Se escribió en {p.Position} pero la lectura posterior no coincide: {check.Problem}. Revisa la pedalera; el estado previo está en {folder}" +
                    (p.NoUndo is null ? "; undo_last_write lo restaura." : "."));
            }
            if (stage is { Changes: true })
            {
                var (problem, drumsFile) = await ApplyDrumsStageAsync(session2, stage, folder);
                var withDrums = new Dictionary<string, byte[]>(check.Files ?? new Dictionary<string, byte[]>());
                if (drumsFile is not null) withDrums[AfterDrumsFile] = drumsFile;
                check = check with { Files = withDrums };
                if (problem is not null)
                {
                    journal.Finish(folder, WriteJournal.Mismatch, now(), files: check.Files, error: "batería: " + problem);
                    ConnectionLog.Write($"gateway {tool} {p.Position}: {WriteJournal.Mismatch} drums journal {folder}", null);
                    throw new GatewayRefusal(DrumsMismatchText(p.Position, problem, folder, p.NoUndo is null));
                }
            }
            journal.Finish(folder, WriteJournal.Applied, now(), files: check.Files);
            ConnectionLog.Write($"gateway {tool} {p.Position}: {WriteJournal.Applied} {string.Join("; ", p.Lines)} journal {folder}", null);
            var result = new Dictionary<string, object?>
            {
                ["position"] = p.Position, ["before"] = p.BeforeName, ["after"] = p.NewName, ["changes"] = p.Lines, ["verified"] = true,
                ["undo"] = undo, ["journal"] = folder,
            };
            if (stage is not null) result["drums"] = DrumsNode(stage);
            foreach (var (key, value) in extra?.Invoke(p) ?? []) result[key] = value;
            return result;
        }
    }

    static string ApplyText => $"«{OsascriptApprover.Apply}» escribe en la pedalera; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada.";

    static ApprovalRequest Ask(string title, string what, string folder) =>
        new($"GP-200 · {title}", $"{what}\n\nEstado previo copiado en:\n{folder}\n\n{ApplyText}");

    static byte[] JsonBytes(object value) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value, Indented);

    /// <summary>T3 undo: the newest undoable entry, routed by what it touched.</summary>
    async Task<object> UndoActionAsync(string folder, JournalEntry entry, CancellationToken cancel)
    {
        var result = entry.Target switch
        {
            BankTarget => await UndoBankAsync(folder, entry, cancel),
            DrumsTarget => await UndoDrumsAsync(folder, entry, cancel),
            IrTarget => await UndoIrAsync(folder, entry, cancel),
            SettingsTarget => await UndoSettingsAsync(folder, entry, cancel),
            _ => throw new GatewayRefusal($"La entrada del diario {entry.Id} no se puede deshacer (tipo {entry.Target})." + NothingSent),
        };
        journal.MarkUndone(folder);
        return result;
    }
}
