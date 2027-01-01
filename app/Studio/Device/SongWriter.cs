// Our own (odd/tasks/roadmap-songs-live.md T15, S11): "Cargar canción…" / "Cargar setlist…" in GP200 Studio. The same two-phase logic as the gateway's
// load_song / load_setlist (Gateway/GatewayTools.Songs.cs), over the app's own device primitives (ISongDevice, see SongWriter.Device.cs), with the app's
// own confirmation and backup rules instead of the gateway's approval dialog and journal:
//
//   1. the songs file alone decides what it can (unknown, ambiguous or repeated song, range past 64-D, invalid spec, no scenes): nothing is read.
//      A concert (odd/tasks/concert-mode.md T2, S3) is the same run with an explicit slot per song (SongWriteRequest.ForConcert: songs of several
//      songs files, the same song allowed twice, a repeated or out-of-range slot refused) and always takes the full backup;
//   2. the pedal is read (what each slot holds, the bank it has, the drum state) and every refusal the pedal decides is raised: still nothing sent;
//   3. ONE confirmation lists slots, songs and the names it overwrites; a setlist then takes a full backup; the slots are read again (a change while
//      the dialog was open refuses) and the 0.8.5 names step is checked once;
//   4. per slot, phase 1: the preset is written plainly and read back; phase 2: the Scene bank the pedal NOW reports for the slot (the identity of the new
//      models: a bank seeded from the slot's previous one is refused by the firmware, L11) is seeded like create_scenes, scenes A-D are filled from the
//      spec, the bank is imported, its names persisted only when they change (0.8.5), and preset and bank are read back;
//   5. the first song's drums (after everything verified, never after a run that stopped). A failure stops the run and says which slots were written,
//      which were not and which are unknown.
// A concert may also list presets that already sit in the pedal (odd/tasks/concert-mode.md T8, S7; SongPlacement.FromPedal): every source preset and its
// Scene bank are read with the rest of step 2, before any write; each is then copied to its target in list order inside the same run (the same plain write,
// then a bank rebuilt from the source's Scenes on the bank the pedal reports for the new preset: SongScenePlanner.SeedCopy) or, when the source is the
// target, used where it is (nothing written). The sources are never written.
using System.Text;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica;

/// <summary>The songs a request names, found and built (no pedal needed); null at the position of a pedal entry.</summary>
internal sealed record SongSet(IReadOnlyList<SongEntry?> Entries, IReadOnlyList<SongBuild?> Builds, IReadOnlyList<PresetDocument?> Documents);

internal sealed class SongWriter(ISongWriterHost host)
{
    static string Nothing => MacText.T("No se escribió nada.");

    /// <summary>A preset that already sits in the pedal: where it is, what it held when it was read and its Scene bank (null = none to copy).</summary>
    sealed record PedalCopy(int Source, byte[] SourceOld, Mx42PresetBundle? Bank)
    {
        internal string Position => BankService.Position(Source);
    }

    sealed record SlotPlan(int Slot, SongEntry? Entry, SongBuild? Build, PresetDocument Document, byte[] Old, string? Overwritten, int OldScenes, SongBankPlan? Scenes, PedalCopy? Pedal = null)
    {
        internal string Position => BankService.Position(Slot);
        internal string PresetName => SongText.Clean(Document.Name);
        internal string Title => Entry is null ? PresetName : SongText.Clean(string.IsNullOrEmpty(Entry.Title) ? Entry.File : Entry.Title);
        /// <summary>A pedal preset used where it is: nothing is written for it.</summary>
        internal bool InPlace => Pedal is { } p && p.Source == Slot;
        /// <summary>The preset bytes the slot gets: the built song, or the source preset as it was read.</summary>
        internal byte[] Preset => Pedal?.SourceOld ?? Build!.Preset;
        /// <summary>What the outcome calls the entry: the song's file name, or the source position of a pedal preset.</summary>
        internal string Key => Entry?.File ?? Pedal!.Position;
    }

    sealed record RunPlan(IReadOnlyList<SlotPlan> Slots, SongDrumsOutcome? Drums, IReadOnlyList<string> NotApplied, int? NamesFrom, string Message);

    // ---------- 1. the songs file ----------

    /// <summary>Everything the songs file alone decides; a <see cref="SongWriteRefusal"/> says why nothing can be written.</summary>
    internal static SongSet Prepare(SongWriteRequest request)
    {
        var items = request.Items;
        if (items.Count == 0) throw Refuse(MacText.T("Elige al menos una canción para cargar."));
        if (request.IsConcert)
        {
            // A concert's slots are explicit: each one in range and none twice (the concert file already checks this; the writer does not trust it).
            foreach (var item in items)
                if (item.Slot is < 0 or > 255) throw Refuse(MacText.T("Posición no válida: usa de 01-A a 64-D."));
            if (items.GroupBy(i => i.Slot).FirstOrDefault(g => g.Count() > 1) is { } twice)
                throw Refuse(string.Format(MacText.T("La posición {0} aparece más de una vez en el concierto."), BankService.Position(twice.Key)));
        }
        else
        {
            if (request.FirstSlot is < 0 or > 255) throw Refuse(MacText.T("Posición no válida: usa de 01-A a 64-D."));
            if (request.FirstSlot + items.Count > 256)
                throw Refuse(string.Format(MacText.T("No caben {0} canciones desde {1}: llegarían más allá de 64-D (desde esa posición caben {2})."), items.Count, BankService.Position(request.FirstSlot), 256 - request.FirstSlot));
        }

        var entries = new List<SongEntry?>();
        var builds = new List<SongBuild?>();
        for (int n = 0; n < items.Count; n++)
        {
            var (file, key, _) = items[n];
            if (items[n].PedalSource is int source)
            {
                if (source is < 0 or > 255) throw Refuse(MacText.T("Posición no válida: usa de 01-A a 64-D."));
                // Copies happen in list order: a source that an earlier entry has already written over is gone (an in-place entry writes nothing).
                int writer = items.Take(n).ToList().FindLastIndex(i => i.Slot == source && !i.InPlace);
                if (writer >= 0)
                    throw Refuse(string.Format(MacText.T("El preset de {0} se sobrescribe en la entrada {1} antes de copiarse."), BankService.Position(source), writer + 1));
                entries.Add(null);
                builds.Add(null);
                continue;
            }
            var found = file.Find(key);
            if (found.Count == 0)
                throw Refuse(string.Format(MacText.T("No hay ninguna canción «{0}» en {1}; las canciones son: {2}."), SongText.Clean(key), file.Path, string.Join(", ", file.Songs.Select(s => s.File))));
            if (found.Count > 1)
                throw Refuse(string.Format(MacText.T("«{0}» corresponde a varias canciones de {1}: {2}; usa el nombre de archivo de la canción."), SongText.Clean(key), file.Path, string.Join(", ", found.Select(s => s.File))));
            var entry = found[0];
            // A setlist writes each song once; a concert may play the same song at two slots.
            int earlier = request.IsConcert ? -1 : entries.FindIndex(e => e!.File == entry.File);
            if (earlier >= 0)
                throw Refuse(string.Format(MacText.T("«{0}» repite la canción «{1}» (ya es la número {2} de la lista); cada canción se escribe una sola vez."), SongText.Clean(key), entry.File, earlier + 1));
            SongBuild build;
            try { build = SongBuilds.Build(file, entry); }
            catch (SongException error) { throw Refuse(string.Format(MacText.T("Canción no válida: {0}."), error.Message.TrimEnd('.'))); }
            if (request.Scenes && build.Scenes.Count == 0)
                throw Refuse(string.Format(MacText.T("La canción «{0}» no define escenas; desactiva «Escenas» para cargar solo el preset."), entry.File));
            entries.Add(entry);
            builds.Add(build);
        }
        return new(entries, builds, [.. builds.Select(b => b is null ? null : new PresetDocument(b.Preset))]);
    }

    static SongWriteRefusal Refuse(string reason) => new(reason + " " + Nothing);

    // ---------- the run ----------

    internal async Task<SongWriteResult> RunAsync(SongWriteRequest request)
    {
        SongSet set;
        try { set = Prepare(request); }
        catch (SongWriteRefusal refusal) { return SongWriteResult.Refused(refusal.Message); }
        if (!host.Connected) return SongWriteResult.Refused(MacText.T("Conecta la GP-200 para cargar canciones.") + " " + Nothing);
        if (host.Busy) return SongWriteResult.Refused(MacText.T("La GP-200 está ocupada con otra operación. Espera a que termine.") + " " + Nothing);

        host.Begin();
        try
        {
            RunPlan plan;
            try
            {
                plan = await PlanAsync(request, set);
                if (!await host.ConfirmAsync(plan.Message)) return new(null, true, null, [], null, plan.NotApplied, null);
                await RecheckAsync(plan);
            }
            catch (SongWriteRefusal refusal) { return SongWriteResult.Refused(refusal.Message); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write("song load: the pedal could not be read before writing", error);
                return SongWriteResult.Refused(string.Format(MacText.T("No se pudo leer la GP-200: {0}."), Clean(error)) + " " + Nothing);
            }

            string? backup = null;
            if (request.Setlist && plan.Slots.Any(s => !s.InPlace))
            {
                host.Progress(MacText.T("Haciendo el respaldo completo de la GP-200…"));
                try { backup = await host.BackupAsync(); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    ConnectionLog.Write("song load: the full backup failed", error);
                    return SongWriteResult.Refused(string.Format(MacText.T("No se pudo hacer el respaldo completo: {0}."), Clean(error)) + " " + Nothing);
                }
                if (backup is null) return SongWriteResult.Refused(MacText.T("No se pudo hacer el respaldo completo.") + " " + Nothing);
            }
            return await WriteAsync(request, plan, backup);
        }
        finally { host.End(); }
    }

    static string Clean(Exception error) => SongText.Clean(error.Message, 200).TrimEnd('.');

    // ---------- 2. read the pedal, decide, build the one confirmation ----------

    async Task<RunPlan> PlanAsync(SongWriteRequest request, SongSet set)
    {
        var device = host.Device;
        var detected = device.Detected;
        var catalog = device.Catalog;
        if (device.WriteRefusal is { } blocked) throw new SongWriteRefusal(blocked);
        for (int i = 0; i < set.Entries.Count; i++)
        {
            if (set.Builds[i] is not { } built) continue; // a pedal entry is checked where its preset is read
            if (built.Routing is not null && !detected.Has(FirmwareFlags.Chain))
                throw Refuse(string.Format(MacText.T("La canción «{0}» usa Cadena doble (routing) y el firmware de la pedalera no la ofrece."), SongText.Clean(set.Entries[i]!.File)));
            RequireModels(set.Documents[i]!, catalog);
        }
        if (request.Scenes && (!device.ScenesAvailable || detected.Scenes == 0))
            throw Refuse(MacText.T("La pedalera no ofrece las escenas completas: hacen falta el firmware Custom con Scenes (snapshot, restore y admisión de presets) y el catálogo Custom. Desactiva «Escenas» para cargar solo los presets."));

        var slots = new List<SlotPlan>();
        var unnamed = new List<string>();
        int? namesFrom = null;
        for (int i = 0; i < set.Entries.Count; i++)
        {
            int slot = request.Items[i].Slot;
            if (request.Items[i].PedalSource is int sourceSlot)
            {
                var copy = await PlanPedalAsync(request, request.Items[i], sourceSlot);
                if (copy.Scenes is { } preview && detected.SupportsSceneNames && !SceneBanks.SameNames(preview.Bank.NameIds, null)) namesFrom ??= slot;
                slots.Add(copy);
                continue;
            }
            var (entry, build, document) = (set.Entries[i]!, set.Builds[i]!, set.Documents[i]!);
            string position = BankService.Position(slot);
            bool empty = await device.IsEmptyAsync(slot);
            byte[] old = await device.ReadPresetAsync(slot);
            string? overwritten = empty ? null : SongText.Clean(new PresetDocument(old).Name);
            int oldScenes = 0;
            SongBankPlan? scenes = null;
            if (request.Scenes)
            {
                var oldBank = await device.ReadBankAsync(slot);
                var oldView = SceneBanks.View(oldBank);
                oldScenes = oldView.HasScenes ? oldView.Count : 0;
                try { scenes = SongScenePlanner.Preview(oldBank, build, document, catalog, detected.Scenes, detected.SupportsSceneNames); }
                catch (SongWriteRefusal refusal) { throw new SongWriteRefusal($"«{SongText.Clean(entry.File)}» ({position}): {refusal.Message}"); }
                if (scenes.Bytes > scenes.Limit)
                    throw Refuse(string.Format(MacText.T("Las escenas de «{0}» ({1}) no caben en la memoria de escenas de la pedalera: se estiman {2} bytes y el límite es {3}."), SongText.Clean(entry.File), position, scenes.Bytes, scenes.Limit));
                if (detected.SupportsSceneNames && !SceneBanks.SameNames(scenes.Bank.NameIds, null)) namesFrom ??= slot;
                if (detected.SupportsSceneNames && scenes.UnnamedScenes.Count > 0)
                    unnamed.Add(string.Format(MacText.T("Nombres de escena sin aplicar en «{0}»: {1} (no son uno de los 31 nombres de la pedalera; esas escenas conservan su letra)."),
                        SongText.Clean(string.IsNullOrEmpty(entry.Title) ? entry.File : entry.Title), string.Join(", ", scenes.UnnamedScenes)));
            }
            slots.Add(new SlotPlan(slot, entry, build, document, old, overwritten, oldScenes, scenes));
        }

        // The pedal has ONE drum state: a setlist leaves it on the first song's drums; later songs' drums are named and ignored.
        SongDrumsOutcome? drums = null;
        if (request.Drums && set.Builds.FirstOrDefault(b => b is not null)?.Drums is { } wanted)
        {
            try { drums = new SongDrumsOutcome(new SongDrumsState(wanted.Pattern, wanted.Bpm), await device.ReadDrumsAsync(), null, null); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                throw Refuse(string.Format(MacText.T("No se pudo leer la batería de la pedalera: {0}."), Clean(error)));
            }
        }

        var notApplied = new List<string>();
        if (request.Drums)
            foreach (var later in slots.Where(s => s.Build is not null).Skip(1).Where(s => s.Build!.Drums is not null))
                notApplied.Add(string.Format(request.IsConcert
                    ? MacText.T("La batería de «{0}» no se aplica: la pedalera tiene una sola batería y un concierto usa la de la primera canción.")
                    : MacText.T("La batería de «{0}» no se aplica: la pedalera tiene una sola batería y un setlist usa la de la primera canción."), later.Title));
        foreach (var s in slots.Where(s => s.Build?.Routing?.Pan is not null))
            notApplied.Add(string.Format(MacText.T("Pan en vivo de «{0}»: A {1}, B {2} (no se aplica desde la app: es solo en vivo y no queda en el preset)."), s.Title, s.Build!.Routing!.Pan!.A, s.Build.Routing.Pan.B));
        notApplied.AddRange(unnamed);

        return new RunPlan(slots, drums, notApplied, namesFrom, Question(request, slots, drums, notApplied));
    }

    /// <summary>
    /// A pedal preset of a concert (odd/tasks/concert-mode.md S7): its slot and Scene bank are read here, before any write. Refused, with nothing sent, when the
    /// source is empty, holds a block the app does not copy (FX Lab, Drop Tune, a model the catalog lacks) or lacks a scene that the concert's sections ask for.
    /// An in-place entry (source == target) only gets those checks.
    /// </summary>
    async Task<SlotPlan> PlanPedalAsync(SongWriteRequest request, SongPlacement item, int sourceSlot)
    {
        var device = host.Device;
        var detected = device.Detected;
        var catalog = device.Catalog;
        int slot = item.Slot;
        string sourcePosition = BankService.Position(sourceSlot);
        if (await device.IsEmptyAsync(sourceSlot))
            throw Refuse(string.Format(MacText.T("La posición {0} está vacía: no hay ningún preset que usar."), sourcePosition));
        byte[] sourceBytes = await device.ReadPresetAsync(sourceSlot);
        var document = new PresetDocument(sourceBytes);
        string name = SongText.Clean(document.Name);
        RequireCopyable(document, catalog, name, sourcePosition);

        Mx42PresetBundle? sourceBank = null;
        if (request.Scenes || item.InPlace && item.PedalScenes.Count > 0 && device.ScenesAvailable)
        {
            var bank = await device.ReadBankAsync(sourceSlot);
            var view = SceneBanks.View(bank);
            foreach (string letter in item.PedalScenes)
            {
                int index = letter[0] - 'A';
                if (view.HasScenes && index < view.Count) continue;
                throw Refuse(string.Format(MacText.T("«{0}» ({1}) no tiene la escena {2} que piden las secciones del concierto: {3}."), name, sourcePosition, letter,
                    view.HasScenes ? string.Format(MacText.T("solo tiene A … {0}"), (char)('A' + view.Count - 1)) : MacText.T("no tiene escenas")));
            }
            if (view.HasScenes && request.Scenes && !item.InPlace) sourceBank = bank;
        }
        if (item.InPlace) return new SlotPlan(slot, null, null, document, sourceBytes, null, 0, null, new PedalCopy(sourceSlot, sourceBytes, null));

        bool empty = await device.IsEmptyAsync(slot);
        byte[] old = await device.ReadPresetAsync(slot);
        string? overwritten = empty ? null : SongText.Clean(new PresetDocument(old).Name);
        int oldScenes = 0;
        SongBankPlan? scenes = null;
        if (request.Scenes)
        {
            var oldBank = await device.ReadBankAsync(slot);
            var oldView = SceneBanks.View(oldBank);
            oldScenes = oldView.HasScenes ? oldView.Count : 0;
            if (sourceBank is not null)
            {
                try { scenes = SongScenePlanner.PreviewCopy(oldBank, sourceBank, document, detected.Scenes, detected.SupportsSceneNames); }
                catch (SongWriteRefusal refusal) { throw new SongWriteRefusal($"«{name}» ({sourcePosition}): {refusal.Message}"); }
                if (scenes.Bytes > scenes.Limit)
                    throw Refuse(string.Format(MacText.T("Las escenas de «{0}» ({1}) no caben en la memoria de escenas de la pedalera: se estiman {2} bytes y el límite es {3}."), name, sourcePosition, scenes.Bytes, scenes.Limit));
            }
        }
        return new SlotPlan(slot, null, null, document, old, overwritten, oldScenes, scenes, new PedalCopy(sourceSlot, sourceBytes, sourceBank));
    }

    /// <summary>What a concert does not copy: FX Lab and Drop Tune blocks (the same codes the gateway never assigns) and models the pedal's catalog lacks.</summary>
    static void RequireCopyable(PresetDocument document, Catalog catalog, string name, string position)
    {
        var unsupported = Enumerable.Range(0, PresetDocument.Modules.Length)
            .Where(module => document.GetEffect(module).Code is var code && (code >> 24 == 0xeb || code is 0x0400f084 or 0xe9000020))
            .Select(module => PresetDocument.Modules[module])
            .ToList();
        if (unsupported.Count > 0)
            throw Refuse(string.Format(MacText.T("«{0}» ({1}) usa un bloque FX Lab o Drop Tune ({2}): la app no copia esos presets."), name, position, string.Join(", ", unsupported)));
        try { RequireModels(document, catalog); }
        catch (SongWriteRefusal refusal) { throw new SongWriteRefusal($"«{name}» ({position}): {refusal.Message}"); }
    }

    /// <summary>Every model of the song must exist in the catalog the pedal answered as.</summary>
    static void RequireModels(PresetDocument document, Catalog catalog)
    {
        var unknown = Enumerable.Range(0, PresetDocument.Modules.Length)
            .Select(module => (module, code: document.GetEffect(module).Code))
            .Where(m => catalog.Find(m.module, m.code) is null)
            .Select(m => $"{PresetDocument.Modules[m.module]} (0x{m.code:x8})")
            .ToList();
        if (unknown.Count > 0)
            throw Refuse(string.Format(MacText.T("Modelos que no existen en el catálogo {0} de la pedalera: {1}."), catalog.IsMx42 ? "Custom (MX42)" : "Stock", string.Join(", ", unknown)));
    }

    /// <summary>The ONE confirmation: the slots, the songs and the names they overwrite, the drums, what this write does not do, and the backup rule.</summary>
    static string Question(SongWriteRequest request, IReadOnlyList<SlotPlan> slots, SongDrumsOutcome? drums, IReadOnlyList<string> notApplied)
    {
        var text = new StringBuilder();
        string artist = SongText.Clean(request.File.Artist);
        if (request.Concert is { } concert)
            text.AppendLine(slots.Count == 1
                ? string.Format(MacText.T("Se cargará el concierto «{0}» (1 canción) en la GP-200:"), SongText.Clean(concert))
                : string.Format(MacText.T("Se cargará el concierto «{0}» ({1} canciones) en la GP-200:"), SongText.Clean(concert), slots.Count));
        else
            text.AppendLine(slots.Count == 1
                ? string.Format(MacText.T("Se cargará «{0}» de {1} en la GP-200:"), slots[0].Title, artist)
                : string.Format(MacText.T("Se cargarán {0} canciones de {1} en la GP-200:"), slots.Count, artist));
        text.AppendLine();
        foreach (var s in slots)
        {
            if (s.Pedal is { } pedal)
            {
                if (s.InPlace) { text.AppendLine($"• {pedal.Position} «{s.PresetName}» · " + MacText.T("se usa en su sitio")); continue; }
                string replaces = s.Overwritten is null ? MacText.T("posición vacía") : string.Format(MacText.T("reemplaza «{0}»"), s.Overwritten);
                string copied = s.Scenes is { } filled ? string.Format(MacText.T("escenas {0}"), string.Join(", ", filled.Filled)) : MacText.T("solo el preset, sin escenas");
                text.AppendLine($"• {pedal.Position} «{s.PresetName}» → {s.Position} ({replaces}) · {copied}");
                continue;
            }
            string old = s.Overwritten is null ? MacText.T("(vacía)") : $"«{s.Overwritten}»";
            string what = s.Scenes is { } scenes
                ? string.Format(MacText.T("escenas {0}"), string.Join(", ", scenes.Filled))
                : MacText.T("solo el preset, sin escenas");
            text.AppendLine($"• {s.Position}: {old} → «{s.PresetName}» · {s.Title} · {what}");
            if (s.Build!.Routing is { } routing) text.AppendLine("   " + RoutingLine(routing));
        }
        if (drums is not null)
        {
            text.AppendLine();
            text.AppendLine(drums.Changed
                ? string.Format(MacText.T("Batería: {0} (ahora: {1})"), drums.Wanted.Text, drums.Before.Text)
                : string.Format(MacText.T("Batería: la pedalera ya está en {0}; sin cambios."), drums.Wanted.Text));
        }
        var over = slots.Where(s => s.Overwritten is not null).ToList();
        if (over.Count > 0)
        {
            text.AppendLine();
            text.Append(over.Count == 1
                ? MacText.T("Atención: se sobrescribe 1 preset que ya tiene contenido.")
                : string.Format(MacText.T("Atención: se sobrescriben {0} presets que ya tienen contenido."), over.Count));
            if (over.Any(s => s.OldScenes > 0)) text.Append(' ').Append(MacText.T("Sus escenas anteriores también se reemplazan."));
            text.AppendLine();
        }
        if (notApplied.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(MacText.T("Lo que esta carga no hace:"));
            foreach (string line in notApplied) text.AppendLine("• " + line);
        }
        text.AppendLine();
        text.Append(request.Setlist
            ? MacText.T("Antes de escribir se hace un respaldo completo de la GP-200; si falla, no se escribe nada. ")
            : MacText.T("Antes de escribir, la app guarda un respaldo automático de cada posición que sobrescribe. "));
        text.Append(MacText.T("Cada preset se escribe y se relee para verificarlo; si algo falla, la carga se detiene y se informa qué quedó escrito."));
        return text.ToString();
    }

    static string Amount(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    static string RoutingLine(SongRouting routing) =>
        string.Format(MacText.T("Cadena doble: A = {0} · B = {1} · mezcla {2}"), string.Join(", ", routing.A), string.Join(", ", routing.B), Amount(routing.Blend)) +
        (routing.Align != 0 ? " · " + string.Format(MacText.T("alineación {0}"), routing.Align) : "") + (routing.Inverted ? " · " + MacText.T("fase invertida") : "");

    /// <summary>After the confirmation, before anything is sent: a slot that changed meanwhile, and the 0.8.5 names step (refused with unsaved edits on the active preset).</summary>
    async Task RecheckAsync(RunPlan plan)
    {
        var device = host.Device;
        foreach (var slot in plan.Slots)
        {
            byte[] now = await device.ReadPresetAsync(slot.Slot);
            if (now.AsSpan().SequenceEqual(slot.Old) || SongReadback.SameContent(new PresetDocument(slot.Old), new PresetDocument(now), device.Catalog)) continue;
            throw Refuse(string.Format(MacText.T("La posición {0} cambió mientras se pedía la confirmación (ahora «{1}»); vuelve a cargar."), slot.Position, SongText.Clean(new PresetDocument(now).Name)));
        }
        foreach (var copy in plan.Slots.Where(s => s.Pedal is { } p && !s.InPlace).Select(s => s.Pedal!))
        {
            byte[] now = await device.ReadPresetAsync(copy.Source);
            if (now.AsSpan().SequenceEqual(copy.SourceOld) || SongReadback.SameContent(new PresetDocument(copy.SourceOld), new PresetDocument(now), device.Catalog)) continue;
            throw Refuse(string.Format(MacText.T("La posición {0} cambió mientras se pedía la confirmación (ahora «{1}»); vuelve a cargar."), copy.Position, SongText.Clean(new PresetDocument(now).Name)));
        }
        if (plan.NamesFrom is int persistFrom)
        {
            try { await device.RequireNamesPersistableAsync(persistFrom); }
            catch (SceneNamePersistence.UnsavedEditsException unsaved) { throw Refuse(unsaved.Message.Trim()); }
        }
    }

    // ---------- 4-5. the write ----------

    async Task<SongWriteResult> WriteAsync(SongWriteRequest request, RunPlan plan, string? backup)
    {
        var device = host.Device;
        var outcomes = new List<SongSlotOutcome>();
        string? stopped = null;
        SongDrumsOutcome? drums = null;
        host.SlotsWritten([.. plan.Slots.Where(s => !s.InPlace).Select(s => s.Slot)]);
        try
        {
            for (int i = 0; i < plan.Slots.Count && stopped is null; i++)
            {
                var slot = plan.Slots[i];
                host.Progress(string.Format(MacText.T("{0} de {1}: {2} «{3}»"), i + 1, plan.Slots.Count, slot.Position, slot.PresetName));
                var outcome = slot.InPlace ? new SongSlotOutcome(slot.Slot, slot.Key, slot.PresetName, SongSlotState.InPlace, null, [], false) : await WriteSlotAsync(request, slot);
                outcomes.Add(outcome);
                if (outcome.State is not (SongSlotState.Written or SongSlotState.InPlace)) stopped = Stop(plan, outcomes, outcome);
            }
            foreach (var rest in plan.Slots.Skip(outcomes.Count))
                outcomes.Add(new SongSlotOutcome(rest.Slot, rest.Key, rest.PresetName, SongSlotState.NotWritten, null, [], false));

            // The drums go after everything verified: a run that stopped never touches them.
            if (stopped is null && plan.Drums is { } wanted) drums = await ApplyDrumsAsync(device, wanted);
        }
        finally
        {
            try { await host.AfterWritesAsync(); }
            catch (Exception error) when (error is not OutOfMemoryException) { ConnectionLog.Write("song load: rereading the window failed", error); }
        }
        return new SongWriteResult(null, false, backup, outcomes, drums ?? plan.Drums, plan.NotApplied, stopped);
    }

    async Task<SongSlotOutcome> WriteSlotAsync(SongWriteRequest request, SlotPlan slot)
    {
        var device = host.Device;
        var detected = device.Detected;
        var catalog = device.Catalog;
        SongSlotOutcome Outcome(SongSlotState state, string? detail = null, IReadOnlyList<string>? scenes = null) =>
            new(slot.Slot, slot.Key, slot.PresetName, state, detail, scenes ?? [], state == SongSlotState.Written);

        // Phase 1: the plain preset write (upstream BankService: its own automatic backup, STORE and readback), read back here.
        try { await device.WritePresetAsync(slot.Slot, slot.Preset); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"song load {slot.Position}: the plain write failed", error);
            // The write threw, but it may have reached the pedal: reread, and call the slot unwritten only when that proves it unchanged.
            string? unknown = await UnknownStateAsync(device, slot);
            return unknown is null
                ? Outcome(SongSlotState.NotWritten, Clean(error))
                : Outcome(SongSlotState.Unknown, Clean(error) + " · " + unknown);
        }
        byte[] stored;
        PresetDocument storedDocument;
        try
        {
            stored = await device.ReadPresetAsync(slot.Slot);
            storedDocument = new PresetDocument(stored); // review R3-001: a malformed readback stops this slot with a report, never the whole run
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"song load {slot.Position}: the readback failed", error);
            return Outcome(SongSlotState.Mismatch, string.Format(MacText.T("se escribió pero no se pudo verificar: {0}"), Clean(error)));
        }
        if (!SongReadback.SameContent(slot.Document, storedDocument, catalog))
            return Outcome(SongSlotState.Mismatch, MacText.T("la lectura posterior del preset no coincide con el enviado"));
        if (slot.Scenes is null) return Outcome(SongSlotState.Written);

        // Phase 2: the bank the pedal reports NOW, seeded like create_scenes, scenes A-D filled, imported; names persisted only when they change.
        SongBankPlan plan;
        try
        {
            var fresh = await device.ReadBankAsync(slot.Slot);
            plan = slot.Pedal is { Bank: { } sourceBank }
                ? SongScenePlanner.SeedCopy(fresh, stored, sourceBank, detected.Scenes, detected.SupportsSceneNames)
                : SongScenePlanner.Seed(fresh, stored, slot.Build!, catalog, detected.Scenes, detected.SupportsSceneNames);
            await device.WriteBankAsync(slot.Slot, plan.Bank);
            if (NeedsNamePersist(detected, plan.Bank, fresh))
                try { await device.PersistNamesAsync(slot.Slot, plan.Bank.NameIds ?? new byte[8]); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    ConnectionLog.Write($"song load {slot.Position}: the names step failed", error);
                    return Outcome(SongSlotState.PresetOnly, string.Format(MacText.T("las escenas se enviaron, pero no se pudieron guardar sus nombres: {0}"), Clean(error)), slot.Scenes.Filled);
                }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"song load {slot.Position}: preset written, Scenes not", error);
            return Outcome(SongSlotState.PresetOnly, Clean(error is SongWriteRefusal ? Strip(error) : error));
        }

        // Readback of preset and bank.
        try
        {
            byte[] after = await device.ReadPresetAsync(slot.Slot);
            if (!SongReadback.SameContent(slot.Document, new PresetDocument(after), catalog))
                return Outcome(SongSlotState.Mismatch, MacText.T("la lectura posterior del preset no coincide con el enviado"));
            var bank = await device.ReadBankAsync(slot.Slot);
            if (!SceneBanks.SameBank(plan.Bank, bank))
                return Outcome(SongSlotState.Mismatch, MacText.T("las escenas leídas después no coinciden con las enviadas"), plan.Filled);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"song load {slot.Position}: the readback failed", error);
            return Outcome(SongSlotState.Mismatch, string.Format(MacText.T("se escribió pero no se pudo verificar: {0}"), Clean(error)), plan.Filled);
        }
        return Outcome(SongSlotState.Written, null, plan.Filled);
    }

    /// <summary>A refusal of the Scene planner carries its own closing "No se escribió nada.", which is false once the preset is on the pedal.</summary>
    static Exception Strip(Exception error) => new InvalidOperationException(error.Message.Replace(Nothing, "", StringComparison.Ordinal).Trim());

    /// <summary>The bank write needs the 0.8.5 persisting step only when the firmware stores names and this bank CHANGES them (the plain write cleared the old ones).</summary>
    static bool NeedsNamePersist(DetectedFirmware detected, Mx42PresetBundle bank, Mx42PresetBundle before) =>
        detected.SupportsSceneNames && SceneBanks.View(bank).HasScenes && !SceneBanks.SameNames(bank.NameIds, before.NameIds);

    /// <summary>A slot whose write threw: reread it. Null when that proves it unchanged; otherwise why its state is unknown.</summary>
    static async Task<string?> UnknownStateAsync(ISongDevice device, SlotPlan slot)
    {
        try
        {
            byte[] now = await device.ReadPresetAsync(slot.Slot);
            return now.AsSpan().SequenceEqual(slot.Old) || SongReadback.SameContent(new PresetDocument(slot.Old), new PresetDocument(now), device.Catalog)
                ? null : MacText.T("la relectura difiere del estado anterior");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return string.Format(MacText.T("no se pudo releer: {0}"), Clean(error));
        }
    }

    static string Positions(IEnumerable<SongSlotOutcome> slots) => string.Join(", ", slots.Select(s => s.Position)) is { Length: > 0 } text ? text : MacText.T("ninguna");
    static string Positions(IEnumerable<SlotPlan> slots) => string.Join(", ", slots.Select(s => s.Position)) is { Length: > 0 } text ? text : MacText.T("ninguna");

    /// <summary>The sentence of a run that stopped: where, why, which slots were written, which were not, and which are unknown.</summary>
    static string Stop(RunPlan plan, List<SongSlotOutcome> outcomes, SongSlotOutcome failed)
    {
        var written = outcomes.Where(o => o.State == SongSlotState.Written);
        var rest = plan.Slots.Skip(outcomes.Count).ToList();
        string position = failed.Position, detail = failed.Detail ?? "";
        return failed.State switch
        {
            SongSlotState.PresetOnly when failed.Scenes.Count > 0 => string.Format(MacText.T("se detuvo en {0}: {1}; escritas: {2}; sin escribir: {3}; escenas enviadas sin nombres guardados: {0}"), position, detail, Positions(written), Positions(rest)),
            SongSlotState.PresetOnly => string.Format(MacText.T("se detuvo en {0}: preset escrito, escenas no: {1}; escritas: {2}; sin escribir: {3}; preset escrito sin escenas: {0}"), position, detail, Positions(written), Positions(rest)),
            SongSlotState.Mismatch => string.Format(MacText.T("se detuvo en {0}: {1}; escritas: {2}; sin escribir: {3}; escrita sin verificar: {0}"), position, detail, Positions(written), Positions(rest)),
            SongSlotState.Unknown => string.Format(MacText.T("se detuvo en {0}: {1}; escritas: {2}; sin escribir: {3}; estado desconocido: {0}"), position, detail, Positions(written), Positions(rest)),
            _ => string.Format(MacText.T("se detuvo en {0}: {1}; escritas: {2}; sin escribir: {3}"), position, detail, Positions(written),
                Positions(new[] { plan.Slots[outcomes.Count - 1] }.Concat(rest))),
        };
    }

    static async Task<SongDrumsOutcome> ApplyDrumsAsync(ISongDevice device, SongDrumsOutcome plan)
    {
        if (!plan.Changed) return plan with { Applied = plan.Before };
        try
        {
            var applied = await device.SetDrumsAsync(plan.Wanted);
            return plan with
            {
                Applied = applied,
                Problem = applied == plan.Wanted ? null : string.Format(MacText.T("la pedalera quedó en {0}"), applied.Text),
            };
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write("song load: the drums were not confirmed", error);
            return plan with { Problem = Clean(error) };
        }
    }

    // ---------- the result as text ----------

    /// <summary>What happened, for the result dialog: the slots, the backup, the drums and everything a song asked for that was not done.</summary>
    internal static string Describe(SongWriteResult result)
    {
        if (result.Refusal is not null) return result.Refusal;
        if (result.Cancelled) return MacText.T("Carga cancelada.") + " " + Nothing;
        var text = new StringBuilder();
        if (result.AllWritten)
            text.AppendLine(result.Slots.Count == 1 ? MacText.T("Canción cargada y verificada.") : string.Format(MacText.T("{0} canciones cargadas y verificadas."), result.Slots.Count));
        else if (result.Stopped is not null)
            text.AppendLine(MacText.T("La carga no terminó:") + " " + result.Stopped + ".");
        else
            text.AppendLine(MacText.T("La carga terminó, pero algo no quedó confirmado:"));
        text.AppendLine();
        foreach (var slot in result.Slots)
        {
            string line = slot.State switch
            {
                SongSlotState.Written when slot.Scenes.Count > 0 => string.Format(MacText.T("preset y escenas {0} escritos y verificados"), string.Join(", ", slot.Scenes)),
                SongSlotState.Written => MacText.T("preset escrito y verificado"),
                SongSlotState.PresetOnly => string.Format(MacText.T("preset escrito y verificado; escenas no: {0}"), slot.Detail),
                SongSlotState.InPlace => MacText.T("se usa en su sitio, sin escribir"),
                SongSlotState.Mismatch => string.Format(MacText.T("escrito, pero sin verificar: {0}"), slot.Detail),
                SongSlotState.Unknown => string.Format(MacText.T("estado desconocido: {0}"), slot.Detail),
                _ => MacText.T("sin escribir") + (slot.Detail is null ? "" : $": {slot.Detail}"),
            };
            text.AppendLine($"• {slot.Position} «{slot.PresetName}»: {line}");
        }
        if (result.BackupFolder is not null)
        {
            text.AppendLine();
            text.AppendLine(string.Format(MacText.T("Respaldo completo: {0}"), result.BackupFolder));
        }
        if (result.Drums is { } drums)
        {
            text.AppendLine();
            text.AppendLine(!drums.Changed ? string.Format(MacText.T("Batería: la pedalera ya estaba en {0}."), drums.Wanted.Text)
                : drums.Verified ? string.Format(MacText.T("Batería: {0} (confirmada por la pedalera)."), drums.Wanted.Text)
                : result.Slots.Any(s => s.State != SongSlotState.Written) ? string.Format(MacText.T("Batería: {0} no se aplicó porque la carga se detuvo."), drums.Wanted.Text)
                : string.Format(MacText.T("Batería: no se pudo confirmar: {0}."), drums.Problem));
        }
        if (result.NotApplied.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(MacText.T("No aplicado:"));
            foreach (string line in result.NotApplied) text.AppendLine("• " + line);
        }
        return text.ToString().TrimEnd();
    }
}
