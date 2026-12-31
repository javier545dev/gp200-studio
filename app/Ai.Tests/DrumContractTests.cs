using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Drums;

namespace Gp200.Ai.Tests;

/// <summary>
/// fixtures/ai/drums.json: the same vectors tools/test/contract.test.mjs checks on the JS side (the drum pattern library validator,
/// roadmap-songs-live S8d), plus the starter patterns of presets/drums.
/// </summary>
public sealed class DrumContractTests
{
    public static TheoryData<string> Names() => new(Contract.Load("drums.json").EnumerateArray().Select(v => v.GetProperty("name").GetString()!));

    [Fact]
    public void Vector_names_are_unique()
    {
        var names = Contract.Load("drums.json").EnumerateArray().Select(v => v.GetProperty("name").GetString()!).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.True(names.Count >= 70);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Drum_vector_matches_the_js_tools(string name)
    {
        var vector = Contract.Load("drums.json").EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);
        var pattern = JsonNode.Parse(vector.GetProperty("pattern").GetRawText());
        var expect = vector.GetProperty("expect");
        if (expect.GetProperty("ok").GetBoolean())
        {
            var want = expect.GetProperty("pattern");
            var got = DrumLibrary.Check(pattern);
            Assert.Equal(want.GetProperty("name").GetString(), got.Name);
            Assert.Equal(want.GetProperty("meter").GetString(), got.Meter);
            Assert.Equal(want.GetProperty("beats").GetInt32(), got.Beats);
            Assert.Equal(want.GetProperty("unit").GetInt32(), got.Unit);
            Assert.Equal(want.GetProperty("bars").GetInt32(), got.Bars);
            Assert.Equal(want.GetProperty("bpm").GetInt32(), got.Bpm);
            Assert.Equal(want.GetProperty("genre").EnumerateArray().Select(t => t.GetString()), got.Genre);
            Assert.Equal(want.GetProperty("source").GetString(), got.Source);
            Assert.Equal(want.GetProperty("stepsPerBar").GetInt32(), got.StepsPerBar);
            Assert.Equal(want.GetProperty("steps").GetInt32(), got.Steps);
            Assert.Equal(want.GetProperty("bytes").GetInt32(), got.Bytes);
            Assert.Equal(
                want.GetProperty("hits").EnumerateArray().Select(h => (h.GetProperty("step").GetInt32(), h.GetProperty("instrument").GetString(), h.GetProperty("velocity").GetInt32())),
                got.Hits.Select(h => (h.Step, (string?)h.Instrument, h.Velocity)));
        }
        else
        {
            var error = Assert.Throws<DrumLibraryException>(() => DrumLibrary.Check(pattern));
            Assert.Equal(expect.GetProperty("error").GetString(), error.Message);
        }
    }

    [Fact]
    public void The_instruments_are_the_drum_grid_rows_in_order()
    {
        Assert.Equal(["E-Kick", "Kick", "Rim / Snare", "E-Snare", "Clap", "Snare", "Closed Hi-Hat", "Open Hi-Hat", "Ride"], DrumLibrary.Instruments);
    }

    [Fact]
    public void Parse_reads_a_file_and_reports_text_that_is_not_json()
    {
        var parsed = DrumLibrary.Parse("""{ "name": "Min", "meter": "4/4", "bars": 1, "bpm": 100, "genre": ["rock"], "source": "user", "steps": { "Kick": "x" } }""");
        Assert.Equal("Min", parsed.Name);
        Assert.StartsWith("the file is not valid JSON", Assert.Throws<DrumLibraryException>(() => DrumLibrary.Parse("{ nope")).Message);
        Assert.Equal("expected a JSON object", Assert.Throws<DrumLibraryException>(() => DrumLibrary.Parse("null")).Message);
    }

    static string LibraryFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "presets", "drums");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("presets/drums");
    }

    [Fact]
    public void Every_pattern_of_the_library_validates()
    {
        var files = Directory.EnumerateFiles(LibraryFolder(), "*.json", SearchOption.AllDirectories).ToList();
        Assert.True(files.Count >= 4);
        foreach (string file in files)
        {
            var pattern = DrumLibrary.Parse(File.ReadAllText(file));
            Assert.True(pattern.Bytes <= 400, file);
        }
    }
}
