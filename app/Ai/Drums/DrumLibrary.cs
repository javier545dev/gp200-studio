// Port of gp-200-presets/tools/lib/drums.mjs (roadmap-songs-live S8d): validation of one drum pattern of the library (presets/drums/*.json).
// Error messages must match the JS ones (fixtures/ai/drums.json contract).
//
// A library pattern is the argument set of the gateway's build_drum_pattern (name, meter, bars, bpm, steps) plus library metadata
// (format, description, genre tags, source and, for AI drafts, request/provider/model).
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Gp200.Ai.Song;

namespace Gp200.Ai.Drums;

/// <summary>A library pattern that fails validation; the message is part of the shared contract (the file's content problem, not the I/O).</summary>
public sealed class DrumLibraryException(string message) : Exception(message);

/// <summary>One hit: the sixteenth (0 = first of the loop), the grid row's name and the velocity 1-127.</summary>
public sealed record DrumHitSpec(int Step, string Instrument, int Velocity);

/// <summary>
/// A validated pattern. <see cref="Hits"/> are sorted by step, then by grid row; <see cref="Bytes"/> is what the pedal stores (2 per hit, 2 per
/// distinct tick after the first, 6 for the tail, end marker and meter word). The metadata strings are null when the file leaves them out.
/// </summary>
public sealed record DrumPatternSpec(
    string Name, string Meter, int Beats, int Unit, int Bars, int Bpm, IReadOnlyList<string> Genre, string Source,
    int StepsPerBar, int Steps, IReadOnlyList<DrumHitSpec> Hits, int Bytes,
    string? Description, string? Request, string? Provider, string? Model);

public static class DrumLibrary
{
    /// <summary>The drum grid's rows (app/Studio/Device/DrumPatterns.cs <c>Instruments</c>), in the order of the pedal's voices.</summary>
    public static readonly IReadOnlyList<string> Instruments = ["E-Kick", "Kick", "Rim / Snare", "E-Snare", "Clap", "Snare", "Closed Hi-Hat", "Open Hi-Hat", "Ride"];

    public const int MinBpm = 40, MaxBpm = 250, MinBars = 1, MaxBars = 16, MinBeats = 1, MaxBeats = 12, NameMax = 40, TextMax = 200, GenreMax = 5, TagMax = 24;
    public const int MinVelocity = 1, MaxVelocity = 127, Simultaneous = 4, Capacity = 400;

    static readonly string[] Fields = ["format", "name", "description", "meter", "bars", "bpm", "genre", "source", "request", "provider", "model", "steps"];
    static readonly string[] TextFields = ["request", "provider", "model"];
    static readonly string[] Sources = ["ai-draft", "user"];
    static readonly Regex Tag = new("^[a-z0-9]+(?:-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant);
    static readonly Regex MeterText = new("^([0-9]{1,2})/(4|8)\\z", RegexOptions.CultureInvariant);

    static Exception Fail(string message) => new DrumLibraryException(message);

    static double AsDouble(JsonNode node) => ((JsonValue)node).GetValue<double>();

    static int Whole(JsonNode? node, string field, int min, int max)
    {
        if (!Js.IsNumber(node)) throw Fail($"{field} must be a number");
        double value = AsDouble(node!);
        if (!double.IsInteger(value)) throw Fail($"{field} must be a whole number {min}..{max}");
        if (value < min || value > max) throw Fail($"{field} {Js.Number(value)} outside {min}..{max}");
        return (int)value;
    }

    /// <summary>Parses the text of a library file and validates it; text that is not JSON is a <see cref="DrumLibraryException"/> too.</summary>
    public static DrumPatternSpec Parse(string json)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(json); }
        catch (Exception bad) when (bad is JsonException or ArgumentException) { throw Fail($"the file is not valid JSON ({bad.Message})"); }
        return Check(node);
    }

    /// <summary>Validates one parsed library pattern; throws <see cref="DrumLibraryException"/> with the message the JS validator throws.</summary>
    public static DrumPatternSpec Check(JsonNode? value)
    {
        if (value is not JsonObject obj) throw Fail("expected a JSON object");
        foreach (var (field, _) in obj) if (!Fields.Contains(field)) throw Fail($"unknown field \"{field}\"");

        if (obj.ContainsKey("format") && !(Js.IsNumber(obj["format"]) && AsDouble(obj["format"]!) == 1)) throw Fail("format must be 1");

        if (!obj.ContainsKey("name")) throw Fail($"name is required (1-{NameMax} printable ASCII characters)");
        if (!Js.IsString(obj["name"])) throw Fail("name must be text");
        string name = obj["name"]!.GetValue<string>().Trim();
        if (name.Length < 1 || name.Length > NameMax || name.Any(c => c < 0x20 || c > 0x7e)) throw Fail($"name must be 1-{NameMax} printable ASCII characters");

        string? description = null;
        if (obj.ContainsKey("description"))
        {
            if (!Js.IsString(obj["description"]) || obj["description"]!.GetValue<string>().Length > TextMax) throw Fail($"description must be text of up to {TextMax} characters");
            description = obj["description"]!.GetValue<string>();
        }

        if (!obj.ContainsKey("meter")) throw Fail("meter is required (for example \"4/4\")");
        if (!Js.IsString(obj["meter"])) throw Fail("meter must be text such as \"4/4\"");
        string meter = obj["meter"]!.GetValue<string>().Trim();
        var m = MeterText.Match(meter);
        int beats = m.Success ? int.Parse(m.Groups[1].Value) : 0, unit = m.Success ? int.Parse(m.Groups[2].Value) : 0;
        if (!m.Success || beats < MinBeats || beats > MaxBeats)
            throw Fail($"meter \"{meter}\" is not valid (1-12 beats of quarter or eighth notes, such as \"4/4\" or \"6/8\")");

        if (!obj.ContainsKey("bars")) throw Fail($"bars is required ({MinBars}-{MaxBars})");
        int bars = Whole(obj["bars"], "bars", MinBars, MaxBars);
        if (!obj.ContainsKey("bpm")) throw Fail($"bpm is required ({MinBpm}-{MaxBpm})");
        int bpm = Whole(obj["bpm"], "bpm", MinBpm, MaxBpm);

        if (!obj.ContainsKey("genre")) throw Fail($"genre is required (a list of 1-{GenreMax} tags)");
        if (obj["genre"] is not JsonArray tags || tags.Count < 1 || tags.Count > GenreMax) throw Fail($"genre must be a list of 1-{GenreMax} tags");
        var genre = new List<string>();
        foreach (var tag in tags)
        {
            if (!Js.IsString(tag) || tag!.GetValue<string>().Length > TagMax || !Tag.IsMatch(tag.GetValue<string>()))
                throw Fail($"genre tag \"{Js.Text(tag)}\" must be lowercase letters, digits and hyphens (1-{TagMax} characters)");
            string text = tag.GetValue<string>();
            if (genre.Contains(text)) throw Fail($"genre tag \"{text}\" appears twice");
            genre.Add(text);
        }

        if (!obj.ContainsKey("source")) throw Fail("source is required (\"ai-draft\" or \"user\")");
        if (!Js.IsString(obj["source"]) || !Sources.Contains(obj["source"]!.GetValue<string>())) throw Fail("source must be \"ai-draft\" or \"user\"");
        string source = obj["source"]!.GetValue<string>();

        var extra = new Dictionary<string, string?>();
        foreach (string field in TextFields)
        {
            extra[field] = null;
            if (!obj.ContainsKey(field)) continue;
            if (!Js.IsString(obj[field]) || obj[field]!.GetValue<string>().Length > TextMax) throw Fail($"{field} must be text of up to {TextMax} characters");
            extra[field] = obj[field]!.GetValue<string>();
        }

        int stepsPerBar = beats * (unit == 8 ? 2 : 4), total = stepsPerBar * bars;
        string list = string.Join(", ", Instruments);
        if (obj["steps"] is not JsonObject steps || steps.Count == 0) throw Fail($"steps must be an object with at least one instrument ({list})");

        var hits = new List<DrumHitSpec>();
        var used = new HashSet<string>();
        foreach (var (key, row) in steps)
        {
            int index = Instruments.ToList().FindIndex(i => i.ToLowerInvariant() == key.Trim().ToLowerInvariant());
            if (index < 0) throw Fail($"unknown instrument \"{key}\" (use: {list})");
            string instrument = Instruments[index];
            if (!used.Add(instrument)) throw Fail($"instrument \"{instrument}\" appears twice");
            var placed = new HashSet<int>();
            void Add(double step, double velocity)
            {
                if (step < 0 || step >= total) throw Fail($"{instrument}: step {Js.Number(step)} outside 0..{total - 1} ({stepsPerBar} sixteenths per bar)");
                if (velocity < MinVelocity || velocity > MaxVelocity) throw Fail($"{instrument}: velocity {Js.Number(velocity)} outside 1..127");
                if (!placed.Add((int)step)) throw Fail($"{instrument}: step {Js.Number(step)} appears twice");
                hits.Add(new((int)step, instrument, (int)velocity));
            }
            if (Js.IsString(row))
            {
                int step = 0;
                foreach (var rune in row!.GetValue<string>().EnumerateRunes())
                {
                    string c = rune.ToString();
                    if (c is " " or "|") continue;
                    if (c is "." or "-")
                    {
                        if (step >= total) throw Fail($"{instrument}: the grid has more than {total} steps");
                    }
                    else if (c == "X") Add(step, 127);
                    else if (c == "x") Add(step, 100);
                    else if (c is "o" or "O") Add(step, 60);
                    else throw Fail($"{instrument}: character \"{c}\" is not valid in the grid (use X, x, o, . or -)");
                    step++;
                }
            }
            else if (row is JsonArray items)
            {
                foreach (var item in items)
                {
                    if (Js.IsNumber(item))
                    {
                        double number = AsDouble(item!);
                        if (!double.IsInteger(number)) throw Fail($"{instrument}: step {Js.Number(number)} must be a whole number");
                        Add(number, 100);
                    }
                    else if (item is JsonObject entry && Js.IsNumber(entry["step"]))
                    {
                        double step = AsDouble(entry["step"]!);
                        if (!double.IsInteger(step)) throw Fail($"{instrument}: step {Js.Number(step)} must be a whole number");
                        double velocity = 100;
                        if (entry.ContainsKey("velocity"))
                        {
                            if (!Js.IsNumber(entry["velocity"])) throw Fail($"{instrument}: velocity must be a number");
                            velocity = AsDouble(entry["velocity"]!);
                            if (!double.IsInteger(velocity)) throw Fail($"{instrument}: velocity must be a whole number 1..127");
                        }
                        Add(step, velocity);
                    }
                    else throw Fail($"{instrument}: each step is a number (0 = first sixteenth) or {{step, velocity}}");
                }
            }
            else throw Fail($"{instrument}: use a grid (\"x...x...\") or a list of steps");
        }
        if (hits.Count == 0) throw Fail("the pattern has no hits");
        var sorted = hits.OrderBy(h => h.Step).ThenBy(h => Instruments.ToList().IndexOf(h.Instrument)).ToList();
        var perStep = sorted.GroupBy(h => h.Step).Select(g => (Step: g.Key, Count: g.Count())).ToList();
        foreach (var (step, count) in perStep) if (count > Simultaneous) throw Fail($"at most four instruments at once: step {step} has {count}");
        int bytes = 2 * sorted.Count + 2 * perStep.Count(s => s.Step > 0) + 6;
        if (bytes > Capacity) throw Fail($"the pattern needs {bytes} bytes, over the pedal's {Capacity}-byte limit");

        return new DrumPatternSpec(name, meter, beats, unit, bars, bpm, genre, source, stepsPerBar, total, sorted, bytes, description, extra["request"], extra["provider"], extra["model"]);
    }
}
