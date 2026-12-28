// Port of gp-200-presets/tools/suggest.mjs (minus the CLI): AI draft of a song spec, validated by the song rules.
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Ai.Audio;
using Gp200.Ai.Song;

namespace Gp200.Ai.Providers;

/// <summary>One draft or refine request, mirroring the suggest.mjs options.</summary>
public sealed record DraftRequest
{
    /// <summary>"Song - Artist" for a new draft, or the player's feedback when <see cref="RefineSpecPath"/> is set.</summary>
    public required string Request { get; init; }
    public string Provider { get; init; } = "gemini";
    public string? Model { get; init; }
    public string? AudioPath { get; init; }
    public string? Youtube { get; init; }
    public string? Section { get; init; }
    public string? RefineSpecPath { get; init; }
    /// <summary>Prompt mode only: the answer pasted from a chat.</summary>
    public string? ResponseText { get; init; }
    public string? OutPath { get; init; }
    /// <summary>Folder that receives <c>ai/&lt;file&gt;.json</c> when <see cref="OutPath"/> is not set.</summary>
    public string SongsDirectory { get; init; } = "songs";
    /// <summary>Optional key from the UI; otherwise the provider's environment variable is used. Never written or logged.</summary>
    public string? ApiKey { get; init; }

    /// <summary>The generated record ToString would print <see cref="ApiKey"/>; never include it.</summary>
    public override string ToString() => $"DraftRequest {{ Provider = {Provider}, Request = {Request} }}";
}

public sealed record DraftResult(string OutPath, JsonObject Spec, string SongName, string Provider, string Model, int Attempts, bool Refined);

public sealed class AiDraftService
{
    public const int MaxAttempts = 3;
    // Gemini caps the whole inline request at 20 MB; base64 adds a third, and the prompt needs room too.
    const int MaxInlineAudio = 14 * 1024 * 1024;
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(180);
    static readonly string[] AudioTypes = [".mp3", ".wav", ".m4a", ".aac", ".flac", ".ogg"];

    public static readonly IReadOnlyDictionary<string, (string? Key, string Model, string? Base)> Providers = new Dictionary<string, (string?, string, string?)>
    {
        ["gemini"] = ("GEMINI_API_KEY", "gemini-helium", "https://generativelanguage.googleapis.com/v1beta"),
        ["claude"] = ("ANTHROPIC_API_KEY", "claude-opus-5-6", "https://api.anthropic.com/v1"),
        ["openai"] = ("OPENAI_API_KEY", "gpt-6.3-astra", "https://api.openai.com/v1"),
        ["prompt"] = (null, "manual", null),
    };

    readonly HttpClient http;
    readonly Func<string, string?> environment;

    /// <param name="environment">Reads API keys and GP200_AI_ENDPOINT; defaults to the process environment.</param>
    /// <remarks>The HTTP client is not injectable: it must never follow redirects (only Authorization is dropped on a
    /// redirect, x-api-key / x-goog-api-key would reach the other host) and must keep the timeout.</remarks>
    public AiDraftService(Func<string, string?>? environment = null)
    {
        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = RequestTimeout };
        this.environment = environment ?? Environment.GetEnvironmentVariable;
    }

    // ---------- validation of the request (same order and messages as parseArgs) ----------

    static void Validate(DraftRequest r)
    {
        if (!Providers.ContainsKey(r.Provider)) throw new SongException($"unknown provider \"{r.Provider}\"");
        if (string.IsNullOrEmpty(r.Request)) throw new SongException(r.RefineSpecPath is null ? "missing \"<song - artist>\"" : "missing \"<feedback>\"");
        if (r.RefineSpecPath is not null && (r.AudioPath is not null || r.Youtube is not null || r.Section is not null))
            throw new SongException("--refine cannot be combined with --audio, --youtube or --section");
        if (r.Youtube is not null && r.AudioPath is not null) throw new SongException("use --youtube or --audio, not both");
        if (r.Youtube is not null && r.Provider != "gemini") throw new SongException("--youtube needs --provider gemini");
        if (r.Section is not null && r.Youtube is null && r.AudioPath is null) throw new SongException("--section needs --audio or --youtube");
        if (r.Section is not null) AudioAnalysis.ParseSection(r.Section);
        if (r.ResponseText is not null && r.Provider != "prompt") throw new SongException("--response needs --provider prompt");
    }

    // ---------- endpoint and HTTP ----------

    string Endpoint(string provider, string path)
    {
        var overrideUrl = environment("GP200_AI_ENDPOINT");
        if (overrideUrl is null) return $"{Providers[provider].Base}/{path}";
        string? host = Uri.TryCreate(overrideUrl, UriKind.Absolute, out var uri) ? uri.Host : null;
        if (host is not ("127.0.0.1" or "localhost" or "[::1]" or "::1")) throw new SongException("GP200_AI_ENDPOINT must point to localhost (it is for tests only)");
        return $"{overrideUrl}/{path}";
    }

    async Task<JsonObject> PostAsync(string provider, string url, IReadOnlyDictionary<string, string> headers, JsonObject body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body.ToJsonString(Prompts.JsStringify), Encoding.UTF8, "application/json") };
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, token);
        }
        catch (TaskCanceledException) when (!token.IsCancellationRequested)
        {
            throw new SongException($"{provider} request failed: timed out");
        }
        catch (HttpRequestException err)
        {
            // Fixed wording only: library messages can echo header values.
            string code = err.HttpRequestError switch
            {
                HttpRequestError.ConnectionError => " (ECONNREFUSED)",
                HttpRequestError.NameResolutionError => " (ENOTFOUND)",
                _ => "",
            };
            throw new SongException($"{provider} request failed: network error{code}");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new SongException($"{provider} request failed: HTTP {(int)response.StatusCode}");
            try
            {
                return JsonNode.Parse(await response.Content.ReadAsStringAsync(token))!.AsObject();
            }
            catch (Exception err) when (err is JsonException or InvalidOperationException or NullReferenceException)
            {
                throw new SongException($"{provider} returned a response that is not JSON");
            }
        }
    }

    async Task<string> AskAsync(string provider, string model, string key, string text, JsonObject? recording, CancellationToken token)
    {
        switch (provider)
        {
            case "claude":
            {
                var data = await PostAsync("claude", Endpoint("claude", "messages"), new Dictionary<string, string> { ["x-api-key"] = key, ["anthropic-version"] = "2026-10-21" }, new JsonObject
                {
                    ["model"] = model,
                    ["max_tokens"] = 16000,
                    ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = text }),
                    ["output_config"] = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = Prompts.ClaudeSchema() } },
                }, token);
                string? stop = data["stop_reason"]?.GetValue<string>();
                if (stop is "max_tokens" or "refusal") throw new SongException($"claude stopped: {stop}");
                var last = (data["content"] as JsonArray ?? []).OfType<JsonObject>().LastOrDefault(b => b["type"]?.GetValue<string>() == "text");
                return last?["text"]?.GetValue<string>() ?? throw new SongException("claude returned no text");
            }
            case "openai":
            {
                var data = await PostAsync("openai", Endpoint("openai", "responses"), new Dictionary<string, string> { ["authorization"] = $"Bearer {key}" }, new JsonObject
                {
                    ["model"] = model,
                    ["input"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = text }),
                    ["text"] = new JsonObject { ["format"] = new JsonObject { ["type"] = "json_schema", ["name"] = "gp200_song", ["strict"] = true, ["schema"] = Prompts.DraftSchema() } },
                }, token);
                if (data["status"]?.GetValue<string>() == "incomplete") throw new SongException($"openai stopped: {data["incomplete_details"]?["reason"]?.GetValue<string>() ?? "incomplete"}");
                var parts = (data["output"] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(o => o["type"]?.GetValue<string>() == "message")
                    .SelectMany(o => (o["content"] as JsonArray ?? []).OfType<JsonObject>()).ToList();
                var refusal = parts.FirstOrDefault(p => p["type"]?.GetValue<string>() == "refusal");
                if (refusal is not null) throw new SongException($"openai refused: {refusal["refusal"]?.GetValue<string>()}");
                var output = parts.FirstOrDefault(p => p["type"]?.GetValue<string>() == "output_text");
                return output?["text"]?.GetValue<string>() ?? throw new SongException("openai returned no text");
            }
            case "gemini":
            {
                var input = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
                if (recording is not null) input.Add(recording.DeepClone());
                var data = await PostAsync("gemini", Endpoint("gemini", "interactions"), new Dictionary<string, string> { ["x-goog-api-key"] = key, ["Api-Revision"] = "2026-05-20" }, new JsonObject
                {
                    ["model"] = model,
                    ["input"] = input,
                    ["response_format"] = new JsonObject { ["type"] = "text", ["mime_type"] = "application/json", ["schema"] = Prompts.DraftSchema() },
                }, token);
                string? status = data["status"]?.GetValue<string>();
                if (status is "failed" or "incomplete" or "cancelled") throw new SongException($"gemini stopped: {status}");
                if (data["output_text"] is JsonValue v && Js.IsString(v)) return v.GetValue<string>();
                var step = (data["steps"] as JsonArray ?? []).OfType<JsonObject>().LastOrDefault(s => s["type"]?.GetValue<string>() == "model_output");
                var part = (step?["content"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(c => Js.IsString(c["text"]));
                return part?["text"]?.GetValue<string>() ?? throw new SongException("gemini returned no text");
            }
            default:
                throw new SongException($"unknown provider \"{provider}\"");
        }
    }

    // ---------- recording, refine and output paths ----------

    sealed record Recording(JsonObject? Part, string? Measured, AudioFeatures? Features);

    static Recording RecordingFor(DraftRequest r)
    {
        var section = r.Section is null ? null : AudioAnalysis.ParseSection(r.Section);
        if (r.Youtube is not null) return new(new JsonObject { ["type"] = "video", ["uri"] = r.Youtube }, r.Section is null ? null : $"Focus on {r.Section} of the video.", null);
        if (r.AudioPath is null) return new(null, null, null);
        string ext = Path.GetExtension(r.AudioPath).ToLowerInvariant();
        if (!AudioTypes.Contains(ext)) throw new SongException($"unsupported audio type {(ext.Length > 0 ? ext : "(none)")}; use {string.Join(" ", AudioTypes)}");
        var features = AudioAnalysis.MeasureAudio(AudioAnalysis.DecodeAudio(r.AudioPath, section));
        string measured = AudioAnalysis.DescribeFeatures(features, r.Section);
        if (r.Provider != "gemini") return new(null, measured, features);
        var wav = AudioAnalysis.SectionWav(r.AudioPath, section);
        if (wav.Length > MaxInlineAudio) throw new SongException("the audio section is over 14 MB as WAV; use a shorter --section");
        return new(new JsonObject { ["type"] = "audio", ["data"] = Convert.ToBase64String(wav), ["mime_type"] = "audio/wav" }, measured, features);
    }

    static (JsonObject Spec, JsonObject Song) ReadRefine(string path)
    {
        JsonObject? spec;
        try
        {
            spec = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
        }
        catch (Exception err) when (err is IOException or UnauthorizedAccessException or JsonException)
        {
            spec = null;
        }
        if (spec is null) throw new SongException($"could not read {path}");
        int count = spec["songs"] is JsonArray songs ? songs.Count : 0;
        if (count != 1 || spec["songs"]![0] is not JsonObject) throw new SongException($"--refine needs a spec with one song ({path} has {count})");
        return (spec, (JsonObject)spec["songs"]![0]!);
    }

    /// <summary>Next free "&lt;name&gt;-rN.json" next to the refined file, chosen before any billed request.</summary>
    public static string NextRefinePath(string path)
    {
        string stem = System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(path, "\\.json$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "-r\\d+$", "");
        for (int n = 1; ; n++) if (!Path.Exists($"{stem}-r{n}.json")) return $"{stem}-r{n}.json";
    }

    static JsonObject FeaturesJson(AudioFeatures f) => new()
    {
        ["durationSec"] = f.DurationSec,
        ["rmsDb"] = f.RmsDb,
        ["peakDb"] = f.PeakDb,
        ["crestDb"] = f.CrestDb,
        ["centroidHz"] = f.CentroidHz,
        ["bandsDb"] = new JsonObject(f.BandsDb.Select(b => new KeyValuePair<string, JsonNode?>(b.Key, b.Value))),
    };

    /// <summary>The prompt that prompt mode shows to the user (prompt text plus the JSON schema).</summary>
    public string PromptFor(DraftRequest r)
    {
        Validate(r);
        var (prompt, _, _, _) = Prepare(r);
        return $"{prompt}\n\nJSON schema:\n{Prompts.DraftSchema().ToJsonString(new JsonSerializerOptions(Prompts.JsStringify) { WriteIndented = true })}\n";
    }

    (string Prompt, Recording Recording, (JsonObject Spec, JsonObject Song)? Original, string Request) Prepare(DraftRequest r)
    {
        var recording = RecordingFor(r);
        (JsonObject Spec, JsonObject Song)? original = r.RefineSpecPath is null ? null : ReadRefine(r.RefineSpecPath);
        string request = original is { } o
            ? o.Song["source"]?["request"]?.GetValue<string>() ?? $"{Js.Text(o.Song["song"] ?? o.Song["name"])} - {Js.Text(o.Spec["artist"])}"
            : r.Request;
        string prompt;
        if (original is { } refine)
        {
            var notes = string.Join(" ", (refine.Spec["notes"] as JsonArray ?? []).Select(n => n?.GetValue<string>() ?? "").Where(n => !n.StartsWith("AI draft (", StringComparison.Ordinal)));
            prompt = Prompts.RefinePrompt(Prompts.BasePrompt(request, false, null), Prompts.ToDraft(refine.Song, notes), r.Request);
        }
        else
        {
            prompt = Prompts.BasePrompt(request, recording.Part is not null || recording.Features is not null, recording.Measured);
        }
        return (prompt, recording, original, request);
    }

    // ---------- main flow ----------

    public async Task<DraftResult> RunAsync(DraftRequest r, CancellationToken token = default)
    {
        Validate(r);
        // Refuse an existing output before any billed request.
        if (r.OutPath is not null && Path.Exists(r.OutPath)) throw new SongException($"{r.OutPath} already exists; choose another --out");
        var (prompt, recording, original, request) = Prepare(r);
        string model = r.Model ?? Providers[r.Provider].Model;
        string? fixedOut = r.OutPath ?? (original is not null ? NextRefinePath(r.RefineSpecPath!) : null);

        JsonObject? song = null;
        int attempts = 0;
        if (r.Provider == "prompt")
        {
            attempts = 1;
            song = Draft.Check(r.ResponseText ?? throw new SongException("prompt mode needs the pasted answer"));
        }
        else
        {
            string keyName = Providers[r.Provider].Key!;
            string key = r.ApiKey ?? environment(keyName) ?? "";
            if (key.Length == 0) throw new SongException($"{keyName} is not set");
            string text = prompt;
            string? lastError = null;
            while (song is null && attempts < MaxAttempts)
            {
                attempts++;
                string answer = await AskAsync(r.Provider, model, key, text, recording.Part, token);
                try
                {
                    song = Draft.Check(answer);
                }
                catch (Exception err) when (err is not OperationCanceledException)
                {
                    lastError = err.Message;
                    text = Prompts.RepairPrompt(prompt, answer, lastError);
                }
            }
            if (song is null) throw new SongException($"AI draft still invalid after {MaxAttempts} attempts: {lastError}");
        }

        string outPath = fixedOut ?? Path.Combine(r.SongsDirectory, "ai", $"{song["file"]!.GetValue<string>()}.json");
        var notes = song["notes"]?.GetValue<string>();
        song.Remove("notes");
        var source = original?.Song["source"] is JsonObject previous ? (JsonObject)previous.DeepClone() : new JsonObject();
        source["type"] = "ai-draft";
        source["provider"] = r.Provider;
        source["model"] = model;
        source["request"] = request;
        if (original is not null)
        {
            source["refinedFrom"] = r.RefineSpecPath;
            source["feedback"] = r.Request;
        }
        if (r.Youtube is not null || r.AudioPath is not null) source["recording"] = r.Youtube ?? r.AudioPath;
        if (r.Section is not null) source["section"] = r.Section;
        if (recording.Features is not null) source["features"] = FeaturesJson(recording.Features);
        song["source"] = source;

        string artist = original?.Spec["artist"]?.GetValue<string>()
            ?? (request.Contains(" - ", StringComparison.Ordinal) ? string.Join(" - ", request.Split(" - ").Skip(1)) : "AI draft");
        var specNotes = new JsonArray($"AI draft ({r.Provider}, {model}): not researched. Check the tone by ear before using it live.");
        if (!string.IsNullOrEmpty(notes)) specNotes.Add(notes);
        var spec = new JsonObject { ["artist"] = artist, ["author"] = Draft.Author, ["notes"] = specNotes, ["songs"] = new JsonArray(song) };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        try
        {
            // CreateNew: never replace a file (or follow a symlink) that appeared since the start.
            await using var stream = new FileStream(outPath, FileMode.CreateNew, FileAccess.Write);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(spec.ToJsonString(new JsonSerializerOptions(Prompts.JsStringify) { WriteIndented = true }) + "\n"), token);
        }
        catch (IOException) when (Path.Exists(outPath))
        {
            throw new SongException($"{outPath} already exists; choose another --out");
        }
        return new DraftResult(outPath, spec, song["name"]!.GetValue<string>(), r.Provider, model, attempts, original is not null);
    }
}
