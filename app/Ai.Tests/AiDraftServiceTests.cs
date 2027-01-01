using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Gp200.Ai.Providers;
using Gp200.Ai.Song;

namespace Gp200.Ai.Tests;

/// <summary>AiDraftService against a local fake provider, mirroring test/suggest.test.mjs. No real API is called.</summary>
public sealed class AiDraftServiceTests
{
    const string Key = "sk-test-secret-123";

    /// <summary>The provider-neutral draft for the first song of the contract, as text.</summary>
    static string ValidDraft(Action<JsonObject>? mutate = null)
    {
        var text = Contract.Load("drafts.json").EnumerateArray().First(v => v.GetProperty("name").GetString() == "valid").GetProperty("text").GetString()!;
        var draft = JsonNode.Parse(text)!.AsObject();
        mutate?.Invoke(draft);
        return draft.ToJsonString();
    }

    static string Invalid => ValidDraft(d => d["blocks"]!["AMP"]!["params"]!.AsArray().OfType<JsonObject>().First(p => p["name"]!.GetValue<string>() == "Gain")["value"] = 150);

    static JsonObject Reply(string provider, string text) => provider switch
    {
        "claude" => new JsonObject { ["stop_reason"] = "end_turn", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) },
        "openai" => new JsonObject { ["status"] = "completed", ["output"] = new JsonArray(new JsonObject { ["type"] = "message", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = text }) }) },
        _ => new JsonObject { ["status"] = "completed", ["steps"] = new JsonArray(new JsonObject { ["type"] = "model_output", ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) }) },
    };

    sealed record Seen(string Path, Dictionary<string, string> Headers, JsonObject Body);

    /// <summary>Run the service against a loopback fake that answers `answers` in order (the last repeats).</summary>
    static async Task<(Exception? Error, DraftResult? Result, List<Seen> Requests)> RunWith(string provider, string[] answers, DraftRequest request, Dictionary<string, string?> env, int status = 200)
    {
        // Pick a free port and bind it; retry if another test grabbed it between the probe and the bind.
        HttpListener listener = null!;
        int port = 0;
        for (int attempt = 0; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { listener.Start(); break; }
            catch (HttpListenerException) when (attempt < 10) { listener.Close(); }
        }
        using var _ = listener;
        var seen = new List<Seen>();
        var cts = new CancellationTokenSource();
        var server = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); } catch { break; }
                using var reader = new StreamReader(ctx.Request.InputStream);
                var body = JsonNode.Parse(await reader.ReadToEndAsync())!.AsObject();
                var headers = ctx.Request.Headers.AllKeys.ToDictionary(k => k!.ToLowerInvariant(), k => ctx.Request.Headers[k]!);
                lock (seen) seen.Add(new Seen(ctx.Request.Url!.AbsolutePath, headers, body));
                string answer = answers[Math.Min(seen.Count - 1, answers.Length - 1)];
                var bytes = Encoding.UTF8.GetBytes(status == 200 ? Reply(provider, answer).ToJsonString() : "{\"error\":\"nope\"}");
                ctx.Response.StatusCode = status;
                await ctx.Response.OutputStream.WriteAsync(bytes);
                ctx.Response.Close();
            }
        });
        env["GP200_AI_ENDPOINT"] = $"http://127.0.0.1:{port}/v1";
        var service = new AiDraftService(environment: name => env.GetValueOrDefault(name));
        try
        {
            return (null, await service.RunAsync(request), seen);
        }
        catch (Exception err)
        {
            return (err, null, seen);
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
        }
    }

    static string TempDir() => Directory.CreateTempSubdirectory("gp200-ai-svc-").FullName;

    [Fact]
    public async Task Claude_draft_is_validated_marked_and_written()
    {
        string dir = TempDir();
        string outPath = Path.Combine(dir, "spec.json");
        var (error, result, requests) = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "Chocolate - The 1975", Provider = "claude", OutPath = outPath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Null(error);
        Assert.Equal(1, result!.Attempts);
        var req = Assert.Single(requests);
        Assert.Equal("/v1/messages", req.Path);
        Assert.Equal(Key, req.Headers["x-api-key"]);
        Assert.Equal("2026-10-21", req.Headers["anthropic-version"]);
        Assert.Equal("claude-opus-5-6", req.Body["model"]!.GetValue<string>());
        Assert.DoesNotContain("maxItems", req.Body["output_config"]!.ToJsonString());
        Assert.Contains("Chocolate - The 1975", req.Body["messages"]!.ToJsonString());
        var written = JsonNode.Parse(File.ReadAllText(outPath))!;
        var source = written["songs"]![0]!["source"]!;
        Assert.Equal("ai-draft", source["type"]!.GetValue<string>());
        Assert.Equal("claude", source["provider"]!.GetValue<string>());
        Assert.StartsWith("AI draft (claude, claude-opus-5-6): not researched", written["notes"]![0]!.GetValue<string>());
        Assert.DoesNotContain(Key, File.ReadAllText(outPath));
        SongBuilder.BuildSong(written["songs"]![0]!.AsObject(), Draft.Author);
    }

    [Fact]
    public async Task An_invalid_draft_is_sent_back_with_the_error_and_repaired()
    {
        var (error, result, requests) = await RunWith("claude", [Invalid, ValidDraft()], new DraftRequest { Request = "Chocolate - The 1975", Provider = "claude", OutPath = Path.Combine(TempDir(), "s.json") }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Null(error);
        Assert.Equal(2, result!.Attempts);
        Assert.Contains("AMP J-120 CL: Gain=150 outside 0..100", requests[1].Body["messages"]!.ToJsonString());
    }

    static string DraftVector(string name) =>
        Contract.Load("drafts.json").EnumerateArray().First(v => v.GetProperty("name").GetString() == name).GetProperty("text").GetString()!;

    [Fact]
    public async Task A_dual_chain_draft_with_a_bad_routing_is_sent_back_with_the_routing_error_and_the_repaired_one_is_written()
    {
        string outPath = Path.Combine(TempDir(), "dual.json");
        var (error, result, requests) = await RunWith("claude", [DraftVector("routing unknown block"), DraftVector("routing dual with pan")],
            new DraftRequest { Request = "Chocolate - The 1975", Provider = "claude", OutPath = outPath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Null(error);
        Assert.Equal(2, result!.Attempts);
        Assert.Contains("routing: a: unknown block", requests[1].Body["messages"]!.ToJsonString());
        var song = JsonNode.Parse(File.ReadAllText(outPath))!["songs"]![0]!.AsObject();
        Assert.Equal("dual", song["routing"]!["mode"]!.GetValue<string>());
        Assert.Equal(40, song["routing"]!["pan"]!["b"]!.GetValue<int>());
        SongBuilder.BuildSong(song, Draft.Author);
    }

    [Fact]
    public async Task Refining_a_dual_chain_draft_sends_its_routing_and_a_single_chain_answer_drops_it()
    {
        string dir = TempDir();
        string basePath = Path.Combine(dir, "dual.json");
        await new AiDraftService(environment: _ => null).RunAsync(new DraftRequest { Request = "Chocolate - The 1975", Provider = "prompt", ResponseText = DraftVector("routing dual with pan"), OutPath = basePath });

        var kept = await RunWith("claude", [DraftVector("routing dual with pan")], new DraftRequest { Request = "narrower", Provider = "claude", RefineSpecPath = basePath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Null(kept.Error);
        Assert.Contains("\\\"routing\\\":{\\\"mode\\\":\\\"dual\\\"", kept.Requests[0].Body["messages"]!.ToJsonString(Prompts.JsStringify));
        Assert.NotNull(JsonNode.Parse(File.ReadAllText(kept.Result!.OutPath))!["songs"]![0]!["routing"]);

        var dropped = await RunWith("claude", [DraftVector("routing null")], new DraftRequest { Request = "back to one chain", Provider = "claude", RefineSpecPath = basePath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Null(dropped.Error);
        Assert.Null(JsonNode.Parse(File.ReadAllText(dropped.Result!.OutPath))!["songs"]![0]!["routing"]);
    }

    [Fact]
    public async Task A_draft_that_stays_invalid_fails_after_three_attempts_and_writes_nothing()
    {
        string outPath = Path.Combine(TempDir(), "s.json");
        var (error, _, requests) = await RunWith("claude", [Invalid], new DraftRequest { Request = "Chocolate - The 1975", Provider = "claude", OutPath = outPath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Equal(3, requests.Count);
        Assert.Equal("AI draft still invalid after 3 attempts: AMP J-120 CL: Gain=150 outside 0..100", Assert.IsType<SongException>(error).Message);
        Assert.False(File.Exists(outPath));
    }

    [Fact]
    public async Task Missing_key_existing_output_and_foreign_endpoint_fail_before_any_request()
    {
        string dir = TempDir();
        var a = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "x", Provider = "claude", OutPath = Path.Combine(dir, "a.json") }, new());
        Assert.Equal("ANTHROPIC_API_KEY is not set", a.Error!.Message);
        Assert.Empty(a.Requests);

        string existing = Path.Combine(dir, "keep.json");
        File.WriteAllText(existing, "keep me");
        var b = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "x", Provider = "claude", OutPath = existing }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Equal($"{existing} already exists; choose another --out", b.Error!.Message);
        Assert.Empty(b.Requests);
        Assert.Equal("keep me", File.ReadAllText(existing));

        var service = new AiDraftService(environment: n => n switch { "ANTHROPIC_API_KEY" => Key, "GP200_AI_ENDPOINT" => "https://evil.example/v1", _ => null });
        var err = await Assert.ThrowsAsync<SongException>(() => service.RunAsync(new DraftRequest { Request = "x", Provider = "claude", OutPath = Path.Combine(dir, "c.json") }));
        Assert.Equal("GP200_AI_ENDPOINT must point to localhost (it is for tests only)", err.Message);
    }

    [Fact]
    public async Task An_http_error_is_reported_without_the_key()
    {
        string outPath = Path.Combine(TempDir(), "s.json");
        var (error, _, requests) = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "x", Provider = "claude", OutPath = outPath }, new() { ["ANTHROPIC_API_KEY"] = Key }, status: 401);
        Assert.Single(requests);
        Assert.Equal("claude request failed: HTTP 401", error!.Message);
        Assert.DoesNotContain(Key, error.Message);
        Assert.False(File.Exists(outPath));
    }

    [Fact]
    public async Task Openai_and_gemini_use_their_request_shapes()
    {
        var o = await RunWith("openai", [ValidDraft()], new DraftRequest { Request = "Chocolate - The 1975", Provider = "openai", OutPath = Path.Combine(TempDir(), "o.json") }, new() { ["OPENAI_API_KEY"] = Key });
        Assert.Null(o.Error);
        Assert.Equal($"Bearer {Key}", o.Requests[0].Headers["authorization"]);
        Assert.True(o.Requests[0].Body["text"]!["format"]!["strict"]!.GetValue<bool>());
        Assert.Contains("\"maxItems\":4", o.Requests[0].Body["text"]!.ToJsonString());

        const string url = "https://www.youtube.com/watch?v=abc123";
        var g = await RunWith("gemini", [ValidDraft()], new DraftRequest { Request = "Chocolate - The 1975", Youtube = url, OutPath = Path.Combine(TempDir(), "g.json") }, new() { ["GEMINI_API_KEY"] = Key });
        Assert.Null(g.Error);
        Assert.Equal("/v1/interactions", g.Requests[0].Path);
        Assert.Equal(Key, g.Requests[0].Headers["x-goog-api-key"]);
        Assert.Equal("2026-05-20", g.Requests[0].Headers["api-revision"]);
        Assert.Contains(g.Requests[0].Body["input"]!.AsArray(), p => p!["type"]!.GetValue<string>() == "video" && p["uri"]!.GetValue<string>() == url);
    }

    [Fact]
    public async Task Refine_sends_the_current_draft_and_writes_numbered_files()
    {
        string dir = TempDir();
        string basePath = Path.Combine(dir, "chocolate.json");
        var first = await new AiDraftService(environment: _ => null).RunAsync(new DraftRequest { Request = "Chocolate - The 1975", Provider = "prompt", ResponseText = ValidDraft(), OutPath = basePath });
        Assert.Equal(1, first.Attempts);
        string before = File.ReadAllText(basePath);

        var r1 = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "darker, less treble", Provider = "claude", RefineSpecPath = basePath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Null(r1.Error);
        Assert.Equal(Path.Combine(dir, "chocolate-r1.json"), r1.Result!.OutPath);
        Assert.True(r1.Result.Refined);
        string prompt = r1.Requests[0].Body["messages"]!.ToJsonString();
        Assert.Contains("darker, less treble", prompt);
        Assert.Contains("Current preset", prompt);
        var source = JsonNode.Parse(File.ReadAllText(r1.Result.OutPath))!["songs"]![0]!["source"]!;
        Assert.Equal(basePath, source["refinedFrom"]!.GetValue<string>());
        Assert.Equal("Chocolate - The 1975", source["request"]!.GetValue<string>());
        Assert.Equal(before, File.ReadAllText(basePath));

        var r2 = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "more delay", Provider = "claude", RefineSpecPath = r1.Result.OutPath }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Equal(Path.Combine(dir, "chocolate-r2.json"), r2.Result!.OutPath);
    }

    [Fact]
    public void The_request_never_prints_the_api_key()
    {
        var request = new DraftRequest { Request = "x", ApiKey = Key };
        Assert.DoesNotContain(Key, request.ToString());
        Assert.DoesNotContain(Key, $"{request}");
    }

    [Fact]
    public async Task An_output_or_refine_path_that_is_a_directory_is_refused_before_any_request()
    {
        string dir = TempDir();
        var a = await RunWith("claude", [ValidDraft()], new DraftRequest { Request = "x", Provider = "claude", OutPath = dir }, new() { ["ANTHROPIC_API_KEY"] = Key });
        Assert.Equal($"{dir} already exists; choose another --out", a.Error!.Message);
        Assert.Empty(a.Requests);
        Directory.CreateDirectory(Path.Combine(dir, "song-r1.json"));
        Assert.Equal(Path.Combine(dir, "song-r2.json"), AiDraftService.NextRefinePath(Path.Combine(dir, "song.json")));
    }

    [Fact]
    public async Task A_refine_spec_with_a_non_object_song_is_a_clear_error()
    {
        string path = Path.Combine(TempDir(), "odd.json");
        File.WriteAllText(path, "{\"artist\": 3, \"songs\": [\"x\"]}");
        var err = await Assert.ThrowsAsync<SongException>(() => new AiDraftService(environment: _ => null).RunAsync(new DraftRequest { Request = "darker", Provider = "prompt", ResponseText = ValidDraft(), RefineSpecPath = path }));
        Assert.Equal($"--refine needs a spec with one song ({path} has 1)", err.Message);
    }

    [Fact]
    public async Task Request_combinations_are_rejected_with_the_cli_messages()
    {
        var service = new AiDraftService(environment: _ => null);
        async Task<string> Message(DraftRequest r) => (await Assert.ThrowsAsync<SongException>(() => service.RunAsync(r))).Message;
        Assert.Equal("--youtube needs --provider gemini", await Message(new DraftRequest { Request = "x", Provider = "claude", Youtube = "https://youtu.be/x" }));
        Assert.Equal("use --youtube or --audio, not both", await Message(new DraftRequest { Request = "x", Youtube = "https://youtu.be/x", AudioPath = "a.mp3" }));
        Assert.Equal("--section needs --audio or --youtube", await Message(new DraftRequest { Request = "x", Provider = "claude", Section = "1:00-1:10" }));
        Assert.Equal("--refine cannot be combined with --audio, --youtube or --section", await Message(new DraftRequest { Request = "x", RefineSpecPath = "a.json", Youtube = "https://youtu.be/x" }));
        Assert.Equal("prompt mode needs the pasted answer", await Message(new DraftRequest { Request = "x", Provider = "prompt" }));
    }
}
