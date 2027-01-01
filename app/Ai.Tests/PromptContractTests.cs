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
    public void Refine_draft_of_a_dual_chain_song_keeps_the_routing_and_leaves_out_a_scenes_routing_change()
    {
        var dual = Fixture["refineDual"]!;
        var draft = Prompts.ToDraft(JsonNode.Parse(dual["song"]!.ToJsonString())!.AsObject(), "Wide stereo.");
        Assert.True(JsonNode.DeepEquals(dual["draft"], draft), draft.ToJsonString());
        Assert.Equal(dual["prompt"]!.GetValue<string>(), Prompts.RefinePrompt(Text("basePlain"), draft, "narrower"));
        Assert.Equal(-30, draft["routing"]!["pan"]!["a"]!.GetValue<int>());
        Assert.Equal(50, draft["routing"]!["blend"]!.GetValue<int>());
        Assert.DoesNotContain("\"block\":\"routing\"", draft.ToJsonString());
    }

    [Fact]
    public void A_single_chain_song_has_a_null_routing_in_its_draft() =>
        Assert.Null(Assert.Contains("routing", (IDictionary<string, JsonNode?>)Fixture["refineDraft"]!.AsObject()));

    [Fact]
    public void The_prompt_tells_the_model_when_a_dual_chain_fits_and_how_to_write_it()
    {
        string prompt = Prompts.BasePrompt(Text("request"), false, null);
        Assert.Contains("- routing: null for a normal single chain", prompt);
        Assert.Contains("Scenes never change the routing.", prompt);
        var routing = Prompts.DraftSchema()["properties"]!["routing"]!;
        Assert.Equal(["object", "null"], routing["type"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Contains("routing", Prompts.DraftSchema()["required"]!.AsArray().Select(n => n!.GetValue<string>()));
    }

    [Fact]
    public void Schemas_match()
    {
        Assert.True(JsonNode.DeepEquals(Fixture["draftSchema"], Prompts.DraftSchema()));
        Assert.True(JsonNode.DeepEquals(Fixture["claudeSchema"], Prompts.ClaudeSchema()));
        Assert.DoesNotContain("maxItems", Prompts.ClaudeSchema().ToJsonString());
    }
}
