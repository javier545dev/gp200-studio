// Our own (odd/tasks/agent-gateway.md S2-S6): the seven tools an agent can call. Every call takes the exclusive pedal
// lock (S5) for its whole duration and releases it afterwards; a refusal changes nothing and returns its reason (S6).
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

    internal async Task<ToolResult> CallAsync(string name, JsonElement arguments)
    {
        if (Definitions.All(d => d.Name != name)) throw new ArgumentException($"Herramienta desconocida: {name}");
        await one.WaitAsync();
        try
        {
            object result = name switch
            {
                "pedal_status" => await StatusAsync(),
                "list_slots" => await WithPedal(name, ListAsync),
                "read_slot" => await ReadSlotAsync(arguments),
                "inventory" => await WithPedal(name, InventoryAsync),
                "backup_full" => await WithPedal(name, BackupAsync),
                "write_preset" => await WritePresetAsync(arguments),
                "undo_last_write" => await UndoAsync(),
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
        _ => "Otro programa está usando la pedalera; no se envió nada.",
    };

    /// <summary>Takes the lock, connects, runs <paramref name="work"/>, disconnects and releases the lock.</summary>
    async Task<T> WithPedal<T>(string tool, Func<IPedalSession, Task<T>> work, Func<T>? whenAbsent = null)
    {
        if (!pedalLock.TryAcquire(PedalLock.Gateway, out var holder)) throw new GatewayRefusal(Busy(holder));
        try
        {
            if (!link.DeviceAvailable())
                return whenAbsent is not null ? whenAbsent() : throw new GatewayRefusal(NoPedal);
            await using var session = await link.OpenAsync();
            return await work(session);
        }
        finally { pedalLock.Release(); }
    }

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
        return await WithPedal("read_slot", async session =>
        {
            byte[] bytes = await session.Bank.ReadAsync(slot);
            string name = new PresetDocument(bytes).Name;
            if (folder is null)
                return (object)new { slot, position = BankService.Position(slot), name, bytes = bytes.Length, base64 = Convert.ToBase64String(bytes) };
            string full = Path.GetFullPath(folder);
            Directory.CreateDirectory(full);
            string safe = SafeName(name), position = BankService.Position(slot);
            string path = Path.Combine(full, safe.Length == 0 ? $"{position}.prst" : $"{position} {safe}.prst");
            await File.WriteAllBytesAsync(path, bytes);
            return new { slot, position = BankService.Position(slot), name, path };
        });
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

    async Task<object> WritePresetAsync(JsonElement arguments)
    {
        int slot = Slot(arguments);
        string path = RequiredString(arguments, "prstPath");
        string full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".prst", StringComparison.OrdinalIgnoreCase))
            throw new GatewayRefusal($"Solo se aceptan archivos .prst: {full}." + NothingSent);
        if (!File.Exists(full)) throw new GatewayRefusal($"No existe el archivo {full}." + NothingSent);
        if (new FileInfo(full).Length > PresetValidator.MaxBytes)
            throw new GatewayRefusal($"Tamaño no válido para un .prst: {new FileInfo(full).Length} bytes (de {PresetValidator.MinBytes} a {PresetValidator.MaxBytes})." + NothingSent);
        byte[] incoming = await File.ReadAllBytesAsync(full);
        var document = PresetValidator.Decode(incoming);
        return await WithPedal("write_preset", async session =>
        {
            PresetValidator.RequireMatchingFirmware(session.Detected, session.Catalog);
            PresetValidator.RequireModels(document, session.Catalog);
            return await GuardedWriteAsync(session, WriteJournal.Write, slot, incoming, full, null,
                (position, before, folder) => new ApprovalRequest("GP-200 · Escritura del agente",
                    $"Un agente quiere escribir el preset en la posición {position}: «{before}» -> «{document.Name}».\n\nCopia previa de la posición en:\n{folder}\n\n«{OsascriptApprover.Apply}» escribe en la pedalera; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada."));
        });
    }

    async Task<object> UndoAsync()
    {
        string folder = journal.LastUndoable() ?? throw new GatewayRefusal("No hay escrituras del agente para deshacer." + NothingSent);
        var entry = WriteJournal.Read(folder);
        byte[] restore = await File.ReadAllBytesAsync(Path.Combine(folder, WriteJournal.BeforeFile));
        var document = PresetValidator.Decode(restore);
        byte[] written = await File.ReadAllBytesAsync(Path.Combine(folder, WriteJournal.NewFile));
        return await WithPedal("undo_last_write", async session =>
        {
            PresetValidator.RequireMatchingFirmware(session.Detected, session.Catalog);
            var result = await GuardedWriteAsync(session, WriteJournal.Undo, entry.Slot, restore, folder, entry.Id,
                (position, before, undoFolder) => new ApprovalRequest("GP-200 · Deshacer escritura del agente",
                    $"Deshacer la escritura del agente en la posición {position}: «{before}» -> «{document.Name}».\n\nCopia previa de la posición en:\n{undoFolder}\n\n«{OsascriptApprover.Apply}» restaura; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada."),
                current => PresetValidator.SameContent(PresetValidator.Decode(written), new PresetDocument(current)) ? null
                    : "Atención: la posición cambió después de la escritura del agente; se perderá lo que tiene ahora (queda copiado en el diario).");
            journal.MarkUndone(folder);
            return result;
        });
    }

    /// <summary>
    /// Journal first (the slot as it is now), then the human's approval, then the write through the editor's bank path,
    /// then a readback compared with what was sent. Anything short of "Aplicar" writes nothing.
    /// </summary>
    async Task<object> GuardedWriteAsync(IPedalSession session, string kind, int slot, byte[] incoming, string source, string? undoOf,
        Func<string, string, string, ApprovalRequest> ask, Func<byte[], string?>? warn = null)
    {
        string position = BankService.Position(slot), tool = kind == WriteJournal.Write ? "write_preset" : "undo_last_write";
        byte[] before = await session.Bank.ReadAsync(slot);
        string beforeName = new PresetDocument(before).Name;
        var expected = new PresetDocument(incoming);
        string folder = journal.Begin(kind, slot, before, incoming, source, now(), undoOf);
        var request = ask(position, beforeName, folder);
        if (warn?.Invoke(before) is { } warning) request = request with { Message = warning + "\n\n" + request.Message };

        if (!await approver.ApproveAsync(request))
        {
            journal.Finish(folder, WriteJournal.Cancelled, now());
            throw new GatewayRefusal($"La persona no aprobó la escritura en {position} (Cancelar o sin respuesta en {OsascriptApprover.Seconds} s).{NothingSent} Diario: {folder}");
        }
        try
        {
            await session.Bank.ReplaceManyAsync(slot, [incoming]);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            journal.Finish(folder, WriteJournal.Failed, now(), error: error.Message);
            ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Failed}", error);
            throw new GatewayRefusal($"La escritura en {position} falló: {error.Message}. La copia previa de la posición está en {folder}.");
        }
        byte[] after = await session.Bank.ReadAsync(slot);
        bool verified = PresetValidator.SameContent(expected, new PresetDocument(after));
        string status = verified ? WriteJournal.Applied : WriteJournal.Mismatch;
        journal.Finish(folder, status, now(), after);
        ConnectionLog.Write($"gateway {tool} {position}: {status} «{beforeName}» -> «{expected.Name}» journal {folder}", null);
        if (!verified)
            throw new GatewayRefusal($"Se escribió en {position} pero la lectura posterior no coincide con el preset enviado. Revisa la pedalera; la copia previa está en {folder}.");
        return new { slot, position, before = beforeName, after = expected.Name, verified, journal = folder };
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

    static string RequiredString(JsonElement arguments, string name) =>
        OptionalString(arguments, name) ?? throw new GatewayRefusal($"Falta el argumento «{name}»." + NothingSent);
}
