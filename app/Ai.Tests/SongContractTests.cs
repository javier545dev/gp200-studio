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
        }
        else
        {
            var error = Assert.Throws<SongException>(() => SongBuilder.BuildSong(song, Draft.Author));
            Assert.Equal(expect.GetProperty("error").GetString(), error.Message);
        }
    }
}
