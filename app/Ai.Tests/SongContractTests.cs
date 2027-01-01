using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Song;

namespace Gp200.Ai.Tests;

/// <summary>fixtures/ai/songs.json: the same vectors test/contract.test.mjs checks on the JS side.</summary>
public sealed class SongContractTests
{
    public static TheoryData<string> Names() => new(Contract.Load("songs.json").EnumerateArray().Select(v => v.GetProperty("name").GetString()!));

    [Theory]
    [MemberData(nameof(Names))]
    public void Song_vector_matches_the_js_tools(string name)
    {
        var vector = Contract.Load("songs.json").EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);
        var song = JsonNode.Parse(vector.GetProperty("song").GetRawText())!.AsObject();
        var expect = vector.GetProperty("expect");
        if (expect.GetProperty("ok").GetBoolean())
        {
            var (bytes, sceneBytes) = SongBuilder.BuildSong(song, Draft.Author);
            Assert.Equal(expect.GetProperty("prstBase64").GetString(), Convert.ToBase64String(bytes));
            int? expected = expect.TryGetProperty("sceneBytes", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : null;
            Assert.Equal(expected, sceneBytes);
            // S8a: the resolved drums ({ pattern 1-100, name, bpm }) are part of the contract only for songs that carry them.
            var drums = SongBuilder.ResolveDrums(song);
            if (expect.TryGetProperty("drums", out var wanted))
            {
                Assert.NotNull(drums);
                Assert.Equal(wanted.GetProperty("pattern").GetInt32(), drums.Pattern);
                Assert.Equal(wanted.GetProperty("name").GetString(), drums.Name);
                Assert.Equal(wanted.GetProperty("bpm").GetInt32(), drums.Bpm);
            }
            else Assert.Null(drums);
            // T2 (dual-chain-songs): the resolved Dual Chain routing is part of the contract only for songs that carry it.
            var routing = SongBuilder.ResolveRouting(song);
            if (expect.TryGetProperty("routing", out var dual))
            {
                Assert.NotNull(routing);
                string[] Names(string key) => [.. dual.GetProperty(key).EnumerateArray().Select(n => n.GetString()!)];
                Assert.Equal(Names("pre"), routing.Pre);
                Assert.Equal(Names("a"), routing.A);
                Assert.Equal(Names("b"), routing.B);
                Assert.Equal(Names("post"), routing.Post);
                Assert.Equal(dual.GetProperty("start").GetInt32(), routing.Start);
                Assert.Equal(dual.GetProperty("split").GetInt32(), routing.Split);
                Assert.Equal(dual.GetProperty("end").GetInt32(), routing.End);
                Assert.Equal(dual.GetProperty("blend").GetDouble(), routing.Blend);
                Assert.Equal(dual.GetProperty("align").GetInt32(), routing.Align);
                Assert.Equal(dual.GetProperty("inverted").GetBoolean(), routing.Inverted);
                if (dual.TryGetProperty("pan", out var pan))
                {
                    Assert.NotNull(routing.Pan);
                    Assert.Equal(pan.GetProperty("a").GetInt32(), routing.Pan.A);
                    Assert.Equal(pan.GetProperty("b").GetInt32(), routing.Pan.B);
                }
                else Assert.Null(routing.Pan);
            }
            else Assert.Null(routing);
        }
        else
        {
            var error = Assert.Throws<SongException>(() => SongBuilder.BuildSong(song, Draft.Author));
            Assert.Equal(expect.GetProperty("error").GetString(), error.Message);
        }
    }
}
