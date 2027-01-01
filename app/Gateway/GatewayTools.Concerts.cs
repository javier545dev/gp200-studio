// Our own (odd/tasks/concert-mode.md T2, S3): list_concerts, read_concert and load_concert over the concert files (presets/concerts/*.json, S2). A concert
// is an ordered list of songs of the songs files, each with its pedal slot; app/Ai ConcertFile validates and resolves it (the same texts as
// tools/lib/concert.mjs). load_concert writes every song to its own slot through the SAME guarded multi-slot write as load_setlist
// (GatewayTools.Songs.cs WriteSongRunAsync): one dialog, the overwritten slots journaled first, readback, undo, stop on failure with its report.
// The repository root is two folders above the concert's folder (presets/concerts), because a concert's songsFile paths are relative to it.
// T7, S7: an entry may be a preset that already sits in the pedal ({ "pedalSlot": "45-B", "slot"? }). load_concert copies it, with its Scene bank and 0.8.5 names,
// to the entry's slot in list order INSIDE the same guarded run as the songs (the sources are read before the first write, so no entry's write can change what
// another copies); an entry whose source is its own slot is used in place (read, never written). read_concert shows each as source -> target, with the source's
// name when the pedal is connected and free; list_concerts lists them without opening the pedal.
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
        new("list_concerts", "Lista los conciertos del repositorio (presets/concerts/*.json): por archivo el nombre del concierto, cuántas entradas tiene, las posiciones de la pedalera que ocupan, sus entradas de preset de la pedalera (pedalEntries: origen -> destino, y si se usa en su sitio) y si es válido o por qué no (el texto exacto del error de validación). " +
            "Solo lectura: no toca la pedalera ni pide aprobación. Para ver el detalle usa read_concert; para escribirlo en la pedalera, load_concert.",
            Schema(("folder", "string", ConcertFolderHelp, false))),
        new("read_concert", "Lee un concierto (archivo de presets/concerts o su nombre) y devuelve la lista resuelta: por canción su posición en la pedalera, el archivo de canciones y la canción (file), su título, las notas de escenario y el orden de secciones/escenas del concierto. " +
            "Una entrada puede ser un preset que ya está en la pedalera (pedalSlot): se muestra con kind «pedal», su origen (sourcePosition) -> su destino (position), inPlace (origen = destino: se usa en su sitio) y, si la pedalera está conectada y libre, el nombre del preset de origen (sourceName); sin pedalera o con la app usándola responde igual, sin nombres y con pedalNote. " +
            "Si no es válido lo rechaza con el texto exacto del error (por ejemplo «songs[1]: slot 02-B is already used by songs[0]»). Solo lectura: no toca la pedalera ni pide aprobación.",
            Schema(("concert", "string", ConcertArgHelp, true), ("folder", "string", ConcertFolderHelp, false))),
        new("load_concert", "Carga un concierto en la pedalera: escribe cada entrada de la lista en SU posición (la del concierto, no consecutivas), en el orden de la lista, en UNA operación protegida de varias posiciones con UNA sola aprobación, igual que load_setlist: " +
            "cada canción se escribe como load_song (preset generado por la especificación con las mismas validaciones que tools/build.mjs, banco de escenas y escenas A-D). " +
            "Una entrada de preset de la pedalera (pedalSlot, por ejemplo «usa el preset de 45-B») se COPIA en esa misma operación a su posición destino con su banco de escenas y los nombres de escena del firmware 0.8.5 (el preset se escribe y se verifica; después se relee el banco de la posición y se reconstruye el banco de origen sobre ese preset; los nombres se guardan solo si cambian); " +
            "el origen nunca se modifica y se lee ANTES de la primera escritura (y se vuelve a comprobar tras la aprobación: si cambió, no se escribe nada). Si el origen es su propia posición (se usa en su sitio) solo se lee y no se escribe. " +
            "El diálogo lo lista: «45-B «Nombre» -> 20-B (reemplaza «Anterior»)» y «30-A «Nombre» se usa en su sitio». Las secciones de esa entrada se comprueban contra el banco del origen (una escena que el preset no tiene se niega, sin enviar nada); " +
            "se niega también un origen vacío, con FX Lab o Drop Tune o con modelos que el catálogo no conoce (como move_preset). Si el concierto solo usa presets en su sitio no hay nada que escribir: no pide aprobación y responde written: false. " +
            "El diálogo lista cada posición, la canción que va a ella y el nombre del preset que se sobrescribe; si alguna posición no está vacía, siempre se muestra ese aviso y se pide el diálogo aunque haya permiso del modo agente (grupo write). " +
            "Antes de enviar nada el diario guarda copia completa de cada posición DESTINO sobrescrita (preset y banco de escenas; no de los orígenes); cada posición se escribe en dos fases (preset verificado y después su banco); después se relee y verifica cada posición, y undo_last_write restaura todas. " +
            "Se niega, sin enviar nada, si el concierto no es válido (con el texto exacto del error de validación, por ejemplo una posición repetida), si alguna canción no existe o no es válida (con el texto exacto del error de build), " +
            "si una canción no define escenas, si las escenas no caben (380 bytes) o la pedalera no las guarda, si una canción usa Cadena doble y el firmware no la ofrece, o si el firmware no ofrece escenas (entonces ofrece scenes: false). " +
            $"Un concierto cuyas entradas a escribir no ocupan posiciones consecutivas admite como máximo {MaxScatteredSlots} (el nombre de la carpeta del diario lista cada posición). " +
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
                var pedal = plan.Songs.Where(s => s.IsPedal).Select(s => new { source = s.SourcePosition, target = s.Position, inPlace = s.InPlace }).ToArray();
                concerts.Add(new { file = name, path = file, name = plan.Name, songs = plan.Songs.Count, slots = plan.Songs.Select(s => s.Position).ToArray(), pedalEntries = pedal, valid = true });
            }
            catch (ConcertException bad)
            {
                concerts.Add(new { file = name, path = file, name = RawConcertName(raw), songs = raw is JsonObject { } o && o["songs"] is JsonArray list ? list.Count : (int?)null, slots = (string[]?)null, pedalEntries = (object[]?)null, valid = false, error = bad.Message });
            }
            catch (Exception bad) when (bad is IOException or UnauthorizedAccessException)
            {
                concerts.Add(new { file = name, path = file, name = RawConcertName(raw), songs = (int?)null, slots = (string[]?)null, pedalEntries = (object[]?)null, valid = false, error = $"no se pudo leer: {SongText.Clean(bad.Message, 200).TrimEnd('.')}" });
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

    /// <summary>
    /// The names of the pedal slots a concert's pedal entries use, when the pedal is connected AND free. Read-only and best effort: a missing pedal, the app
    /// holding it or a read that fails never fails the reading of a file; the reason is returned as the note.
    /// </summary>
    async Task<(Dictionary<int, PedalSlot> Slots, string? Note)> PedalNamesAsync(int[] slots)
    {
        if (slots.Length == 0) return ([], null);
        try
        {
            return await WithPedal("read_concert", async session =>
            {
                var found = new Dictionary<int, PedalSlot>();
                foreach (int slot in slots) found[slot] = (await session.Bank.ReadSlotAsync(slot)) with { Empty = await session.Bank.IsEmptyAsync(slot) };
                return (found, (string?)null);
            }, () => (new Dictionary<int, PedalSlot>(), (string?)$"no se leyeron los nombres de la pedalera: {NoPedal.TrimEnd('.')}"));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            string reason = error is GatewayRefusal ? error.Message.Replace(NothingSent, "").Trim() : error.Message;
            return ([], $"no se leyeron los nombres de la pedalera: {SongText.Clean(reason, 200).TrimEnd('.')}");
        }
    }

    async Task<object> ReadConcertAsync(JsonElement arguments)
    {
        var (full, _, plan) = ReadConcert(arguments);
        var (names, note) = await PedalNamesAsync([.. plan.Songs.Where(s => s.IsPedal).Select(s => s.SourceSlot!.Value).Distinct()]);
        var songs = plan.Songs.Select((s, i) =>
        {
            var entry = new Dictionary<string, object?> { ["index"] = i + 1, ["kind"] = s.IsPedal ? "pedal" : "song", ["slot"] = s.Slot, ["position"] = s.Position };
            if (s.IsPedal)
            {
                names.TryGetValue(s.SourceSlot!.Value, out var held);
                string? name = held is { Empty: false } ? SongText.Clean(held.Name) : null;
                entry["sourceSlot"] = s.SourceSlot;
                entry["sourcePosition"] = s.SourcePosition;
                entry["inPlace"] = s.InPlace;
                entry["sourceName"] = name;
                if (held is { Empty: true }) entry["sourceEmpty"] = true;
                string shown = name is null ? "" : $" «{name}»";
                entry["line"] = s.InPlace ? $"{s.SourcePosition}{shown} (se usa en su sitio)" : $"{s.SourcePosition}{shown} -> {s.Position}";
            }
            else
            {
                entry["songsFile"] = s.SongsFile;
                entry["song"] = s.Song;
                entry["title"] = s.Title;
            }
            entry["notes"] = s.Notes;
            entry["sections"] = s.Sections.Select(section => new { label = section.Label, scene = section.Scene }).ToArray();
            return entry;
        }).ToArray();
        var result = new Dictionary<string, object?> { ["file"] = full, ["name"] = plan.Name, ["count"] = songs.Length, ["songs"] = songs };
        if (note is not null) result["pedalNote"] = note;
        return result;
    }

    async Task<object> LoadConcertAsync(JsonElement arguments, CancellationToken cancel)
    {
        bool withScenes = OptionalBoolean(arguments, "scenes") ?? true;
        bool withDrums = OptionalBoolean(arguments, "drums") ?? true;
        var (_, root, plan) = ReadConcert(arguments);
        // An entry used in place is never written: only the others are slots of the run (and of its journal folder name).
        int[] slots = [.. plan.Songs.Where(s => !s.InPlace).Select(s => s.Slot)];
        bool consecutive = slots.Zip(slots.Skip(1), (a, b) => b == a + 1).All(x => x);
        if (!consecutive && slots.Length > MaxScatteredSlots)
            throw new GatewayRefusal($"El concierto «{SongText.Clean(plan.Name)}» tiene {slots.Length} entradas que se escriben en posiciones no consecutivas; el máximo es {MaxScatteredSlots} " +
                "(el nombre de la carpeta del diario lista cada posición). Usa posiciones consecutivas (firstSlot) o divide el concierto." + NothingSent);

        // Everything that can be decided from the files alone is decided here: any bad song refuses the whole concert before the pedal is opened.
        var files = new Dictionary<string, SongsFile>();
        var items = new List<RunItem>();
        foreach (var song in plan.Songs)
        {
            // A pedal entry has no songs file: its preset, bank and sections are read from the pedal inside the guarded run.
            if (song.IsPedal)
            {
                items.Add(new PedalRunItem(song.SourceSlot!.Value, song.Slot, song.Sections));
                continue;
            }
            if (!files.TryGetValue(song.SongsFile, out var file))
                files[song.SongsFile] = file = ReadSongsFile(Path.Combine([root, .. song.SongsFile.Split('/')]));
            var entry = FindSong(file, song.Song);
            var build = BuildSong(file, entry);
            if (withScenes && build.Scenes.Count == 0)
                throw new GatewayRefusal($"La canción «{entry.File}» no define escenas; para cargar solo los presets llama con scenes: false." + NothingSent);
            items.Add(new SongRunItem(file, entry, build, song.Slot));
        }

        string name = SongText.Clean(plan.Name);
        if (slots.Length == 0) return await UseConcertInPlaceAsync(name, items);

        string where = consecutive && slots.Length > 2 ? $"{BankService.Position(slots[0])}..{BankService.Position(slots[^1])}" : string.Join(", ", slots.Select(BankService.Position));
        int songCount = items.OfType<SongRunItem>().Count(), copies = items.OfType<PedalRunItem>().Count(p => !p.InPlace), stays = items.OfType<PedalRunItem>().Count(p => p.InPlace);
        var parts = new List<string>();
        if (songCount > 0) parts.Add($"{songCount} {(songCount == 1 ? "canción" : "canciones")}");
        if (copies > 0) parts.Add($"{copies} {(copies == 1 ? "preset copiado" : "presets copiados")} de la pedalera");
        if (stays > 0) parts.Add($"{stays} en su sitio");
        string count = string.Join(", ", parts);
        string what = withScenes
            ? $"Un agente quiere cargar el concierto «{name}» ({count}) en {where}, cada una con sus escenas."
            : $"Un agente quiere cargar el concierto «{name}» ({count}) en {where}: solo los presets, sin escenas.";
        var result = await WriteSongRunAsync("load_concert", "Cargar concierto del agente", what, $"load_concert {SongText.Clean(plan.Name, 100)}", items, withScenes, withDrums, cancel);

        var node = result is JsonObject obj ? obj : JsonSerializer.SerializeToNode(result, Indented)!.AsObject();
        node["concert"] = plan.Name;
        node["written"] = true;
        if (node["songs"] is JsonArray songs)
            for (int i = 0; i < songs.Count && i < plan.Songs.Count; i++)
                if (!plan.Songs[i].IsPedal) songs[i]!["songsFile"] = plan.Songs[i].SongsFile;
        return node;
    }

    /// <summary>
    /// A concert whose every entry is a preset used in place has nothing to write: no dialog, no journal, no backup. The pedal is still read (read-only,
    /// no approval) so the answer names each preset and the sections are checked against its scene bank.
    /// </summary>
    Task<object> UseConcertInPlaceAsync(string name, List<RunItem> items) => WithPedal<object>("load_concert", async session =>
    {
        var sources = new Dictionary<int, PedalSource>();
        await ReadPedalSourcesAsync(session, items, sources, withScenes: false);
        CheckPedalSources(session, items, sources, withScenes: false);
        var songs = new JsonArray([.. items.Cast<PedalRunItem>().Select(stay => (JsonNode)PedalItemNode(stay, SongText.Clean(new PresetDocument(sources[stay.Source].Preset).Name), null))]);
        ConnectionLog.Write($"gateway load_concert {name}: every entry is used in place, nothing written", null);
        return new JsonObject
        {
            ["concert"] = name, ["written"] = false, ["verified"] = false, ["slots"] = new JsonArray(), ["songs"] = songs,
            ["message"] = "Todas las entradas del concierto usan un preset de la pedalera en su sitio: no hay nada que escribir (no se pidió aprobación ni se creó diario).",
        };
    });

    // ---------- S7: the pedal entries of a concert ----------

    /// <summary>
    /// An entry that uses a preset of the pedal: <see cref="Source"/> is where it is now, <see cref="RunItem.Slot"/> where the concert wants it. When they are the
    /// same the preset is used in place (nothing is written for it). <see cref="Sections"/> are the concert's scene order for it, checked against the source's bank.
    /// </summary>
    sealed record PedalRunItem(int Source, int Slot, IReadOnlyList<ConcertSection> Sections) : RunItem(Slot)
    {
        public bool InPlace => Source == Slot;
    }

    /// <summary>A source slot as read before the run: its preset and, when the session reads Scenes and the run needs it, its Scene bank.</summary>
    sealed record PedalSource(byte[] Preset, SceneBank? Bank);

    static bool NamesALetter(ConcertSection section) => !section.Scene.Equals("BASE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads every source slot once, BEFORE the first write: the preset and, for a copy that carries its bank or an entry whose sections name a scene letter,
    /// the Scene bank (a read-only export). An empty source is refused. An entry used in place is read too (its name, and its bank only when sections need it).
    /// </summary>
    async Task ReadPedalSourcesAsync(IPedalSession session, IReadOnlyList<RunItem> items, Dictionary<int, PedalSource> sources, bool withScenes)
    {
        sources.Clear();
        foreach (var entries in items.OfType<PedalRunItem>().GroupBy(copy => copy.Source))
        {
            int slot = entries.First().Source;
            if (await session.Bank.IsEmptyAsync(slot))
                throw new GatewayRefusal($"La posición {BankService.Position(slot)} está vacía: no hay preset que usar en el concierto (entrada para {string.Join(", ", entries.Select(c => BankService.Position(c.Slot)))})." + NothingSent);
            byte[] preset = await session.Bank.ReadAsync(slot);
            SceneBank? bank = null;
            if (session.Scenes is { } scenes && entries.Any(copy => (!copy.InPlace && withScenes) || copy.Sections.Any(NamesALetter)))
                bank = await ReadScenes(session, scenes, slot);
            sources[slot] = new PedalSource(preset, bank);
        }
    }

    /// <summary>The first model of the preset that a copy cannot carry (FX Lab, Drop Tune), or null.</summary>
    static string? UnsupportedPedalModel(PresetDocument document, Catalog catalog)
    {
        for (int module = 0; module < PresetDocument.Modules.Length; module++)
        {
            uint code = document.GetEffect(module).Code;
            if (Catalog.IsDrop(code)) return $"usa Drop Tune ({PresetDocument.Modules[module]})";
            if (catalog.Find(module, code) is { IsFxLab: true }) return $"usa FX Lab ({PresetDocument.Modules[module]})";
        }
        return null;
    }

    /// <summary>
    /// What is decided before anything is sent (and before the journal): a copied preset must be a complete one with models the catalog knows and no FX Lab or
    /// Drop Tune (as move_preset's bank transaction), and every section naming a scene must find it in the source's bank. An entry used in place is never
    /// copied, so only its sections are checked. Every refusal ends with "No se escribió nada.".
    /// </summary>
    static void CheckPedalSources(IPedalSession session, IReadOnlyList<RunItem> items, IReadOnlyDictionary<int, PedalSource> sources, bool withScenes)
    {
        foreach (var copy in items.OfType<PedalRunItem>())
        {
            var from = sources[copy.Source];
            string at = BankService.Position(copy.Source);
            var document = PresetValidator.Decode(from.Preset);
            string name = SongText.Clean(document.Name);
            if (!copy.InPlace)
            {
                if (UnsupportedPedalModel(document, session.Catalog) is { } why)
                    throw new GatewayRefusal($"No se puede copiar «{name}» de {at} al concierto: {why}; solo se copian presets con modelos de fábrica (sin FX Lab ni Drop Tune)." + NothingSent);
                try { PresetValidator.RequireModels(document, session.Catalog); }
                catch (GatewayRefusal refusal) { throw new GatewayRefusal($"No se puede copiar «{name}» de {at} al concierto: {refusal.Message}"); }
            }
            if (from.Bank is not { } bank) continue; // the pedal's firmware cannot read banks (and then the run refuses scenes elsewhere)
            foreach (var section in copy.Sections.Where(NamesALetter))
            {
                int scene = char.ToUpperInvariant(section.Scene[0]) - 'A';
                string label = SongText.Clean(section.Label);
                if (!bank.View.HasScenes)
                    throw new GatewayRefusal($"El preset «{name}» de {at} no tiene escenas y la sección «{label}» de su entrada ({BankService.Position(copy.Slot)}) usa la escena {SceneLetter(scene)}." + NothingSent);
                if (scene >= bank.View.Count)
                    throw new GatewayRefusal($"La sección «{label}» usa la escena {SceneLetter(scene)} pero el preset «{name}» de {at} solo tiene {bank.View.Count} escenas ({SceneLetter(0)} … {SceneLetter(bank.View.Count - 1)})." + NothingSent);
            }
        }
    }

    /// <summary>After the approval: the sources read before the dialog must still be what the pedal holds (a copy made from stale data would write the wrong preset).</summary>
    async Task RecheckPedalSourcesAsync(IPedalSession session, IReadOnlyDictionary<int, PedalSource> sources)
    {
        foreach (var (slot, held) in sources)
        {
            byte[] now = await session.Bank.ReadAsync(slot);
            bool changed = !PresetValidator.SameContent(new PresetDocument(held.Preset), new PresetDocument(now), session.Catalog);
            if (!changed && held.Bank is { } bank && session.Scenes is { } scenes)
            {
                // A source without Scenes must still have none; one with Scenes must hold the same bank.
                var reread = await ReadScenes(session, scenes, slot);
                changed = bank.View.HasScenes ? !scenes.Same(bank, reread) : reread.View.HasScenes;
            }
            if (changed)
                throw new GatewayRefusal($"El preset de origen {BankService.Position(slot)} «{SongText.Clean(new PresetDocument(held.Preset).Name)}» cambió mientras se pedía la aprobación; vuelve a pedir la carga." + NothingSent);
        }
    }

    /// <summary>The result's view of a pedal entry; a copy also lists the scenes it carries (filled by the plan) and the name it replaces.</summary>
    static JsonObject PedalItemNode(PedalRunItem item, string name, string? before)
    {
        var node = new JsonObject
        {
            ["kind"] = "pedal", ["source"] = BankService.Position(item.Source), ["sourceSlot"] = item.Source,
            ["slot"] = item.Slot, ["position"] = BankService.Position(item.Slot), ["inPlace"] = item.InPlace, ["name"] = name,
        };
        if (item.InPlace) return node;
        node["before"] = before;
        node["after"] = name;
        node["scenesCopied"] = new JsonArray();
        return node;
    }
}
