// Our own (odd/tasks/agent-gateway.md S2-S11): the tools an agent can call. Every call takes the exclusive pedal
// lock (S5) for its whole duration and releases it afterwards; a refusal changes nothing and returns its reason (S6).
// Writes ask the human with the USB session closed (the lock stays held) and re-read the slot before writing.
// There is deliberately no raw MIDI, firmware or FX Lab tool.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gp200.Replica.Songs;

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

    static JsonObject Schema(params (string Name, object Type, string Description, bool Required)[] properties)
    {
        var props = new JsonObject();
        foreach (var p in properties)
            props[p.Name] = p.Type switch
            {
                JsonObject schema => WithDescription(schema, p.Description),
                "slot" => new JsonObject { ["type"] = new JsonArray("integer", "string"), ["description"] = p.Description },
                _ => new JsonObject { ["type"] = (string)p.Type, ["description"] = p.Description },
            };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray([.. properties.Where(p => p.Required).Select(p => (JsonNode)p.Name)]),
            ["additionalProperties"] = false,
        };
    }

    static JsonObject WithDescription(JsonObject schema, string description)
    {
        schema["description"] = description;
        return schema;
    }

    const string SlotHelp = "Posición: \"01-A\" … \"64-D\", o índice 0-255 (0 = 01-A).";
    const string ModuleHelp = "Bloque: PRE, WAH, DST, AMP, NR, CAB, EQ, MOD, DLY, RVB, VOL, el nombre del modelo que tiene, o su índice 0-10.";

    static JsonObject ModuleSchema() => new() { ["type"] = new JsonArray("integer", "string"), ["description"] = ModuleHelp };

    /// <summary>A list of {module, parameter, value} and/or {module, enabled} (S8, S10, S11).</summary>
    static JsonObject ChangesSchema() => new()
    {
        ["type"] = "array",
        ["minItems"] = 1,
        ["items"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["module"] = ModuleSchema(),
                ["parameter"] = new JsonObject { ["type"] = "string", ["description"] = "Nombre del parámetro como en la app (p. ej. Mix)." },
                ["value"] = new JsonObject { ["type"] = new JsonArray("number", "string"), ["description"] = "Valor dentro del rango del catálogo del firmware detectado, o el nombre de la opción en selectores." },
                ["enabled"] = new JsonObject { ["type"] = "boolean", ["description"] = "Encender (true) o apagar (false) el bloque." },
            },
            ["required"] = new JsonArray("module"),
            ["additionalProperties"] = false,
        },
    };

    static JsonObject BlockList() => new() { ["type"] = "array", ["items"] = ModuleSchema() };

    static JsonObject DualSchema() => new()
    {
        ["type"] = new JsonArray("object", "boolean"),
        ["properties"] = new JsonObject { ["pre"] = BlockList(), ["a"] = BlockList(), ["b"] = BlockList(), ["post"] = BlockList() },
        ["additionalProperties"] = false,
    };

    internal static readonly IReadOnlyList<ToolDefinition> Definitions =
    [
        new("pedal_status", "Estado de la GP-200: conectada, firmware detectado (Custom o Stock) y sus capacidades, catálogo en uso y preset activo. Solo lectura.", Schema()),
        new("list_slots", "Nombres de las 256 posiciones de la pedalera (01-A … 64-D). Solo lectura.", Schema()),
        new("read_slot", "Lee un preset de la pedalera: lo guarda como .prst en 'folder' o lo devuelve en base64. Solo lectura.",
            Schema(("slot", "slot", SlotHelp, true), ("folder", "string", "Carpeta donde guardar el .prst (opcional).", false))),
        new("read_preset", "Lee un preset de la pedalera de forma estructurada: nombre, autor, orden de la cadena y enrutado (Dual Chain con sus ramas), y por bloque el modelo (nombre del catálogo del firmware detectado), si está encendido y sus parámetros por nombre con valor y rango u opción; el CAB que usa un IR de usuario y el AMP que usa un NAM o SnapTone indican su ranura y nombre; y, con firmware que ofrece escenas, qué cambia cada escena respecto a BASE. Para las escenas la pedalera carga esa posición un momento y vuelve al preset activo con sus cambios sin guardar (la misma transacción que read_scenes, sin guardar ningún archivo). Solo lectura, no pide aprobación.",
            Schema(("slot", "slot", SlotHelp, true))),
        new("inventory", "Inventario de las ranuras IR (20), SnapTone (10) y NAM (32, solo si el firmware informa los nombres NAM): ocupada, nombre y suma IR. El audio no se puede descargar. Solo lectura.", Schema()),
        new("backup_full", "Respaldo completo como el de la app (256 presets, identidad, ajustes, footswitch, inventario IR/SnapTone y manifiesto) en ~/Documents/GP200 Respaldos/agente/<fecha>. Solo lectura de la pedalera.", Schema()),
        new("write_preset", "Escribe un .prst en una posición. Valida el archivo y los modelos contra el firmware detectado, guarda la posición actual en el diario, pide aprobación a la persona en un diálogo de macOS (Aplicar/Cancelar, 50 s) o usa el permiso del modo agente de la app, y relee para verificar.",
            Schema(("slot", "slot", SlotHelp, true), ("prstPath", "string", "Ruta del archivo .prst a escribir.", true))),
        new("undo_last_write", "Deshace la última escritura aplicada por el agente restaurando la copia del diario: preset (y sus escenas), operación de biblioteca, ritmo guardado, IR subido a una ranura vacía o ajustes; con la misma aprobación y verificación. Las subidas que sobrescriben un IR o un SnapTone no se pueden deshacer (el audio no se puede leer de la pedalera).", Schema()),
        new("edit_preset", "Cambia parámetros (por bloque y nombre, validados contra los rangos del catálogo del firmware detectado) y enciende o apaga bloques del preset leído de la pedalera. Misma escritura protegida que write_preset: diario, diálogo de aprobación con cada cambio (\"DLY Mix 25 -> 30\") y relectura. Conserva las escenas.",
            Schema(("slot", "slot", SlotHelp, true), ("changes", ChangesSchema(), "Cambios: {module, parameter, value} y/o {module, enabled}.", true))),
        new("reorder_chain", "Mueve bloques en la cadena de señal y, en firmware Custom con la capacidad Chain, define Dual Chain (ramas Pre / A / B / Post). Misma escritura protegida que write_preset. Conserva las escenas si el enrutado no cambia.",
            Schema(("slot", "slot", SlotHelp, true), ("order", BlockList(), "Los 11 bloques en el nuevo orden (cadena en serie, o el mismo reparto Pre/A/B/Post si Dual Chain ya está activa).", false),
                ("dual", DualSchema(), "Dual Chain: {pre, a, b, post} con los 11 bloques repartidos, o false para volver a la cadena en serie.", false))),
        new("read_scenes", "Lee el banco de escenas de un preset (BASE y A-H, qué parámetros guarda cada escena y sus valores; en firmware Custom 0.8.5 también el nombre de cada escena) y lo guarda como .gpscene en ~/Documents/GP200 Respaldos/agente/escenas. No guarda nada, pero para leerlo la pedalera carga esa posición un momento y vuelve al preset activo con sus cambios sin guardar (transacción de la app). Necesita firmware Custom con Scenes.",
            Schema(("slot", "slot", SlotHelp, true))),
        new("write_scene", "Cambia una escena (A-H) de un preset: valores de los parámetros que la escena guarda, bloques encendidos o apagados y, en firmware Custom 0.8.5, su nombre en la pedalera (uno de 31 o «letter»). Misma escritura protegida (diario con .gpscene, aprobación, relectura).",
            Schema(("slot", "slot", SlotHelp, true), ("scene", "string", "Letra de la escena: A … H.", true), ("changes", ChangesSchema(), "Cambios: {module, parameter, value} y/o {module, enabled}. Obligatorio salvo que se dé «name».", false),
                ("name", "string", "Nombre de la escena en la pedalera (firmware Custom 0.8.5): uno de los 31 nombres (" + SceneNamesText + ") o «letter» para dejar solo la letra. Sin «changes» solo cambia el nombre.", false))),
        new("create_scenes", "Crea el banco de escenas de un preset que no tiene ninguna, como la primera captura de la app: las escenas A-H (8 en firmware Custom con Scenes Universal) empiezan como copia de BASE, sin cambiar el preset. Después write_scene puede editarlas. Misma escritura protegida (diario con .gpscene, aprobación en el diálogo de macOS, relectura del banco) y undo_last_write quita el banco. Se niega si el preset ya tiene escenas, si el firmware no las ofrece o si no caben en la memoria de escenas (380 bytes). Necesita firmware Custom con Scenes.",
            Schema(("slot", "slot", SlotHelp, true))),
        new("live_set", "Aplica cambios de parámetros al preset activo SIN guardar (para escuchar): no pide aprobación porque nada queda guardado; se pierde al cambiar de preset. live_revert vuelve al estado leído.",
            Schema(("changes", ChangesSchema(), "Cambios: {module, parameter, value} y/o {module, enabled}.", true))),
        new("live_revert", "Devuelve el preset activo al estado leído antes del primer live_set. No guarda nada.", Schema()),
        .. BlockDefinitions(),
        .. NamDefinitions(),
        .. T3Definitions(),
        .. SongDefinitions(),
        .. DrumLibraryDefinitions(),
        .. ConcertDefinitions(),
    ];

    internal async Task<ToolResult> CallAsync(string name, JsonElement arguments, CancellationToken cancel = default)
    {
        if (Definitions.All(d => d.Name != name)) throw new ArgumentException($"Herramienta desconocida: {name}");
        long arrived = Time.GetTimestamp(); // D5: the approval budget counts from the call's arrival
        await one.WaitAsync();
        try
        {
            callStarted = arrived;
            RequireKnownArguments(name, arguments);
            object result = name switch
            {
                "pedal_status" => await StatusAsync(),
                "list_slots" => await WithPedal(name, ListAsync),
                "read_slot" => await ReadSlotAsync(arguments),
                "read_preset" => await ReadPresetAsync(arguments),
                "inventory" => await WithPedal(name, InventoryAsync),
                "backup_full" => await WithPedal(name, BackupAsync),
                "write_preset" => await WritePresetAsync(arguments, cancel),
                "undo_last_write" => await UndoAsync(cancel),
                "edit_preset" => await EditPresetAsync(arguments, cancel),
                "reorder_chain" => await ReorderChainAsync(arguments, cancel),
                "read_scenes" => await ReadScenesAsync(arguments),
                "write_scene" => await WriteSceneAsync(arguments, cancel),
                "create_scenes" => await CreateScenesAsync(arguments, cancel),
                "load_song" => await LoadSongAsync(arguments, cancel),
                "load_setlist" => await LoadSetlistAsync(arguments, cancel),
                "set_block_model" => await SetBlockModelAsync(arguments, cancel),
                "set_block_resource" => await SetBlockResourceAsync(arguments, cancel),
                "upload_nam" => await UploadNamAsync(arguments, cancel),
                "live_set" => await LiveSetAsync(arguments),
                "live_revert" => await LiveRevertAsync(),
                "read_drums" => await ReadDrumsAsync(),
                "build_drum_pattern" => await BuildDrumPatternAsync(arguments),
                "audition_drums" => await AuditionDrumsAsync(arguments),
                "drums_revert" => await DrumsRevertAsync(),
                "save_drum_pattern" => await SaveDrumPatternAsync(arguments, cancel),
                "list_drum_library" => await ListDrumLibraryAsync(arguments),
                "list_concerts" => await ListConcertsAsync(arguments),
                "read_concert" => await ReadConcertAsync(arguments),
                "load_concert" => await LoadConcertAsync(arguments, cancel),
                "rename_preset" => await RenamePresetAsync(arguments, cancel),
                "swap_presets" => await SwapPresetsAsync(arguments, cancel),
                "move_preset" => await MovePresetAsync(arguments, cancel),
                "upload_ir" => await UploadIrAsync(arguments, cancel),
                "upload_snaptone" => await UploadSnapToneAsync(arguments, cancel),
                "read_footswitch" => await ReadFootswitchAsync(),
                "set_footswitch" => await SetFootswitchAsync(arguments, cancel),
                "read_settings" => await ReadSettingsAsync(),
                "set_setting" => await SetSettingAsync(arguments, cancel),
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
        sceneNames = session.Detected.SupportsSceneNames,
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

    /// <summary>Writes <c>name.prst</c> (or another extension), or <c>name-2.prst</c>, <c>name-3.prst</c>… when it exists: never overwrites.</summary>
    static async Task<string> WriteNewFileAsync(string folder, string name, byte[] bytes, string extension = ".prst")
    {
        for (int n = 1; ; n++)
        {
            string path = Path.Combine(folder, n == 1 ? $"{name}{extension}" : $"{name}-{n}{extension}");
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
                s => new { slot = s.Index + 1, occupied = IrOccupied(s), name = s.Name, sum = $"0x{s.Checksum:x8}" }),
            snapTone = Section<SnapToneSlot>(parts.SnapToneCatalog, parts.SnapToneError, SnapToneSlots.Catalog,
                s => new { slot = s.Index + 1, occupied = s.State == 0, name = s.Name }),
            nam = await NamSection(session),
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

    // ---------- writes (S3, S4, S8-S10) ----------

    /// <summary>
    /// What a guarded write sends, decided with the slot just read: the preset to store, the changes for the dialog,
    /// the Scene bank to put back after the plain write (S10, same blocks) or a bank-only write (write_scene).
    /// </summary>
    /// <param name="ExpectNoScenes">The write removes the preset's Scene bank (undo of create_scenes): the readback must find none.</param>
    /// <param name="SceneSeed">
    /// Two-phase song write (roadmap-songs-live L11): the preset is written plainly and verified first; then the bank the pedal reports for the slot
    /// (its identity keys now belong to the NEW models) is read and this builds the bank to import from it (the preset the pedal stored is the second
    /// argument). A bank seeded from the slot's previous bank carries the old preset's identity and the firmware rejects it.
    /// <paramref name="SeedHasNames"/> (0.8.5): the seeded bank will carry Scene names, so the pre-check asks for the persisting step.
    /// </param>
    sealed record WritePlan(byte[] Incoming, IReadOnlyList<string> Lines, SceneBank? Keep = null, SceneBank? SceneOnly = null, bool ExpectNoScenes = false,
        Func<IPedalSession, SceneBank, byte[], SceneBank>? SceneSeed = null, bool SeedHasNames = false);

    static string Apply => $"«{OsascriptApprover.Apply}» escribe en la pedalera; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada.";

    static void RequireFirmware(IPedalSession session) => PresetValidator.RequireMatchingFirmware(session.Detected, session.Catalog);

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
        return await Locked(() => GuardedWriteAsync("write_preset", WriteJournal.Write, slot, full, null,
            session =>
            {
                RequireFirmware(session);
                PresetValidator.RequireModels(document, session.Catalog);
            },
            (session, before, bank) => Plan(incoming, [], before, bank),
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Escritura del agente",
                $"Un agente quiere escribir el preset en la posición {position}: «{before}» -> «{after}».\n\nCopia previa de la posición en:\n{folder}\n\n{Apply}"),
            null, cancel));
    }

    async Task<object> EditPresetAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        var changes = Changes(arguments);
        return await Locked(() => GuardedWriteAsync("edit_preset", WriteJournal.Write, slot, "edit_preset", null, RequireFirmware,
            (session, before, bank) =>
            {
                var document = new PresetDocument(before);
                PresetValidator.RequireModels(document, session.Catalog);
                var lines = ApplyChanges(document, session.Catalog, changes);
                return Plan(document.ToBytes(), lines, before, bank);
            },
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Edición del agente",
                $"Un agente quiere cambiar el preset «{before}» en la posición {position}.\n\nCopia previa de la posición en:\n{folder}\n\n{Apply}"),
            null, cancel));
    }

    async Task<object> ReorderChainAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        bool hasOrder = arguments.TryGetProperty("order", out var orderArgument) && orderArgument.ValueKind != JsonValueKind.Null;
        bool hasDual = arguments.TryGetProperty("dual", out var dual) && dual.ValueKind != JsonValueKind.Null;
        if (!hasOrder && !hasDual) throw new GatewayRefusal("Indica «order» (los 11 bloques en orden) o «dual» (ramas Pre / A / B / Post, o false para quitar Dual Chain)." + NothingSent);
        if (hasOrder && orderArgument.ValueKind != JsonValueKind.Array) throw new GatewayRefusal("«order» debe ser una lista de bloques." + NothingSent);
        if (hasDual && dual.ValueKind is not (JsonValueKind.Object or JsonValueKind.False))
            throw new GatewayRefusal("«dual» debe ser {pre, a, b, post} o false." + NothingSent);
        return await Locked(() => GuardedWriteAsync("reorder_chain", WriteJournal.Write, slot, "reorder_chain", null, RequireFirmware,
            (session, before, bank) =>
            {
                var document = new PresetDocument(before);
                var catalog = session.Catalog;
                PresetValidator.RequireModels(document, catalog);
                byte[]? order = hasOrder ? Order(document, catalog, orderArgument) : null;
                var lines = new List<string>();
                PresetDocument result;
                if (hasDual && dual.ValueKind == JsonValueKind.Object)
                {
                    RequireRouting(session);
                    foreach (var property in dual.EnumerateObject())
                        if (property.Name is not ("pre" or "a" or "b" or "post"))
                            throw new GatewayRefusal($"Rama desconocida «{property.Name}» en «dual»; usa pre, a, b y post." + NothingSent);
                    byte[][] groups = [.. new[] { "pre", "a", "b", "post" }.Select(name => dual.TryGetProperty(name, out var g) && g.ValueKind == JsonValueKind.Array
                        ? g.EnumerateArray().Select(m => (byte)Module(document, catalog, m)).ToArray() : [])];
                    byte[] all = [.. groups.SelectMany(g => g)];
                    RequireEleven(all);
                    if (order is not null && !order.SequenceEqual(all))
                        throw new GatewayRefusal("«order» no coincide con las ramas de «dual» (Pre + A + B + Post); envía solo «dual»." + NothingSent);
                    result = ChainEdits.WithDual(document, groups);
                    lines.Add($"Dual Chain: Pre {Blocks(document, catalog, groups[0])} · A {Blocks(document, catalog, groups[1])} · B {Blocks(document, catalog, groups[2])} · Post {Blocks(document, catalog, groups[3])}");
                }
                else if (hasDual && !ChainEdits.Dual(document))
                {
                    // D1: a serial preset keeps its routing (FX loop Send/Return, loop mode): dual:false only reorders.
                    if (order is null) throw new GatewayRefusal("Dual Chain ya está desactivada en este preset; para mover bloques envía «order»." + NothingSent);
                    result = ChainEdits.WithOrder(document, order);
                }
                else if (hasDual)
                {
                    RequireRouting(session);
                    result = ChainEdits.WithoutDual(document, order ?? document.Chain);
                    lines.Add("Dual Chain: activada -> desactivada (cadena en serie)");
                }
                else result = ChainEdits.WithOrder(document, order!);
                if (!document.Chain.SequenceEqual(result.Chain))
                    lines.Insert(0, $"Cadena: {Blocks(document, catalog, document.Chain)} -> {Blocks(document, catalog, result.Chain)}");
                var routing = RoutingLines(document, result);
                if (routing.Count > 0) RequireRouting(session); // no routing rewrite without the Chain capability
                lines.AddRange(routing);
                if (PresetValidator.SameContent(document, result, catalog))
                    throw new GatewayRefusal("Los cambios no cambian nada: la cadena ya está así." + NothingSent);
                return Plan(result.ToBytes(), lines, before, bank);
            },
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Cadena del agente",
                $"Un agente quiere cambiar el orden de la cadena del preset «{before}» en la posición {position}.\n\nCopia previa de la posición en:\n{folder}\n\n{Apply}"),
            null, cancel));
    }

    /// <summary>
    /// D1/D4: changing the routing (Dual Chain, Send/Return) needs Custom with the Chain capability and the MX42 catalog.
    /// The catalog condition is exactly upstream's Mx42Policy.RequireScenes() (CatalogRuntime.Current.IsMx42), which
    /// PresetDocument.SetCustomRouting calls first; the session catalog is CatalogRuntime.Current on the real pedal.
    /// </summary>
    static void RequireRouting(IPedalSession session)
    {
        if (!session.Catalog.IsMx42 || !session.Detected.Has(FirmwareFlags.Chain))
            throw new GatewayRefusal("Dual Chain necesita firmware Custom con la capacidad Chain y el catálogo Custom (MX42)." + NothingSent);
    }

    /// <summary>Every routing change the dialog must show: Send/Return positions, loop mode, CHAIN branch bounds.</summary>
    static List<string> RoutingLines(PresetDocument before, PresetDocument after)
    {
        var lines = new List<string>();
        byte[] a = before.RoutingRaw, b = after.RoutingRaw;
        if (!a.SequenceEqual(b)) lines.Add($"Send/Return {a[0]}/{a[1]} -> {b[0]}/{b[1]}");
        bool dualChanged = ChainEdits.Dual(before) != ChainEdits.Dual(after);
        if (before.FxLoopMode != after.FxLoopMode && !dualChanged) lines.Add($"Modo de ruta {before.FxLoopMode} -> {after.FxLoopMode}");
        if (!dualChanged && !ChainEdits.Dual(after))
        {
            var (x, y) = (Mx42ChainConfig.GetOrDefault(before), Mx42ChainConfig.GetOrDefault(after));
            if (x.Start != y.Start || x.Split != y.Split || x.End != y.End)
                lines.Add($"Ramas CHAIN (inicio/división/fin) {x.Start}/{x.Split}/{x.End} -> {y.Start}/{y.Split}/{y.End}");
        }
        return lines;
    }

    /// <summary>D3/D7: what differs between two presets, as dialog lines ("DLY Mix 25 -> 20").</summary>
    static List<string> Differences(PresetDocument before, PresetDocument after, Catalog catalog)
    {
        var lines = new List<string>();
        if (before.Name != after.Name) lines.Add($"Nombre «{before.Name}» -> «{after.Name}»");
        if (!before.Chain.SequenceEqual(after.Chain))
            lines.Add($"Cadena: {Blocks(before, catalog, before.Chain)} -> {Blocks(after, catalog, after.Chain)}");
        lines.AddRange(RoutingLines(before, after));
        for (int m = 0; m < PresetDocument.Modules.Length; m++)
        {
            var (x, y) = (before.GetEffect(m), after.GetEffect(m));
            string label = Label(before, catalog, m);
            if (x.Code != y.Code)
            {
                lines.Add($"{label} modelo {catalog.Find(m, x.Code)?.Name ?? x.Code.ToString("x8")} -> {catalog.Find(m, y.Code)?.Name ?? y.Code.ToString("x8")}");
                continue;
            }
            if (x.Enabled != y.Enabled) lines.Add($"{label} {OnOff(x.Enabled)} -> {OnOff(y.Enabled)}");
            var algorithm = catalog.Find(m, x.Code);
            for (int i = 0; i < Math.Min(x.Parameters.Length, y.Parameters.Length); i++)
            {
                if (BitConverter.SingleToInt32Bits(x.Parameters[i]) == BitConverter.SingleToInt32Bits(y.Parameters[i])) continue;
                var info = algorithm?.Parameters.FirstOrDefault(p => p.Slot == i);
                lines.Add(info is null ? $"{label} palabra {i} {Number(x.Parameters[i])} -> {Number(y.Parameters[i])}"
                    : $"{label} {info.Name} {Show(info, x.Parameters[i])} -> {Show(info, y.Parameters[i])}");
            }
        }
        if (lines.Count == 0 && !PresetValidator.SameContent(before, after, catalog)) lines.Add("otros datos del preset (no son parámetros de bloque)");
        return lines;
    }

    static string Blocks(PresetDocument document, Catalog catalog, IEnumerable<byte> modules) =>
        string.Join(" ", modules.Select(m => Label(document, catalog, m)));

    static byte[] Order(PresetDocument document, Catalog catalog, JsonElement order)
    {
        byte[] modules = [.. order.EnumerateArray().Select(m => (byte)Module(document, catalog, m))];
        RequireEleven(modules);
        return modules;
    }

    static void RequireEleven(byte[] modules)
    {
        if (modules.Length != 11 || modules.Distinct().Count() != 11)
            throw new GatewayRefusal($"La cadena necesita los 11 bloques, cada uno una vez (llegaron {modules.Length}): {string.Join(", ", PresetDocument.Modules)}." + NothingSent);
    }

    /// <summary>The 31 Scene names of Custom 0.8.5 as one text (tool help and refusals).</summary>
    static string SceneNamesText => string.Join(", ", SceneNameCatalog.Names);

    /// <summary>Scene names exist only on Custom 0.8.5 (7/8 answered with names); 0.8.4 and an inconclusive detection refuse them before anything is sent.</summary>
    const string NoSceneNames = "Esta pedalera no guarda nombres de escena: hace falta el firmware Custom 0.8.5." + NothingSent;

    /// <summary>
    /// The optional «name» of write_scene: null when absent; otherwise the wire ID of one of the 31 names (exact, case-insensitive) or 0 for «letter»
    /// (the Scene letter alone). Anything else is refused, listing the valid ones.
    /// </summary>
    static byte? SceneNameArgument(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("name", out var node) || node.ValueKind == JsonValueKind.Null) return null;
        string text = node.ValueKind == JsonValueKind.String ? node.GetString() ?? "" : "";
        if (node.ValueKind == JsonValueKind.String && SceneNameCatalog.TryParse(text, out byte id)) return id;
        throw new GatewayRefusal($"«{SongText.Clean(text, 60)}» no es uno de los 31 nombres de escena de la pedalera: {SceneNamesText}; o «{SceneNameCatalog.Letter}» para dejar solo la letra." + NothingSent);
    }

    static string ShowSceneName(byte id) => SceneNameCatalog.NameOf(id) is { } name ? $"«{name}»" : "solo la letra";

    async Task<object> WriteSceneAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        string sceneName = RequiredString(arguments, "scene").Trim().ToUpperInvariant();
        if (sceneName.Length != 1 || sceneName[0] is < 'A' or > 'H')
            throw new GatewayRefusal("«scene» es la letra de la escena: A … H. BASE es el preset: cámbialo con edit_preset." + NothingSent);
        int index = sceneName[0] - 'A';
        byte? nameId = SceneNameArgument(arguments);
        // «changes» is required unless the call only names the Scene.
        var changes = nameId is not null && !arguments.TryGetProperty("changes", out _) ? [] : Changes(arguments);
        return await Locked(() => GuardedWriteAsync("write_scene", WriteJournal.Write, slot, "write_scene", null,
            session =>
            {
                RequireFirmware(session);
                if (nameId is not null && !session.Detected.SupportsSceneNames) throw new GatewayRefusal(NoSceneNames);
            },
            (session, before, bank) =>
            {
                var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes + NothingSent);
                if (bank is not { View.HasScenes: true })
                    throw new GatewayRefusal($"El preset de {BankService.Position(slot)} no tiene escenas; créalas primero en la pedalera o en la app." + NothingSent);
                if (index >= bank.View.Count)
                    throw new GatewayRefusal($"El preset tiene {bank.View.Count} escenas: {SceneLetter(0)} … {SceneLetter(bank.View.Count - 1)}." + NothingSent);
                var document = new PresetDocument(before);
                var catalog = session.Catalog;
                PresetValidator.RequireModels(document, catalog);
                var (values, switches, lines) = PlanScene(bank, index, document, catalog, changes);
                var edited = lines.Count > 0 ? scenes.WithScene(bank, index, values, switches) : bank;
                if (nameId is byte wanted)
                {
                    byte current = bank.View.NameIds is { } ids && index < ids.Length ? ids[index] : (byte)0;
                    if (wanted != current)
                    {
                        edited = scenes.WithName(edited, index, wanted);
                        lines.Add($"Escena {SceneLetter(index)}: nombre {ShowSceneName(current)} -> {ShowSceneName(wanted)}");
                    }
                }
                if (lines.Count == 0) throw new GatewayRefusal(nameId is null ? "Los cambios no cambian nada: la escena ya tiene esos valores." + NothingSent : "Los cambios no cambian nada: la escena ya tiene ese nombre y esos valores." + NothingSent);
                // D3: the Scene import stores the bundle's BASE as the slot; list anything it changes in the stored preset.
                lines.AddRange(Differences(document, new PresetDocument(edited.Stored), catalog).Select(line => "Preset guardado: " + line));
                return new WritePlan(edited.Stored, lines, SceneOnly: edited);
            },
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Escena del agente",
                $"Un agente quiere cambiar la escena {sceneName} del preset «{before}» en la posición {position}.\n\nCopia previa de la posición y de sus escenas en:\n{folder}\n\n{Apply}"),
            null, cancel));
    }

    /// <summary>
    /// What changing one Scene of <paramref name="bank"/> comes to: the owned words to set, the block switches and the "Escena A: DLY Mix 20 -> 30"
    /// lines. write_scene and load_song share it, so a Scene change is validated and mapped the same way (catalog range, ownership of the word).
    /// </summary>
    static (List<(int Module, int Slot, float Value)> Values, List<(int Module, bool Enabled)> Switches, List<string> Lines) PlanScene(
        SceneBank bank, int index, PresetDocument document, Catalog catalog, IReadOnlyList<ChangeRequest> changes)
    {
        var state = bank.View.Scenes[index].Select(b => new SceneBlockState(b.Enabled, (float[])b.Values.Clone())).ToArray();
        var values = new List<(int Module, int Slot, float Value)>();
        var switches = new List<(int Module, bool Enabled)>();
        var lines = new List<string>();
        string scene = $"Escena {SceneLetter(index)}";
        foreach (var change in changes)
        {
            int module = Module(document, catalog, change.Module);
            string label = Label(document, catalog, module);
            if (change.Enabled is true) RequireNotEmpty(catalog, module, document.GetEffect(module), label);
            if (change.Enabled is bool on && on != state[module].Enabled)
            {
                lines.Add($"{scene}: {label} {OnOff(state[module].Enabled)} -> {OnOff(on)}");
                state[module] = state[module] with { Enabled = on };
                switches.Add((module, on));
            }
            if (change.Parameter is not { } name) continue;
            var effect = document.GetEffect(module);
            var algorithm = Known(catalog, module, effect, label);
            var sceneEffect = effect with { Enabled = state[module].Enabled, Parameters = state[module].Values };
            var (info, value) = Parameter(algorithm, sceneEffect, label, name, change.Value!.Value);
            if (!bank.View.Owns(module, info.Slot))
            {
                var owned = algorithm.Parameters.Where(p => bank.View.Owns(module, p.Slot)).Select(p => p.Name).ToList();
                throw new GatewayRefusal($"Las escenas no guardan «{info.Name}» de {label}; " +
                    (owned.Count == 0 ? "no guardan ningún parámetro de ese bloque." : $"guardan: {string.Join(", ", owned)}.") + NothingSent);
            }
            float old = state[module].Values[info.Slot];
            if (BitConverter.SingleToInt32Bits(old) == BitConverter.SingleToInt32Bits(value)) continue;
            state[module].Values[info.Slot] = value;
            values.Add((module, info.Slot, value));
            lines.Add($"{scene}: {label} {info.Name} {Show(info, old)} -> {Show(info, value)}");
        }
        return (values, switches, lines);
    }

    /// <summary>
    /// create_scenes (odd/tasks/gateway-create-scenes.md S2-S5): the first Scene bank of a preset that has none, every Scene a
    /// copy of BASE (the app's first capture). A bank-only write through the Scene import, like write_scene.
    /// </summary>
    async Task<object> CreateScenesAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        int count = 0;
        return await Locked(() => GuardedWriteAsync("create_scenes", WriteJournal.Write, slot, "create_scenes", null,
            session =>
            {
                RequireFirmware(session);
                if (session.Scenes is null || session.Detected.Scenes == 0) throw new GatewayRefusal(NoScenes + NothingSent);
            },
            (session, before, bank) =>
            {
                var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes + NothingSent);
                if (bank is null) throw new GatewayRefusal(NoScenes + NothingSent);
                if (bank.View.HasScenes)
                    throw new GatewayRefusal($"El preset de {BankService.Position(slot)} ya tiene {bank.View.Count} escenas; para cambiarlas usa write_scene." + NothingSent);
                PresetValidator.RequireModels(new PresetDocument(before), session.Catalog);
                var first = scenes.CreateFirst(bank, before, session.Detected.Scenes);
                if (first.Bytes > first.Limit)
                    throw new GatewayRefusal($"Las escenas no caben en la memoria de escenas de la pedalera: se estiman {first.Bytes} bytes y el límite es {first.Limit}." + NothingSent);
                count = first.Bank.View.Count;
                string range = $"{SceneLetter(0)} … {SceneLetter(count - 1)}";
                return new WritePlan(before, [$"Crear {count} escenas ({range}), cada una copia de BASE; el preset no cambia"], SceneOnly: first.Bank);
            },
            (position, before, after, folder) => new ApprovalRequest("GP-200 · Crear escenas del agente",
                $"Un agente quiere crear las {count} escenas (A … {SceneLetter(count - 1)}) del preset «{before}» en la posición {position}, cada una como copia de BASE.\n\nCopia previa de la posición en:\n{folder}\n\n{Apply}"),
            null, cancel));
    }

    async Task<object> UndoAsync(CancellationToken cancel)
    {
        string folder = journal.LastUndoable() ?? throw new GatewayRefusal("No hay escrituras del agente para deshacer." + NothingSent);
        var entry = WriteJournal.Read(folder);
        // D1 (T3): undo is strictly the newest write; one that cannot be undone blocks undo instead of being skipped.
        if (entry.NoUndo is { } why)
            throw new GatewayRefusal($"La última escritura del agente ({entry.Tool ?? entry.Kind} en {entry.Position}, diario {entry.Id}) {why}. " +
                "undo_last_write solo deshace la escritura más reciente, así que no deshace otras más antiguas." + NothingSent);
        if (entry.Target is not null) return await UndoActionAsync(folder, entry, cancel);
        byte[] restore = await File.ReadAllBytesAsync(Path.Combine(folder, WriteJournal.BeforeFile));
        var document = PresetValidator.Decode(restore);
        var written = PresetValidator.Decode(await File.ReadAllBytesAsync(Path.Combine(folder, WriteJournal.NewFile)));
        string scenesFile = Path.Combine(folder, WriteJournal.BeforeScenesFile);
        byte[]? savedScenes = File.Exists(scenesFile) ? await File.ReadAllBytesAsync(scenesFile) : null;
        string writtenScenesFile = Path.Combine(folder, WriteJournal.NewScenesFile);
        byte[]? writtenScenes = File.Exists(writtenScenesFile) ? await File.ReadAllBytesAsync(writtenScenesFile) : null;
        bool removesBank = entry.Tool is "create_scenes" or "load_song" && savedScenes is null && writtenScenes is not null;
        // S8a: a song written with drums put the pedal's pattern and tempo back with it.
        var undoDrums = UndoDrums.Read(folder);
        // S3 (dual-chain-songs): a song written with a live pan put the pedal's previous pan back with it.
        var undoPan = UndoPan.Read(folder, entry.Slot);
        return await Locked(async () =>
        {
            var result = await GuardedWriteAsync("undo_last_write", WriteJournal.Undo, entry.Slot, folder, entry.Id,
                session =>
                {
                    // The journal copy is a file anyone could edit, and the firmware may have changed since: same model
                    // check as write_preset.
                    RequireFirmware(session);
                    PresetValidator.RequireModels(document, session.Catalog);
                    if (savedScenes is not null && session.Scenes is null)
                        throw new GatewayRefusal("La escritura que se deshace guardó las escenas del preset, y la pedalera ya no ofrece el servicio de escenas para restaurarlas." + NothingSent);
                    // S5: undoing create_scenes (or load_song onto a preset without Scenes) removes the bank, and that is verified by reading the bank back.
                    if (removesBank && session.Scenes is null)
                        throw new GatewayRefusal("La escritura que se deshace creó las escenas del preset, y la pedalera ya no ofrece el servicio de escenas para comprobar que se quitan." + NothingSent);
                },
                (session, before, bank) => new WritePlan(restore, [], savedScenes is null ? null : session.Scenes!.Parse(savedScenes), ExpectNoScenes: removesBank),
                (position, before, after, undoFolder) => new ApprovalRequest("GP-200 · Deshacer escritura del agente",
                    $"Deshacer la escritura del agente en la posición {position}: «{before}» -> «{after}».\n\nCopia previa de la posición en:\n{undoFolder}\n\n«{OsascriptApprover.Apply}» restaura; «{OsascriptApprover.Cancel}» o no responder en {OsascriptApprover.Seconds} s no cambia nada."),
                (session, current, currentBank) =>
                {
                    var warnings = new List<string>();
                    if (!PresetValidator.SameContent(written, new PresetDocument(current), session.Catalog))
                        warnings.Add("Atención: la posición cambió después de la escritura del agente; se perderá lo que tiene ahora (queda copiado en el diario).");
                    // D6: the Scenes the agent wrote (or restored) may have been edited on the pedal since.
                    if (writtenScenes is not null && currentBank is not null && session.Scenes is { } scenes && !SameWritten(scenes, writtenScenes, currentBank))
                        warnings.Add("Atención: las escenas del preset cambiaron después de la escritura del agente; se perderán las actuales (quedan copiadas en el diario).");
                    if (undoDrums?.Warning() is { } drumsWarning) warnings.Add(drumsWarning);
                    return warnings.Count == 0 ? null : string.Join("\n", warnings);
                },
                cancel,
                drums: undoDrums is null ? null : undoDrums.PlanAsync,
                pan: undoPan is null ? null : undoPan.Plan);
            journal.MarkUndone(folder);
            var drumsNode = undoDrums?.ResultNode();
            var panNode = undoPan?.ResultNode();
            if (drumsNode is null && panNode is null) return result;
            var node = JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
            if (drumsNode is not null) node["drums"] = drumsNode;
            if (panNode is not null) node["pan"] = panNode;
            return node;
        });
    }

    static bool SameWritten(IPedalScenes scenes, byte[] written, SceneBank current)
    {
        try { return scenes.Same(scenes.Parse(written), current); }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
    }

    /// <summary>
    /// S10: the Scene bank is put back after the write when the preset keeps the same blocks (same model in each of the
    /// eleven blocks and the same routing; the order may change, Scene words are indexed by block).
    /// </summary>
    static WritePlan Plan(byte[] incoming, IReadOnlyList<string> lines, byte[] before, SceneBank? bank) =>
        new(incoming, lines, bank is { View.HasScenes: true } && SameBlocks(new PresetDocument(before), new PresetDocument(incoming)) ? bank : null);

    static bool SameBlocks(PresetDocument a, PresetDocument b)
    {
        if (Enumerable.Range(0, PresetDocument.Modules.Length).Any(m => a.GetEffect(m).Code != b.GetEffect(m).Code)) return false;
        if (a.FxLoopMode != b.FxLoopMode || !a.RoutingRaw.SequenceEqual(b.RoutingRaw)) return false;
        var (x, y) = (Mx42ChainConfig.GetOrDefault(a), Mx42ChainConfig.GetOrDefault(b));
        return x.Start == y.Start && x.Split == y.Split && x.End == y.End;
    }

    /// <summary>Same Scenes A-H: ownership masks, active Scene, block switches and every owned word (D8).</summary>
    static bool SameScenes(SceneBankView expected, SceneBankView actual) =>
        expected.HasScenes == actual.HasScenes && expected.Count == actual.Count && SceneBanks.SameNames(expected.NameIds, actual.NameIds) &&
        expected.Owned.SequenceEqual(actual.Owned) && expected.Active == actual.Active &&
        Enumerable.Range(0, expected.Count).All(s => Enumerable.Range(0, 11).All(m =>
            expected.Scenes[s][m].Enabled == actual.Scenes[s][m].Enabled &&
            Enumerable.Range(0, 15).Where(i => expected.Owns(m, i)).All(i =>
                BitConverter.SingleToInt32Bits(expected.Scenes[s][m].Values[i]) == BitConverter.SingleToInt32Bits(actual.Scenes[s][m].Values[i]))));

    /// <summary>
    /// With the lock held: read the slot and its Scene bank (short session), plan the write and journal it, ask the human
    /// with no USB session open, then reconnect, re-read the slot (and bank) and refuse if it changed meanwhile, write
    /// through the editor's bank path (or the Scene import), read back comparing every record, and put the Scene bank back
    /// when the plan keeps it. Anything short of "Aplicar" (or a call the agent cancelled) writes nothing.
    /// </summary>
    Task<object> GuardedWriteAsync(string tool, string kind, int slot, string source, string? undoOf,
        Action<IPedalSession> check, Func<IPedalSession, byte[], SceneBank?, WritePlan> plan,
        Func<string, string, string, string, ApprovalRequest> ask, Func<IPedalSession, byte[], SceneBank?, string?>? warn, CancellationToken cancel,
        Func<IPedalSession, Task<DrumsStage?>>? drums = null, Func<IPedalSession, PanStage?>? pan = null) =>
        GuardedWriteAsync(tool, kind, slot, source, undoOf, check, (session, before, bank) => Task.FromResult(plan(session, before, bank)), ask, warn, cancel, drums: drums, pan: pan);

    /// <summary>
    /// The same flow for a plan that needs to read something else from the pedal (an IR, SnapTone or NAM inventory) with the same short session;
    /// <paramref name="recheck"/> reads it again after the approval and returns what changed (null when the plan still holds).
    /// </summary>
    async Task<object> GuardedWriteAsync(string tool, string kind, int slot, string source, string? undoOf,
        Action<IPedalSession> check, Func<IPedalSession, byte[], SceneBank?, Task<WritePlan>> plan,
        Func<string, string, string, string, ApprovalRequest> ask, Func<IPedalSession, byte[], SceneBank?, string?>? warn, CancellationToken cancel,
        Func<IPedalSession, Task<string?>>? recheck = null, Func<IPedalSession, Task<DrumsStage?>>? drums = null, Func<IPedalSession, PanStage?>? pan = null)
    {
        string position = BankService.Position(slot);
        byte[] before;
        SceneBank? bank;
        WritePlan writing;
        string? warning;
        bool scenesUnknown;
        DrumsStage? stage = null;
        PanStage? panStage = null;
        await using (var session = await OpenAsync())
        {
            check(session);
            // S8a: the song's drums (or the ones an undo restores): read first so the plan's own warnings can use them; one more line of the dialog.
            if (drums is not null) stage = await drums(session);
            before = await session.Bank.ReadAsync(slot);
            bank = session.Scenes is { } scenes ? await ReadScenes(session, scenes, slot) : null;
            // D2: the firmware keeps Scenes but this session cannot read or restore them.
            scenesUnknown = session.Detected.Scenes > 0 && session.Scenes is null;
            writing = await plan(session, before, bank);
            // S3 (dual-chain-songs): the live pan of a Dual Chain song (or the one an undo restores), decided here from the firmware and the active preset.
            if (pan is not null && (panStage = pan(session)) is not null) writing = writing with { Lines = [.. writing.Lines, panStage.Line()] };
            if (stage is not null) writing = writing with { Lines = [.. writing.Lines, DrumsLine(stage)] };
            warning = warn?.Invoke(session, before, bank);
        }
        var expected = new PresetDocument(writing.Incoming);
        string beforeName = new PresetDocument(before).Name;
        string folder = journal.Begin(kind, slot, before, writing.Incoming, source, now(), undoOf, tool, writing.Lines);
        bool hadScenes = bank is { View.HasScenes: true };
        // The write carries its own Scene bank: imported alone (SceneOnly) or built once the preset is stored (SceneSeed); nothing is put back around it.
        bool banked = writing.SceneOnly is not null || writing.SceneSeed is not null;
        if (hadScenes) File.WriteAllBytes(Path.Combine(folder, WriteJournal.BeforeScenesFile), bank!.File);
        if (writing.SceneOnly is { } sceneOnly) File.WriteAllBytes(Path.Combine(folder, WriteJournal.NewScenesFile), sceneOnly.File);
        if (stage is { Changes: true }) File.WriteAllBytes(Path.Combine(folder, BeforeDrumsFile), DrumsFile(stage.Before));

        var request = ask(position, beforeName, expected.Name, folder);
        var extra = new List<string>();
        if (writing.Lines.Count > 0) extra.Add("Cambios:\n" + string.Join("\n", writing.Lines.Select(line => "• " + line)));
        if (writing.ExpectNoScenes)
            extra.Add("Escenas: el preset vuelve a no tener escenas (se quita el banco que creó el agente" + (hadScenes ? $"; copia en {WriteJournal.BeforeScenesFile})." : ")."));
        else if (writing.Keep is { } keeping && !banked)
            extra.Add($"Escenas: se conservan las {keeping.View.Count} escenas del preset (copia en {WriteJournal.BeforeScenesFile})." +
                (keeping.View.Active is >= 0 and < 8 ? $" Después la pedalera vuelve a BASE (la escena activa era {SceneLetter(keeping.View.Active)})." : ""));
        else if (scenesUnknown && !banked)
            extra.Add("Atención: no se pueden conservar las escenas de este preset (el firmware no ofrece leerlas y restaurarlas); si tiene escenas, se borrarán.");
        else if (hadScenes && !banked)
            extra.Add($"Atención: el preset tiene {bank!.View.Count} escenas y los bloques cambian: las escenas se borrarán (copia en {WriteJournal.BeforeScenesFile}).");
        string message = request.Message;
        if (extra.Count > 0)
        {
            int cut = message.IndexOf("\n\n", StringComparison.Ordinal);
            string block = string.Join("\n\n", extra);
            message = cut < 0 ? message + "\n\n" + block : message[..cut] + "\n\n" + block + message[cut..];
        }
        if (warning is not null) message = warning + "\n\n" + message;
        request = request with { Message = message };

        GatewayRefusal Stop(string status, string text, string? error = null)
        {
            journal.Finish(folder, status, now(), error: error);
            return new GatewayRefusal(text);
        }

        GatewayRefusal AgentCancelled() =>
            Stop(WriteJournal.Cancelled, $"El agente canceló la llamada antes de escribir en {position}.{NothingSent} Diario: {folder}", "cancelada por el agente");

        // T4 D2: scenes that cannot be read are destroyed without a copy, so that write is not undoable.
        bool undoable = !(scenesUnknown && !banked);
        // T4 D3: any warning the human would read in the dialog forces the dialog.
        // A drum change is a global setting no slot grant covers: it always asks the human.
        bool warned = warning is not null || stage is { Changes: true } || (!banked && (scenesUnknown || (hadScenes && writing.Keep is null)));
        var approval = await ApproveAsync(tool, [slot], undoable, warned, folder, request, cancel);
        // A cancel closes the dialog as a "no": report it as the agent's, not as the human's answer.
        if (cancel.IsCancellationRequested) throw AgentCancelled();
        if (approval == Approval.Refused)
            throw Stop(WriteJournal.Cancelled, $"{NotApproved(position)}{NothingSent} Diario: {folder}");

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
                // What the plan was built from besides the slot (an IR / SnapTone / NAM inventory entry) is read again with the same session.
                if (recheck is not null && await recheck(write) is { } stale)
                    throw Stop(WriteJournal.Changed, $"{stale} cambió mientras se pedía la aprobación; vuelve a pedir la escritura.{NothingSent} Diario: {folder}");
                if (hadScenes || writing.Keep is not null || banked)
                {
                    var scenes = write.Scenes ?? throw new GatewayRefusal(NoScenes + NothingSent);
                    // S3: create_scenes assumes the slot has no bank; one captured on the pedal during the dialog would be overwritten with no copy.
                    bool changedScenes = hadScenes
                        ? !scenes.Same(bank!, await ReadScenes(write, scenes, slot))
                        : banked && (await ReadScenes(write, scenes, slot)).View.HasScenes;
                    if (changedScenes)
                        throw Stop(WriteJournal.Changed, $"Las escenas de {position} cambiaron mientras se pedía la aprobación; vuelve a pedir la escritura.{NothingSent} Diario: {folder}");
                }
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
            if (await GrantWithdrawnAsync(approval, tool, [slot], cancel) is { } withdrawn)
                throw Stop(WriteJournal.Cancelled, $"El permiso del modo agente ya no cubre la escritura en {position} ({withdrawn}); vuelve a pedirla.{NothingSent} Diario: {folder}", "permiso retirado: " + withdrawn);
            // S3: the pan the pedal holds is read (and journaled) right before the first send; a failed read only leaves the pan out of this write.
            if (panStage is { Planned: true }) await panStage.PrepareAsync(write, folder);
            // Review R4-001: a bank write that will need the 0.8.5 name-persisting step is checked here, while nothing is sent, so a refused
            // step never leaves preset and bank written with the names lost.
            // A plain preset write (Keep / SceneSeed paths) clears the slot's bank and its names, so those restore against "no names".
            bool mayPersist = writing.SceneOnly is { } onlyBank ? NeedsNamePersist(write, onlyBank, bank)
                : writing.Keep is { } kept ? NeedsNamePersist(write, kept, null)
                : writing.SceneSeed is not null && writing.SeedHasNames && write.Detected.SupportsSceneNames && write.Scenes is not null;
            if (mayPersist)
            {
                try { await write.Scenes!.RequireNamesPersistableAsync(slot); }
                catch (SceneNamePersistence.UnsavedEditsException unsaved)
                {
                    throw Stop(WriteJournal.Cancelled, $"{unsaved.Message}{NothingSent} Diario: {folder}", unsaved.Message);
                }
            }
            journal.MarkWriting(folder);
            // Live edits (S11) on this slot are gone once it is written: nothing left to revert.
            if (liveBaseline is not null && liveSlot == slot) liveBaseline = null;
            try
            {
                if (writing.SceneOnly is { } scenesOnly) await WriteBankAsync(write, slot, scenesOnly, bank);
                else await write.Bank.ReplaceManyAsync(slot, [writing.Incoming]);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Failed}", error);
                throw Stop(WriteJournal.Failed, $"La escritura en {position} falló: {error.Message}. La copia previa de la posición está en {folder}; undo_last_write la restaura.", error.Message);
            }
            async Task<byte[]> ReadBack()
            {
                try { return await write.Bank.ReadAsync(slot); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Unverified}", error);
                    throw Stop(WriteJournal.Unverified, $"Se escribió en {position} pero no se pudo verificar: la lectura posterior falló ({error.Message}). Revisa la pedalera; la copia previa está en {folder} y undo_last_write la restaura.", error.Message);
                }
            }
            GatewayRefusal Mismatch(byte[] after)
            {
                journal.Finish(folder, WriteJournal.Mismatch, now(), after);
                ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Mismatch} journal {folder}", null);
                return new GatewayRefusal($"Se escribió en {position} pero la lectura posterior no coincide con el preset enviado. Revisa la pedalera; la copia previa está en {folder} y undo_last_write la restaura.");
            }
            byte[] after = await ReadBack();
            if (!PresetValidator.SameContent(expected, new PresetDocument(after), write.Catalog)) throw Mismatch(after);

            SceneBank? expectedScenes = writing.SceneOnly;
            if (writing.SceneSeed is { } seed)
            {
                // Phase 2 (L11): the preset is stored and verified, so the pedal's own bank for the slot now carries the new models' identity. Seed the
                // first bank from it exactly like create_scenes, fill the Scenes, import (preset + bank together) and let the readback below verify.
                try
                {
                    var scenes = write.Scenes ?? throw new GatewayRefusal(NoScenes + NothingSent);
                    var fresh = await ReadScenes(write, scenes, slot);
                    expectedScenes = seed(write, fresh, after);
                    File.WriteAllBytes(Path.Combine(folder, WriteJournal.NewScenesFile), expectedScenes.File);
                    await WriteBankAsync(write, slot, expectedScenes, fresh);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    string reason = SceneFailure(error);
                    journal.Finish(folder, WriteJournal.Mismatch, now(), after, "escenas: " + reason);
                    ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Mismatch} preset written, Scenes not", error);
                    throw new GatewayRefusal($"En {position}: preset escrito, escenas no: {reason}. Revisa la pedalera; la copia previa del preset y de sus escenas está en {folder}; undo_last_write restaura el estado anterior.");
                }
                after = await ReadBack();
                if (!PresetValidator.SameContent(expected, new PresetDocument(after), write.Catalog)) throw Mismatch(after);
            }
            if (writing.Keep is { } keep && !banked)
            {
                // The plain write cleared the bank (upstream WritePlain): put it back around what the pedal stored.
                try
                {
                    expectedScenes = write.Scenes!.Rebase(keep, after);
                    File.WriteAllBytes(Path.Combine(folder, WriteJournal.NewScenesFile), expectedScenes.File);
                    await WriteBankAsync(write, slot, expectedScenes, null); // the plain write cleared the names: restore them
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    journal.Finish(folder, WriteJournal.ScenesLost, now(), after, error.Message);
                    ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.ScenesLost}", error);
                    throw new GatewayRefusal($"Se escribió y verificó el preset en {position}, pero no se pudieron restaurar sus {keep.View.Count} escenas: {error.Message}. La copia de las escenas está en {Path.Combine(folder, WriteJournal.BeforeScenesFile)}; undo_last_write restaura el preset y sus escenas.");
                }
                after = await ReadBack();
                if (!PresetValidator.SameContent(expected, new PresetDocument(after), write.Catalog)) throw Mismatch(after);
            }
            if (writing.ExpectNoScenes)
            {
                SceneBank left;
                try { left = await write.Scenes!.ReadAsync(slot); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    journal.Finish(folder, WriteJournal.Unverified, now(), after, error.Message);
                    throw new GatewayRefusal($"Se restauró {position} pero no se pudo comprobar que se quitaron sus escenas ({error.Message}). Revisa la pedalera; la copia previa está en {folder}.");
                }
                if (left.View.HasScenes)
                {
                    journal.Finish(folder, WriteJournal.Mismatch, now(), after);
                    throw new GatewayRefusal($"Se restauró el preset de {position}, pero {position} sigue teniendo {left.View.Count} escenas: no se quitaron. Revisa la pedalera; la copia previa está en {folder}.");
                }
            }
            if (expectedScenes is not null)
            {
                SceneBank stored;
                try { stored = await write.Scenes!.ReadAsync(slot); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    journal.Finish(folder, WriteJournal.Unverified, now(), after, error.Message);
                    throw new GatewayRefusal($"Se escribió en {position} pero no se pudieron releer sus escenas ({error.Message}). Revisa la pedalera; la copia previa está en {folder} y undo_last_write la restaura.");
                }
                File.WriteAllBytes(Path.Combine(folder, WriteJournal.AfterScenesFile), stored.File);
                if (!SameScenes(expectedScenes.View, stored.View))
                {
                    journal.Finish(folder, banked ? WriteJournal.Mismatch : WriteJournal.ScenesLost, now(), after);
                    throw new GatewayRefusal($"Se escribió en {position} pero las escenas leídas después no coinciden con las enviadas. La copia previa está en {folder}; undo_last_write restaura el preset y sus escenas.");
                }
            }
            // S3: the live pan goes after the verified write (preset and Scenes) and before the drums; the pan is live-only, so a pedal that does not
            // confirm it is reported in the result (pan.applied: false + reason) and undo puts the previous pan back, but the stored write stays applied.
            if (panStage is { Planned: true }) await panStage.ApplyAsync(write, folder);
            if (stage is { Changes: true })
            {
                var (problem, drumsFile) = await ApplyDrumsStageAsync(write, stage, folder);
                if (drumsFile is not null) File.WriteAllBytes(Path.Combine(folder, AfterDrumsFile), drumsFile);
                if (problem is not null)
                {
                    journal.Finish(folder, WriteJournal.Mismatch, now(), after, "batería: " + problem);
                    ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Mismatch} drums journal {folder}", null);
                    throw new GatewayRefusal(DrumsMismatchText(position, problem, folder, undoable: true));
                }
            }
            journal.Finish(folder, WriteJournal.Applied, now(), after);
            ConnectionLog.Write($"gateway {tool} {position}: {WriteJournal.Applied} «{beforeName}» -> «{expected.Name}» journal {folder}", null);
            return new
            {
                slot, position, before = beforeName, after = expected.Name, verified = true, changes = writing.Lines,
                scenes = expectedScenes?.View.Count ?? 0, scenesCleared = hadScenes && expectedScenes is null, scenesUnknown,
                activeScene = expectedScenes is { View.Active: >= 0 and < 8 } active ? SceneLetter(active.View.Active) : expectedScenes is null ? null : "BASE",
                journal = folder,
            };
        }
    }

    // ---------- scenes (S10) ----------

    const string NoScenes = "La pedalera no ofrece las escenas completas: hacen falta el firmware Custom con Scenes (snapshot, restore y admisión de presets) y el catálogo Custom.";

    static string SceneLetter(int index) => ((char)('A' + index)).ToString();

    /// <summary>
    /// D5: a Scene bank read is the upstream export transaction: it loads the slot, reads its bank and selects the active
    /// preset again with its unsaved edits. A failure may leave another preset active: say which one to check.
    /// </summary>
    /// <summary>
    /// Writes a Scene bank (upstream import) and, on a firmware that stores Scene names, the step that makes its names permanent (L11/L12):
    /// 7/9 is volatile, so the import leaves the names in RAM and the next transactional read loses them unless the preset is stored with them.
    /// Needed when the bank carries names or replaces one that did (removing a name is a 7/9 too); 0.8.4 and name-less banks send nothing more.
    /// </summary>
    /// <summary>
    /// The bank write needs the 0.8.5 name-persisting step: the firmware stores names and the write CHANGES them. Names already stored and
    /// sent again unchanged are what a reload returns, so a value-only write keeps the baseline behaviour with no extra step (review R4-001).
    /// </summary>
    static bool NeedsNamePersist(IPedalSession session, SceneBank? bank, SceneBank? before) =>
        session.Detected.SupportsSceneNames && session.Scenes is not null && bank is { View.HasScenes: true }
        && !SameNames(bank.View.NameIds, before?.View.NameIds);

    /// <summary>Same Scene names; no name table equals all Scenes showing their letter (id 0).</summary>
    static bool SameNames(byte[]? a, byte[]? b) => (a ?? new byte[8]).SequenceEqual(b ?? new byte[8]);

    /// <summary>
    /// Review R4-001 / L14: whether the persisting step will refuse (unsaved edits on the active preset) is checked by the CALLER, once, before its
    /// first send (GuardedWriteAsync before MarkWriting; load_setlist and the library undo in their recheck after the approval through
    /// <see cref="RequireNamesPersistableUpFrontAsync"/>). Checking again here, slot by slot, would refuse after earlier slots were written and
    /// then claim "No se escribió nada"; a step that still fails here is reported by the caller as a failure after a write.
    /// </summary>
    internal static async Task WriteBankAsync(IPedalSession session, int slot, SceneBank bank, SceneBank? before = null)
    {
        var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes + NothingSent);
        bool persist = NeedsNamePersist(session, bank, before);
        await scenes.WriteAsync(slot, bank);
        if (persist) await scenes.PersistNamesAsync(slot, bank);
    }

    /// <summary>
    /// The one up-front check of a multi-slot operation (nothing sent yet): when any slot's bank write will need the persisting step, refuse with
    /// "No se escribió nada" while the active preset has unsaved edits. The caller journals the refusal as cancelled.
    /// </summary>
    static async Task RequireNamesPersistableUpFrontAsync(IPedalSession session, int slot)
    {
        try { await session.Scenes!.RequireNamesPersistableAsync(slot); }
        catch (SceneNamePersistence.UnsavedEditsException unsaved) { throw new GatewayRefusal(unsaved.Message + NothingSent); }
    }

    static async Task<SceneBank> ReadScenes(IPedalSession session, IPedalScenes scenes, int slot)
    {
        try { return await scenes.ReadAsync(slot); }
        catch (Exception error) when (error is not (GatewayRefusal or OutOfMemoryException))
        {
            string active = BankService.Position(session.ActiveSlot);
            ConnectionLog.Write($"gateway scenes read {BankService.Position(slot)} failed (active {active})", error);
            throw new GatewayRefusal($"No se pudo leer el banco de escenas de {BankService.Position(slot)}: {error.Message}. Leer escenas carga esa posición y vuelve al preset activo; " +
                $"comprueba en la pedalera que el preset activo sigue siendo {active} «{session.ActiveName}» (los cambios sin guardar pueden haberse perdido). No se escribió nada.");
        }
    }

    async Task<object> ReadScenesAsync(JsonElement arguments)
    {
        int slot = Slot(arguments);
        return await WithPedal("read_scenes", async session =>
        {
            var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes + " No se leyó nada.");
            byte[] preset = await session.Bank.ReadAsync(slot);
            var bank = await ReadScenes(session, scenes, slot);
            string position = BankService.Position(slot), folder = Path.Combine(paths.AgentBackups, "escenas");
            Directory.CreateDirectory(folder);
            string file = await WriteNewFileAsync(folder, $"{now():yyyy-MM-dd HH-mm-ss} {position}", bank.File, ".gpscene");
            ConnectionLog.Write($"gateway read_scenes {position}: {file}", null);
            var document = new PresetDocument(preset);
            var catalog = session.Catalog;
            var view = bank.View;
            string Name(int module, int word) => catalog.Find(module, document.GetEffect(module).Code)?.Parameters.FirstOrDefault(p => p.Slot == word)?.Name ?? $"palabra {word}";
            bool names = session.Detected.SupportsSceneNames;
            IEnumerable<object> Blocks(SceneBlockState[] blocks) => Enumerable.Range(0, 11).Select(m => (object)new
            {
                module = Label(document, catalog, m),
                enabled = blocks[m].Enabled,
                values = Enumerable.Range(0, 15).Where(i => view.Owns(m, i)).ToDictionary(i => Name(m, i), i => (double)blocks[m].Values[i]),
            });
            object State(string scene, SceneBlockState[] blocks) => new { scene, blocks = Blocks(blocks) };
            // Custom 0.8.5: each Scene's name on the pedal ("letter" = none, the Scene letter alone), the word write_scene takes back.
            object Named(int index, SceneBlockState[] blocks) => new { scene = SceneLetter(index), name = view.NameOf(index) ?? SceneNameCatalog.Letter, blocks = Blocks(blocks) };
            var states = new List<object>();
            if (view.Base is { } baseState) states.Add(State("BASE", baseState));
            states.AddRange(view.Scenes.Select((s, i) => names ? Named(i, s) : State(SceneLetter(i), s)));
            return (object)new
            {
                slot, position, name = document.Name, scenes = view.Count, sceneNames = names,
                active = view.Active is >= 0 and < 8 ? SceneLetter(view.Active) : "BASE",
                owned = Enumerable.Range(0, 11).Where(m => view.Owned[m] != 0).Select(m => new
                {
                    module = Label(document, catalog, m),
                    parameters = Enumerable.Range(0, 15).Where(i => view.Owns(m, i)).Select(i => Name(m, i)),
                }),
                states, file,
            };
        });
    }

    // ---------- live audition (S11) ----------

    /// <summary>The active preset as read before the first live_set (what live_revert sends back), and its slot.</summary>
    byte[]? liveBaseline;
    int liveSlot;

    async Task<object> LiveSetAsync(JsonElement arguments)
    {
        var changes = Changes(arguments);
        return await WithPedal("live_set", async session =>
        {
            RequireFirmware(session);
            byte[] current = session.Live.Current;
            var document = new PresetDocument(current);
            PresetValidator.RequireModels(document, session.Catalog);
            var lines = ApplyChanges(document, session.Catalog, changes, " No se envió nada.");
            if (liveBaseline is null || liveSlot != session.ActiveSlot)
            {
                liveBaseline = current;
                liveSlot = session.ActiveSlot;
            }
            var readback = new PresetDocument(await session.Live.ApplyAsync(document.ToBytes()));
            var differences = Differences(document, readback, session.Catalog);
            bool verified = differences.Count == 0;
            string position = BankService.Position(session.ActiveSlot);
            ConnectionLog.Write($"gateway live_set {position}: {string.Join("; ", lines)}{(verified ? "" : " · readback differs: " + string.Join("; ", differences))}", null);
            return (object)new
            {
                slot = session.ActiveSlot, position, name = document.Name, changes = lines, verified, differences,
                note = verified ? "Cambios en vivo, sin guardar: se pierden al cambiar de preset. live_revert vuelve al estado leído; edit_preset los guarda."
                    : "La pedalera no muestra todos los cambios enviados (ver differences: enviado -> leído). Nada se guardó; live_revert vuelve al estado leído.",
            };
        });
    }

    async Task<object> LiveRevertAsync()
    {
        if (liveBaseline is null) throw new GatewayRefusal("No hay cambios en vivo para revertir. No se envió nada.");
        return await WithPedal("live_revert", async session =>
        {
            if (session.ActiveSlot != liveSlot)
            {
                string was = BankService.Position(liveSlot);
                liveBaseline = null;
                throw new GatewayRefusal($"El preset activo cambió (ahora {BankService.Position(session.ActiveSlot)}, los cambios en vivo eran en {was}); al cambiar de preset la pedalera ya descartó esos cambios. No se envió nada.");
            }
            byte[] baseline = liveBaseline;
            var expected = new PresetDocument(baseline);
            var differences = Differences(expected, new PresetDocument(await session.Live.ApplyAsync(baseline)), session.Catalog);
            bool verified = differences.Count == 0;
            // An unverified revert keeps the baseline: live_revert can be tried again.
            if (verified) liveBaseline = null;
            string position = BankService.Position(liveSlot);
            ConnectionLog.Write($"gateway live_revert {position}{(verified ? "" : " · readback differs: " + string.Join("; ", differences))}", null);
            return (object)new
            {
                slot = liveSlot, position, name = expected.Name, reverted = verified, verified, differences,
                note = verified ? "El preset activo volvió al estado leído." : "La pedalera no volvió del todo al estado leído (ver differences); vuelve a llamar live_revert.",
            };
        });
    }

    // ---------- parameter changes (S8, S10, S11) ----------

    internal sealed record ChangeRequest(JsonElement Module, string? Parameter, JsonElement? Value, bool? Enabled);

    /// <summary>The shape of «changes» (no pedal needed): each item names a block and a parameter+value and/or enabled.</summary>
    static IReadOnlyList<ChangeRequest> Changes(JsonElement arguments)
    {
        const string Shape = "«changes» debe ser una lista con al menos un cambio: {\"module\": \"DLY\", \"parameter\": \"Mix\", \"value\": 30} y/o {\"module\": \"DLY\", \"enabled\": true}.";
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("changes", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new GatewayRefusal(Shape + NothingSent);
        var result = new List<ChangeRequest>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("module", out var module)) throw new GatewayRefusal(Shape + NothingSent);
            foreach (var property in item.EnumerateObject())
                if (property.Name is not ("module" or "parameter" or "value" or "enabled"))
                    throw new GatewayRefusal($"Campo desconocido «{property.Name}» en un cambio; acepta module, parameter, value, enabled." + NothingSent);
            string? parameter = item.TryGetProperty("parameter", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            JsonElement? value = item.TryGetProperty("value", out var v) ? v.Clone() : null;
            bool? enabled = item.TryGetProperty("enabled", out var e) ? e.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new GatewayRefusal("«enabled» debe ser true o false." + NothingSent),
            } : null;
            if ((parameter is null) != (value is null) || parameter is null && enabled is null) throw new GatewayRefusal(Shape + NothingSent);
            result.Add(new(module.Clone(), parameter, value, enabled));
        }
        return result;
    }

    /// <summary>A block by index 0-10, by its name (PRE … VOL) or by the name of the model it holds now.</summary>
    static int Module(PresetDocument document, Catalog catalog, JsonElement module)
    {
        if (module.ValueKind == JsonValueKind.Number && module.TryGetInt32(out int index) && index is >= 0 and < 11) return index;
        string text = module.ValueKind == JsonValueKind.String ? module.GetString()!.Trim() : module.ToString();
        bool Same(string? name) => name is not null && string.Equals(name.Trim(), text, StringComparison.OrdinalIgnoreCase);
        var found = Enumerable.Range(0, 11).Where(m =>
        {
            var algorithm = catalog.Find(m, document.GetEffect(m).Code);
            return Same(PresetDocument.Modules[m]) || Same(algorithm?.Module) || Same(algorithm?.Name);
        }).ToList();
        if (found.Count == 1) return found[0];
        if (found.Count > 1)
            throw new GatewayRefusal($"«{text}» es ambiguo (bloques {string.Join(", ", found)}); usa el índice 0-10." + NothingSent);
        throw new GatewayRefusal($"Bloque desconocido «{text}»; usa {string.Join(", ", PresetDocument.Modules)}, el nombre del modelo o el índice 0-10." + NothingSent);
    }

    static string Label(PresetDocument document, Catalog catalog, int module) =>
        catalog.Find(module, document.GetEffect(module).Code)?.Module is { Length: > 0 } name ? name : PresetDocument.Modules[module];

    static string OnOff(bool on) => on ? "encendido" : "apagado";

    static string Number(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    static string Show(ParameterInfo info, float value) => info.Menus.FirstOrDefault(m => m.Value == value) is { } menu ? menu.Name : Number(value);

    /// <summary>D9: an empty block (model None) is never switched on.</summary>
    static void RequireNotEmpty(Catalog catalog, int module, Effect effect, string label)
    {
        if (catalog.Find(module, effect.Code) is { IsNone: true })
            throw new GatewayRefusal($"El bloque {label} está vacío (sin modelo): no se puede encender; elige un modelo con write_preset." + NothingSent);
    }

    static AlgorithmInfo Known(Catalog catalog, int module, Effect effect, string label) =>
        catalog.Find(module, effect.Code) is { ParametersKnown: true, IsNone: false } algorithm ? algorithm
            : throw new GatewayRefusal($"No se conocen los parámetros del modelo de {label} en el catálogo de la pedalera." + NothingSent);

    /// <summary>The parameter by name and the value checked against the catalog (range, or the options of a selector).</summary>
    static (ParameterInfo Info, float Value) Parameter(AlgorithmInfo algorithm, Effect effect, string label, string name, JsonElement value)
    {
        var info = algorithm.Parameters.FirstOrDefault(p => string.Equals(p.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new GatewayRefusal($"{label} ({algorithm.Name}) no tiene el parámetro «{name}»; tiene: {string.Join(", ", algorithm.Parameters.Select(p => p.Name))}." + NothingSent);
        float? number = value.ValueKind switch
        {
            JsonValueKind.Number => (float)value.GetDouble(),
            JsonValueKind.String when float.TryParse(value.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed) => parsed,
            _ => null,
        };
        if (info.Menus.Count > 0)
        {
            var menu = value.ValueKind == JsonValueKind.String ? info.Menus.FirstOrDefault(m => string.Equals(m.Name.Trim(), value.GetString()!.Trim(), StringComparison.OrdinalIgnoreCase)) : null;
            menu ??= number is { } n ? info.Menus.FirstOrDefault(m => m.Value == n) : null;
            return menu is not null ? (info, menu.Value)
                : throw new GatewayRefusal($"{label} {info.Name}: valor no válido ({value}); opciones: {string.Join(", ", info.Menus.Select(m => $"{m.Name} ({Number(m.Value)})"))}." + NothingSent);
        }
        var (minimum, maximum) = info.Bounds(effect);
        if (number is not { } v || !float.IsFinite(v) || v < minimum || v > maximum)
            throw new GatewayRefusal($"{label} {info.Name} fuera de rango: {value} (de {Number(minimum)} … {Number(maximum)})." + NothingSent);
        return (info, v);
    }

    /// <summary>Applies the changes to <paramref name="document"/> with the editor's own setters; returns "DLY Mix 25 -> 30" lines.</summary>
    static List<string> ApplyChanges(PresetDocument document, Catalog catalog, IReadOnlyList<ChangeRequest> changes, string nothing = NothingSent)
    {
        var lines = new List<string>();
        try
        {
            foreach (var change in changes)
            {
                int module = Module(document, catalog, change.Module);
                string label = Label(document, catalog, module);
                var effect = document.GetEffect(module);
                if (change.Enabled is true) RequireNotEmpty(catalog, module, effect, label);
                if (change.Enabled is bool on && on != effect.Enabled)
                {
                    document.SetEffect(module, on, effect.Parameters);
                    lines.Add($"{label} {OnOff(effect.Enabled)} -> {OnOff(on)}");
                }
                if (change.Parameter is not { } name) continue;
                effect = document.GetEffect(module);
                var (info, value) = Parameter(Known(catalog, module, effect, label), effect, label, name, change.Value!.Value);
                float old = effect.Parameters[info.Slot];
                if (BitConverter.SingleToInt32Bits(old) == BitConverter.SingleToInt32Bits(value)) continue;
                try { document.SetParameter(module, info.Slot, value, catalog); }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException)
                {
                    throw new GatewayRefusal($"{label} {info.Name}: {error.Message}." + NothingSent);
                }
                lines.Add($"{label} {info.Name} {Show(info, old)} -> {Show(info, value)}");
            }
        }
        catch (GatewayRefusal refusal) when (nothing != NothingSent)
        {
            throw new GatewayRefusal(refusal.Message.Replace(NothingSent, nothing, StringComparison.Ordinal));
        }
        if (lines.Count == 0) throw new GatewayRefusal("Los cambios no cambian nada: el preset ya tiene esos valores." + nothing);
        return lines;
    }

    // ---------- arguments ----------

    static int Slot(JsonElement arguments, string name = "slot")
    {
        if (arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int index) && index is >= 0 and <= 255) return index;
            if (value.ValueKind == JsonValueKind.String && Position().Match(value.GetString()!.Trim()) is { Success: true } m)
            {
                int bank = int.Parse(m.Groups[1].Value);
                if (bank is >= 1 and <= 64) return (bank - 1) * 4 + (char.ToUpperInvariant(m.Groups[2].Value[0]) - 'A');
            }
        }
        throw new GatewayRefusal($"Posición no válida{(name == "slot" ? "" : $" en «{name}»")}: usa \"01-A\" … \"64-D\" o un índice 0-255." + NothingSent);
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
