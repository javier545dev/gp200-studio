// Our own (odd/tasks/agent-gateway.md S14): IR and SnapTone uploads through the app's own paths (IrService.ReadWav and
// the IR transport; SnapToneImportService for a final CLO). The inventory is journaled before and after, the dialog
// says when a slot is overwritten, and the catalog read back must confirm the new name with every other slot unchanged.
// The pedal cannot return IR or SnapTone audio: an overwrite cannot be undone; an IR put into an empty slot can (delete).
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string IrTarget = "ir", SnapToneTarget = "snaptone";
    const long MaxWav = 64L * 1024 * 1024;
    const string InventoryBefore = "inventario-antes.json", InventoryAfter = "inventario-despues.json";

    static string Ir(int slot) => $"USER IR {slot + 1:00}";
    static string SnapTone(int slot) => $"SnapTone {(slot < 5 ? "AMP" : "DST")} {slot % 5 + 1}";

    static byte[] Inventory<T>(IReadOnlyList<T> slots) => JsonBytes(slots);

    static int ResourceSlot(JsonElement arguments, int count)
    {
        if (arguments.TryGetProperty("slot", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= 1 && n <= count) return n - 1;
        throw new GatewayRefusal($"«slot» es la ranura 1 … {count}." + NothingSent);
    }

    static string ResourceName(string name)
    {
        name = IrService.CanonicalName(name.Trim());
        if (name.Length is < 1 or > 16 || name.Any(c => c < 32 || c > 126))
            throw new GatewayRefusal("El nombre debe tener de 1 a 16 caracteres ASCII imprimibles (sin tildes ni ñ)." + NothingSent);
        return name;
    }

    /// <summary>
    /// An input file (T3 verification D5): the extension, inside the user's home once every link is resolved (the same
    /// policy as read_slot), a regular file (not a directory; FIFOs, sockets and devices report size 0 and are refused by
    /// the size bounds before anything opens them), read once. The returned bytes are what is validated, journaled and
    /// sent (D2, D6): the file is never read again.
    /// </summary>
    (string Full, byte[] Bytes) InputFile(JsonElement arguments, string argument, string extension, long minimum, long maximum)
    {
        string full = Path.GetFullPath(RequiredString(arguments, argument));
        if (!string.Equals(Path.GetExtension(full), extension, StringComparison.OrdinalIgnoreCase))
            throw new GatewayRefusal($"Solo se aceptan archivos {extension}: {full}." + NothingSent);
        string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.AllowedRoot));
        string? real = RealPath(Path.TrimEndingDirectorySeparator(full)), realHome = RealPath(home);
        if (real is null || realHome is null || !real.StartsWith(realHome + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new GatewayRefusal($"Solo se aceptan archivos dentro de tu carpeta personal ({home}), también después de seguir los enlaces: {full}." + NothingSent);
        var info = new FileInfo(real);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.Directory) || info.LinkTarget is not null)
            throw new GatewayRefusal($"No existe el archivo o no es un archivo normal: {full}." + NothingSent);
        long length = info.Length;
        if (length < minimum || length > maximum)
            throw new GatewayRefusal($"Tamaño no válido para un {extension}, o no es un archivo normal: {full}, {length} bytes." + NothingSent);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(real); }
        catch (Exception bad) when (bad is IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"No se pudo leer {full}: {bad.Message}." + NothingSent);
        }
        if (bytes.Length < minimum || bytes.Length > maximum)
            throw new GatewayRefusal($"Tamaño no válido para un {extension}: {full}, {bytes.Length} bytes." + NothingSent);
        return (full, bytes);
    }

    /// <summary>
    /// The validated bytes in a private folder (mode 700) for the app's file-based paths (IrService.ReadWav,
    /// SnapToneImportService), so they never read the user's file again (D2, D6). The caller deletes it.
    /// </summary>
    static string PrivateCopy(byte[] bytes, string fileName)
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("gp200-gateway-").FullName, fileName);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static void DeletePrivateCopy(string path)
    {
        try { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// One rule for an occupied IR slot (T3 verification D7): anything the catalog does not report as empty (State 1),
    /// a nameless stored IR included. Upload warns and refuses undo for it; undo and readback use the same rule.
    /// </summary>
    static bool IrOccupied(IrSlot slot) => slot.State != 1;

    static async Task<IReadOnlyList<IrSlot>> IrCatalog(IPedalSession session)
    {
        var slots = await session.Resources.ReadIrAsync();
        if (slots.Count != 20) throw new GatewayRefusal($"Catálogo IR incompleto ({slots.Count} de 20 ranuras)." + NothingSent);
        return slots;
    }

    static async Task<IReadOnlyList<SnapToneSlot>> SnapToneCatalog(IPedalSession session)
    {
        var slots = await session.Resources.ReadSnapToneAsync();
        if (slots.Count != 10) throw new GatewayRefusal($"Catálogo SnapTone incompleto ({slots.Count} de 10 ranuras)." + NothingSent);
        return slots;
    }

    static bool SameCatalog<T>(IReadOnlyList<T> a, IReadOnlyList<T> b, int except = -1) =>
        a.Count == b.Count && Enumerable.Range(0, a.Count).All(i => i == except || Equals(a[i], b[i]));

    /// <summary>The catalog read after an upload, retried briefly (the pedal updates it after storing).</summary>
    static async Task<IReadOnlyList<T>> Confirmed<T>(Func<Task<IReadOnlyList<T>>> read, Func<IReadOnlyList<T>, bool> confirms)
    {
        var slots = await read();
        for (int attempt = 0; attempt < 3 && !confirms(slots); attempt++)
        {
            await Task.Delay(250);
            slots = await read();
        }
        return slots;
    }

    // ---------- upload_ir ----------

    async Task<object> UploadIrAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = ResourceSlot(arguments, 20);
        var (full, wav) = InputFile(arguments, "wavPath", ".wav", 44, MaxWav);
        string name = ResourceName(OptionalString(arguments, "name") ?? Path.GetFileNameWithoutExtension(full));
        IrImport import;
        string copy = PrivateCopy(wav, "ir.wav");
        try { import = IrService.ReadWav(copy, slot, name, useLeftChannelForStereo24: true); }
        catch (Exception bad) when (bad is InvalidDataException or NotSupportedException or EndOfStreamException or IOException or ArgumentException)
        {
            throw new GatewayRefusal($"WAV no válido para un IR: {bad.Message} ({full})." + NothingSent);
        }
        finally { DeletePrivateCopy(copy); }
        IReadOnlyList<IrSlot>? before = null;
        return await Locked(() => GuardedActionAsync("upload_ir", WriteJournal.Write, null, full,
            async session =>
            {
                before = await IrCatalog(session);
                var current = before[slot];
                bool occupied = IrOccupied(current);
                var lines = new List<string>
                {
                    $"{Ir(slot)}: {(occupied ? $"«{Shown(current)}»" : "vacía")} -> «{name}»",
                    $"Se conservan {import.RetainedFrames} muestras y se descartan {import.DiscardedFrames}." + (import.SourceChannels == 2 ? " Se usa el canal izquierdo." : ""),
                };
                if (occupied) lines.Add($"ATENCIÓN: sobrescribe «{Shown(current)}»; su audio no se puede leer de la pedalera ni restaurar (guarda el WAV original).");
                return new ActionPlan(IrTarget, slot, $"ir-{slot + 1:00}", occupied ? Shown(current) : "(vacía)", name, lines,
                    new Dictionary<string, byte[]> { [InventoryBefore] = Inventory(before), ["nuevo.wav"] = wav },
                    folder => Ask("IR del agente", $"Un agente quiere subir «{Path.GetFileName(full)}» a {Ir(slot)}.", folder),
                    NoUndo: occupied ? "no se puede deshacer: la ranura tenía otro IR y su audio no se puede leer de la pedalera" : null);
            },
            async session => SameCatalog(await IrCatalog(session), before!) ? null : "El inventario IR",
            session => session.Resources.SendIrAsync(import.Record),
            async session =>
            {
                var after = await Confirmed(() => IrCatalog(session), slots => IrService.ImportConfirmed(slots[slot], slot, name));
                var files = new Dictionary<string, byte[]> { [InventoryAfter] = Inventory(after) };
                if (!IrService.ImportConfirmed(after[slot], slot, name))
                    return new ActionCheck(false, $"el inventario no confirma «{name}» en {Ir(slot)} (lee «{after[slot].Name}»)", files);
                return SameCatalog(after, before!, slot) ? new ActionCheck(true, Files: files) : new ActionCheck(false, "otra ranura IR cambió", files);
            },
            _ => new() { ["slot"] = slot + 1, ["name"] = name, ["note"] = "El catálogo confirma el nombre; el audio solo se puede comprobar escuchando." },
            cancel));
    }

    async Task<object> UndoIrAsync(string folder, JournalEntry entry, CancellationToken cancel)
    {
        int slot = entry.Slot;
        IReadOnlyList<IrSlot>? before = null;
        return await Locked(() => GuardedActionAsync("undo_last_write", WriteJournal.Undo, entry.Id, folder,
            async session =>
            {
                before = await IrCatalog(session);
                var current = before[slot];
                if (!IrOccupied(current)) throw new GatewayRefusal($"{Ir(slot)} ya está vacía." + NothingSent);
                string? warning = IrService.CanonicalName(current.Name) != IrService.CanonicalName(entry.NewName)
                    ? $"Atención: {Ir(slot)} cambió después de la subida del agente (ahora «{current.Name}»); se borrará." : null;
                return new ActionPlan(IrTarget, slot, $"ir-{slot + 1:00}", current.Name, "(vacía)", [$"{Ir(slot)}: «{current.Name}» -> vacía"],
                    new Dictionary<string, byte[]> { [InventoryBefore] = Inventory(before) },
                    f => Ask("Deshacer IR del agente", $"Deshacer la subida del agente: borrar {Ir(slot)} (estaba vacía antes).", f), Warning: warning);
            },
            async session => SameCatalog(await IrCatalog(session), before!) ? null : "El inventario IR",
            session => session.Resources.SendIrAsync(IrService.Delete(slot)),
            async session =>
            {
                var after = await Confirmed(() => IrCatalog(session), slots => slots[slot].State == 1);
                var files = new Dictionary<string, byte[]> { [InventoryAfter] = Inventory(after) };
                if (after[slot].State != 1) return new ActionCheck(false, $"el inventario no confirma que {Ir(slot)} esté vacía", files);
                return SameCatalog(after, before!, slot) ? new ActionCheck(true, Files: files) : new ActionCheck(false, "otra ranura IR cambió", files);
            },
            null, cancel));
    }

    // ---------- upload_snaptone ----------

    /// <summary>Firmware 1.8.2 keeps at most 15 characters of a 16-character name (upstream CatalogConfirms).</summary>
    static bool SnapToneConfirms(SnapToneSlot actual, int slot, string name) =>
        actual.Index == slot && actual.State == 0 &&
        (actual.Name.TrimEnd() == name.TrimEnd() || name.Length == 16 && actual.Name.TrimEnd() == name[..15].TrimEnd());

    async Task<object> UploadSnapToneAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = ResourceSlot(arguments, 10);
        var (full, clo) = InputFile(arguments, "cloPath", ".clo", 1, 1024 * 1024);
        string name = ResourceName(RequiredString(arguments, "name"));
        try { new CloDocument(clo).UploadRecord(slot, name); }
        catch (Exception bad) when (bad is InvalidDataException or ArgumentException)
        {
            throw new GatewayRefusal($"No es un CLO final de la GP-200 que se pueda subir: {bad.Message} ({full}). Convierte los .nam en la app." + NothingSent);
        }
        IReadOnlyList<SnapToneSlot>? before = null;
        const string NoUndo = "no se puede deshacer: la pedalera no permite leer ni borrar un SnapTone desde el editor (guarda el archivo original)";
        // D2 (T3): the upload reads this private copy of the validated bytes, never the user's file after the approval.
        string copy = PrivateCopy(clo, Path.GetFileName(full));
        try
        {
        return await Locked(() => GuardedActionAsync("upload_snaptone", WriteJournal.Write, null, full,
            async session =>
            {
                before = await SnapToneCatalog(session);
                var current = before[slot];
                bool occupied = current.State == 0;
                var lines = new List<string> { $"{SnapTone(slot)}: {(occupied ? $"«{current.Name}»" : "vacía")} -> «{name}»" };
                if (occupied) lines.Add($"ATENCIÓN: sobrescribe «{current.Name}»; no se puede leer de la pedalera ni restaurar.");
                return new ActionPlan(SnapToneTarget, slot, $"snaptone-{slot + 1:00}", occupied ? current.Name : "(vacía)", name, lines,
                    new Dictionary<string, byte[]> { [InventoryBefore] = Inventory(before), ["nuevo.clo"] = clo },
                    folder => Ask("SnapTone del agente", $"Un agente quiere subir «{Path.GetFileName(full)}» a {SnapTone(slot)}. La subida no se puede deshacer.", folder),
                    NoUndo: NoUndo);
            },
            async session => SameCatalog(await SnapToneCatalog(session), before!) ? null : "El inventario SnapTone",
            session => session.Resources.LoadSnapToneAsync(copy, Path.Combine(paths.AgentBackups, "snaptone"), slot, name),
            async session =>
            {
                var after = await Confirmed(() => SnapToneCatalog(session), slots => SnapToneConfirms(slots[slot], slot, name));
                var files = new Dictionary<string, byte[]> { [InventoryAfter] = Inventory(after) };
                if (!SnapToneConfirms(after[slot], slot, name))
                    return new ActionCheck(false, $"el inventario no confirma «{name}» en {SnapTone(slot)} (lee «{after[slot].Name}»)", files);
                return SameCatalog(after, before!, slot) ? new ActionCheck(true, Files: files) : new ActionCheck(false, "otra ranura SnapTone cambió", files);
            },
            _ => new() { ["slot"] = slot + 1, ["name"] = name },
            cancel));
        }
        finally { DeletePrivateCopy(copy); }
    }

    static string Shown(IrSlot slot) => slot.Name.Length > 0 ? slot.Name : "(sin nombre)";
}
