// odd/tasks/roadmap-songs-live.md S9 / T12: "Sincronizar seleccionados". The order of a run, and nothing else:
// connected? -> read the pedal now -> status of the chosen items -> ONE confirmation listing them -> full backup -> each item through
// the host's write seam (the app's existing guarded write paths) in queue order -> sent items leave the queue, failures stay.
// Nothing is ever sent without that confirmation, offline, or by itself.
using System.Text;

namespace Gp200.Replica;

/// <summary>What a sync run needs from the main window. The write seam is the app's existing guarded paths (never a new MIDI path).</summary>
internal interface ISyncHost
{
    bool Connected { get; }
    /// <summary>A live edit or another pedal operation is running: pedal writes must wait.</summary>
    bool Busy { get; }
    /// <summary>What the pedal holds now, for the given kinds only (reading the others would be wasted MIDI). May throw when the pedal cannot be read.</summary>
    Task<PedalSnapshot> ReadSnapshotAsync(IReadOnlyCollection<SyncKind> kinds);
    /// <summary>The one confirmation of a run. False = declined.</summary>
    Task<bool> ConfirmAsync(string message);
    /// <summary>A full backup of the pedal through the existing full-backup path; the folder, or null when it could not be made. May throw.</summary>
    Task<string?> BackupAsync();
    /// <summary>Writes one item through the existing guarded write path for its kind. Throws with the reason when it fails.</summary>
    Task WriteAsync(SyncWrite write);
    /// <summary>Called once after the writes (also when some failed) so the window rereads what it shows.</summary>
    Task AfterWritesAsync(IReadOnlyList<SyncItem> attempted);
}

/// <summary>An item the user picked; <see cref="Overwrite"/> is that item's own "Sobrescribir igual" (only a conflict honours it).</summary>
internal sealed record SyncChoice(string Id, bool Overwrite = false);
internal sealed record SyncSkip(SyncItem Item, string Reason);
internal sealed record SyncFailure(SyncItem Item, string Reason);

/// <summary>The outcome of a run. <see cref="Refusal"/> = nothing was sent and why; <see cref="Cancelled"/> = the confirmation was declined.</summary>
internal sealed record SyncRunResult(
    string? Refusal, bool Cancelled, string? BackupFolder, IReadOnlyList<SyncItem> Sent, IReadOnlyList<SyncFailure> Failed, IReadOnlyList<SyncSkip> Skipped)
{
    internal static SyncRunResult Refused(string reason, IReadOnlyList<SyncSkip>? skipped = null) => new(reason, false, null, [], [], skipped ?? []);
}

internal sealed class SyncRunner(SyncQueue queue, ISyncHost host)
{
    static string F(string spanish, params object[] args) => string.Format(MacText.T(spanish), args);

    internal async Task<SyncRunResult> RunAsync(IReadOnlyList<SyncChoice> chosen)
    {
        if (chosen.Count == 0) return SyncRunResult.Refused(MacText.T("Elige al menos un cambio para sincronizar."));
        if (!host.Connected) return SyncRunResult.Refused(MacText.T("Conecta la GP-200 para sincronizar. No se envió nada."));
        if (host.Busy) return SyncRunResult.Refused(MacText.T("La GP-200 está ocupada con otra operación. Espera a que termine; no se envió nada."));

        var choices = chosen.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Any(c => c.Overwrite));
        var items = queue.Items().Where(i => choices.ContainsKey(i.Id)).ToList();   // queue order, whatever the order of the selection
        if (items.Count == 0) return SyncRunResult.Refused(MacText.T("Los cambios elegidos ya no están en la cola."));

        // The pedal is read now, not when the list was painted: a conflict that appeared in between must not be overwritten silently.
        PedalSnapshot snapshot;
        try { snapshot = await host.ReadSnapshotAsync(SyncPlanner.KindsOf(items)); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return SyncRunResult.Refused(F("No se pudo leer la GP-200: {0}. No se envió nada.", error.Message));
        }

        var send = new List<SyncEvaluation>();
        var skipped = new List<SyncSkip>();
        foreach (var evaluation in SyncPlanner.Evaluate(items, snapshot))
        {
            if (evaluation.Status == SyncStatus.Ready || (evaluation.Status == SyncStatus.Conflict && choices[evaluation.Item.Id])) send.Add(evaluation);
            else skipped.Add(new SyncSkip(evaluation.Item, evaluation.Reason));
        }
        if (send.Count == 0)
            return SyncRunResult.Refused(F("Ninguno de los cambios elegidos se puede enviar: {0} No se envió nada.", skipped.Count > 0 ? skipped[0].Reason : ""), skipped);

        if (!await host.ConfirmAsync(Question(send, skipped.Count)))
            return new SyncRunResult(null, true, null, [], [], skipped);

        string? backup;
        try { backup = await host.BackupAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return SyncRunResult.Refused(F("No se pudo hacer el respaldo completo: {0}. No se envió nada.", error.Message), skipped);
        }
        if (backup is null) return SyncRunResult.Refused(MacText.T("No se pudo hacer el respaldo completo. No se envió nada."), skipped);

        var sent = new List<SyncItem>();
        var failed = new List<SyncFailure>();
        var attempted = new List<SyncItem>();
        try
        {
            foreach (var evaluation in send)
            {
                var item = evaluation.Item;
                attempted.Add(item);
                try
                {
                    byte[]? payload = queue.ReadPayload(item), scenes = queue.ReadScenes(item);
                    if (item.Kind != SyncKind.Setting && payload is null) throw new IOException(MacText.T("Falta el archivo guardado de este cambio."));
                    await host.WriteAsync(new SyncWrite(item, payload, scenes));
                    queue.Remove(item.Id);
                    sent.Add(item);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    failed.Add(new SyncFailure(item, error.Message));
                }
            }
        }
        finally
        {
            try { await host.AfterWritesAsync(attempted); }
            catch (Exception error) when (error is not OutOfMemoryException) { ConnectionLog.Write("sync after-writes failed", error); }
        }
        return new SyncRunResult(null, false, backup, sent, failed, skipped);
    }

    /// <summary>The ONE confirmation: every item with its target and what it replaces, the conflicts that will be overwritten, and the backup note.</summary>
    internal static string Question(IReadOnlyList<SyncEvaluation> send, int notSent)
    {
        var text = new StringBuilder();
        text.AppendLine(send.Count == 1 ? MacText.T("Se enviará 1 cambio a la GP-200:") : F("Se enviarán {0} cambios a la GP-200:", send.Count));
        text.AppendLine();
        foreach (var evaluation in send)
        {
            text.Append("• ").Append(evaluation.Target).Append(" · ").Append(evaluation.Summary);
            if (evaluation.Status == SyncStatus.Conflict) text.Append("\n   ").Append(MacText.T("Sobrescribir igual")).Append(": ").Append(evaluation.Reason);
            text.AppendLine();
        }
        if (notSent > 0)
        {
            text.AppendLine();
            text.AppendLine(F("Los otros {0} elegidos no se envían (conflicto sin «Sobrescribir igual» o no válidos).", notSent));
        }
        text.AppendLine();
        text.Append(MacText.T("Antes de enviar se hace un respaldo completo de la GP-200; si falla, no se envía nada. Cada cambio se escribe con las mismas protecciones que al hacerlo a mano."));
        return text.ToString();
    }
}
