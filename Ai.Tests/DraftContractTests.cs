using System.Text.Json.Nodes;
using Gp200.Ai.Song;

namespace Gp200.Ai.Tests;

/// <summary>fixtures/ai/drafts.json: model answer text -> song spec, or the exact error.</summary>
public sealed class DraftContractTests
{
    public static TheoryData<string> Names() => new(Contract.Load("drafts.json").EnumerateArray().Select(v => v.GetProperty("name").GetString()!));

    [Theory]
    [MemberData(nameof(Names))]
    public void Draft_vector_matches_the_js_tools(string name)
    {
        var vector = Contract.Load("drafts.json").EnumerateArray().Single(v => v.GetProperty("name").GetString() == name);
        string text = vector.GetProperty("text").GetString()!;
        var expect = vector.GetProperty("expect");
        if (expect.GetProperty("ok").GetBoolean())
        {
            var song = Draft.Check(text);
            var expected = JsonNode.Parse(expect.GetProperty("song").GetRawText());
            Assert.True(JsonNode.DeepEquals(expected, song), $"expected {expected!.ToJsonString()}\nactual   {song.ToJsonString()}");
        }
        else
        {
            var error = Assert.Throws<SongException>(() => Draft.Check(text));
            Assert.Equal(expect.GetProperty("error").GetString(), error.Message);
        }
    }
}
