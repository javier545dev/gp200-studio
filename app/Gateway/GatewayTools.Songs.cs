// Our own (odd/tasks/roadmap-songs-live.md T1, S1): load_song. A song of presets/songs/*.json goes to a slot in ONE guarded write
// with ONE approval: the preset built by the C# port in app/Ai (Studio/Songs: the same rules as tools/build.mjs), its Scene bank
// seeded like create_scenes (every Scene = BASE) and Scenes A-D filled from the spec's structured scenes with the same mapping
// write_scene uses (PlanScene). It travels through the Scene import (preset and bank together), is read back and journaled
// (before preset + before bank), so undo_last_write restores both. Every refusal happens before anything is sent.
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

    static IEnumerable<ToolDefinition> SongDefinitions() =>
    [
        new("load_song", "Carga una canción de un archivo de canciones (presets/songs/*.json) en una posición, en UNA escritura protegida con UNA sola aprobación: " +
            "escribe el preset que genera la especificación (mismas validaciones que tools/build.mjs), crea su banco de escenas (como create_scenes: las escenas A-H empiezan como copia de BASE) " +
            "y rellena las escenas A-D con los cambios estructurados de la canción respecto a BASE (los mismos que write_scene). El diálogo (o el permiso del modo agente, grupo write) lista todo: " +
            "preset, escenas y valores; si la posición no está vacía, siempre se muestra el nombre del preset que se sobrescribe y se pide el diálogo. Relee el preset y el banco para verificar; " +
            "el diario guarda el preset y el banco previos y undo_last_write restaura ambos. Se niega, sin enviar nada, si la canción no existe o es ambigua, si la especificación no es válida " +
            "(con el texto exacto del error de build), si la canción no define escenas, si las escenas no caben (380 bytes), si la pedalera no guarda alguno de los parámetros que cambian las escenas " +
            "o si el firmware no ofrece escenas (entonces ofrece cargar solo el preset con scenes: false).",
            Schema(("songsFile", "string", "Ruta del archivo de canciones .json (por ejemplo presets/songs/the-1975.json).", true),
                ("song", "string", "La canción: su file (\"01-Chocolate\"), el nombre del preset (\"75 Chocolate\") o el título (\"Chocolate\"), como en la especificación.", true),
                ("slot", "slot", SlotHelp, true),
                ("scenes", "boolean", "true (por defecto): crea el banco y rellena las escenas A-D. false: escribe solo el preset (sin escenas; necesario si el firmware no ofrece escenas).", false))),
    ];

    /// <summary>The spec's change of one block as the write_scene-style changes: its on/off state, then each parameter.</summary>
    static IEnumerable<ChangeRequest> SongChanges(SongSceneChange change)
    {
        var module = JsonSerializer.SerializeToElement(change.ModuleIndex);
        if (change.On is bool on) yield return new(module, null, null, on);
        foreach (var parameter in change.Params) yield return new(module, parameter.Name, JsonSerializer.SerializeToElement(parameter.Value), null);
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

    async Task<object> LoadSongAsync(JsonElement arguments, CancellationToken cancel)
    {
        int slot = Slot(arguments);
        string path = RequiredString(arguments, "songsFile");
        string key = RequiredString(arguments, "song").Trim();
        bool withScenes = OptionalBoolean(arguments, "scenes") ?? true;

        string full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase))
            throw new GatewayRefusal($"Solo se aceptan archivos .json: {full}." + NothingSent);
        if (!File.Exists(full)) throw new GatewayRefusal($"No existe el archivo {full}." + NothingSent);
        // Only a regular file of a sane size is opened: a FIFO or device (size 0) would block the read forever.
        long length = new FileInfo(full).Length;
        if (length is < 1 or > MaxSongsBytes)
            throw new GatewayRefusal($"Tamaño no válido para un archivo de canciones: {full}, {length} bytes (máximo {MaxSongsBytes})." + NothingSent);

        SongsFile file;
        try { file = SongsFile.Load(full); }
        catch (SongException error) { throw new GatewayRefusal($"Archivo de canciones no válido: {error.Message.TrimEnd('.')}." + NothingSent); }
        catch (IOException error) { throw new GatewayRefusal($"No se pudo leer {full}: {error.Message}." + NothingSent); }

        var found = file.Find(key);
        if (found.Count == 0)
            throw new GatewayRefusal($"No hay ninguna canción «{key}» en {full}; las canciones son: {string.Join(", ", file.Songs.Select(s => s.File))}." + NothingSent);
        if (found.Count > 1)
            throw new GatewayRefusal($"«{key}» corresponde a varias canciones de {full}: {string.Join(", ", found.Select(s => s.File))}; usa el nombre de archivo de la canción (file)." + NothingSent);
        var entry = found[0];

        SongBuild build;
        try { build = SongBuilds.Build(file, entry); }
        catch (SongException error) { throw new GatewayRefusal($"Canción no válida: {error.Message}." + NothingSent); }
        if (withScenes && build.Scenes.Count == 0)
            throw new GatewayRefusal($"La canción «{entry.File}» no define escenas; para cargar solo el preset llama con scenes: false." + NothingSent);
        var document = PresetValidator.Decode(build.Preset);

        string position = BankService.Position(slot);
        string? overwritten = null;
        int oldScenes = 0, size = 0, limit = 0;
        var filled = new List<string>();
        var result = await Locked(() => GuardedWriteAsync("load_song", WriteJournal.Write, slot, $"load_song {entry.File}", null,
            session =>
            {
                RequireFirmware(session);
                if (withScenes && (session.Scenes is null || session.Detected.Scenes == 0)) throw new GatewayRefusal(NoScenes + PresetOnlyHint + NothingSent);
            },
            async (session, before, bank) =>
            {
                var catalog = session.Catalog;
                PresetValidator.RequireModels(document, catalog);
                // A non-empty slot is overwritten: its name goes into the dialog, and that always asks the human (a warning).
                overwritten = await session.Bank.IsEmptyAsync(slot) ? null : new PresetDocument(before).Name;
                oldScenes = bank is { View.HasScenes: true } ? bank.View.Count : 0;
                string title = string.IsNullOrEmpty(entry.Title) ? entry.File : entry.Title;
                if (!withScenes)
                    return Plan(build.Preset, [$"Cargar solo el preset «{document.Name}» de la canción «{title}»; sin escenas"], before, bank);

                var scenes = session.Scenes ?? throw new GatewayRefusal(NoScenes + PresetOnlyHint + NothingSent);
                if (bank is null) throw new GatewayRefusal(NoScenes + PresetOnlyHint + NothingSent);
                var first = scenes.CreateFresh(bank, build.Preset, session.Detected.Scenes);
                var current = first.Bank;
                int count = current.View.Count;
                var lines = new List<string>
                {
                    $"Preset «{document.Name}» de la canción «{title}»",
                    $"Crear {count} escenas ({SceneLetter(0)} … {SceneLetter(count - 1)}), cada una copia de BASE; después se rellenan las de la canción",
                };
                foreach (var scene in build.Scenes)
                {
                    if (scene.Index >= count)
                        throw new GatewayRefusal($"Escena {scene.Id}: el preset tendrá {count} escenas: {SceneLetter(0)} … {SceneLetter(count - 1)}." + NothingSent);
                    var plan = PlanSceneOf(scene, current, document, catalog);
                    lines.Add($"Escena {scene.Id} ({scene.Label})");
                    lines.AddRange(plan.Lines);
                    if (plan.Values.Count > 0 || plan.Switches.Count > 0) current = scenes.WithScene(current, scene.Index, plan.Values, plan.Switches);
                    filled.Add(scene.Id);
                }
                (size, limit) = scenes.Size(current);
                if (size > limit)
                    throw new GatewayRefusal($"Las escenas no caben en la memoria de escenas de la pedalera: se estiman {size} bytes y el límite es {limit}." + NothingSent);
                lines.Add($"Memoria de escenas: {size} de {limit} bytes");
                return new WritePlan(current.Stored, lines, SceneOnly: current);
            },
            (where, before, after, folder) => new ApprovalRequest("GP-200 · Cargar canción del agente",
                (withScenes
                    ? $"Un agente quiere cargar la canción «{entry.Title}» ({file.Artist}) en la posición {where}: preset «{after}» y sus escenas ({string.Join(", ", build.Scenes.Select(s => s.Id))})."
                    : $"Un agente quiere cargar solo el preset de la canción «{entry.Title}» ({file.Artist}) en la posición {where}: «{before}» -> «{after}», sin escenas.") +
                $"\n\nCopia previa de la posición y de sus escenas en:\n{folder}\n\n{Apply}"),
            (session, before, bank) => overwritten is null ? null
                : $"Atención: se sobrescribe «{overwritten}» en {position}." +
                  (withScenes && oldScenes > 0 ? $" Sus {oldScenes} escenas se reemplazan (copia en {WriteJournal.BeforeScenesFile})." : ""),
            cancel));

        var node = JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
        node["song"] = entry.File;
        node["songTitle"] = entry.Title;
        node["scenesFilled"] = new JsonArray([.. filled.Select(id => (JsonNode)id)]);
        if (withScenes) node["sceneMemory"] = new JsonObject { ["bytes"] = size, ["limit"] = limit };
        return node;
    }

    /// <summary>One scene of the song as <see cref="PlanScene"/> plans it; a refusal says which scene asked for it.</summary>
    static (List<(int Module, int Slot, float Value)> Values, List<(int Module, bool Enabled)> Switches, List<string> Lines) PlanSceneOf(
        SongScene scene, SceneBank bank, PresetDocument document, Catalog catalog)
    {
        try { return PlanScene(bank, scene.Index, document, catalog, [.. scene.Changes.SelectMany(SongChanges)]); }
        catch (GatewayRefusal refusal) { throw new GatewayRefusal($"Escena {scene.Id}: {refusal.Message}"); }
    }
}
