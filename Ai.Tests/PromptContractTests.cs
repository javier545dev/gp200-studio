using System.Text.Json.Nodes;
using Gp200.Ai.Audio;
using Gp200.Ai.Providers;

namespace Gp200.Ai.Tests;

/// <summary>fixtures/ai/prompts.json: the model sees exactly the same text and schema from C# as from the JS tools.</summary>
public sealed class PromptContractTests
{
    static JsonObject Fixture => JsonNode.Parse(Contract.Load("prompts.json").GetRawText())!.AsObject();
    static string Text(string key) => Fixture[key]!.GetValue<string>();

    [Fact]
    public void Plain_prompt_matches() => Assert.Equal(Text("basePlain"), Prompts.BasePrompt(Text("request"), false, null));

    [Fact]
    public void Measured_prompt_matches()
    {
        var f = Fixture["features"]!;
        var bands = f["bandsDb"]!.AsObject().Select(kv => new KeyValuePair<string, double>(kv.Key, kv.Value!.GetValue<double>())).ToList();
        var features = new AudioFeatures(f["durationSec"]!.GetValue<double>(), f["rmsDb"]!.GetValue<double>(), f["peakDb"]!.GetValue<double>(), f["crestDb"]!.GetValue<double>(), f["centroidHz"]!.GetValue<double>(), bands);
        Assert.Equal(Text("baseMeasured"), Prompts.BasePrompt(Text("request"), true, AudioAnalysis.DescribeFeatures(features, "0:01-0:02")));
    }

    [Fact]
    public void Youtube_section_prompt_matches() => Assert.Equal(Text("baseYoutubeSection"), Prompts.BasePrompt(Text("request"), true, "Focus on 1:00-1:30 of the video."));

    [Fact]
    public void Repair_prompt_matches() => Assert.Equal(Text("repair"), Prompts.RepairPrompt(Text("basePlain"), "PREVIOUS ANSWER", "AMP J-120 CL: Gain=150 outside 0..100"));

    [Fact]
    public void Refine_draft_and_prompt_match()
    {
        var song = Contract.Load("songs.json").EnumerateArray().First().GetProperty("song");
        var draft = Prompts.ToDraft(JsonNode.Parse(song.GetRawText())!.AsObject(), "Bright clean amp.");
        Assert.True(JsonNode.DeepEquals(Fixture["refineDraft"], draft), draft.ToJsonString());
        Assert.Equal(Text("refine"), Prompts.RefinePrompt(Text("basePlain"), draft, "darker, less chorus"));
    }

    [Fact]
    public void Schemas_match()
    {
        Assert.True(JsonNode.DeepEquals(Fixture["draftSchema"], Prompts.DraftSchema()));
        Assert.True(JsonNode.DeepEquals(Fixture["claudeSchema"], Prompts.ClaudeSchema()));
        Assert.DoesNotContain("maxItems", Prompts.ClaudeSchema().ToJsonString());
    }
}
