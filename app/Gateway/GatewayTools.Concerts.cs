// Our own (odd/tasks/concert-mode.md T2, S3): list_concerts, read_concert and load_concert over the concert files (presets/concerts/*.json, S2). A concert
// is an ordered list of songs of the songs files, each with its pedal slot; app/Ai ConcertFile validates and resolves it (the same texts as
// tools/lib/concert.mjs). load_concert writes every song to its own slot through the SAME guarded multi-slot write as load_setlist
// (GatewayTools.Songs.cs WriteSongRunAsync): one dialog, the overwritten slots journaled first, readback, undo, stop on failure with its report.
// The repository root is two folders above the concert's folder (presets/concerts), because a concert's songsFile paths are relative to it.
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Concert;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string DefaultConcertFolder = "presets/concerts";
    const long MaxConcertBytes = 256 * 1024;
    const int MaxConcertFiles = 200;

    /// <summary>
    /// The journal folder of a run is named by its slots: a run of consecutive slots is named by its ends, anything else lists every position
    /// (6 characters each, in a 255-character file name), so a scattered concert is limited to this many songs.
    /// </summary>
    const int MaxScatteredSlots = 32;

    const string ConcertArgHelp = "El concierto: la ruta de su archivo .json (por ejemplo presets/concerts/mi-concierto.json) o su nombre (el archivo sin .json, o el «name» del concierto) dentro de la carpeta de conciertos.";
    const string ConcertFolderHelp = "Carpeta de conciertos, dentro de tu carpeta personal (por defecto " + DefaultConcertFolder + ", relativa a la carpeta donde corre el gateway). Las rutas songsFile del concierto cuentan desde dos carpetas más arriba (la raíz del repositorio).";

    static IEnumerable<ToolDefinition> ConcertDefinitions() =>
    [
        new("list_concerts", "Lista los conciertos del repositorio (presets/concerts/*.json): por archivo el nombre del concierto, cuántas canciones tiene, las posiciones de la pedalera que ocupan y si es válido o por qué no (el texto exacto del error de validación). " +
            "Solo lectura: no toca la pedalera ni pide aprobación. Para ver el detalle usa read_concert; para escribirlo en la pedalera, load_concert.",
            Schema(("folder", "string", ConcertFolderHelp, false))),
        new("read_concert", "Lee un concierto (archivo de presets/concerts o su nombre) y devuelve la lista resuelta: por canción su posición en la pedalera, el archivo de canciones y la canción (file), su título, las notas de escenario y el orden de secciones/escenas del concierto. " +
            "Si no es válido lo rechaza con el texto exacto del error (por ejemplo «songs[1]: slot 02-B is already used by songs[0]»). Solo lectura: no toca la pedalera ni pide aprobación.",
            Schema(("concert", "string", ConcertArgHelp, true), ("folder", "string", ConcertFolderHelp, false))),
        new("load_concert", "Carga un concierto en la pedalera: escribe cada canción de la lista en SU posición (la del concierto, no consecutivas), en UNA operación protegida de varias posiciones con UNA sola aprobación, igual que load_setlist: " +
            "cada canción se escribe como load_song (preset generado por la especificación con las mismas validaciones que tools/build.mjs, banco de escenas y escenas A-D). " +
            "El diálogo lista cada posición, la canción que va a ella y el nombre del preset que se sobrescribe; si alguna posición no está vacía, siempre se muestra ese aviso y se pide el diálogo aunque haya permiso del modo agente (grupo write). " +
            "Antes de enviar nada el diario guarda copia completa de cada posición sobrescrita (preset y banco de escenas); cada posición se escribe en dos fases (preset verificado y después su banco); después se relee y verifica cada posición, y undo_last_write restaura todas. " +
            "Se niega, sin enviar nada, si el concierto no es válido (con el texto exacto del error de validación, por ejemplo una posición repetida), si alguna canción no existe o no es válida (con el texto exacto del error de build), " +
            "si una canción no define escenas, si las escenas no caben (380 bytes) o la pedalera no las guarda, si una canción usa Cadena doble y el firmware no la ofrece, o si el firmware no ofrece escenas (entonces ofrece scenes: false). " +
            $"Un concierto con posiciones no consecutivas admite como máximo {MaxScatteredSlots} canciones (el nombre de la carpeta del diario lista cada posición). " +
            "Si una posición falla a mitad, se detiene, relee esa posición e informa qué posiciones se escribieron, cuáles no y cuáles quedaron en estado desconocido; el diario queda como verificacion-fallida y undo_last_write restaura todas. " +
            "El orden de secciones del concierto (sections) y las notas no se escriben en la pedalera: son para la vista En vivo de la app. " +
            RoutingToolText + DrumsToolText + " En un concierto solo cuenta la batería de la primera canción de la lista (la de la pedalera es una sola).",
            Schema(("concert", "string", ConcertArgHelp, true),
                ("folder", "string", ConcertFolderHelp, false),
                ("scenes", "boolean", "true (por defecto): crea el banco y rellena las escenas A-D de cada canción. false: escribe solo los presets (necesario si el firmware no ofrece escenas).", false),
                ("drums", "boolean", DrumsArgHelp + " Solo se usa la batería de la primera canción.", false))),
    ];

    /// <summary>The concerts folder: inside the user's home once every link is resolved (the policy of the other input files), an existing directory.</summary>
    string ConcertFolder(JsonElement arguments)
    {
        string requested = OptionalString(arguments, "folder") ?? DefaultConcertFolder, full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requested)); }
        catch (Exception bad) when (bad is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"Ruta no válida para la carpeta de conciertos: {SongText.Clean(bad.Message, 200).TrimEnd('.')}." + NothingSent);
        }
        string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.AllowedRoot));
        string? real = RealPath(full), realHome = RealPath(home);
        if (real is null || realHome is null || !(real == realHome || real.StartsWith(realHome + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new GatewayRefusal($"Solo se aceptan carpetas dentro de tu carpeta personal ({home}), también después de seguir los enlaces: {full}." + NothingSent);
        if (!Directory.Exists(real))
            throw new GatewayRefusal($"No existe la carpeta de conciertos: {full}. Pasa «folder» (por ejemplo {DefaultConcertFolder}, relativa a la carpeta donde corre el gateway)." + NothingSent);
        return full;
    }

    /// <summary>The repository root a concert's songsFile paths count from: two folders above the concert's own folder (<c>presets/concerts</c>).</summary>
    /// <summary>
    /// The repository root the concert's songs files resolve from (two folders above the concert, i.e. a concert lives in
    /// &lt;root&gt;/presets/concerts/). Review R3-001: that root must stay inside the home as well, after following links.
    /// </summary>
    string ConcertRepoRoot(string concertFile)
    {
        string root = Path.TrimEndingDirectorySeparator(ConcertSongs.RepoRootOf(concertFile));
        string? real = RealPath(root), realHome = RealPath(Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.AllowedRoot)));
        if (real is null || realHome is null || !(real == realHome || real.StartsWith(realHome + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new GatewayRefusal($"Un concierto va en <repo>/presets/concerts/ dentro de tu carpeta personal; la carpeta de sus canciones ({root}) quedaría fuera: {concertFile}." + NothingSent);
        return root;
    }

    /// <summary>The concert's own name field, when the file is readable JSON with one; the file's text otherwise unknown.</summary>
    static string? RawConcertName(JsonNode? root) => root is JsonObject { } obj && Js.IsString(obj["name"]) ? SongText.Clean(obj["name"]!.GetValue<string>(), 80) : null;

    /// <summary>The <c>*.json</c> files of the folder, top level only, never following links, in a stable order.</summary>
    static List<string> ConcertFiles(string folder)
    {
        string real = RealPath(folder)!;
        var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
        return [.. Directory.EnumerateFiles(real, "*.json", options).Select(file => Path.Combine(folder, Path.GetFileName(file))).Order(StringComparer.Ordinal)];
    }

    Task<object> ListConcertsAsync(JsonElement arguments)
    {
        string folder = ConcertFolder(arguments);
        string root = ConcertRepoRoot(Path.Combine(folder, "x.json"));
        var files = ConcertFiles(folder);
        var concerts = new List<object>();
        foreach (string file in files.Take(MaxConcertFiles))
        {
            string name = Path.GetFileName(file);
            JsonNode? raw = null;
            try
            {
                long length = new FileInfo(file).Length;
                if (length > MaxConcertBytes) throw new IOException($"tamaño no válido para un concierto: {length} bytes (máximo {MaxConcertBytes})");
                try { raw = JsonNode.Parse(File.ReadAllText(file)); } catch (JsonException) { }
                var plan = ConcertFile.Load(file, root);
                concerts.Add(new { file = name, path = file, name = plan.Name, songs = plan.Songs.Count, slots = plan.Songs.Select(s => s.Position).ToArray(), valid = true });
            }
            catch (ConcertException bad)
            {
                concerts.Add(new { file = name, path = file, name = RawConcertName(raw), songs = raw is JsonObject { } o && o["songs"] is JsonArray list ? list.Count : (int?)null, slots = (string[]?)null, valid = false, error = bad.Message });
            }
            catch (Exception bad) when (bad is IOException or UnauthorizedAccessException)
            {
                concerts.Add(new { file = name, path = file, name = RawConcertName(raw), songs = (int?)null, slots = (string[]?)null, valid = false, error = $"no se pudo leer: {SongText.Clean(bad.Message, 200).TrimEnd('.')}" });
            }
        }
        ConnectionLog.Write($"gateway list_concerts: {folder}: {concerts.Count} concerts", null);
        return Task.FromResult<object>(new { folder, count = concerts.Count, concerts, truncated = files.Count > MaxConcertFiles });
    }

    /// <summary>
    /// The concert file an argument names: a path (ends in .json or has a separator) or a name looked up in the concerts folder, first as
    /// <c>&lt;name&gt;.json</c> and then as a concert's own <c>name</c> field (ignoring case).
    /// </summary>
    string ConcertPath(JsonElement arguments)
    {
        string text = RequiredString(arguments, "concert").Trim();
        if (text.Length == 0) throw new GatewayRefusal("Falta el argumento «concert»." + NothingSent);
        if (text.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || text.Contains('/') || text.Contains('\\'))
        {
            try { return Path.GetFullPath(text); }
            catch (Exception bad) when (bad is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                throw new GatewayRefusal($"Ruta no válida para un concierto: {SongText.Clean(bad.Message, 200).TrimEnd('.')}." + NothingSent);
            }
        }
        string folder = ConcertFolder(arguments);
        string direct = Path.Combine(folder, text + ".json");
        if (File.Exists(direct)) return direct;
        var files = ConcertFiles(folder);
        var byName = new List<string>();
        var known = new List<string>();
        foreach (string file in files.Take(MaxConcertFiles))
        {
            known.Add(Path.GetFileNameWithoutExtension(file));
            try
            {
                if (new FileInfo(file).Length <= MaxConcertBytes && RawConcertName(JsonNode.Parse(File.ReadAllText(file)))?.Equals(text, StringComparison.OrdinalIgnoreCase) == true) byName.Add(file);
            }
            catch (Exception bad) when (bad is JsonException or IOException or UnauthorizedAccessException) { }
        }
        if (byName.Count == 1) return byName[0];
        if (byName.Count > 1)
            throw new GatewayRefusal($"«{SongText.Clean(text)}» corresponde a varios conciertos de {folder}: {string.Join(", ", byName.Select(Path.GetFileName))}; usa la ruta del archivo." + NothingSent);
        throw new GatewayRefusal($"No hay ningún concierto «{SongText.Clean(text)}» en {folder}; los conciertos son: {(known.Count == 0 ? "ninguno" : string.Join(", ", known))}." + NothingSent);
    }

    /// <summary>Opens and validates a concert; every refusal ends with "No se escribió nada." and carries the ConcertFile text for an invalid one.</summary>
    (string Full, string Root, ConcertPlan Plan) ReadConcert(JsonElement arguments)
    {
        string path = ConcertPath(arguments);
        // Home policy, regular file, size: the same as every other input file (the file is then resolved by ConcertFile, which owns the songs-file confinement).
        var (full, _) = InputFile(JsonSerializer.SerializeToElement(new { concert = path }), "concert", ".json", 2, MaxConcertBytes);
        string root = ConcertRepoRoot(full);
        try { return (full, root, ConcertFile.Load(full, root)); }
        catch (ConcertException bad) { throw new GatewayRefusal($"Concierto no válido: {bad.Message}." + NothingSent); }
        catch (Exception bad) when (bad is IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"No se pudo leer {full}: {SongText.Clean(bad.Message, 200).TrimEnd('.')}." + NothingSent);
        }
    }

    Task<object> ReadConcertAsync(JsonElement arguments)
    {
        var (full, _, plan) = ReadConcert(arguments);
        var songs = plan.Songs.Select((s, i) => new
        {
            index = i + 1, slot = s.Slot, position = s.Position, songsFile = s.SongsFile, song = s.Song, title = s.Title, notes = s.Notes,
            sections = s.Sections.Select(section => new { label = section.Label, scene = section.Scene }).ToArray(),
        }).ToArray();
        return Task.FromResult<object>(new { file = full, name = plan.Name, count = songs.Length, songs });
    }

    async Task<object> LoadConcertAsync(JsonElement arguments, CancellationToken cancel)
    {
        bool withScenes = OptionalBoolean(arguments, "scenes") ?? true;
        bool withDrums = OptionalBoolean(arguments, "drums") ?? true;
        var (_, root, plan) = ReadConcert(arguments);
        int[] slots = [.. plan.Songs.Select(s => s.Slot)];
        bool consecutive = slots.Zip(slots.Skip(1), (a, b) => b == a + 1).All(x => x);
        if (!consecutive && slots.Length > MaxScatteredSlots)
            throw new GatewayRefusal($"El concierto «{SongText.Clean(plan.Name)}» tiene {slots.Length} canciones en posiciones no consecutivas; el máximo es {MaxScatteredSlots} " +
                "(el nombre de la carpeta del diario lista cada posición). Usa posiciones consecutivas (firstSlot) o divide el concierto." + NothingSent);

        // Everything that can be decided from the files alone is decided here: any bad song refuses the whole concert before the pedal is opened.
        var files = new Dictionary<string, SongsFile>();
        var items = new List<SongRunItem>();
        foreach (var song in plan.Songs)
        {
            if (!files.TryGetValue(song.SongsFile, out var file))
                files[song.SongsFile] = file = ReadSongsFile(Path.Combine([root, .. song.SongsFile.Split('/')]));
            var entry = FindSong(file, song.Song);
            var build = BuildSong(file, entry);
            if (withScenes && build.Scenes.Count == 0)
                throw new GatewayRefusal($"La canción «{entry.File}» no define escenas; para cargar solo los presets llama con scenes: false." + NothingSent);
            items.Add(new SongRunItem(file, entry, build, song.Slot));
        }

        string where = consecutive && slots.Length > 2 ? $"{BankService.Position(slots[0])}..{BankService.Position(slots[^1])}" : string.Join(", ", slots.Select(BankService.Position));
        string count = $"{items.Count} {(items.Count == 1 ? "canción" : "canciones")}";
        string name = SongText.Clean(plan.Name);
        string what = withScenes
            ? $"Un agente quiere cargar el concierto «{name}» ({count}) en {where}, cada una con sus escenas."
            : $"Un agente quiere cargar el concierto «{name}» ({count}) en {where}: solo los presets, sin escenas.";
        var result = await WriteSongRunAsync("load_concert", "Cargar concierto del agente", what, $"load_concert {SongText.Clean(plan.Name, 100)}", items, withScenes, withDrums, cancel);

        var node = result is JsonObject obj ? obj : JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
        node["concert"] = plan.Name;
        if (node["songs"] is JsonArray songs)
            for (int i = 0; i < songs.Count && i < plan.Songs.Count; i++) songs[i]!["songsFile"] = plan.Songs[i].SongsFile;
        return node;
    }
}
