// Our own (odd/tasks/live-studio-ideas.md T2, S1): one "Nivelar volumen" session over a list of slots (a bank of 4, the slots of a concert). It reads the rows,
// keeps the manual levels, auditions (selects a slot, never a write), measures and suggests, and writes ALL the changes in ONE guarded run: connected? not busy? ->
// read every changed preset NOW -> ONE confirmation listing "20-A «Name»: 70 -> 64" -> full backup -> write each (the app's existing guarded write of one preset)
// and read it back -> journal. "Deshacer nivelado" is the same run with the journal's previous levels. The run order is the song writer's and the sync run's.
using System.Text;

namespace Gp200.Replica;

internal sealed class LevelSession
{
    readonly ILevelHost host;
    readonly LevelJournal journal;
    readonly List<LevelRow> rows = [];

    internal LevelSession(ILevelHost host, string title, IReadOnlyList<int> slots, LevelJournal? journal = null)
    {
        this.host = host;
        Title = title;
        Slots = slots;
        this.journal = journal ?? new LevelJournal(host.JournalRoot);
    }

    static string F(string spanish, params object[] args) => string.Format(MacText.T(spanish), args);
    static string Nothing => MacText.T("No se escribió nada.");

    internal string Title { get; }
    internal IReadOnlyList<int> Slots { get; }
    internal IReadOnlyList<LevelRow> Rows => rows;

    /// <summary>Why nothing can be leveled now (no pedal connected), or null.</summary>
    internal string? OfflineHint => host.Connected ? null : MacText.T("Conecta la GP-200 para nivelar el volumen.");

    /// <summary>The optional "Medir" is offered: connected and a meter whose capture tool is there.</summary>
    internal bool CanMeasure => host.Connected && host.Meter is { Available: true };

    /// <summary>The changes a run would write now.</summary>
    internal IReadOnlyList<LevelChange> Changes =>
        [.. rows.Where(r => r.Changed).Select(r => new LevelChange(r.Slot, r.Position, r.Name, r.Original!.Value, r.Level!.Value))];

    /// <summary>The newest leveling run that wrote something and was not undone.</summary>
    internal bool CanUndo => journal.LatestUndoable() is not null;

    // ---------- rows ----------

    /// <summary>Reads the preset of every slot now (again after a run). Offline there is nothing to read: every row carries the hint.</summary>
    internal async Task LoadAsync()
    {
        rows.Clear();
        if (OfflineHint is { } hint)
        {
            rows.AddRange(Slots.Select(slot => new LevelRow(slot, "", null, hint)));
            return;
        }
        foreach (int slot in Slots) rows.Add(await ReadRowAsync(slot));
    }

    async Task<LevelRow> ReadRowAsync(int slot)
    {
        try
        {
            var stored = await host.Device.ReadPresetAsync(slot);
            var document = new PresetDocument(stored);
            if (BankService.IsCleared(document)) return new LevelRow(slot, "", null, MacText.T("vacío: no hay preset que nivelar"));
            try { _ = LevelEdit.WithLevel(stored, document.Volume); } // what a run would do with it: the editor's own setter decides
            catch (ArgumentException error) { return new LevelRow(slot, document.Name, null, F("no se puede cambiar su volumen: {0}", error.Message)); }
            return new LevelRow(slot, document.Name, document.Volume, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return new LevelRow(slot, "", null, F("no se pudo leer: {0}", error.Message));
        }
    }

    LevelRow? RowOf(int slot) => rows.FirstOrDefault(r => r.Slot == slot);

    /// <summary>The manual adjustment (0-100). A preset that is skipped has no level to adjust.</summary>
    internal void SetLevel(int slot, int level)
    {
        if (RowOf(slot) is { Original: not null } row) row.Level = Math.Clamp(level, LevelRow.Min, LevelRow.Max);
    }

    // ---------- audition, measuring, suggestion ----------

    /// <summary>"Escuchar": the pedal selects the slot through the preset-click path. Never a write.</summary>
    internal Task ListenAsync(int slot) => host.SelectSlotAsync(slot);

    /// <summary>"Medir": selects the slot, takes one peak measurement of the USB audio (the guitar must be played meanwhile) and keeps it in the row.</summary>
    internal async Task<LevelMeasure> MeasureAsync(int slot, CancellationToken cancel)
    {
        if (RowOf(slot) is not { Original: not null } row || !CanMeasure || host.Meter is not { } meter)
            return new LevelMeasure(null, MacText.T("No se puede medir: falta el audio USB de la GP-200."));
        await host.SelectSlotAsync(slot);
        var measure = await meter.MeasureAsync(cancel);
        if (measure.Db is double db) row.MeasuredDb = db;
        return measure;
    }

    /// <summary>Fills the levels from the measurements relative to the quietest or the loudest measured preset; returns how many levels now differ from the pedal's. Writes nothing.</summary>
    internal int Suggest(LevelReference reference)
    {
        foreach (var (slot, level) in LevelSuggester.Suggest(rows, reference)) SetLevel(slot, level);
        return rows.Count(r => r.Changed);
    }

    // ---------- the one guarded write ----------

    /// <summary>Writes every changed level in one run.</summary>
    internal Task<LevelResult> ApplyAsync() => RunAsync(Changes, undoOf: null);

    /// <summary>Puts back what the newest not-undone run wrote (only the presets that still hold that level), in one run with its own confirmation.</summary>
    internal Task<LevelResult> UndoAsync()
    {
        if (journal.LatestUndoable() is not { } latest) return Task.FromResult(LevelResult.Refused(MacText.T("No hay un nivelado que deshacer.")));
        var changes = latest.Entry.Written.Select(i => new LevelChange(i.Slot, i.Position, i.Name, i.After, i.Before)).ToList();
        return RunAsync(changes, latest);
    }

    async Task<LevelResult> RunAsync(IReadOnlyList<LevelChange> wanted, (LevelJournalEntry Entry, string File)? undoOf)
    {
        bool undo = undoOf is not null;
        if (!host.Connected) return LevelResult.Refused(MacText.T("Conecta la GP-200 para nivelar el volumen.") + " " + Nothing);
        if (host.Busy) return LevelResult.Refused(MacText.T("La GP-200 está ocupada con otra operación. Espera a que termine.") + " " + Nothing);
        if (host.Device.WriteRefusal is { } refusal) return LevelResult.Refused(refusal);
        if (wanted.Count == 0) return LevelResult.Refused(MacText.T("No hay cambios de volumen que escribir.") + " " + Nothing);

        host.Begin();
        try
        {
            var device = host.Device;
            var plan = new List<(LevelChange Change, byte[] Before)>();
            var skipped = new List<string>();
            try
            {
                foreach (var change in wanted)
                {
                    byte[] before = await device.ReadPresetAsync(change.Slot);
                    var document = new PresetDocument(before);
                    if (BankService.IsCleared(document)) { skipped.Add(F("{0}: ahora está vacío; no se toca.", Label(change))); continue; }
                    if (document.Volume != change.From)
                    {
                        skipped.Add(F("{0}: ya no tiene el nivel {1} (ahora {2}); no se toca.", Label(change), change.From, document.Volume));
                        continue;
                    }
                    try { _ = LevelEdit.WithLevel(before, change.To); }
                    catch (ArgumentException error) { skipped.Add(F("{0}: no se puede cambiar su volumen ({1}); no se toca.", Label(change), error.Message)); continue; }
                    plan.Add((change, before));
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write("leveler: the pedal could not be read before writing", error);
                return LevelResult.Refused(F("No se pudo leer la GP-200: {0}.", Clean(error)) + " " + Nothing);
            }
            if (plan.Count == 0)
                return new LevelResult(MacText.T("Ningún preset se puede nivelar ahora.") + " " + Nothing, false, null, [], skipped, null, undo);

            if (!await host.ConfirmAsync(Question(plan.Select(p => p.Change).ToList(), skipped, undo)))
                return new LevelResult(null, true, null, [], skipped, null, undo);

            host.Progress(MacText.T("Haciendo el respaldo completo de la GP-200…"));
            string? backup;
            try { backup = await host.BackupAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write("leveler: the full backup failed", error);
                return new LevelResult(F("No se pudo hacer el respaldo completo: {0}.", Clean(error)) + " " + Nothing, false, null, [], skipped, null, undo);
            }
            if (backup is null) return new LevelResult(MacText.T("No se pudo hacer el respaldo completo.") + " " + Nothing, false, null, [], skipped, null, undo);

            return await WriteAsync(plan, skipped, backup, undoOf);
        }
        finally { host.End(); }
    }

    async Task<LevelResult> WriteAsync(List<(LevelChange Change, byte[] Before)> plan, List<string> skipped, string backup, (LevelJournalEntry Entry, string File)? undoOf)
    {
        bool undo = undoOf is not null;
        var device = host.Device;
        var outcomes = new List<LevelOutcome>();
        string? stopped = null;
        host.SlotsWritten([.. plan.Select(p => p.Change.Slot)]);
        string kind = undo ? "undo" : "level";
        string? file = null;
        LevelJournalEntry Entry() => new(kind, Title, DateTime.Now, backup, false,
            [.. plan.Select((p, i) => new LevelJournalItem(p.Change.Slot, p.Change.Position, p.Change.Name, p.Change.From, p.Change.To,
                (i < outcomes.Count ? outcomes[i].State : LevelState.NotWritten).ToString()))]);
        try
        {
            file = TrySaveJournal(Entry(), null); // before the first send: a crash leaves the record of what was about to change
            for (int i = 0; i < plan.Count && stopped is null; i++)
            {
                var (change, before) = plan[i];
                host.Progress(F("{0} de {1}: {2}", i + 1, plan.Count, Label(change)));
                var outcome = await WriteOneAsync(device, change, before);
                outcomes.Add(outcome);
                if (outcome.State != LevelState.Written)
                    stopped = F("Se detuvo en {0}: {1}.", Label(change), outcome.Detail ?? "");
            }
            foreach (var rest in plan.Skip(outcomes.Count)) outcomes.Add(new LevelOutcome(rest.Change, LevelState.NotWritten));
        }
        finally
        {
            if (outcomes.Count < plan.Count) outcomes.AddRange(plan.Skip(outcomes.Count).Select(p => new LevelOutcome(p.Change, LevelState.Unknown, MacText.T("interrumpido"))));
            TrySaveJournal(Entry() with { When = DateTime.Now }, file);
            try { await host.AfterWritesAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException) { ConnectionLog.Write("leveler: rereading the window failed", error); }
        }
        if (undoOf is { } original && stopped is null && outcomes.Any(o => o.State == LevelState.Written))
            TrySaveJournal(original.Entry with { Undone = true }, original.File);
        return new LevelResult(null, false, backup, outcomes, skipped, stopped, undo);
    }

    /// <summary>One preset: the guarded write, then the preset is read back and must hold the wanted level with everything else as it was.</summary>
    static async Task<LevelOutcome> WriteOneAsync(ILevelDevice device, LevelChange change, byte[] before)
    {
        try { await device.WriteLevelAsync(change.Slot, change.To); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"leveler: write of {change.Position} failed", error);
            return new LevelOutcome(change, LevelState.Unknown, Clean(error));
        }
        try
        {
            var after = new PresetDocument(await device.ReadPresetAsync(change.Slot));
            if (after.Volume != change.To)
                return new LevelOutcome(change, LevelState.Failed, F("al leerlo de vuelta tiene el nivel {0}, no {1}", after.Volume, change.To));
            if (!SongReadback.SameContent(LevelEdit.WithLevel(before, change.To), after, device.Catalog))
                return new LevelOutcome(change, LevelState.Failed, MacText.T("al leerlo de vuelta el preset no coincide con lo escrito"));
            return new LevelOutcome(change, LevelState.Written);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"leveler: readback of {change.Position} failed", error);
            return new LevelOutcome(change, LevelState.Unknown, F("no se pudo leer de vuelta: {0}", Clean(error)));
        }
    }

    string? TrySaveJournal(LevelJournalEntry entry, string? file)
    {
        try { return journal.Save(entry, file); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ConnectionLog.Write("leveler: the journal could not be written", error);
            return file;
        }
    }

    static string Label(LevelChange change) => $"{change.Position} «{change.Name}»";
    static string Clean(Exception error) => error.Message.Trim().TrimEnd('.');

    // ---------- texts ----------

    /// <summary>The ONE confirmation: every change as "20-A «Name»: 70 -> 64", what is left alone, and the protections.</summary>
    internal static string Question(IReadOnlyList<LevelChange> changes, IReadOnlyList<string> skipped, bool undo)
    {
        var text = new StringBuilder();
        text.AppendLine(undo
            ? changes.Count == 1 ? MacText.T("Se devolverá el volumen de 1 preset a su valor anterior:") : F("Se devolverá el volumen de {0} presets a su valor anterior:", changes.Count)
            : changes.Count == 1 ? MacText.T("Se cambiará el volumen de 1 preset de la GP-200:") : F("Se cambiará el volumen de {0} presets de la GP-200:", changes.Count));
        text.AppendLine();
        foreach (var change in changes) text.Append("• ").AppendLine(change.Text);
        if (skipped.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(MacText.T("No se tocan:"));
            foreach (string line in skipped) text.Append("• ").AppendLine(line);
        }
        text.AppendLine();
        text.Append(MacText.T("Antes de escribir se hace un respaldo completo de la GP-200; si falla, no se escribe nada. Cada preset se lee de vuelta para comprobar que quedó con el nivel pedido y lo demás igual."));
        return text.ToString();
    }

    /// <summary>What the result dialog and the status bar say: the outcome first, then each preset, the backup and the way back.</summary>
    internal static string Describe(LevelResult result)
    {
        if (result.Refusal is { } refusal)
            return result.Skipped.Count == 0 ? refusal : refusal + "\n\n" + string.Join("\n", result.Skipped.Select(s => "• " + s));
        if (result.Cancelled) return MacText.T("Cancelado: no se escribió nada.");
        var text = new StringBuilder();
        text.AppendLine(result.Undo
            ? F("Deshecho: {0} de {1} presets devueltos a su valor anterior y leídos de vuelta.", result.Written, result.Outcomes.Count)
            : F("Nivelado terminado: {0} de {1} presets escritos y leídos de vuelta.", result.Written, result.Outcomes.Count));
        if (result.Stopped is { } stopped) text.AppendLine(stopped);
        text.AppendLine();
        foreach (var outcome in result.Outcomes)
        {
            text.Append("• ").Append(outcome.Change.Text).Append(" · ").Append(outcome.State switch
            {
                LevelState.Written => MacText.T("escrito y verificado"),
                LevelState.NotWritten => MacText.T("sin escribir"),
                LevelState.Failed => F("no coincide: {0}", outcome.Detail ?? ""),
                _ => F("estado desconocido, compruébalo en la GP-200: {0}", outcome.Detail ?? ""),
            }).AppendLine();
        }
        foreach (string line in result.Skipped) text.Append("• ").AppendLine(line);
        if (result.Backup is { } backup)
        {
            text.AppendLine();
            text.AppendLine($"{MacText.T("Respaldo completo")}: {backup}");
        }
        if (!result.Undo && result.Written > 0) text.Append(MacText.T("«Deshacer nivelado» devuelve los niveles anteriores."));
        return text.ToString().TrimEnd();
    }
}
