// Our own (odd/tasks/roadmap-songs-live.md T11, S8d): the drum pattern library (presets/drums/*.json). list_drum_library reads it (no pedal, no
// approval); build_drum_pattern, audition_drums and save_drum_pattern take one of its files as <c>drumsFile</c> instead of a .gpdrum. The file is
// validated by the C# port of tools/lib/drums.mjs (app/Ai, DrumLibrary: the same texts as the JS validator) and then built with the drum grid's
// own encoder, so the guarded behaviour of the three tools does not change.
using System.Text;
using System.Text.Json;
using Gp200.Ai.Drums;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    const string DefaultDrumLibrary = "presets/drums";
    const int MaxLibraryFiles = 500;

    static IEnumerable<ToolDefinition> DrumLibraryDefinitions() =>
    [
        new("list_drum_library", "Lista la biblioteca de patrones de batería del repositorio (presets/drums/*.json y presets/drums/ai/*.json): por patrón el archivo, el nombre, el compás, los compases, el BPM sugerido, los estilos, el origen (ai-draft o user), los golpes y los bytes que ocupa en la pedalera; los archivos que no son válidos salen aparte con su motivo. Solo lectura: no toca la pedalera ni pide aprobación. Para escuchar o guardar un patrón, pasa su «path» como «drumsFile» a audition_drums, save_drum_pattern o build_drum_pattern.",
            Schema(("folder", "string", $"Carpeta de la biblioteca, dentro de tu carpeta personal (por defecto {DefaultDrumLibrary}, relativa a la carpeta donde corre el gateway).", false))),
    ];

    static bool HasArgument(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;

    /// <summary>The library folder: inside the user's home once every link is resolved (the policy of the other input files), an existing directory.</summary>
    string DrumLibraryFolder(JsonElement arguments)
    {
        string requested = OptionalString(arguments, "folder") ?? DefaultDrumLibrary, full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requested)); }
        catch (Exception bad) when (bad is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new GatewayRefusal($"Ruta no válida para la biblioteca de ritmos: {SongText.Clean(bad.Message, 200).TrimEnd('.')}." + NothingSent);
        }
        string home = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.AllowedRoot));
        string? real = RealPath(full), realHome = RealPath(home);
        if (real is null || realHome is null || !(real == realHome || real.StartsWith(realHome + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            throw new GatewayRefusal($"Solo se aceptan carpetas dentro de tu carpeta personal ({home}), también después de seguir los enlaces: {full}." + NothingSent);
        if (!Directory.Exists(real))
            throw new GatewayRefusal($"No existe la carpeta de la biblioteca de ritmos: {full}. Pasa «folder» (por ejemplo {DefaultDrumLibrary}, relativa a la carpeta donde corre el gateway)." + NothingSent);
        return full;
    }

    Task<object> ListDrumLibraryAsync(JsonElement arguments)
    {
        string folder = DrumLibraryFolder(arguments);
        string real = RealPath(folder)!;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive,
            // Links are neither followed nor listed: a link could lead out of the home.
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
        };
        var relatives = Directory.EnumerateFiles(real, "*.json", options)
            .Select(file => Path.GetRelativePath(real, file).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal).ToList();
        bool truncated = relatives.Count > MaxLibraryFiles;

        var patterns = new List<object>();
        var invalid = new List<object>();
        foreach (string relative in relatives.Take(MaxLibraryFiles))
        {
            string file = Path.Combine(real, relative);
            try
            {
                long length = new FileInfo(file).Length;
                if (length > MaxPatternFile) throw new DrumLibraryException($"tamaño no válido para un patrón de la biblioteca: {length} bytes (máximo {MaxPatternFile})");
                var spec = DrumLibrary.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(file)));
                patterns.Add(new
                {
                    file = relative, path = Path.Combine(folder, relative), name = spec.Name, meter = spec.Meter, bars = spec.Bars, bpm = spec.Bpm,
                    genre = spec.Genre, source = spec.Source, hits = spec.Hits.Count, bytes = spec.Bytes, description = spec.Description,
                });
            }
            catch (DrumLibraryException bad) { invalid.Add(new { file = relative, error = bad.Message }); }
            catch (Exception bad) when (bad is IOException or UnauthorizedAccessException) { invalid.Add(new { file = relative, error = $"no se pudo leer: {bad.Message.TrimEnd('.')}" }); }
        }
        ConnectionLog.Write($"gateway list_drum_library: {folder}: {patterns.Count} patterns, {invalid.Count} invalid", null);
        return Task.FromResult<object>(new { folder, count = patterns.Count, patterns, invalid, truncated });
    }

    /// <summary>A pattern source of audition_drums / save_drum_pattern: the encoded pattern, its name, the file it came from and the library's tempo hint.</summary>
    sealed record DrumSource(byte[] Pattern, string Name, string Path, int? LibraryBpm);

    /// <summary>Exactly one of <c>patternFile</c> (.gpdrum of build_drum_pattern) and <c>drumsFile</c> (a library pattern).</summary>
    DrumSource PatternSource(JsonElement arguments)
    {
        bool pattern = HasArgument(arguments, "patternFile"), library = HasArgument(arguments, "drumsFile");
        if (pattern == library)
            throw new GatewayRefusal("Indica «patternFile» o «drumsFile» (uno solo): el archivo .gpdrum de build_drum_pattern o un patrón de la biblioteca de ritmos." + NothingSent);
        if (pattern)
        {
            var (bytes, name, path) = PatternFile(arguments);
            return new(bytes, name, path, null);
        }
        var (spec, file) = LibraryFile(arguments);
        return new(EncodeLibraryPattern(spec), spec.Name, file, spec.Bpm);
    }

    /// <summary>A library file, read once from inside the user's home and validated like tools/lib/drums.mjs validates it.</summary>
    (DrumPatternSpec Spec, string Path) LibraryFile(JsonElement arguments)
    {
        var (full, bytes) = InputFile(arguments, "drumsFile", ".json", 2, MaxPatternFile);
        try { return (DrumLibrary.Parse(Encoding.UTF8.GetString(bytes)), full); }
        catch (DrumLibraryException bad) { throw new GatewayRefusal($"El archivo {full} no es un ritmo válido de la biblioteca: {bad.Message}." + NothingSent); }
    }

    static List<(int Tick, int Voice, int Value)> LibraryHits(DrumPatternSpec spec) =>
        [.. spec.Hits.Select(h => (h.Step * DrumPatterns.Step, DrumPatterns.Voices[Array.IndexOf(DrumPatterns.Instruments, h.Instrument)], h.Velocity))];

    /// <summary>The pattern as the drum grid encodes it (meter word included), exactly what build_drum_pattern writes into a .gpdrum.</summary>
    static byte[] EncodeLibraryPattern(DrumPatternSpec spec)
    {
        try { return DrumPatterns.Build(spec.Beats, spec.Unit, spec.Bars, LibraryHits(spec)); }
        catch (InvalidDataException bad) { throw new GatewayRefusal($"La pedalera no admite este ritmo: {bad.Message}." + NothingSent); }
    }

    /// <summary>build_drum_pattern with <c>drumsFile</c>: the library pattern replaces name, steps, meter and bars; bpm may replace the file's hint.</summary>
    async Task<object> BuildFromLibraryAsync(JsonElement arguments)
    {
        if (new[] { "name", "steps", "meter", "bars" }.Any(argument => HasArgument(arguments, argument)))
            throw new GatewayRefusal("Con «drumsFile» no se indican «name», «steps», «meter» ni «bars» (vienen del archivo); «bpm» sí puede sustituir al tempo del archivo." + NothingSent);
        var (spec, _) = LibraryFile(arguments);
        int bpm = OptionalInt(arguments, "bpm", 40, 250) ?? spec.Bpm;
        return await WriteBuiltAsync(spec.Name, spec.Meter, spec.Bars, bpm, spec.Beats, spec.Unit, spec.StepsPerBar, spec.Steps, LibraryHits(spec));
    }
}
