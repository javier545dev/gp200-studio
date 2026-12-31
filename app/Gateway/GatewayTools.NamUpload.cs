// Our own (odd/tasks/gateway-presets-resources.md S5): upload_nam, the NAM area's upload to one of the 32 NAM slots. Nothing here
// talks to the pedal by itself: the file is checked with the app's own NAM validation (Studio/Device/NamLoader -> A2LiteModel,
// the NAM area's CheckModel) before anything is asked, and the upload is the app's Mx42NamService.Upload (preflight, previous
// record kept in a recovery folder, begin / chunks / commit, full physical readback, no automatic retry). The gateway only adds the
// guarded flow of every resource upload (journal, dialog, pedal released while the human decides, inventory before and after).
// Like upload_snaptone, an upload cannot be undone (the editor has no NAM delete and cannot read a NAM back to restore it), so it
// always asks the dialog, an empty slot included; the gateway never reads the user's file again after the approval.
using System.Text.Json;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string NamTarget = "nam";
    const string NamRule = "de 1 a 16 caracteres: letras ASCII sin tildes, números, espacios, _ o -";
    const string NoUndoNam = "no se puede deshacer: el editor no puede leer ni borrar un NAM de la pedalera (guarda el archivo original)";

    static IEnumerable<ToolDefinition> NamDefinitions() =>
    [
        new("upload_nam", "Sube un modelo NAM (.nam, WaveNet A2 Lite a 48 kHz) a una ranura NAM (1-32) por el cargador de la app (Mx42NamService: comprobaciones previas, copia del registro anterior en la carpeta de recuperación, subida por bloques y relectura física completa). Antes de enviar nada se valida el archivo con la comprobación de la app (se niega, sin escribir, si no es un A2 Lite válido) y solo se leen archivos dentro de tu carpeta personal. Inventario NAM antes y después en el diario; el diálogo de macOS lista «NAM 02: vacía -> «Mi amp»» y avisa si sobrescribe. NO se puede deshacer (la pedalera no permite leer ni borrar un NAM desde el editor): siempre pide el diálogo, también con una ranura vacía y con permiso del modo agente. Necesita firmware Custom con las capacidades NamUpload, NamRecovery y NamNames, y se niega si el preset activo usa esa ranura. Elegir el NAM en un bloque AMP: set_block_resource.",
            Schema(("slot", "integer", "Ranura NAM 1-32 como en inventory.", true),
                ("file", "string", "Ruta absoluta del archivo .nam (dentro de tu carpeta personal).", true),
                ("name", "string", "Nombre en la pedalera: de 1 a 16 caracteres (letras ASCII, números, espacios, _ o -). Por omisión, el nombre del archivo.", false))),
    ];

    /// <summary>The slot name: the argument, or the file's own name when it is a valid NAM name.</summary>
    static string NamName(JsonElement arguments, string full)
    {
        if (arguments.TryGetProperty("name", out var given) && given.ValueKind != JsonValueKind.Null)
        {
            string name = given.ValueKind == JsonValueKind.String ? given.GetString()!.Trim() : "";
            if (!NamLoader.ValidName(name)) throw new GatewayRefusal($"El nombre NAM debe tener {NamRule}." + NothingSent);
            return name;
        }
        string stem = Path.GetFileNameWithoutExtension(full);
        if (!NamLoader.ValidName(stem))
            throw new GatewayRefusal($"El nombre del archivo «{stem}» no sirve como nombre NAM ({NamRule}): indica «name»." + NothingSent);
        return stem;
    }

    static bool NamConfirms(IReadOnlyList<NamSlotName> slots, int number, string name) =>
        slots.FirstOrDefault(s => s.Slot == number) is { Occupied: true } slot && slot.Name.TrimEnd() == name.TrimEnd();

    /// <summary>Upstream refuses an upload over the NAM the active preset uses too, but only after connecting; saying it first keeps the dialog for something that can work.</summary>
    static void RequireNamNotActive(IPedalSession session, int index)
    {
        var active = new PresetDocument(session.Live.Current);
        if (Enumerable.Range(0, PresetDocument.Modules.Length).Any(m => active.GetEffect(m).Code == (0xea0b0000u | (uint)index)))
            throw new GatewayRefusal($"{Nam(index)} está en uso por el preset activo ({BankService.Position(session.ActiveSlot)} «{session.ActiveName}»): elige otro modelo en la pedalera y vuelve a pedirlo." + NothingSent);
    }

    async Task<object> UploadNamAsync(JsonElement arguments, CancellationToken cancel)
    {
        int index = ResourceSlot(arguments, 32);
        int number = index + 1;
        var (full, file) = InputFile(arguments, "file", ".nam", 1, NamLoader.MaxBytes);
        string name = NamName(arguments, full);
        try { NamLoader.Validate(file); }
        catch (InvalidDataException bad)
        {
            throw new GatewayRefusal($"El archivo no es un modelo NAM que la pedalera pueda cargar: {bad.Message} ({full}). Solo se cargan modelos WaveNet A2 Lite a 48 kHz; otros .nam se convierten en SnapTone en la app." + NothingSent);
        }
        IReadOnlyList<NamSlotName>? before = null;
        string recovery = "";
        // The upload reads this private copy of the validated bytes, never the user's file after the approval.
        string copy = PrivateCopy(file, "model.nam");
        try
        {
            return await Locked(() => GuardedActionAsync("upload_nam", WriteJournal.Write, null, full,
                async session =>
                {
                    RequireFirmware(session);
                    if (!session.Catalog.IsMx42) throw new GatewayRefusal("Los NAM necesitan firmware Custom con el catálogo Custom." + NothingSent);
                    if (!session.Detected.Has(FirmwareFlags.NamUpload))
                        throw new GatewayRefusal("Este firmware no ofrece el cargador NAM (capacidad NamUpload): no se puede subir un NAM desde aquí." + NothingSent);
                    if (!session.Detected.Has(FirmwareFlags.NamRecovery))
                        throw new GatewayRefusal("Falta la extensión de recuperación NAM (capacidad NamRecovery): la app tampoco carga NAM sin ella." + NothingSent);
                    RequireNamNotActive(session, index);
                    before = await NamCatalog(session);
                    var current = before.FirstOrDefault(s => s.Slot == number)
                        ?? throw new GatewayRefusal($"{Nam(index)} no está en el inventario NAM de la pedalera." + NothingSent);
                    var lines = new List<string> { $"{Nam(index)}: {(current.Occupied ? $"«{current.Name}»" : "vacía")} -> «{name}»" };
                    if (current.Occupied) lines.Add($"ATENCIÓN: sobrescribe «{current.Name}»; su modelo no se puede leer de la pedalera ni restaurar (guarda el archivo original).");
                    return new ActionPlan(NamTarget, index, $"nam-{number:00}", current.Occupied ? current.Name : "(vacía)", name, lines,
                        new Dictionary<string, byte[]> { [InventoryBefore] = Inventory(before), ["nuevo.nam"] = file },
                        folder => Ask("NAM del agente", $"Un agente quiere subir «{Path.GetFileName(full)}» a {Nam(index)}. La subida no se puede deshacer.", folder),
                        NoUndo: NoUndoNam);
                },
                async session =>
                {
                    // The active preset may have picked this slot on the pedal while the dialog was open.
                    RequireNamNotActive(session, index);
                    return SameCatalog(await NamCatalog(session), before!) ? null : "El inventario NAM";
                },
                async session => recovery = await session.Resources.UploadNamAsync(copy, index, name),
                async session =>
                {
                    IReadOnlyList<NamSlotName> after;
                    try { after = await Confirmed(() => NamCatalog(session), slots => NamConfirms(slots, number, name)); }
                    catch (GatewayRefusal unreadable)
                    {
                        // The upload was sent: the reader's own "No se escribió nada" would be false here.
                        throw new IOException($"se envió la subida a {Nam(index)} pero no se pudo releer el inventario NAM ({unreadable.Message.Replace(NothingSent, "").Trim().TrimEnd('.')})");
                    }
                    var files = new Dictionary<string, byte[]> { [InventoryAfter] = Inventory(after) };
                    if (!NamConfirms(after, number, name))
                    {
                        string read = after.FirstOrDefault(s => s.Slot == number) is { } found ? $"lee «{found.Name}»" : "no tiene esa ranura";
                        return new ActionCheck(false, $"el inventario no confirma «{name}» en {Nam(index)} ({read})", files);
                    }
                    return SameCatalog(after, before!, index) ? new ActionCheck(true, Files: files) : new ActionCheck(false, "otra ranura NAM cambió", files);
                },
                _ => new() { ["slot"] = number, ["name"] = name, ["recovery"] = recovery, ["note"] = "El inventario confirma el nombre y la app leyó el registro completo de vuelta; el modelo solo se puede comprobar tocando." },
                cancel));
        }
        finally { DeletePrivateCopy(copy); }
    }
}
