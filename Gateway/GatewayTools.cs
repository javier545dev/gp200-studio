// Our own (odd/tasks/agent-gateway.md S2-S6): the seven tools an agent can call. Every call takes the exclusive pedal
// lock (S5) for its whole duration and releases it afterwards; a refusal changes nothing and returns its reason (S6).
// Writes ask the human with the USB session closed (the lock stays held) and re-read the slot before writing.
// There is deliberately no raw MIDI, firmware or FX Lab tool.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Gp200.Replica.Gateway;

internal sealed record ToolResult(string Text, bool IsError);

internal sealed record ToolDefinition(string Name, string Description, JsonObject InputSchema);

internal sealed partial class GatewayTools(IPedalLink link, PedalLock pedalLock, IApprover approver, GatewayPaths paths, Func<DateTime> now)
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    readonly WriteJournal journal = new(paths.Journal);
    readonly SemaphoreSlim one = new(1, 1);

    const string NothingSent = " No se escribió nada.";
    internal const string NoPedal = "No hay ninguna GP-200 conectada por USB.";

    static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] properties)
    {
        var props = new JsonObject();
        foreach (var p in properties)
            props[p.Name] = p.Type == "slot"
                ? new JsonObject { ["type"] = new JsonArray("integer", "string"), ["description"] = p.Description }
                : new JsonObject { ["type"] = p.Type, ["description"] = p.Description };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray([.. properties.Where(p => p.Required).Select(p => (JsonNode)p.Name)]),
            ["additionalProperties"] = false,
        };
    }

    const string SlotHelp = "Posición: \"01-A\" … \"64-D\", o índice 0-255 (0 = 01-A).";

    internal static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new("pedal_status", "Estado de la GP-200: conectada, firmware detectado (Custom o Stock) y sus capacidades, catálogo en uso y preset activo. Solo lectura.", Schema()),
        new("list_slots", "Nombres de las 256 posiciones de la pedalera (01-A … 64-D). Solo lectura.", Schema()),
        new("read_slot", "Lee un preset de la pedalera: lo guarda como .prst en 'folder' o lo devuelve en base64. Solo lectura.",
            Schema(("slot", "slot", SlotHelp, true), ("folder", "string", "Carpeta donde guardar el .prst (opcional).", false))),
        new("inventory", "Inventario de las ranuras IR y SnapTone (ocupada, nombre, suma IR). El audio no se puede descargar. Solo lectura.", Schema()),
        new("backup_full", "Respaldo completo como el de la app (256 presets, identidad, ajustes, footswitch, inventario IR/SnapTone y manifiesto) en ~/Documents/GP200 Respaldos/agente/<fecha>. Solo lectura de la pedalera.", Schema()),
        new("write_preset", "Escribe un .prst en una posición. Valida el archivo y los modelos contra el firmware detectado, guarda la posición actual en el diario, pide aprobación a la persona en un diálogo de macOS (Aplicar/Cancelar, 120 s) y relee para verificar.",
            Schema(("slot", "slot", SlotHelp, true), ("prstPath", "string", "Ruta del archivo .prst a escribir.", true))),
        new("undo_last_write", "Deshace la última escritura aplicada por el agente restaurando la copia del diario, con la misma aprobación y verificación.", Schema()),
    ];

    internal async Task<ToolResult> CallAsync(string name, JsonElement arguments, CancellationToken cancel = default)
    {
        if (Definitions.All(d => d.Name != name)) throw new ArgumentException($"Herramienta desconocida: {name}");
        await one.WaitAsync();
        try
        {
            RequireKnownArguments(name, arguments);
            object result = name switch
            {
                "pedal_status" => await StatusAsync(),
                "list_slots" => await WithPedal(name, ListAsync),
                "read_slot" => await ReadSlotAsync(arguments),
                "inventory" => await WithPedal(name, InventoryAsync),
                "backup_full" => await WithPedal(name, BackupAsync),
                "write_preset" => await WritePresetAsync(arguments, cancel),
                "undo_last_write" => await UndoAsync(cancel),
                _ => throw new ArgumentException(name),
            };
            return new(JsonSerializer.Serialize(result, Indented), false);
        }
        catch (GatewayRefusal refusal)
        {
            ConnectionLog.Write($"gateway {name}: refused: {refusal.Message}", null);
            return new(refusal.Message, true);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ConnectionLog.Write($"gateway {name}: error", error);
            return new($"Error en {name}: {error.Message}", true);
        }
        finally { one.Release(); }
    }

    // ---------- pedal access (S5) ----------

    static string Busy(PedalLockHolder? holder) => holder switch
    {
        { Owner: PedalLock.App } => $"La app GP200 está conectada a la pedalera (pid {holder.Pid}). Desconéctala en la app (botón Conectar) o ciérrala y vuelve a intentarlo; no se envió nada.",
        { Owner: PedalLock.Gateway } => $"Otra sesión del agente está usando la pedalera (pid {holder.Pid}); no se envió nada.",
        { Owner: PedalLock.Unavailable } => "No se puede bloquear la pedalera en este Mac (el bloqueo de archivos no funciona: revisa que DOTNET_SYSTEM_IO_DISABLEFILELOCKING no esté definida y que la carpeta ~/Library/Application Support/GP200 Replica se pueda escribir). Sin bloqueo la app y el agente podrían usarla a la vez, así que no se envió nada.",
        _ => "Otro programa está usando la pedalera; no se envió nada.",
    };

    /// <summary>Takes the lock, runs <paramref name="work"/> and releases the lock.</summary>
    async Task<T> Locked<T>(Func<Task<T>> work)
    {
        if (!pedalLock.TryAcquire(PedalLock.Gateway, out var holder)) throw new GatewayRefusal(Busy(holder));
        try { return await work(); }
        finally { pedalLock.Release(); }
    }

    /// <summary>Takes the lock, connects, runs <paramref name="work"/>, disconnects and releases the lock.</summary>
    Task<T> WithPedal<T>(string tool, Func<IPedalSession, Task<T>> work, Func<T>? whenAbsent = null) => Locked(async () =>
    {
        if (!link.DeviceAvailable() && whenAbsent is not null) return whenAbsent();
        await using var session = await OpenAsync();
        return await work(session);
    });

    async Task<IPedalSession> OpenAsync() => link.DeviceAvailable() ? await link.OpenAsync() : throw new GatewayRefusal(NoPedal);

    // ---------- read tools (S2) ----------

    Task<object> StatusAsync() => WithPedal<object>("pedal_status", session => Task.FromResult<object>(new
    {
        connected = true,
        firmware = session.Detected.IsCustom ? "Custom" : "Stock (Custom no detectado)",
        reason = session.Detected.Reason,
        catalog = session.Catalog.IsMx42 ? "MX42" : "Stock",
        capabilities = FirmwareFlags.Names(session.Detected.Flags),
        scenes = session.Detected.Scenes,
        fxLab = session.Detected.FxLab,
        eqModels = session.Detected.EqModels,
        identity = session.Detected.IdentityHex,
        activeSlot = new { slot = session.ActiveSlot, position = BankService.Position(session.ActiveSlot), name = session.ActiveName },
    }), () => new { connected = false, message = NoPedal });

    static async Task<object> ListAsync(IPedalSession session)
    {
        var slots = await session.Bank.ReadAllAsync();
        return new { slots = slots.Select(s => new { slot = s.Slot, position = s.Position, name = s.Name, empty = s.Empty }) };
    }

    async Task<object> ReadSlotAsync(JsonElement arguments)
    {
        int slot = Slot(arguments);
        string? folder = OptionalString(arguments, "folder");
        string? full = folder is null ? null : InsideHome(folder);
        return await WithPedal("read_slot", async session =>
        {
            byte[] bytes = await session.Bank.ReadAsync(slot);
            string name = new PresetDocument(bytes).Name;
            if (full is null)
                return (object)new { slot, position = BankService.Position(slot), name, bytes = bytes.Length, base64 = Convert.ToBase64String(bytes) };
            Directory.CreateDirectory(full);
            string safe = SafeName(name), position = BankService.Position(slot);
            string path = await WriteNewFileAsync(full, safe.Length == 0 ? position : $"{position} {safe}", bytes);
            return new { slot, position = BankService.Position(slot), name, path };
        });
    }

    /// <summary>The folder as a full path, only when it is inside the user's home (read_slot never writes elsewhere).</summary>
    string InsideHome(string folder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.AllowedRoot));
        string? real = RealPath(full), realHome = RealPath(home);
        if (real is null || realHome is null || (real != realHome && !real.StartsWith(realHome + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new GatewayRefusal($"read_slot solo guarda dentro de tu carpeta personal ({home}); no se aceptó {full}. No se leyó ni se escribió nada.");
        return full;
    }

    /// <summary>
    /// <paramref name="full"/> with every symbolic link of its existing part resolved (the part that does not exist yet
    /// is appended as is), or null when a link cannot be resolved (a loop, no permission).
    /// </summary>
    internal static string? RealPath(string full, int depth = 0)
    {
        if (depth > 40) return null;
        string root = Path.GetPathRoot(full)!, current = root;
        var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        try
        {
            for (int i = 0; i < parts.Length; i++)
            {
                string next = Path.Combine(current, parts[i]);
                FileSystemInfo info = new FileInfo(next);
                if (info.LinkTarget is not null)
                {
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null) return null;
                    next = RealPath(Path.TrimEndingDirectorySeparator(target.FullName), depth + 1) ?? throw new IOException(next);
                }
                else if (!info.Exists && !Directory.Exists(next))
                    return Path.TrimEndingDirectorySeparator(Path.Combine([next, .. parts[(i + 1)..]]));
                current = next;
            }
            return Path.TrimEndingDirectorySeparator(current);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Writes <c>name.prst</c>, or <c>name-2.prst</c>, <c>name-3.prst</c>… when it exists: never overwrites.</summary>
    static async Task<string> WriteNewFileAsync(string folder, string name, byte[] bytes)
    {
        for (int n = 1; ; n++)
        {
            string path = Path.Combine(folder, n == 1 ? $"{name}.prst" : $"{name}-{n}.prst");
            try
            {
                await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                await file.WriteAsync(bytes);
                return path;
            }
            catch (IOException) when (File.Exists(path)) { }
        }
    }

    static string SafeName(string name) => UnsafeChars().Replace(name, "_").Trim();

    [GeneratedRegex("[^A-Za-z0-9 _-]")]
    private static partial Regex UnsafeChars();

    static async Task<object> InventoryAsync(IPedalSession session)
    {
        var parts = await session.ReadPartsAsync();
        object Section<TSlot>(IReadOnlyList<WireRecord>? records, string? error, Func<IEnumerable<WireRecord>, IReadOnlyList<TSlot>> parse, Func<TSlot, object> row)
        {
            if (records is null) return new { error = error ?? parts.SettingsError ?? "Sin respuesta de la pedalera." };
            try { return new { slots = parse(records).Select(row).ToList() }; }
            catch (Exception bad) when (bad is InvalidDataException or ArgumentException) { return new { error = bad.Message }; }
        }
        return new
        {
            note = FullBackup.InventoryNote,
            ir = Section<IrSlot>(parts.IrCatalog, parts.IrError, IrService.Catalog,
                s => new { slot = s.Index + 1, occupied = IrInventory.Occupied(s), name = s.Name, sum = $"0x{s.Checksum:x8}" }),
            snapTone = Section<SnapToneSlot>(parts.SnapToneCatalog, parts.SnapToneError, SnapToneSlots.Catalog,
                s => new { slot = s.Index + 1, occupied = s.State == 0, name = s.Name }),
        };
    }

    async Task<object> BackupAsync(IPedalSession session)
    {
        var made = now();
        string folder = Path.Combine(paths.AgentBackups, made.ToString("yyyy-MM-dd HH-mm-ss"));
        Directory.CreateDirectory(folder);
        await FullBackup.WriteAllAsync(folder, session.Bank, session.ReadPartsAsync, made, beforeFirmware: false);
        ConnectionLog.Write($"gateway backup_full: {folder}", null);
        return new { folder, presets = Directory.GetFiles(folder, "*.prst").Length };
    }

    // ---------- writes (S3, S4) ----------

    async Task<object> WritePresetAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        string path = RequiredString(arguments, "prstPath");
        string full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".prst", StringComparison.OrdinalIgnoreCase))
            throw new GatewayRefusal($"Solo se aceptan archivos .prst: {full}." + NothingSent);
        if (!File.Exists(full)) throw new GatewayRefusal($"No existe el archivo {full}." + NothingSent);
        // Only a regular file with a .prst size is opened: a FIFO or device (size 0) would block the read forever.
        long length = new FileInfo(full).Length;
        if (length is < PresetValidator.MinBytes or > PresetValidator.MaxBytes)
            throw new GatewayRefusal($"Tamaño no válido para un .prst, o no es un archivo normal: {full}, {length} bytes (de {PresetValidator.MinBytes} a {PresetValidator.MaxBytes})." + NothingSent);
        byte[] incoming = await File.ReadAllBytesAsync(full);
        var document = PresetValidator.Decode(incoming);
        return await Locked(() => GuardedWriteAsync(WriteJournal.Write, slot, incoming, full, null,
            session =>
            {
                PresetValidator.RequireMatchingFirmware(session.Detected, session.Catalog);
                PresetValidator.RequireModels(document, session.Catalog);
            },
            (position, before, folder) => new ApprovalRequest("GP-200 · Escritura del agente",
                $"Un agente quiere escribir el preset en la posición {position}: «{before}» -> «{document.Name}».\n\nCopia previa de la posición en:\n{folder}\n\n«{OsascriptApprover.Apply}» escribe en la pedalera; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada."),
            null, cancel));
    }

    async Task<object> UndoAsync(CancellationToken cancel)
    {
        string folder = journal.LastUndoable() ?? throw new GatewayRefusal("No hay escrituras del agente para deshacer." + NothingSent);
        var entry = WriteJournal.Read(folder);
        byte[] restore = await File.ReadAllBytesAsync(Path.Combine(folder, WriteJournal.BeforeFile));
        var document = PresetValidator.Decode(restore);
        var written = PresetValidator.Decode(await File.ReadAllBytesAsync(Path.Combine(folder, WriteJournal.NewFile)));
        return await Locked(async () =>
        {
            var result = await GuardedWriteAsync(WriteJournal.Undo, entry.Slot, restore, folder, entry.Id,
                session =>
                {
                    // The journal copy is a file anyone could edit, and the firmware may have changed since: same model
                    // check as write_preset.
                    PresetValidator.RequireMatchingFirmware(session.Detected, session.Catalog);
                    PresetValidator.RequireModels(document, session.Catalog);
                },
                (position, before, undoFolder) => new ApprovalRequest("GP-200 · Deshacer escritura del agente",
                    $"Deshacer la escritura del agente en la posición {position}: «{before}» -> «{document.Name}».\n\nCopia previa de la posición en:\n{undoFolder}\n\n«{OsascriptApprover.Apply}» restaura; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada."),
                (current, catalog) => PresetValidator.SameContent(written, new PresetDocument(current), catalog) ? null
                    : "Atención: la posición cambió después de la escritura del agente; se perderá lo que tiene ahora (queda copiado en el diario).",
                cancel);
            journal.MarkUndone(folder);
            return result;
        });
    }

    /// <summary>
    /// With the lock held: read the slot (short session) and journal it, ask the human with no USB session open, then
    /// reconnect, re-read the slot and refuse if it changed meanwhile, write through the editor's bank path and read back
    /// comparing every record. Anything short of "Aplicar" (or a call the agent cancelled) writes nothing.
    /// </summary>
    async Task<object> GuardedWriteAsync(string kind, int slot, byte[] incoming, string source, string? undoOf,
        Action<IPedalSession> check, Func<string, string, string, ApprovalRequest> ask, Func<byte[], Catalog, string?>? warn, CancellationToken cancel)
    {
        string position = BankService.Position(slot), tool = kind == WriteJournal.Write ? "write_preset" : "undo_last_write";
        var expected = new PresetDocument(incoming);
        byte[] before;
        string? warning;
        await using (var session = await OpenAsync())
        {
            check(session);
            before = await session.Bank.ReadAsync(slot);
            warning = warn?.Invoke(before, session.Catalog);
        }
        string beforeName = new PresetDocument(before).Name;
        string folder = journal.Begin(kind, slot, before, incoming, source, now(), undoOf);
        var request = ask(position, beforeName, folder);
        if (warning is not null) request = request with { Message = warning + "\n\n" + request.Message };

        GatewayRefusal Stop(string status, string message, string? error = null)
        {
            journal.Finish(folder, status, now(), error: error);
            return new GatewayRefusal(message);
        }

        GatewayRefusal AgentCancelled() =>
            Stop(WriteJournal.Cancelled, $"El agente canceló la llamada antes de escribir en {position}.{NothingSent} Diario: {folder}", "cancelada por el agente");

        bool approved = await approver.ApproveAsync(request, cancel);
        // A cancel closes the dialog as a "no": report it as the agent's, not as the human's answer.
        if (cancel.IsCancellationRequested) throw AgentCancelled();
        if (!approved)
            throw Stop(WriteJournal.Cancelled, $"La persona no aprobó la escritura en {position} (Cancelar o sin respuesta en {OsascriptApprover.Seconds} s).{NothingSent} Diario: {folder}");

        IPedalSession write;
        try { write = await OpenAsync(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw Stop(WriteJournal.Cancelled, $"No se pudo reconectar con la pedalera después de la aprobación: {error.Message}.{NothingSent} Diario: {folder}", error.Message);
        }
        await using (write)
        {
            try
            {
                check(write);
                byte[] current = await write.Bank.ReadAsync(slot);
                if (!PresetValidator.SameContent(new PresetDocument(before), new PresetDocument(current), write.Catalog))
                    throw Stop(WriteJournal.Changed, $"La posición {position} cambió mientras se pedía la aprobación (ahora «{new PresetDocument(current).Name}»); vuelve a pedir la escritura.{NothingSent} Diario: {folder}");
            }
            catch (GatewayRefusal refusal) when (WriteJournal.Read(folder).Status == WriteJournal.Pending)
            {
                throw Stop(WriteJournal.Cancelled, refusal.Message, refusal.Message);
            }
            catch (Exception error) when (error is not (GatewayRefusal or OutOfMemoryException))
            {
                throw Stop(WriteJournal.Cancelled, $"No se pudo releer {position} antes de escribir: {error.Message}.{NothingSent} Diario: {folder}", error.Message);
            }

            // Last point where nothing was sent: a cancel during the reconnect and re-read still stops here. Once the
            // write starts it is committed (the journal says escribiendo, so it stays undoable if the process dies).
            if (cancel.IsCancellationRequested) throw AgentCancelled();
            journal.MarkWriting(folder);
            try
            {
                await write.Bank.ReplaceManyAsync(slot, [incoming]);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Failed}", error);
                throw Stop(WriteJournal.Failed, $"La escritura en {position} falló: {error.Message}. La copia previa de la posición está en {folder}; undo_last_write la restaura.", error.Message);
            }
            byte[] after;
            try { after = await write.Bank.ReadAsync(slot); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Unverified}", error);
                throw Stop(WriteJournal.Unverified, $"Se escribió en {position} pero no se pudo verificar: la lectura posterior falló ({error.Message}). Revisa la pedalera; la copia previa está en {folder} y undo_last_write la restaura.", error.Message);
            }
            bool verified = PresetValidator.SameContent(expected, new PresetDocument(after), write.Catalog);
            string status = verified ? WriteJournal.Applied : WriteJournal.Mismatch;
            journal.Finish(folder, status, now(), after);
            ConnectionLog.Write($"gateway {tool} {position}: {status} «{beforeName}» -> «{expected.Name}» journal {folder}", null);
            if (!verified)
                throw new GatewayRefusal($"Se escribió en {position} pero la lectura posterior no coincide con el preset enviado. Revisa la pedalera; la copia previa está en {folder} y undo_last_write la restaura.");
            return new { slot, position, before = beforeName, after = expected.Name, verified, journal = folder };
        }
    }

    // ---------- arguments ----------

    static int Slot(JsonElement arguments)
    {
        if (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty("slot", out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int index) && index is >= 0 and <= 255) return index;
            if (value.ValueKind == JsonValueKind.String && Position().Match(value.GetString()!.Trim()) is { Success: true } m)
            {
                int bank = int.Parse(m.Groups[1].Value);
                if (bank is >= 1 and <= 64) return (bank - 1) * 4 + (char.ToUpperInvariant(m.Groups[2].Value[0]) - 'A');
            }
        }
        throw new GatewayRefusal("Posición no válida: usa \"01-A\" … \"64-D\" o un índice 0-255." + NothingSent);
    }

    [GeneratedRegex("^(\\d{1,2})-?([A-Da-d])$")]
    private static partial Regex Position();

    static string? OptionalString(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

    /// <summary>The schemas say additionalProperties:false; an argument the tool does not know is refused, not ignored.</summary>
    static void RequireKnownArguments(string tool, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) return;
        var known = Definitions.First(d => d.Name == tool).InputSchema["properties"]!.AsObject();
        foreach (var argument in arguments.EnumerateObject())
            if (!known.ContainsKey(argument.Name))
                throw new GatewayRefusal($"Argumento desconocido «{argument.Name}» para {tool}; acepta: {(known.Count == 0 ? "ninguno" : string.Join(", ", known.Select(p => p.Key)))}." + NothingSent);
    }

    static string RequiredString(JsonElement arguments, string name) =>
        OptionalString(arguments, name) ?? throw new GatewayRefusal($"Falta el argumento «{name}»." + NothingSent);
}
