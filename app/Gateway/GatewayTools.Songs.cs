// Our own (odd/tasks/roadmap-songs-live.md T1, S1): load_song. A song of presets/songs/*.json goes to a slot in ONE guarded write
// with ONE approval: the preset built by the C# port in app/Ai (Studio/Songs: the same rules as tools/build.mjs), its Scene bank
// seeded like create_scenes (every Scene = BASE) and Scenes A-D filled from the spec's structured scenes with the same mapping
// write_scene uses (PlanScene). It travels through the Scene import (preset and bank together), is read back and journaled
// (before preset + before bank), so undo_last_write restores both. Every refusal happens before anything is sent.
// T2, S2: load_setlist writes several songs to consecutive slots through the library's multi-slot guarded flow (BankOperationAsync):
// ONE dialog, every overwritten slot (preset + bank) journaled first, every slot read back, undo restoring all of them.
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    /// <summary>The songs file is read whole: a spec file is a few dozen KB (the-1975.json is 38 KB).</summary>
    const long MaxSongsBytes = 1024 * 1024;

    const string PresetOnlyHint = " Para cargar solo el preset, sin escenas, llama con scenes: false.";
    const string PresetsOnlyHint = " Para cargar solo los presets, sin escenas, llama con scenes: false.";

    static IEnumerable<ToolDefinition> SongDefinitions() =>
    [
        new("load_song", "Carga una canción de un archivo de canciones (presets/songs/*.json) en una posición, en UNA escritura protegida con UNA sola aprobación: " +
            "escribe el preset que genera la especificación (mismas validaciones que tools/build.mjs), crea su banco de escenas (como create_scenes: las escenas A-H empiezan como copia de BASE) " +
            "y rellena las escenas A-D con los cambios estructurados de la canción respecto a BASE (los mismos que write_scene). El diálogo (o el permiso del modo agente, grupo write) lista todo: " +
            "preset, escenas y valores; si la posición no está vacía, siempre se muestra el nombre del preset que se sobrescribe y se pide el diálogo. Relee el preset y el banco para verificar; " +
            "lo hace en dos fases dentro de la misma aprobación (primero escribe y verifica el preset; después crea el banco a partir del que la pedalera informa para ese preset, porque un banco de otro preset es rechazado): " +
            "si las escenas fallan con el preset ya escrito lo dice («preset escrito, escenas no: motivo»). " +
            "El diario guarda el preset y el banco previos y undo_last_write restaura ambos. Se niega, sin enviar nada, si la canción no existe o es ambigua, si la especificación no es válida " +
            "(con el texto exacto del error de build), si la canción no define escenas, si las escenas no caben (380 bytes), si la pedalera no guarda alguno de los parámetros que cambian las escenas " +
            "o si el firmware no ofrece escenas (entonces ofrece cargar solo el preset con scenes: false). " + RoutingToolText + DrumsToolText,
            Schema(("songsFile", "string", "Ruta del archivo de canciones .json (por ejemplo presets/songs/the-1975.json).", true),
                ("song", "string", "La canción: su file (\"01-Chocolate\"), el nombre del preset (\"75 Chocolate\") o el título (\"Chocolate\"), como en la especificación.", true),
                ("slot", "slot", SlotHelp, true),
                ("scenes", "boolean", "true (por defecto): crea el banco y rellena las escenas A-D. false: escribe solo el preset (sin escenas; necesario si el firmware no ofrece escenas).", false),
                ("drums", "boolean", DrumsArgHelp, false))),
        new("load_setlist", "Carga varias canciones de un archivo de canciones (presets/songs/*.json) en posiciones consecutivas (firstSlot, firstSlot + 1, …), una canción por posición y en el orden de la lista, " +
            "en UNA operación protegida de varias posiciones con UNA sola aprobación: cada canción se escribe como load_song (preset generado por la especificación con las mismas validaciones que tools/build.mjs, banco de escenas y escenas A-D). " +
            "El diálogo lista cada posición, la canción que va a ella y el nombre del preset que se sobrescribe; si alguna posición no está vacía, siempre se muestra ese aviso y se pide el diálogo aunque haya permiso del modo agente (grupo write). " +
            "Antes de enviar nada el diario guarda copia completa de cada posición sobrescrita (preset y banco de escenas); cada posición se escribe en dos fases (preset verificado y después su banco, creado a partir del que la pedalera informa para ese preset); después se relee y verifica cada posición, y undo_last_write restaura todas. " +
            "Se niega, sin enviar nada, si alguna canción no existe, es ambigua o no es válida (con el texto exacto del error de build), si la lista está vacía o repite una canción, si el rango pasa de 64-D, " +
            "si una canción no define escenas, si las escenas no caben (380 bytes) o la pedalera no las guarda, o si el firmware no ofrece escenas (entonces ofrece scenes: false). " +
            "Si una posición falla a mitad, se detiene, relee esa posición e informa qué posiciones se escribieron, cuáles no y cuáles quedaron en estado desconocido (la relectura no prueba que no cambiara), el diario queda como verificacion-fallida y undo_last_write restaura todas. " +
            RoutingToolText + DrumsToolText + " En un setlist solo cuenta la batería de la primera canción de la lista (la de la pedalera es una sola).",
            Schema(("songsFile", "string", "Ruta del archivo de canciones .json (por ejemplo presets/songs/the-1975.json).", true),
                ("songs", new JsonObject { ["type"] = "array", ["minItems"] = 1, ["items"] = new JsonObject { ["type"] = "string" } },
                    "Las canciones en el orden del setlist: file (\"01-Chocolate\"), nombre del preset o título, como en load_song. No se puede repetir una canción.", true),
                ("firstSlot", "slot", "Primera posición del setlist: \"01-A\" … \"64-D\", o índice 0-255. Cada canción va a la siguiente posición; la última no puede pasar de 64-D.", true),
                ("scenes", "boolean", "true (por defecto): crea el banco y rellena las escenas A-D de cada canción. false: escribe solo los presets (necesario si el firmware no ofrece escenas).", false),
                ("drums", "boolean", DrumsArgHelp + " Solo se usa la batería de la primera canción.", false))),
    ];

    const string RoutingToolText = "Si la canción define routing (Cadena doble: routing { mode: \"dual\", pre, a, b, post, blend, align, inverted, pan }: los 11 bloques exactamente una vez, las rutas A y B no vacías), " +
        "el preset lleva el orden de la cadena, el modo y los puntos de la cadena doble, y el diálogo lista las dos rutas («Cadena doble: A = AMP, CAB · B = MOD, DLY · mezcla 50»); " +
        "sus escenas solo pueden cambiar mezcla, alineación y fase (routing: { blend, align, inverted }), nunca la topología, y se niegan, sin enviar nada, si el firmware no ofrece Cadena doble. " +
        "El pan de cada ruta (pan: { a, b }) no está en el preset, es solo en vivo: load_song lo aplica DESPUÉS de verificar el preset y solo si el firmware ofrece el pan A/B y la posición escrita es el preset activo de la pedalera " +
        "(antes de enviar nada lee el pan actual y lo guarda en el diario como antes-pan.json; el diálogo dice si se aplicará o por qué no; el resultado lo dice en routing.pan.applied con su reason; undo_last_write restaura el pan de antes si se aplicó, " +
        "y si no puede leerlo igualmente restaura presets y escenas y lo dice). load_setlist NO aplica el pan (routing.pan.applied: false, usa load_song). ";

    const string DrumsToolText = "Si la canción define batería (drums: { pattern, bpm } en la especificación: un patrón de fábrica por nombre o número 1-100 y el tempo, por defecto el bpm de la canción), " +
        "después de verificar el preset deja la pedalera en ese patrón y tempo (los mismos ajustes globales de Batería de la app), con una línea más en el mismo diálogo y diario; " +
        "undo_last_write restaura el patrón y el tempo de antes. Es un ajuste global, no de la posición: cambiarlo siempre abre el diálogo aunque haya un permiso del modo agente. " +
        "No toca el tempo del preset ni el Sync de los delays.";
    const string DrumsArgHelp = "true (por defecto): aplica la batería de la canción si la define. false: no toca la batería de la pedalera.";

    /// <summary>The spec's change of one block as the write_scene-style changes: its on/off state, then each parameter.</summary>
    static IEnumerable<ChangeRequest> SongChanges(SongSceneChange change)
    {
        var module = JsonSerializer.SerializeToElement(change.ModuleIndex);
        if (change.On is bool on) yield return new(module, null, null, on);
        foreach (var parameter in change.Params) yield return new(module, parameter.Name, JsonSerializer.SerializeToElement(parameter.Value), null);
    }

    static string Amount(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The dialog line of a Dual Chain song: the blocks of each path, the blend and, when they are not the defaults, the alignment and phase.</summary>
    static string RoutingLine(SongRouting routing) =>
        $"Cadena doble: A = {string.Join(", ", routing.A)} · B = {string.Join(", ", routing.B)} · mezcla {Amount(routing.Blend)}" +
        (routing.Align != 0 ? $" · alineación {routing.Align}" : "") + (routing.Inverted ? " · fase invertida" : "");

    /// <summary>A setlist never applies a pan: the pedal's live pan belongs to the one active preset, and a setlist writes many slots.</summary>
    const string PanNotInSetlist = "usa load_song para aplicar el pan";

    /// <summary>
    /// The dialog lines of a Dual Chain song: its paths and, for a setlist (<paramref name="setlistPan"/>), the pan with the fact that it is not applied.
    /// load_song lists its pan through the <see cref="PanStage"/> line instead. None for a single chain song.
    /// </summary>
    static IEnumerable<string> RoutingLines(SongRouting? routing, bool setlistPan = false)
    {
        if (routing is null) yield break;
        yield return RoutingLine(routing);
        if (setlistPan && routing.Pan is { } pan) yield return $"Pan en vivo: A {pan.A}, B {pan.B} (no se aplica en un setlist: {PanNotInSetlist})";
    }

    /// <summary>The result's view of a Dual Chain song: its paths and values, and the pan with whether it was applied (load_setlist: never).</summary>
    static JsonObject RoutingNode(SongRouting routing, PanStage? stage = null)
    {
        JsonArray Blocks(IEnumerable<string> names) => new([.. names.Select(n => (JsonNode)n)]);
        var node = new JsonObject
        {
            ["mode"] = "dual", ["pre"] = Blocks(routing.Pre), ["a"] = Blocks(routing.A), ["b"] = Blocks(routing.B), ["post"] = Blocks(routing.Post),
            ["blend"] = routing.Blend, ["align"] = routing.Align, ["inverted"] = routing.Inverted,
        };
        if (routing.Pan is { } pan)
            node["pan"] = stage is null
                ? new JsonObject { ["a"] = pan.A, ["b"] = pan.B, ["applied"] = false, ["reason"] = PanNotInSetlist }
                : stage.Node();
        return node;
    }

    // ---- S3 (odd/tasks/dual-chain-songs.md): the live pan of the two paths ----

    /// <summary>The pan of the two Dual Chain paths, -100..100 each.</summary>
    internal sealed record PanValues(int A, int B);

    /// <summary>
    /// The journal copies of the pan: the pan before (written right before the first send), the readback after, and the marker that the pan was
    /// actually started (written before the first pan send, holding the wanted values), so undo only restores a pan the write moved.
    /// </summary>
    internal const string BeforePanFile = "antes-pan.json", AfterPanFile = "despues-pan.json", SentPanFile = "pan-enviado.json";

    /// <summary>
    /// What a song's pan does to the pedal. Decided at plan time from the firmware and the active preset (<see cref="Reason"/> null = it will be
    /// applied), refined when the write starts (<see cref="Skipped"/>: the previous pan could not be read) and finished after the verified write
    /// (<see cref="Problem"/>: the pedal did not confirm). Never a reason to stop the write: the pan is live-only, the preset is what is stored.
    /// </summary>
    internal sealed class PanStage(PanValues? wanted, string label, string? reason, int slot, string reads = "previo")
    {
        /// <summary>The pan to set; null only for an undo with nothing readable to restore (never planned).</summary>
        public PanValues? Wanted { get; } = wanted;
        public string Label { get; } = label;
        public string? Reason { get; } = reason;
        public int Slot { get; } = slot;
        /// <summary>The pan the pedal held right before the write; null when the preset had none to read (status 4) or it was not read.</summary>
        public PanValues? Before { get; private set; }
        public PanValues? Applied { get; private set; }
        public string? Skipped { get; private set; }
        public string? Problem { get; private set; }

        public bool Planned => Reason is null;
        public bool IsApplied => Planned && Skipped is null && Problem is null && Wanted is not null && Applied == Wanted;
        public string? WhyNot => Reason ?? Skipped ?? Problem;

        /// <summary>The dialog line: what the pan will be and whether it is applied.</summary>
        public string Line() => Wanted is not { } wanted
            ? $"{Label}: no se restaura ({Reason})"
            : $"{Label}: A {wanted.A}, B {wanted.B} " + (Planned
                ? "(se aplica después de verificar el preset; es solo en vivo, no queda en el preset)"
                : $"(no se aplicará: {Reason})");

        /// <summary>Reads the pan the pedal holds right before the first send and journals it; a failed read means the pan is not applied, never the write.</summary>
        public async Task PrepareAsync(IPedalSession session, string folder)
        {
            if (!Planned) return;
            try
            {
                var read = await session.Live.ReadBranchPanAsync();
                if (read is not null && read.Slot != Slot)
                {
                    Skipped = $"el pan que informa la pedalera es de la posición {BankService.Position(read.Slot)}, no de {BankService.Position(Slot)}";
                    return;
                }
                Before = read is null ? null : new PanValues(read.A, read.B);
                File.WriteAllBytes(Path.Combine(folder, BeforePanFile), PanFile(Slot, Before));
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Skipped = $"no se pudo leer el pan {reads}: {SongText.Clean(error.Message, 200).TrimEnd('.')}";
            }
        }

        /// <summary>Sets A then B (each confirmed by the pedal's own reread) after the verified write; marked before the first send so undo knows.</summary>
        public async Task ApplyAsync(IPedalSession session, string folder)
        {
            if (!Planned || Skipped is not null || Wanted is not { } wanted) return;
            try
            {
                // Review R3-001: a failed marker write is a pan problem too, never a reason to stop a verified write (nothing was sent yet).
                File.WriteAllBytes(Path.Combine(folder, SentPanFile), PanFile(Slot, wanted));
                await session.Live.SetBranchPanAsync(Slot, 0, wanted.A);
                var read = await session.Live.SetBranchPanAsync(Slot, 1, wanted.B);
                Applied = new PanValues(read.A, read.B);
                if (Applied != wanted) Problem = $"la pedalera quedó en A {Applied.A}, B {Applied.B}";
                File.WriteAllBytes(Path.Combine(folder, AfterPanFile), PanFile(Slot, Applied));
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Problem = SongText.Clean(error.Message, 200).TrimEnd('.');
            }
        }

        /// <summary>The "pan" part of a result: the wanted values, whether the pedal confirmed them and why not, and the pan that was there before.</summary>
        public JsonObject Node()
        {
            var node = new JsonObject { ["a"] = Wanted?.A, ["b"] = Wanted?.B, ["applied"] = IsApplied };
            if (WhyNot is { } why) node["reason"] = why;
            if (Before is { } before) { node["previousA"] = before.A; node["previousB"] = before.B; }
            return node;
        }
    }

    static byte[] PanFile(int slot, PanValues? pan) =>
        JsonBytes(new { slot, position = BankService.Position(slot), a = pan?.A, b = pan?.B, readable = pan is not null });

    static PanValues? ReadPanFile(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path));
            if (node?["a"]?.GetValue<int>() is not { } a || node["b"]?.GetValue<int>() is not { } b) return null;
            return a is >= -100 and <= 100 && b is >= -100 and <= 100 ? new PanValues(a, b) : null;
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>Why the live pan cannot be applied to <paramref name="slot"/> with this session (null = it can): the capability and the active preset.</summary>
    static string? PanUnavailable(IPedalSession session, int slot) =>
        !session.Detected.Has(FirmwareFlags.BranchPan)
            ? "el firmware de la pedalera no ofrece el pan A/B (BranchPan)"
            : session.ActiveSlot != slot
                ? $"{BankService.Position(slot)} no es el preset activo de la pedalera (el activo es {BankService.Position(session.ActiveSlot)}); el pan A/B es solo en vivo y solo existe para el preset activo: actívalo en la pedalera y vuelve a cargar"
                : null;

    /// <summary>The song's pan as a stage, or null when the song has none.</summary>
    static PanStage? PlanSongPan(IPedalSession session, SongRouting? routing, int slot) =>
        routing?.Pan is { } pan ? new PanStage(new PanValues(pan.A, pan.B), "Pan en vivo", PanUnavailable(session, slot), slot) : null;

    /// <summary>
    /// The pan stage of an undo: put the journaled pan back, but only one the write actually sent (its marker is in the journal). When the pan is not
    /// readable or cannot be set, the presets and scene banks are restored anyway and <see cref="Reason"/> says why, in the dialog and in the result.
    /// </summary>
    sealed class UndoPan(int slot, PanValues? previous)
    {
        public int Slot { get; } = slot;
        public PanValues? Previous { get; } = previous;
                public PanStage? Stage { get; private set; }

        internal static UndoPan? Read(string folder, int slot)
        {
            if (!File.Exists(Path.Combine(folder, SentPanFile)) && !File.Exists(Path.Combine(folder, AfterPanFile))) return null;
            return new UndoPan(slot, ReadPanFile(Path.Combine(folder, BeforePanFile)));
        }

        internal PanStage? Plan(IPedalSession session)
        {
            const string label = "Pan en vivo (se restaura)";
            if (Previous is null)
                return Stage = new PanStage(null, label, "no había pan previo legible (el preset de antes no tenía cadena doble): no hay nada que restaurar", Slot, "actual");
            return Stage = new PanStage(Previous, label, PanUnavailable(session, Slot), Slot, "actual");
        }

        /// <summary>The "pan" part of the undo's result: restored or not, why and the values.</summary>
        internal JsonObject? ResultNode()
        {
            if (Stage is not { } stage) return null;
            var node = new JsonObject { ["restored"] = stage.Planned && stage.IsApplied };
            if (Previous is { } previous) { node["a"] = previous.A; node["b"] = previous.B; node["previousA"] = previous.A; node["previousB"] = previous.B; }
            if (stage.WhyNot is { } why) node["reason"] = why;
            return node;
        }
    }

    /// <summary>A Dual Chain song needs the firmware's Chain capability; without it nothing is sent.</summary>
    static void RequireChain(IPedalSession session, SongEntry song, SongBuild build)
    {
        if (build.Routing is not null && !session.Detected.Has(FirmwareFlags.Chain))
            throw new GatewayRefusal($"La canción «{SongText.Clean(song.File)}» usa Cadena doble (routing) y el firmware de la pedalera no la ofrece." + NothingSent);
    }

    static bool? OptionalBoolean(JsonElement arguments, string name)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new GatewayRefusal($"«{name}» debe ser true o false." + NothingSent),
        };
    }

    /// <summary>
    /// Opens a songs file. Every refusal here (before the lock, before the pedal) ends with "No se escribió nada.": a path the OS rejects, a file
    /// that is not a readable .json spec of a sane size, or content that is not a songs file (review R4-001).
    /// </summary>
    static SongsFile ReadSongsFile(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"Ruta no válida para un archivo de canciones: {SongText.Clean(error.Message, 200).TrimEnd('.')}." + NothingSent);
        }
        if (!string.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase))
            throw new GatewayRefusal($"Solo se aceptan archivos .json: {full}." + NothingSent);
        if (!File.Exists(full)) throw new GatewayRefusal($"No existe el archivo {full}." + NothingSent);
        // Only a regular file of a sane size is opened: a FIFO or device (size 0) would block the read forever.
        long length;
        try { length = new FileInfo(full).Length; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"No se pudo leer {full}: {error.Message.TrimEnd('.')}." + NothingSent);
        }
        if (length is < 1 or > MaxSongsBytes)
            throw new GatewayRefusal($"Tamaño no válido para un archivo de canciones: {full}, {length} bytes (máximo {MaxSongsBytes})." + NothingSent);

        try { return SongsFile.Load(full); }
        catch (SongException error) { throw new GatewayRefusal($"Archivo de canciones no válido: {error.Message.TrimEnd('.')}." + NothingSent); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"No se pudo leer {full}: {error.Message.TrimEnd('.')}." + NothingSent);
        }
    }

    static SongEntry FindSong(SongsFile file, string key)
    {
        var found = file.Find(key);
        if (found.Count == 0)
            throw new GatewayRefusal($"No hay ninguna canción «{key}» en {file.Path}; las canciones son: {string.Join(", ", file.Songs.Select(s => s.File))}." + NothingSent);
        if (found.Count > 1)
            throw new GatewayRefusal($"«{key}» corresponde a varias canciones de {file.Path}: {string.Join(", ", found.Select(s => s.File))}; usa el nombre de archivo de la canción (file)." + NothingSent);
        return found[0];
    }

    static SongBuild BuildSong(SongsFile file, SongEntry entry)
    {
        try { return SongBuilds.Build(file, entry); }
        catch (SongException error) { throw new GatewayRefusal($"Canción no válida: {error.Message}." + NothingSent); }
    }

    /// <summary>Why the Scenes of a song write failed, as a sentence of the report (a refusal's own "No se escribió nada." is false once the preset was written).</summary>
    static string SceneFailure(Exception error) =>
        SongText.Clean(error is GatewayRefusal ? error.Message.Replace(NothingSent, "").Trim().TrimEnd('.') : error.Message, 300).TrimEnd('.');

    /// <summary>The song's title as a dialog may show it (review R1-dialog-untrusted-text); the file name when the spec has no title.</summary>
    static string ShownTitle(SongEntry entry) => SongText.Clean(string.IsNullOrEmpty(entry.Title) ? entry.File : entry.Title);

    /// <summary>The song's Scene bank: seeded like create_scenes from the slot's own bank, then Scenes A-D filled from the spec; its estimated size.</summary>
    sealed record SongScenesPlan(SceneBank Bank, int Count, List<string> Lines, List<string> Filled, int Size, int Limit);

    /// <summary>
    /// A song's bank before the dialog, seeded from <paramref name="old"/> (what the pedal holds in the slot). It is a PREVIEW for the dialog lines, the
    /// size check and the refusals: its identity keys and ownership masks are the old preset's, so the pedal would reject it. What is imported is built
    /// after the preset is stored, from the bank the pedal reports then (<see cref="SeedSongScenes"/>).
    /// </summary>
    static SongScenesPlan PlanSongScenes(IPedalScenes scenes, SceneBank old, SongBuild build, PresetDocument document, Catalog catalog, int sceneCount, bool names = false) =>
        FillSongScenes(scenes, scenes.CreateFresh(old, build.Preset, sceneCount).Bank, build, document, catalog, names);

    /// <summary>
    /// Phase 2 of a song write: <paramref name="fresh"/> is the bank the pedal reports for the slot AFTER the preset was stored (identity of the new models).
    /// The first bank is seeded from it exactly like create_scenes, then scenes A-D are applied like write_scene. A refusal here happens after the preset
    /// was written; the caller reports it as "preset escrito, escenas no".
    /// </summary>
    static SceneBank SeedSongScenes(IPedalSession session, SceneBank fresh, byte[] stored, SongBuild build)
    {
        var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes);
        var first = scenes.CreateFirst(fresh, stored, session.Detected.Scenes);
        var planned = FillSongScenes(scenes, first.Bank, build, new PresetDocument(stored), session.Catalog, session.Detected.SupportsSceneNames);
        if (planned.Size > planned.Limit)
            throw new GatewayRefusal($"Las escenas no caben en la memoria de escenas de la pedalera: se estiman {planned.Size} bytes y el límite es {planned.Limit}.");
        return planned.Bank;
    }

    /// <summary>Each scene of the song through <see cref="PlanScene"/> on <paramref name="first"/> (every Scene a copy of BASE), then the pedal's own size estimate. Refusals carry no slot context.</summary>
    static SongScenesPlan FillSongScenes(IPedalScenes scenes, SceneBank first, SongBuild build, PresetDocument document, Catalog catalog, bool names = false)
    {
        var current = first;
        int count = current.View.Count;
        var lines = new List<string>();
        var filled = new List<string>();
        foreach (var scene in build.Scenes)
        {
            if (scene.Index >= count)
                throw new GatewayRefusal($"Escena {scene.Id}: el preset tendrá {count} escenas: {SceneLetter(0)} … {SceneLetter(count - 1)}." + NothingSent);
            var plan = PlanSceneOf(scene, current, document, catalog);
            lines.Add($"Escena {scene.Id} ({SongText.Clean(scene.Label)})");
            lines.AddRange(plan.Lines);
            if (scene.Routing is { } change && build.Routing is { } routing) PlanSceneRouting(scene, change, routing, current, plan.Values, lines);
            if (plan.Values.Count > 0 || plan.Switches.Count > 0) current = scenes.WithScene(current, scene.Index, plan.Values, plan.Switches);
            if (names) current = NameSongScene(scenes, current, scene, lines);
            filled.Add(scene.Id);
        }
        var (size, limit) = scenes.Size(current);
        return new(current, count, lines, filled, size, limit);
    }

    /// <summary>
    /// Custom 0.8.5 (odd/tasks/firmware-0.8.5.md T2, S3): the song scene's label becomes the Scene's name on the pedal only when its short name
    /// ("Chorus" of "Chorus: MOD on.") is exactly one of the 31 names, ignoring case; otherwise the Scene keeps its letter. Either way a line
    /// tells the human, because the dialog is where they decide.
    /// </summary>
    static SceneBank NameSongScene(IPedalScenes scenes, SceneBank current, SongScene scene, List<string> lines)
    {
        string label = SongText.Clean(scene.Label);
        if (string.IsNullOrWhiteSpace(scene.Label) || scene.Label.Trim().Equals(scene.Id, StringComparison.OrdinalIgnoreCase)) return current; // the spec gives no name
        string shortName = SongText.Clean(SceneToolbar.ShortName(scene.Label));
        if (SceneNameCatalog.ForSpecLabel(scene.Label) is not byte id)
        {
            lines.Add($"Escena {scene.Id}: sin nombre en la pedalera: «{shortName}» no es uno de los 31 nombres; queda la letra");
            return current;
        }
        lines.Add($"Escena {scene.Id}: nombre «{SceneNameCatalog.NameOf(id)}» (la etiqueta «{shortName}» coincide con uno de los 31 nombres)");
        return scenes.WithName(current, scene.Index, id);
    }

    async Task<object> LoadSongAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        string path = RequiredString(arguments, "songsFile");
        string key = RequiredString(arguments, "song").Trim();
        bool withScenes = OptionalBoolean(arguments, "scenes") ?? true;
        bool withDrums = OptionalBoolean(arguments, "drums") ?? true;

        var file = ReadSongsFile(path);
        var entry = FindSong(file, key);
        var build = BuildSong(file, entry);
        if (withScenes && build.Scenes.Count == 0)
            throw new GatewayRefusal($"La canción «{entry.File}» no define escenas; para cargar solo el preset llama con scenes: false." + NothingSent);
        var document = PresetValidator.Decode(build.Preset);
        // S8a: the song's drums, planned with the guarded flow's first session (the state is read there, before anything is sent).
        DrumsStage? drumsStage = null;
        Func<IPedalSession, Task<DrumsStage?>>? drums = withDrums && build.Drums is { } wanted
            ? async session => drumsStage = await PlanDrumsAsync(session, new DrumsState(wanted.Pattern, wanted.Bpm), "Batería")
            : null;

        // S3: the song's live pan, decided with the guarded flow's first session (capability and active preset); read and applied by the flow itself.
        PanStage? panStage = null;
        Func<IPedalSession, PanStage?>? pan = build.Routing?.Pan is not null ? session => panStage = PlanSongPan(session, build.Routing, slot) : null;

        string position = BankService.Position(slot);
        string? overwritten = null;
        int oldScenes = 0, size = 0, limit = 0;
        var filled = new List<string>();
        string title = ShownTitle(entry), artist = SongText.Clean(file.Artist), presetName = SongText.Clean(document.Name);
        var result = await Locked(() => GuardedWriteAsync("load_song", WriteJournal.Write, slot, $"load_song {SongText.Clean(entry.File)}", null,
            session =>
            {
                RequireFirmware(session);
                RequireChain(session, entry, build);
                if (withScenes && (session.Scenes is null || session.Detected.Scenes == 0)) throw new GatewayRefusal(NoScenes + PresetOnlyHint + NothingSent);
            },
            async (session, before, bank) =>
            {
                var catalog = session.Catalog;
                PresetValidator.RequireModels(document, catalog);
                // A non-empty slot is overwritten: its name goes into the dialog, and that always asks the human (a warning).
                overwritten = await session.Bank.IsEmptyAsync(slot) ? null : SongText.Clean(new PresetDocument(before).Name);
                oldScenes = bank is { View.HasScenes: true } ? bank.View.Count : 0;
                if (!withScenes)
                    return Plan(build.Preset, [$"Cargar solo el preset «{presetName}» de la canción «{title}»; sin escenas", .. RoutingLines(build.Routing)], before, bank);

                var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes + PresetOnlyHint + NothingSent);
                if (bank is null) throw new GatewayRefusal(NoScenes + PresetOnlyHint + NothingSent);
                var planned = PlanSongScenes(scenes, bank, build, document, catalog, session.Detected.Scenes, session.Detected.SupportsSceneNames);
                filled.AddRange(planned.Filled);
                (size, limit) = (planned.Size, planned.Limit);
                if (size > limit)
                    throw new GatewayRefusal($"Las escenas no caben en la memoria de escenas de la pedalera: se estiman {size} bytes y el límite es {limit}." + NothingSent);
                var lines = new List<string> { $"Preset «{presetName}» de la canción «{title}»" };
                lines.AddRange(RoutingLines(build.Routing));
                lines.Add($"Crear {planned.Count} escenas ({SceneLetter(0)} … {SceneLetter(planned.Count - 1)}), cada una copia de BASE; después se rellenan las de la canción");
                lines.AddRange(planned.Lines);
                lines.Add($"Memoria de escenas: {size} de {limit} bytes");
                // Two phases in this one approval (L11): the preset is written and verified, then the bank is built from what the pedal reports for the slot.
                return new WritePlan(build.Preset, lines, SceneSeed: (session, fresh, stored) => SeedSongScenes(session, fresh, stored, build),
                    SeedHasNames: session.Detected.SupportsSceneNames && !SameNames(planned.Bank.View.NameIds, null));
            },
            (where, before, after, folder) => new ApprovalRequest("GP-200 · Cargar canción del agente",
                (withScenes
                    ? $"Un agente quiere cargar la canción «{title}» ({artist}) en la posición {where}: preset «{SongText.Clean(after)}» y sus escenas ({string.Join(", ", build.Scenes.Select(s => s.Id))})."
                    : $"Un agente quiere cargar solo el preset de la canción «{title}» ({artist}) en la posición {where}: «{SongText.Clean(before)}» -> «{SongText.Clean(after)}», sin escenas.") +
                $"\n\nCopia previa de la posición y de sus escenas en:\n{folder}\n\n{Apply}"),
            (session, before, bank) => overwritten is null ? null
                : $"Atención: se sobrescribe «{overwritten}» en {position}." +
                  (withScenes && oldScenes > 0 ? $" Sus {oldScenes} escenas se reemplazan (copia en {WriteJournal.BeforeScenesFile})." : ""),
            cancel, drums: drums, pan: pan));

        var node = JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
        if (drumsStage is not null) node["drums"] = DrumsNode(drumsStage);
        if (build.Routing is { } dual) node["routing"] = RoutingNode(dual, panStage);
        node["song"] = entry.File;
        node["songTitle"] = entry.Title;
        node["scenesFilled"] = new JsonArray([.. filled.Select(id => (JsonNode)id)]);
        if (withScenes) node["sceneMemory"] = new JsonObject { ["bytes"] = size, ["limit"] = limit };
        return node;
    }

    /// <summary>
    /// A scene's Dual Chain change (blend, alignment, inverted): the scene owns VOL words 13 (the packed CHAIN word) and 14 (BLEND), so it is two more words
    /// for the scene, set only when they differ from what the scene holds. The topology (Start/Split/End) is the preset's and never changes here.
    /// </summary>
    static void PlanSceneRouting(SongScene scene, SongSceneRouting change, SongRouting routing, SceneBank bank, List<(int Module, int Slot, float Value)> values, List<string> lines)
    {
        const int vol = 10, chainWord = 13, blendWord = 14;
        float[] state = bank.View.Scenes[scene.Index][vol].Values;
        Mx42ChainConfig held;
        try { held = Mx42ChainConfig.Decode(BitConverter.SingleToUInt32Bits(state[chainWord]), state[blendWord]); }
        catch (InvalidDataException) { held = new(routing.Start, routing.Split, routing.End, routing.Align, routing.Inverted, (float)routing.Blend); }
        var wanted = held with { Blend = change.Blend is { } blend ? (float)blend : held.Blend, Align = change.Align ?? held.Align, Inverted = change.Inverted ?? held.Inverted };
        string label = $"Escena {scene.Id}: cadena doble";
        var changes = new List<string>();
        if (wanted.Blend != held.Blend) changes.Add($"{label} mezcla {Amount(held.Blend)} -> {Amount(wanted.Blend)}");
        if (wanted.Align != held.Align) changes.Add($"{label} alineación {held.Align} -> {wanted.Align}");
        if (wanted.Inverted != held.Inverted) changes.Add($"{label} fase invertida {(held.Inverted ? "sí" : "no")} -> {(wanted.Inverted ? "sí" : "no")}");
        if (changes.Count == 0) return;
        if (!bank.View.Owns(vol, chainWord) || !bank.View.Owns(vol, blendWord))
            throw new GatewayRefusal($"Escena {scene.Id}: las escenas de la pedalera no guardan la mezcla ni la alineación de la cadena doble." + NothingSent);
        if (wanted.Blend != held.Blend) values.Add((vol, blendWord, wanted.Blend));
        if (wanted.Align != held.Align || wanted.Inverted != held.Inverted) values.Add((vol, chainWord, BitConverter.UInt32BitsToSingle(wanted.Pack())));
        lines.AddRange(changes);
    }

    /// <summary>One scene of the song as <see cref="PlanScene"/> plans it; a refusal says which scene asked for it.</summary>
    static (List<(int Module, int Slot, float Value)> Values, List<(int Module, bool Enabled)> Switches, List<string> Lines) PlanSceneOf(
        SongScene scene, SceneBank bank, PresetDocument document, Catalog catalog)
    {
        try { return PlanScene(bank, scene.Index, document, catalog, [.. scene.Changes.SelectMany(SongChanges)]); }
        catch (GatewayRefusal refusal) { throw new GatewayRefusal($"Escena {scene.Id}: {refusal.Message}"); }
    }

    // ---------- load_setlist (T2, S2) ----------

    /// <summary>
    /// A slot whose write threw: reread it (preset, and its Scene bank when the session reads Scenes) and compare with what it held before the run.
    /// Null when that proves it unchanged; otherwise why its state is unknown: the reread differs, or the reread itself failed.
    /// </summary>
    static async Task<string?> UnknownStateAsync(IPedalSession session, int slot, BankState? before)
    {
        if (before is null || !before.Presets.TryGetValue(slot, out var preset)) return "no se pudo comparar con el estado anterior";
        try
        {
            byte[] now = await session.Bank.ReadAsync(slot);
            if (!PresetValidator.SameContent(new PresetDocument(preset), new PresetDocument(now), session.Catalog)) return "la relectura difiere del estado anterior";
            if (session.Scenes is { } scenes)
            {
                var bank = await scenes.ReadAsync(slot);
                bool had = before.Scenes.TryGetValue(slot, out var old);
                if (had != bank.View.HasScenes || had && !scenes.Same(old!, bank)) return "la relectura difiere del estado anterior";
            }
            return null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return $"no se pudo releer: {SongText.Clean(error.Message, 120).TrimEnd('.')}";
        }
    }

    /// <summary>The "songs" list: one non-blank text per song, at least one.</summary>
    static List<string> SetlistKeys(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("songs", out var songs) || songs.ValueKind == JsonValueKind.Null)
            throw new GatewayRefusal("Falta el argumento «songs»." + NothingSent);
        if (songs.ValueKind != JsonValueKind.Array) throw new GatewayRefusal("«songs» debe ser una lista de canciones." + NothingSent);
        var keys = new List<string>();
        foreach (var item in songs.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
                throw new GatewayRefusal($"«songs» debe tener solo nombres de canción (texto); el elemento {keys.Count + 1} no lo es." + NothingSent);
            keys.Add(item.GetString()!.Trim());
        }
        if (keys.Count == 0) throw new GatewayRefusal("«songs» necesita al menos una canción." + NothingSent);
        return keys;
    }

    async Task<object> LoadSetlistAsync(JsonElement arguments, CancellationToken cancel)
    {
        string path = RequiredString(arguments, "songsFile");
        var keys = SetlistKeys(arguments);
        int first = Slot(arguments, "firstSlot");
        bool withScenes = OptionalBoolean(arguments, "scenes") ?? true;
        bool withDrums = OptionalBoolean(arguments, "drums") ?? true;
        if (first + keys.Count > 256)
            throw new GatewayRefusal($"No caben {keys.Count} canciones desde {BankService.Position(first)}: el setlist llegaría más allá de 64-D (desde esa posición caben {256 - first})." + NothingSent);

        // Everything that can be decided from the file alone is decided here: any bad song refuses the whole setlist before the pedal is opened.
        var file = ReadSongsFile(path);
        var entries = new List<SongEntry>();
        var builds = new List<SongBuild>();
        foreach (string key in keys)
        {
            var entry = FindSong(file, key);
            int earlier = entries.FindIndex(e => e.File == entry.File);
            if (earlier >= 0)
                throw new GatewayRefusal($"«{key}» repite la canción «{entry.File}» (ya es la número {earlier + 1} de la lista); cada canción se escribe una sola vez." + NothingSent);
            var build = BuildSong(file, entry);
            if (withScenes && build.Scenes.Count == 0)
                throw new GatewayRefusal($"La canción «{entry.File}» no define escenas; para cargar solo los presets llama con scenes: false." + NothingSent);
            entries.Add(entry);
            builds.Add(build);
        }

        int[] slots = [.. Enumerable.Range(first, entries.Count)];
        string range = slots.Length == 1 ? BankService.Position(first) : $"{BankService.Position(first)}..{BankService.Position(slots[^1])}";
        string artist = SongText.Clean(file.Artist);
        string count = $"{entries.Count} {(entries.Count == 1 ? "canción" : "canciones")}";
        string what = withScenes
            ? $"Un agente quiere cargar un setlist de {count} ({artist}) en {range}, cada una con sus escenas."
            : $"Un agente quiere cargar un setlist de {count} ({artist}) en {range}: solo los presets, sin escenas.";
        var items = entries.Select((entry, i) => new SongRunItem(file, entry, builds[i], slots[i])).ToList();
        return await WriteSongRunAsync("load_setlist", "Cargar setlist del agente", what,
            $"load_setlist {SongText.Clean(string.Join(" ", entries.Select(e => e.File)), 200)}", items, withScenes, withDrums, cancel);
    }

    /// <summary>One entry of a multi-slot run, in list order: a song (built from a songs file) or, for a concert, a preset of the pedal (<see cref="PedalRunItem"/>).</summary>
    abstract record RunItem(int Slot);

    /// <summary>One song of a multi-slot run: the songs file it comes from, the song, its build and the slot it goes to.</summary>
    sealed record SongRunItem(SongsFile File, SongEntry Entry, SongBuild Build, int Slot) : RunItem(Slot);

    /// <summary>
    /// The guarded multi-slot song write shared by load_setlist (consecutive slots) and load_concert (an explicit slot per entry): ONE dialog listing every
    /// slot, song and overwritten name, every overwritten slot journaled first (preset and bank), every slot written in two phases and read back, a run that
    /// fails stopped with its written/unwritten report, and undo_last_write restoring all of it. <paramref name="what"/> is the dialog's first sentence.
    /// A concert may also carry <see cref="PedalRunItem"/> entries (odd/tasks/concert-mode.md T7/S7): a preset of the pedal is copied, with its Scene bank, to
    /// the entry's slot in list order, inside this same run; one used in place is only read and is never a slot of the write.
    /// </summary>
    async Task<object> WriteSongRunAsync(string tool, string title, string what, string source, IReadOnlyList<RunItem> items, bool withScenes, bool withDrums, CancellationToken cancel)
    {
        // An entry used in place is only read: it is not a slot of the write (no journal copy, no readback, no grant).
        var run = items.Where(i => i is not PedalRunItem { InPlace: true }).ToList();
        var songItems = items.OfType<SongRunItem>().ToList();
        var documents = run.Select(i => i is SongRunItem song ? PresetValidator.Decode(song.Build.Preset) : null).ToList();
        int[] slots = [.. run.Select(i => i.Slot)];
        string Pos(int slot) => BankService.Position(slot);
        // Concert S7: the pedal presets (and banks) the entries copy, read before the first write; a later entry that overwrites a source cannot change them.
        var sources = new Dictionary<int, PedalSource>();
        byte[] PresetOf(RunItem item) => item is SongRunItem song ? song.Build.Preset : sources[((PedalRunItem)item).Source].Preset;
        var empty = new HashSet<int>();
        var expected = new Dictionary<int, SlotExpectation>();
        var summary = new List<JsonObject>();
        var written = new List<int>();
        string? stopped = null;
        // S8a: the pedal has ONE drum state, so a setlist leaves it on the first song's drums; later songs' drums are named in the dialog and ignored.
        DrumsStage? drumsStage = null;
        Func<IPedalSession, Task<DrumsStage?>>? drums = withDrums && songItems.Count > 0 && songItems[0].Build.Drums is { } wantedDrums
            ? async session => drumsStage = await PlanDrumsAsync(session, new DrumsState(wantedDrums.Pattern, wantedDrums.Bpm),
                $"Batería de «{ShownTitle(songItems[0].Entry)}» (primera canción)")
            : null;
        var ignoredDrums = withDrums ? songItems.Skip(1).Where(s => s.Build.Drums is not null).Select(s => ShownTitle(s.Entry)).ToList() : [];
        // L5 follow-up (review-3f3649333e3812d7): what the pedal held before, to prove a slot whose write threw is unchanged.
        BankState? beforeState = null;
        // L14: the first slot whose bank will carry Scene names (its plain write cleared the old ones, so it is checked against "no names"):
        // that slot's bank write needs the persisting step, which is asked for once, before the first send.
        int? persistsFrom = null;

        Task RequireScenes(IPedalSession session)
        {
            foreach (var song in songItems) RequireChain(session, song.Entry, song.Build);
            if (withScenes && (session.Scenes is null || session.Detected.Scenes == 0)) throw new GatewayRefusal(NoScenes + PresetsOnlyHint + NothingSent);
            return Task.CompletedTask;
        }

        var result = await Locked(() => BankOperationAsync(tool, WriteJournal.Write, null, slots,
            (session, state) =>
            {
                var catalog = session.Catalog;
                beforeState = state;
                var lines = new List<string>();
                expected.Clear();
                summary.Clear();
                persistsFrom = null;
                CheckPedalSources(session, items, sources, withScenes);
                int at = 0; // the position in `run` (the written entries)
                foreach (var candidate in items)
                {
                    if (candidate is PedalRunItem { InPlace: true } stay)
                    {
                        string stayName = SongText.Clean(new PresetDocument(sources[stay.Source].Preset).Name);
                        lines.Add($"{Pos(stay.Slot)} «{stayName}» se usa en su sitio (no se escribe)");
                        summary.Add(PedalItemNode(stay, stayName, null));
                        continue;
                    }
                    int i = at++;
                    int slot = slots[i];
                    string old = empty.Contains(slot) ? "(vacía)" : $"«{SongText.Clean(Name(state.Presets[slot]))}»";
                    if (candidate is PedalRunItem copy)
                    {
                        var from = sources[copy.Source];
                        var fromDocument = new PresetDocument(from.Preset);
                        string fromName = SongText.Clean(fromDocument.Name);
                        var node = PedalItemNode(copy, fromName, Name(state.Presets[slot]));
                        lines.Add(empty.Contains(slot) ? $"{Pos(copy.Source)} «{fromName}» -> {Pos(slot)} (vacía)" : $"{Pos(copy.Source)} «{fromName}» -> {Pos(slot)} (reemplaza {old})");
                        bool carries = withScenes && from.Bank is { View.HasScenes: true };
                        if (!withScenes) lines.Add($"{Pos(slot)}: solo el preset, sin escenas");
                        else if (!carries) lines.Add($"{Pos(slot)}: el preset de origen no tiene escenas; queda sin escenas");
                        else
                        {
                            var view = from.Bank!.View;
                            bool named = session.Detected.SupportsSceneNames && !SameNames(view.NameIds, null);
                            lines.Add($"{Pos(slot)}: con sus {view.Count} escenas ({SceneLetter(0)} … {SceneLetter(view.Count - 1)}){(named ? " y sus nombres" : "")}");
                            if (named) persistsFrom ??= slot;
                            foreach (int scene in Enumerable.Range(0, view.Count)) node["scenesCopied"]!.AsArray().Add(SceneLetter(scene));
                        }
                        expected[slot] = new SlotExpectation(from.Preset, carries ? from.Bank : null);
                        summary.Add(node);
                        continue;
                    }
                    var song = (SongRunItem)candidate;
                    var (entry, build, document) = (song.Entry, song.Build, documents[i]!);
                    string shown = ShownTitle(entry), name = SongText.Clean(document.Name);
                    var item = new JsonObject
                    {
                        ["kind"] = "song", ["song"] = entry.File, ["songTitle"] = entry.Title, ["slot"] = slot, ["position"] = Pos(slot),
                        ["before"] = Name(state.Presets[slot]), ["after"] = document.Name,
                        ["scenesFilled"] = new JsonArray(),
                    };
                    if (build.Routing is { } dual) item["routing"] = RoutingNode(dual);
                    if (!withScenes)
                    {
                        PresetValidator.RequireModels(document, catalog);
                        expected[slot] = new SlotExpectation(build.Preset, null);
                        lines.Add($"{Pos(slot)}: {old} -> «{name}» ({shown})");
                        lines.AddRange(RoutingLines(build.Routing, setlistPan: true).Select(line => $"{Pos(slot)}: {line}"));
                        summary.Add(item);
                        continue;
                    }
                    SongScenesPlan planned;
                    try
                    {
                        PresetValidator.RequireModels(document, catalog);
                        planned = PlanSongScenes(session.Scenes!, state.Read![slot], build, document, catalog, session.Detected.Scenes, session.Detected.SupportsSceneNames);
                    }
                    catch (GatewayRefusal refusal) { throw new GatewayRefusal($"«{entry.File}» ({Pos(slot)}): {refusal.Message}"); }
                    if (planned.Size > planned.Limit)
                        throw new GatewayRefusal($"Las escenas de «{entry.File}» ({Pos(slot)}) no caben en la memoria de escenas de la pedalera: se estiman {planned.Size} bytes y el límite es {planned.Limit}." + NothingSent);
                    expected[slot] = new SlotExpectation(planned.Bank.Stored, planned.Bank);
                    if (session.Detected.SupportsSceneNames && !SameNames(planned.Bank.View.NameIds, null)) persistsFrom ??= slot;
                    lines.Add($"{Pos(slot)}: {old} -> «{name}» ({shown}; escenas {string.Join(", ", planned.Filled)})");
                    lines.AddRange(RoutingLines(build.Routing, setlistPan: true).Select(line => $"{Pos(slot)}: {line}"));
                    foreach (string id in planned.Filled) item["scenesFilled"]!.AsArray().Add(id);
                    item["sceneMemory"] = new JsonObject { ["bytes"] = planned.Size, ["limit"] = planned.Limit };
                    summary.Add(item);
                }
                if (ignoredDrums.Count > 0)
                    lines.Add($"{(ignoredDrums.Count == 1 ? "La batería" : "Las baterías")} de {string.Join(" y ", ignoredDrums.Select(t => $"«{t}»"))} no se {(ignoredDrums.Count == 1 ? "aplica" : "aplican")}: " +
                        $"la pedalera tiene una sola batería y {tool} solo usa la de la primera canción.");
                return (lines, expected, what);
            },
            async session =>
            {
                written.Clear();
                stopped = null;
                for (int i = 0; i < slots.Length; i++)
                {
                    int slot = slots[i];
                    var entry = run[i];
                    byte[] preset = PresetOf(entry);
                    var document = documents[i] ?? new PresetDocument(preset);
                    // A song always has its scenes; a copied preset only when its source had a bank (the plain write of a copy without one leaves none).
                    var copyBank = entry is PedalRunItem pedal ? sources[pedal.Source].Bank : null;
                    bool carries = withScenes && (entry is SongRunItem || copyBank is { View.HasScenes: true });
                    bool presetStored = false;
                    try
                    {
                        // Two phases per slot (L11): the plain preset write is verified first; the bank is then built from what the pedal reports for
                        // the slot, so its identity keys belong to the new preset (a bank seeded from the slot's previous one is rejected by the firmware).
                        // A copy builds its bank from the FRESH bank of the target, exactly like a song (the snapshot carries the target's slot, identity keys and
                        // masks; a bank rebased from the source keeps the SOURCE's slot and the firmware refuses it: "Scene identity/order does not match the
                        // native preset."), then puts every Scene of the source on it: switches of all blocks, values of the words the bank owns, names.
                        await session.Bank.ReplaceManyAsync(slot, [preset]);
                        if (carries)
                        {
                            byte[] stored = await session.Bank.ReadAsync(slot);
                            if (!PresetValidator.SameContent(document, new PresetDocument(stored), session.Catalog))
                                throw new InvalidOperationException("la lectura posterior del preset no coincide con el enviado");
                            presetStored = true;
                            var scenes = session.Scenes!;
                            var fresh = await ReadScenes(session, scenes, slot);
                            var bank = entry is SongRunItem song ? SeedSongScenes(session, fresh, stored, song.Build) : RebuildScenes(session, copyBank!, fresh, stored, NoChangedBlock);
                            await WriteBankAsync(session, slot, bank, fresh);
                            expected[slot] = new SlotExpectation(bank.Stored, bank);
                        }
                    }
                    catch (Exception error) when (error is not OutOfMemoryException && presetStored)
                    {
                        // The preset is on the pedal and verified; only its Scenes failed. Undo restores every slot of the run.
                        ConnectionLog.Write($"gateway {tool} {Pos(slot)}: {WriteJournal.Mismatch} preset written, Scenes not", error);
                        var untouched = slots[(i + 1)..];
                        stopped = $"se detuvo en {Pos(slot)}: preset escrito, escenas no: {SceneFailure(error)}; escritas: " +
                            (written.Count == 0 ? "ninguna" : string.Join(", ", written.Select(Pos))) + "; sin escribir: " +
                            (untouched.Length == 0 ? "ninguna" : string.Join(", ", untouched.Select(Pos))) + $"; preset escrito sin escenas: {Pos(slot)}";
                        // Its preset is still checked by the readback (without Scenes); the later slots were never written.
                        expected[slot] = new SlotExpectation(preset, null);
                        foreach (int rest in untouched) expected.Remove(rest);
                        return;
                    }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        ConnectionLog.Write($"gateway {tool} {Pos(slot)}: {WriteJournal.Failed}", error);
                        // L5 (review R3-001/R4): a write that threw may still have reached the pedal, so the slot is reread, best effort, and is
                        // "sin escribir" only when that reread proves it unchanged; otherwise (changed, or the reread failed too) its state is unknown.
                        string? unknown = await UnknownStateAsync(session, slot, beforeState);
                        var untouched = slots[(i + 1)..];
                        var unwritten = unknown is null ? slots[i..] : untouched;
                        stopped = $"se detuvo en {Pos(slot)}: {SongText.Clean(error.Message, 200)}; escritas: " +
                            (written.Count == 0 ? "ninguna" : string.Join(", ", written.Select(Pos))) + "; sin escribir: " +
                            (unwritten.Length == 0 ? "ninguna" : string.Join(", ", unwritten.Select(Pos))) +
                            (unknown is null ? "" : $"; estado desconocido: {Pos(slot)} ({unknown})");
                        // The readback compares only what was written; the rest is reported by `stopped`, and undo restores every slot.
                        foreach (int rest in slots[i..]) expected.Remove(rest);
                        return;
                    }
                    written.Add(slot);
                }
            }, cancel,
            before: async session =>
            {
                empty.Clear();
                foreach (int slot in slots)
                    if (await session.Bank.IsEmptyAsync(slot)) empty.Add(slot);
                // Every source is read here, before the first write: a later entry that overwrites one cannot change what an earlier entry copies.
                await ReadPedalSourcesAsync(session, items, sources, withScenes);
            },
            warn: (session, state) =>
            {
                var over = slots.Where(s => !empty.Contains(s)).ToList();
                if (over.Count == 0) return null;
                string text = $"Atención: se sobrescribe{(over.Count == 1 ? "" : "n")} {over.Count} preset{(over.Count == 1 ? "" : "s")}: " +
                    string.Join(", ", over.Select(s => $"{Pos(s)} «{SongText.Clean(Name(state.Presets[s]))}»")) + ".";
                var banks = over.Where(state.Scenes.ContainsKey).ToList();
                if (banks.Count > 0)
                    text += $" Sus {string.Join(" y sus ", banks.Select(s => $"{state.Scenes[s].View.Count} escenas de {Pos(s)}"))} " +
                        (withScenes ? "se reemplazan" : "se borran") + " (copias en el diario).";
                return text;
            },
            // After the approval the same check runs again: the sources read before the dialog must still be what the pedal holds.
            check: async session =>
            {
                await RequireScenes(session);
                await RecheckPedalSourcesAsync(session, sources);
            },
            source: source,
            title: title,
            precheck: RequireScenes,
            incomplete: () => stopped,
            drums: drums,
            namesNeedPersisting: _ => persistsFrom));

        var node = JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
        if (drumsStage is not null) node["drums"] = DrumsNode(drumsStage);
        node["songs"] = new JsonArray([.. summary.Select(item => (JsonNode)item.DeepClone())]);
        node["slots"] = new JsonArray([.. slots.Select(s => (JsonNode)Pos(s))]);
        return node;
    }
}
