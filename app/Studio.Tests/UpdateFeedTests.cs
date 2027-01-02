using Xunit;

namespace Gp200.Replica;

public sealed class UpdateFeedTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-updates-").FullName;
    public void Dispose() => Directory.Delete(folder, recursive: true);

    const string Contents = """
        [{"name":"_OLD","type":"dir"},{"name":"GP200_Custom_0.8.4_R1.html","type":"file"},
         {"name":"GP200_Custom_0.8.4_R2.html","type":"file"},{"name":"GP200_Custom_0.8.10.html","type":"file"},
         {"name":"Custom_0.9.0.html","type":"file"},{"name":"GP200_Custom_0.9.0.html","type":"dir"},
         {"name":"GP200_Custom_1.0_R1.html.zip","type":"file"},{"name":"README.md","type":"file"}]
        """;

    const string Releases = """
        [{"tag_name":"0.9.0-beta","draft":false,"prerelease":true,"html_url":"https://github.com/x/beta"},
         {"tag_name":"v0.8.10","draft":false,"prerelease":false,"html_url":"https://github.com/x/0.8.10"},
         {"tag_name":"1.0.0","draft":true,"prerelease":false,"html_url":"https://github.com/x/draft"},
         {"tag_name":"0.8.4","draft":false,"prerelease":false,"html_url":"https://github.com/x/0.8.4"}]
        """;

    [Fact]
    public void The_newest_firmware_patcher_is_picked_by_version_then_revision()
    {
        var latest = UpdateFeed.LatestFirmware(Contents);
        Assert.NotNull(latest);
        Assert.Equal("GP200_Custom_0.8.10.html", latest.FileName);
        Assert.Equal("Custom 0.8.10", latest.Label);
        Assert.True(UpdateFeed.FirmwareFrom("GP200_Custom_0.8.4_R2.html")! > UpdateFeed.FirmwareFrom("GP200_Custom_0.8.4_R1.html")!);
        Assert.Equal("Custom 0.8.4 R2", UpdateFeed.FirmwareFrom("GP200_Custom_0.8.4_R2.html")!.Label);
        Assert.Null(UpdateFeed.FirmwareFrom("../GP200_Custom_9.0.html"));
        Assert.Null(UpdateFeed.LatestFirmware("{\"message\":\"API rate limit exceeded\"}"));
        Assert.Equal("https://raw.githubusercontent.com/Goaltoday/GP-200-FIRMWARE-MODS/main/GP200_Custom_0.8.10.html", UpdateFeed.PatcherUrl(latest).ToString());
    }

    [Fact]
    public void The_newest_editor_release_ignores_drafts_and_prereleases()
    {
        var latest = UpdateFeed.LatestEditor(Releases);
        Assert.NotNull(latest);
        Assert.Equal(new Version(0, 8, 10), latest.Version);
        Assert.Equal("https://github.com/x/0.8.10", latest.Url);
    }

    sealed class Web(Dictionary<string, string> pages)
    {
        public List<string> Requests { get; } = [];
        public bool Fail { get; set; }
        public Task<string> Get(Uri uri, CancellationToken token)
        {
            Requests.Add(uri.ToString());
            if (Fail) throw new HttpRequestException("offline");
            return Task.FromResult(pages.First(p => uri.ToString().Contains(p.Key, StringComparison.Ordinal)).Value);
        }
    }

    UpdateChecker Checker(Web web, DateTime now) => new(web.Get, Path.Combine(folder, "updates.json"), () => now);
    static Web Feeds() => new(new() { ["GP-200-FIRMWARE-MODS"] = Contents, ["GP200_Custom_Editor"] = Releases });

    [Fact]
    public async Task A_newer_firmware_and_editor_are_reported_and_notified_once_per_version()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var web = Feeds();
        var notice = await Checker(web, now).CheckAsync(force: false);
        Assert.NotNull(notice);
        Assert.Equal("Custom 0.8.10", notice.Firmware!.Label);
        Assert.Equal(new Version(0, 8, 10), notice.Editor!.Version);
        Assert.True(notice.NotifyFirmware);
        Assert.True(notice.NotifyEditor);

        // A later forced check still reports both versions, but the system notification is not repeated.
        var again = await Checker(web, now.AddHours(1)).CheckAsync(force: true);
        Assert.Equal("Custom 0.8.10", again!.Firmware!.Label);
        Assert.False(again.NotifyFirmware);
        Assert.False(again.NotifyEditor);
    }

    [Fact]
    public async Task Nothing_is_reported_when_the_installed_versions_are_current()
    {
        var web = new Web(new()
        {
            ["GP-200-FIRMWARE-MODS"] = """[{"name":"GP200_Custom_0.8.4_R1.html","type":"file"}]""",
            ["GP200_Custom_Editor"] = """[{"tag_name":"0.8.4","draft":false,"prerelease":false,"html_url":"u"}]""",
        });
        var notice = await Checker(web, DateTime.UtcNow).CheckAsync(force: true);
        Assert.NotNull(notice);
        Assert.Null(notice.Firmware);
        Assert.Null(notice.Editor);
    }

    [Fact]
    public async Task Checks_run_at_most_once_a_day_unless_forced_and_failures_are_silent()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var web = Feeds();
        await Checker(web, now).CheckAsync(force: false);
        Assert.Equal(2, web.Requests.Count);
        Assert.Null(await Checker(web, now.AddHours(23)).CheckAsync(force: false));
        Assert.Equal(2, web.Requests.Count);
        await Checker(web, now.AddHours(25)).CheckAsync(force: false);
        Assert.Equal(4, web.Requests.Count);

        MacText.SetLanguage("es", persist: false);
        web.Fail = true;
        var checker = Checker(web, now.AddDays(3));
        Assert.Null(await checker.CheckAsync(force: true));
        Assert.Equal("No se pudo buscar actualizaciones: offline", checker.LastError);
    }

    [Fact]
    public async Task Marking_a_firmware_as_installed_stops_reporting_it()
    {
        var web = Feeds();
        var checker = Checker(web, DateTime.UtcNow);
        checker.MarkInstalled(UpdateFeed.FirmwareFrom("GP200_Custom_0.8.10.html")!);
        Assert.Equal("Custom 0.8.10", checker.InstalledFirmware.Label);
        var notice = await Checker(web, DateTime.UtcNow).CheckAsync(force: true);
        Assert.Null(notice!.Firmware);
    }

    static DetectedFirmware Pedal(bool? sceneNames) => DetectedFirmware.Custom(FirmwareFlags.SceneSnapshot, 1024, true, true, 7, [], sceneNames);

    const string Feed085 = """[{"name":"GP200_Custom_0.8.4_R1.html","type":"file"},{"name":"GP200_Custom_0.8.5_R1.html","type":"file"}]""";
    const string Feed090 = """[{"name":"GP200_Custom_0.8.5.html","type":"file"},{"name":"GP200_Custom_0.9.0.html","type":"file"}]""";
    static Web FeedOf(string firmware) => new(new() { ["GP-200-FIRMWARE-MODS"] = firmware, ["GP200_Custom_Editor"] = "[]" });

    [Fact]
    public async Task A_pedal_detected_with_the_0_8_5_capabilities_counts_as_Custom_0_8_5_installed()
    {
        var web = FeedOf(Feed085);
        var checker = Checker(web, DateTime.UtcNow);
        Assert.NotNull((await checker.CheckAsync(force: true))!.Firmware); // before connecting: 0.8.5 looks new
        Assert.True(checker.ObserveDetected(Pedal(sceneNames: true)));
        Assert.Equal("Custom 0.8.5", checker.MarkedFirmware!.Label);
        // The revision is unknown (the protocol has no version): 0.8.5 R1 is not "newer" than what the pedal runs.
        Assert.Null((await Checker(web, DateTime.UtcNow).CheckAsync(force: true))!.Firmware);
    }

    [Fact]
    public async Task A_pedal_detected_as_0_8_4_or_not_conclusively_keeps_the_offer()
    {
        var web = FeedOf(Feed085);
        var checker = Checker(web, DateTime.UtcNow);
        Assert.False(checker.ObserveDetected(Pedal(sceneNames: false)));
        Assert.False(checker.ObserveDetected(Pedal(sceneNames: null)));
        Assert.False(checker.ObserveDetected(DetectedFirmware.NotDetected("no answer", [])));
        Assert.Null(checker.MarkedFirmware);
        Assert.Equal("Custom 0.8.5 R1", (await checker.CheckAsync(force: true))!.Firmware!.Label);
    }

    [Fact]
    public async Task A_detected_0_8_5_pedal_still_gets_the_offer_for_a_newer_firmware()
    {
        var web = FeedOf(Feed090);
        var checker = Checker(web, DateTime.UtcNow);
        Assert.True(checker.ObserveDetected(Pedal(sceneNames: true)));
        Assert.Equal("Custom 0.9.0", (await checker.CheckAsync(force: true))!.Firmware!.Label);
    }

    [Fact]
    public void Detection_never_lowers_a_version_the_user_marked()
    {
        var checker = Checker(Feeds(), DateTime.UtcNow);
        checker.MarkInstalled(UpdateFeed.FirmwareFrom("GP200_Custom_0.8.10.html")!);
        Assert.False(checker.ObserveDetected(Pedal(sceneNames: true)));
        Assert.Equal("Custom 0.8.10", checker.MarkedFirmware!.Label);
    }

    [Fact]
    public async Task A_version_the_user_marks_later_is_compared_as_written()
    {
        var web = FeedOf(Feed085);
        var checker = Checker(web, DateTime.UtcNow);
        Assert.True(checker.ObserveDetected(Pedal(sceneNames: true)));
        checker.MarkInstalled(UpdateFeed.FirmwareFrom("GP200_Custom_0.8.5.html")!); // an explicit mark: R1 is newer again
        Assert.Equal("Custom 0.8.5 R1", (await Checker(web, DateTime.UtcNow).CheckAsync(force: true))!.Firmware!.Label);
    }

    [Fact]
    public async Task Automatic_checks_can_be_turned_off_and_on_but_check_now_always_works()
    {
        var now = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
        var web = Feeds();
        var checker = Checker(web, now);
        Assert.True(checker.AutoCheck); // on by default
        checker.AutoCheck = false;
        Assert.False(Checker(web, now).AutoCheck); // remembered
        Assert.Null(await Checker(web, now).CheckAsync(force: false));
        Assert.Empty(web.Requests); // nothing goes to the network while off
        Assert.NotNull(await Checker(web, now).CheckAsync(force: true)); // "Buscar ahora"
        Assert.Equal(2, web.Requests.Count);
        Checker(web, now).AutoCheck = true;
        Assert.NotNull(await Checker(web, now.AddDays(2)).CheckAsync(force: false));
        Assert.Equal(4, web.Requests.Count);
    }
}
