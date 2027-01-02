using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gp200.Replica;

/// <summary>Versions this Mac port is built on.</summary>
internal static class AppVersion
{
    /// <summary>Goaltoday editor release merged into the port.</summary>
    internal static readonly Version UpstreamEditor = new(0, 8, 4);
    /// <summary>Custom firmware the port targets; assumed installed until the user marks another one.</summary>
    internal const string TargetFirmwareFile = "GP200_Custom_0.8.4_R1.html";
}

/// <summary>One Goaltoday Custom firmware patcher (an HTML file at the root of the firmware repository).</summary>
internal sealed record FirmwareRelease(Version Version, int Revision, string FileName) : IComparable<FirmwareRelease>
{
    internal string Label => Revision > 0 ? $"Custom {Version} R{Revision}" : $"Custom {Version}";
    public int CompareTo(FirmwareRelease? other) =>
        other is null ? 1 : Version.CompareTo(other.Version) is var c and not 0 ? c : Revision.CompareTo(other.Revision);
    public static bool operator >(FirmwareRelease a, FirmwareRelease b) => a.CompareTo(b) > 0;
    public static bool operator <(FirmwareRelease a, FirmwareRelease b) => a.CompareTo(b) < 0;
}

internal sealed record EditorRelease(Version Version, string Tag, string Url);

/// <summary>Reads the GitHub listings of Goaltoday's firmware and editor repositories.</summary>
internal static class UpdateFeed
{
    internal const string FirmwareRepo = "Goaltoday/GP-200-FIRMWARE-MODS";
    internal const string EditorRepo = "Goaltoday/GP200_Custom_Editor";
    internal static readonly Uri FirmwareListing = new($"https://api.github.com/repos/{FirmwareRepo}/contents/");
    internal static readonly Uri EditorReleases = new($"https://api.github.com/repos/{EditorRepo}/releases?per_page=20");
    internal static readonly Uri FirmwarePage = new($"https://github.com/{FirmwareRepo}");
    internal static readonly Uri ValetonPage = new("https://www.valeton.net/product/gp-200/");

    static readonly Regex FirmwareFile = new(@"^GP200_Custom_(\d+(?:\.\d+){1,3})(?:_R(\d+))?\.html$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    static readonly Regex Tag = new(@"^v?(\d+(?:\.\d+){1,3})$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The release named by a patcher file, or null for any other name (paths included).</summary>
    internal static FirmwareRelease? FirmwareFrom(string fileName)
    {
        var m = FirmwareFile.Match(fileName);
        if (!m.Success) return null;
        int revision = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        return new FirmwareRelease(Version.Parse(m.Groups[1].Value), revision, fileName);
    }

    /// <summary>Newest patcher in a GitHub "contents" listing; null when the listing is not one (rate limit, error).</summary>
    internal static FirmwareRelease? LatestFirmware(string contentsJson)
    {
        using var doc = JsonDocument.Parse(contentsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        return doc.RootElement.EnumerateArray()
            .Where(e => e.TryGetProperty("type", out var t) && t.GetString() == "file" && e.TryGetProperty("name", out _))
            .Select(e => FirmwareFrom(e.GetProperty("name").GetString() ?? ""))
            .OfType<FirmwareRelease>()
            .Max();
    }

    /// <summary>Newest published (not draft, not pre-release) editor release with a numeric tag.</summary>
    internal static EditorRelease? LatestEditor(string releasesJson)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        EditorRelease? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Flag(r, "draft") || Flag(r, "prerelease")) continue;
            string tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var m = Tag.Match(tag);
            if (!m.Success) continue;
            var version = Version.Parse(m.Groups[1].Value);
            string url = r.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            if (best is null || version > best.Version) best = new EditorRelease(version, tag, url);
        }
        return best;
    }

    static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    internal static Uri PatcherUrl(FirmwareRelease release) =>
        new($"https://raw.githubusercontent.com/{FirmwareRepo}/main/{Uri.EscapeDataString(release.FileName)}");

    static readonly Lazy<HttpClient> Client = new(() =>
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GP200-Mac-Editor", AppVersion.UpstreamEditor.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    });

    /// <summary>Plain HTTPS GET used by the app (GitHub needs a User-Agent).</summary>
    internal static Task<string> GetAsync(Uri uri, CancellationToken token) => Client.Value.GetStringAsync(uri, token);
}

internal sealed record UpdateNotice(FirmwareRelease? Firmware, EditorRelease? Editor, bool NotifyFirmware, bool NotifyEditor);

/// <summary>Looks for newer Custom firmware and editor releases, at most once a day, remembering what was already notified.</summary>
internal sealed class UpdateChecker(Func<Uri, CancellationToken, Task<string>> get, string statePath, Func<DateTime> utcNow)
{
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    internal UpdateChecker() : this(UpdateFeed.GetAsync, Path.Combine(AppPaths.Root, "updates.json"), () => DateTime.UtcNow) { }

    sealed record State
    {
        public DateTime? LastCheckUtc { get; init; }
        public string? InstalledFirmware { get; init; }
        /// <summary>InstalledFirmware came from the connected pedal's capabilities, not from the user: its revision is unknown.</summary>
        public bool InstalledFromPedal { get; init; }
        public string? NotifiedFirmware { get; init; }
        public string? NotifiedEditor { get; init; }
        /// <summary>Automatic launch checks; on unless the user turns them off.</summary>
        public bool AutoCheck { get; init; } = true;
    }

    State Load()
    {
        try { return File.Exists(statePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(statePath)) ?? new() : new(); }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    void Save(State state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        File.WriteAllText(statePath, JsonSerializer.Serialize(state));
    }

    internal string? LastError { get; private set; }

    /// <summary>When off, launch checks never touch the network; "Buscar ahora" (force) still works.</summary>
    internal bool AutoCheck
    {
        get => Load().AutoCheck;
        set => Save(Load() with { AutoCheck = value });
    }

    /// <summary>The version the user marked as installed, or null when never marked.</summary>
    internal FirmwareRelease? MarkedFirmware => UpdateFeed.FirmwareFrom(Load().InstalledFirmware ?? "");

    /// <summary>Baseline for notices: the marked version, else the firmware this port targets.</summary>
    internal FirmwareRelease InstalledFirmware => MarkedFirmware ?? UpdateFeed.FirmwareFrom(AppVersion.TargetFirmwareFile)!;

    /// <summary>Newest patcher seen by the last successful check (newer or not).</summary>
    internal FirmwareRelease? LatestFirmware { get; private set; }

    internal void MarkInstalled(FirmwareRelease release) => Save(Load() with { InstalledFirmware = release.FileName, InstalledFromPedal = false });

    /// <summary>The first Custom release that answers the Scene name query (upstream SceneLabels); there is no version number in the protocol.</summary>
    internal static readonly Version SceneNamesVersion = new(0, 8, 5);

    /// <summary>
    /// A connected pedal that shows the 0.8.5 capabilities (Scene names) runs Custom 0.8.5 or later: records "Custom 0.8.5" like
    /// "Marcar como instalado" would, unless the user already marked that version or a newer one. A pedal without them (0.8.4,
    /// inconclusive, not Custom) changes nothing, so an older firmware still gets the offer. Returns true when it recorded.
    /// </summary>
    internal bool ObserveDetected(DetectedFirmware detected)
    {
        if (!detected.SupportsSceneNames) return false;
        var state = Load();
        if ((UpdateFeed.FirmwareFrom(state.InstalledFirmware ?? "") ?? UpdateFeed.FirmwareFrom(AppVersion.TargetFirmwareFile)!).Version >= SceneNamesVersion) return false;
        Save(state with { InstalledFirmware = $"GP200_Custom_{SceneNamesVersion}.html", InstalledFromPedal = true });
        return true;
    }

    /// <summary>
    /// Whether a patcher is newer than what is installed. A version recorded from the pedal has an unknown revision, so a
    /// revision of the same version (0.8.5 R1 on a 0.8.5 pedal) is not an update; a version the user marked is compared as written.
    /// </summary>
    internal bool IsNewer(FirmwareRelease release) =>
        release > InstalledFirmware && !(Load().InstalledFromPedal && release.Version == InstalledFirmware.Version);

    /// <summary>Null when skipped (checked less than 24 h ago) or failed (see <see cref="LastError"/>).</summary>
    internal async Task<UpdateNotice?> CheckAsync(bool force, CancellationToken token = default)
    {
        var state = Load();
        var now = utcNow();
        if (!force && !state.AutoCheck) return null;
        if (!force && state.LastCheckUtc is { } last && now - last < Interval) return null;
        FirmwareRelease? firmware;
        EditorRelease? editor;
        try
        {
            firmware = UpdateFeed.LatestFirmware(await get(UpdateFeed.FirmwareListing, token));
            editor = UpdateFeed.LatestEditor(await get(UpdateFeed.EditorReleases, token));
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            LastError = MacText.T("No se pudo buscar actualizaciones:") + $" {error.Message}";
            return null;
        }
        LastError = null;
        LatestFirmware = firmware;
        var newFirmware = firmware is not null && IsNewer(firmware) ? firmware : null;
        var newEditor = editor is not null && editor.Version > AppVersion.UpstreamEditor ? editor : null;
        var notice = new UpdateNotice(newFirmware, newEditor,
            newFirmware is not null && state.NotifiedFirmware != newFirmware.FileName,
            newEditor is not null && state.NotifiedEditor != newEditor.Tag);
        Save(state with
        {
            LastCheckUtc = now,
            NotifiedFirmware = newFirmware?.FileName ?? state.NotifiedFirmware,
            NotifiedEditor = newEditor?.Tag ?? state.NotifiedEditor,
        });
        return notice;
    }
}
