using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;
using static Gp200.Replica.SettingsAreaTests;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T5 (S7a): "En vivo" gets a Play View mode that mirrors the pedal's: the eight footswitches with their current assignments
/// (read through the Footswitch area's own host seam), their ON/OFF LED colors where the firmware has them, the active Scene and the Scene names. It is
/// read-only and reads again on connect, on entering the mode and after a Scene change. Fakes only: no MIDI is opened.
/// </summary>
[Collection("UiLanguage")]
public sealed class PlayViewTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    // ---------- the reader (the Footswitch area's read path) ----------

    sealed class FakeFootswitch : IFootswitchHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public bool IsMx42 { get; set; }
        public DeviceSettings State { get; set; } = Settings(fsTemplate: 1, footswitch: (t, v) => { for (int s = 0; s < 16; s++) v[20 + s] = (byte)(t == 1 ? s + 1 : t == 2 ? 7 : 0); });
        public SceneTable Table { get; set; } = new(new int[22], 0);
        public Exception? TableFails { get; set; }
        public int? SceneStatus { get; set; }
        public PedalFootswitchColors? Colors { get; set; }
        public Exception? ColorsFail { get; set; }
        public Exception? SettingsFail { get; set; }
        public List<string> Calls { get; } = [];

        public Task<bool> ConfirmAsync(string message) => throw new InvalidOperationException("Play View never asks: it does not write.");
        public Task<DeviceSettings> ReadSettingsAsync() { Calls.Add("settings"); return SettingsFail is { } fail ? Task.FromException<DeviceSettings>(fail) : Task.FromResult(State); }
        public Task<SceneTable> ReadSceneTableAsync() { Calls.Add("table"); return TableFails is { } fail ? Task.FromException<SceneTable>(fail) : Task.FromResult(Table); }
        public Task<int?> ReadSceneStatusAsync() { Calls.Add("status"); return Task.FromResult(SceneStatus); }
        public Task<int> SetSceneModeAsync(bool scenes) => throw new InvalidOperationException("write");
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change) => throw new InvalidOperationException("write");
        public Task<DeviceSettings> ResetTemplateAsync(int template) => throw new InvalidOperationException("write");
        public Task<SceneTable> SetSceneAsync(int slot, int action) => throw new InvalidOperationException("write");
        public Task<PedalFootswitchColors?> ReadColorsAsync() { Calls.Add("colors"); return ColorsFail is { } fail ? Task.FromException<PedalFootswitchColors?>(fail) : Task.FromResult(Colors); }
        public Task<PedalFootswitchColors> ApplyColorsAsync(PedalFootswitchColors before, byte[] pairs) => throw new InvalidOperationException("write");
    }

    static int[] SceneActions()
    {
        var actions = new int[22];
        // FS1 Scene A / Capture, FS2-FS4 Scene B-D, FS5-FS6 Scene E-F, FS7 BASE, FS8 the first block switch; FS2's HOLD inherits (63).
        int[] values = [27, 31, 28, 63, 29, 0, 30, 0, 47, 0, 48, 0, 35, 0, 36, 0];
        values.CopyTo(actions, 0);
        return actions;
    }

    [Fact]
    public async Task A_stock_template_lists_the_eight_footswitches_with_tap_and_hold_and_no_colors()
    {
        MacText.SetLanguage("es", persist: false);
        var data = await PlayViewReader.ReadAsync(new FakeFootswitch());
        Assert.Equal("Modo Stomp", data.Template);
        Assert.False(data.HasColors);
        Assert.Null(data.Notice);
        Assert.Equal(8, data.Tiles.Count);
        Assert.Equal(Enumerable.Range(1, 8), data.Tiles.Select(t => t.Number));
        // Template 1 holds slot + 1 as its action: FS1 TAP = action 1, HOLD = action 2, FS8 TAP = 15, HOLD = 16.
        Assert.Equal(UiText.T(DeviceSettings.Actions[1]), data.Tiles[0].Tap);
        Assert.Equal(UiText.T(DeviceSettings.Actions[2]), data.Tiles[0].Hold);
        Assert.Equal(UiText.T(DeviceSettings.Actions[15]), data.Tiles[7].Tap);
        Assert.Equal(UiText.T(DeviceSettings.Actions[16]), data.Tiles[7].Hold);
        Assert.All(data.Tiles, t => { Assert.Null(t.On); Assert.Null(t.Off); Assert.Null(t.Scene); });
    }

    [Fact]
    public async Task The_Scenes_template_shows_the_scene_each_footswitch_recalls_and_the_inherited_assignments()
    {
        MacText.SetLanguage("es", persist: false);
        var host = new FakeFootswitch { IsMx42 = true, Table = new(SceneActions(), 0), SceneStatus = 5 };
        var data = await PlayViewReader.ReadAsync(host);
        Assert.Equal("Escenas", data.Template);
        var tiles = data.Tiles;
        Assert.Equal(("Scene A", 0), (tiles[0].Tap, tiles[0].Scene));
        Assert.Equal(UiText.T("Capture"), tiles[0].Hold);
        Assert.Equal(("Scene B", 1), (tiles[1].Tap, tiles[1].Scene));
        Assert.Equal(("Scene D", 3), (tiles[3].Tap, tiles[3].Scene));
        Assert.Equal(("Scene E", 4), (tiles[4].Tap, tiles[4].Scene));   // the wide table: E-H exist
        Assert.Equal(("Scene F", 5), (tiles[5].Tap, tiles[5].Scene));
        Assert.True(tiles[6].IsBase);
        Assert.Equal("BASE", tiles[6].Tap);
        Assert.Equal("01 Bloque", tiles[7].Tap);
        Assert.Null(tiles[7].Scene);
        // FS2's HOLD stores 63 (upstream 0.8.5 no longer writes "Inherit"): shown as the User template's assignment.
        Assert.Equal("Usuario · " + UiText.T(DeviceSettings.Actions[7]), tiles[1].Hold);
        Assert.Null(data.Notice);
    }

    [Fact]
    public async Task Colors_appear_only_where_the_firmware_has_them_and_each_switch_gets_its_own_pair()
    {
        MacText.SetLanguage("es", persist: false);
        var pairs = new byte[8];
        pairs[0] = (1 << 4) | 5; // ON Azul, OFF Apagado
        pairs[1] = (9 << 4) | 2; // ON Rojo, OFF Auto
        var host = new FakeFootswitch { IsMx42 = true, Table = new(SceneActions(), 0), SceneStatus = 5, Colors = new PedalFootswitchColors(pairs, 0) };
        var data = await PlayViewReader.ReadAsync(host);
        Assert.True(data.HasColors);
        Assert.Equal(("Azul", 0x75b9ffu), (data.Tiles[0].On!.Name, data.Tiles[0].On!.Rgb));
        Assert.Equal("Apagado", data.Tiles[0].Off!.Name);
        Assert.Equal("Rojo", data.Tiles[1].On!.Name);
        Assert.Equal("Auto", data.Tiles[1].Off!.Name);
        Assert.Equal("Por defecto", data.Tiles[7].On!.Name);

        host.Colors = null; // Custom 0.8.4: the color read says "no colors"
        data = await PlayViewReader.ReadAsync(host);
        Assert.False(data.HasColors);
        Assert.All(data.Tiles, t => Assert.Null(t.On));
        Assert.Null(data.Notice);

        host.Colors = new PedalFootswitchColors(pairs, 1); // LED Colors is open on the pedal
        data = await PlayViewReader.ReadAsync(host);
        Assert.False(data.HasColors);
        Assert.Contains("LED Colors", data.Notice);
    }

    [Fact]
    public async Task Colors_are_asked_only_after_a_ready_wide_table_on_a_Custom_pedal()
    {
        MacText.SetLanguage("es", persist: false);
        var stock = new FakeFootswitch { IsMx42 = false, Colors = new PedalFootswitchColors(new byte[8], 0) };
        await PlayViewReader.ReadAsync(stock);
        Assert.DoesNotContain("colors", stock.Calls);
        Assert.DoesNotContain("table", stock.Calls);

        var narrow = new FakeFootswitch { IsMx42 = true, Table = new(new int[16], 0), Colors = new PedalFootswitchColors(new byte[8], 0) };
        await PlayViewReader.ReadAsync(narrow);
        Assert.DoesNotContain("colors", narrow.Calls);

        var notReady = new FakeFootswitch { IsMx42 = true, Table = new(new int[22], 1), Colors = new PedalFootswitchColors(new byte[8], 0), SceneStatus = 5 };
        var data = await PlayViewReader.ReadAsync(notReady);
        Assert.DoesNotContain("colors", notReady.Calls);
        Assert.All(data.Tiles, t => Assert.Equal("—", t.Tap)); // the Scenes template, but its table is not ready
        Assert.NotNull(data.Notice);
    }

    [Fact]
    public async Task A_failed_table_or_color_read_leaves_only_those_parts_out_and_a_failed_settings_read_throws()
    {
        MacText.SetLanguage("es", persist: false);
        var table = new FakeFootswitch { IsMx42 = true, TableFails = new IOException("la tabla no respondió") };
        var data = await PlayViewReader.ReadAsync(table);
        Assert.Equal("la tabla no respondió", data.Notice);
        Assert.Equal("Modo Stomp", data.Template); // the stock template still shows
        Assert.Equal(UiText.T(DeviceSettings.Actions[1]), data.Tiles[0].Tap);

        var colors = new FakeFootswitch { IsMx42 = true, Table = new(SceneActions(), 0), SceneStatus = 5, ColorsFail = new TimeoutException("sin respuesta") };
        data = await PlayViewReader.ReadAsync(colors);
        Assert.False(data.HasColors);
        Assert.Contains("sin respuesta", data.Notice);
        Assert.Equal("Scene A", data.Tiles[0].Tap);

        await Assert.ThrowsAsync<IOException>(() => PlayViewReader.ReadAsync(new FakeFootswitch { SettingsFail = new IOException("sin conexión") }));
    }

    // ---------- the view ----------

    sealed class FakeHost : ILiveHost
    {
        public LiveState State { get; set; } = new("Chocolate", null, [], LiveLink.Ready, null, 8);
        public PlayViewData? Data { get; set; } = SampleData();
        public Exception? Fails { get; set; }
        public int Reads { get; private set; }
        public List<int> Recalls { get; } = [];
        public Task RecallAsync(int scene) { Recalls.Add(scene); return Task.CompletedTask; }
        public Task<PlayViewData?> ReadPlayViewAsync()
        {
            Reads++;
            return Fails is { } fails ? Task.FromException<PlayViewData?>(fails) : Task.FromResult(Data);
        }
    }

    static PlayViewData SampleData(bool colors = true) => new("Escenas",
        [.. Enumerable.Range(0, 8).Select(i => new PlayViewTile(i + 1, i < 4 ? $"Scene {(char)('A' + i)}" : "Tuner", i == 0 ? "Capture" : "None", i < 4 ? i : null, false,
            colors ? new PlayViewLed(5, "Azul", 0x75b9ff) : null, colors ? new PlayViewLed(1, "Apagado", 0x080b10) : null))],
        colors, null);

    static (LiveStageView View, FakeHost Host) Open(FakeHost? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new FakeHost();
        var view = new LiveStageView(host) { PlayViewMinGap = TimeSpan.Zero };
        view.Show();
        view.Refresh();
        return (view, host);
    }

    static T Named<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string? TextOf(Visual root, string name) => Named<TextBlock>(root, name).Text;

    static void Toggle(LiveStageView view) => Named<Button>(view, "LivePlayView").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task The_mode_is_off_by_default_and_the_toggle_swaps_the_stage_for_the_pedals_view()
    {
        var (view, host) = Open();
        Assert.Equal("Play View", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LivePlayView")));
        Assert.False(Named<Control>(view, "LivePlayViewPanel").IsVisible);
        Assert.True(Named<Control>(view, "LiveStage").IsVisible);
        Assert.Equal(0, host.Reads); // nothing is read until the mode is on

        Toggle(view);
        await view.PlayViewIdle();
        Assert.True(Named<Control>(view, "LivePlayViewPanel").IsVisible);
        Assert.False(Named<Control>(view, "LiveStageRow").IsVisible);
        Assert.Equal(1, host.Reads);

        Toggle(view);
        Assert.False(Named<Control>(view, "LivePlayViewPanel").IsVisible);
        Assert.True(Named<Control>(view, "LiveStageRow").IsVisible);
        Assert.Equal(1, host.Reads);
        view.Close();
    }

    [AvaloniaFact]
    public async Task It_shows_the_eight_footswitches_with_their_labels_colors_and_the_active_scene_with_scene_names()
    {
        var host = new FakeHost();
        host.State = host.State with { Active = 1, SceneNames = ["Clean", "Lead", null, null, null, null, null, null] };
        var (view, _) = Open(host);
        Toggle(view);
        await view.PlayViewIdle();

        Assert.Equal("Escenas", TextOf(view, "PlayViewTemplate"));
        for (int i = 1; i <= 8; i++) Named<Border>(view, $"PlayViewTile{i}");
        Assert.Equal("Scene A", TextOf(view, "PlayViewTap1"));
        Assert.Equal("Capture", TextOf(view, "PlayViewHold1"));
        Assert.Equal("Tuner", TextOf(view, "PlayViewTap5"));
        Assert.True(Named<Border>(view, "PlayViewOn1").IsVisible);
        Assert.True(Named<Border>(view, "PlayViewOff1").IsVisible);
        Assert.Equal(0xff75b9ffu, ((Avalonia.Media.ISolidColorBrush)Named<Border>(view, "PlayViewOn1").Background!).Color.ToUInt32());

        // The active scene and the names the pedal stores.
        Assert.Equal("B", TextOf(view, "PlayViewScene"));
        Assert.Equal("Lead", TextOf(view, "PlayViewSceneName"));
        Assert.Equal("Clean", TextOf(view, "PlayViewChipAName"));
        Assert.Equal("Lead", TextOf(view, "PlayViewChipBName"));
        Assert.Equal("", TextOf(view, "PlayViewChipCName") ?? "");
        // The footswitch that recalls the active scene is marked.
        Assert.True((bool?)Named<Border>(view, "PlayViewTile2").Tag);
        Assert.False((bool?)Named<Border>(view, "PlayViewTile1").Tag ?? false);
        view.Close();
    }

    [AvaloniaFact]
    public async Task Without_LED_colors_the_swatches_are_hidden_and_without_a_pedal_it_says_so_and_reads_nothing()
    {
        var host = new FakeHost { Data = SampleData(colors: false) };
        var (view, _) = Open(host);
        Toggle(view);
        await view.PlayViewIdle();
        Assert.False(Named<Border>(view, "PlayViewOn1").IsVisible);
        Assert.False(Named<Border>(view, "PlayViewOff1").IsVisible);

        var offline = new FakeHost { State = new LiveState(null, null, [], LiveLink.Offline, null, 4) };
        var (second, _) = Open(offline);
        Toggle(second);
        await second.PlayViewIdle();
        Assert.Equal(0, offline.Reads);
        Assert.Contains("Conecta la GP-200", TextOf(second, "PlayViewStatus"));
        view.Close();
        second.Close();
    }

    [AvaloniaFact]
    public async Task It_reads_again_on_connect_after_a_scene_change_and_on_refresh_but_not_on_every_tick()
    {
        var host = new FakeHost { State = new LiveState("Chocolate", null, [], LiveLink.Offline, null, 8) };
        var (view, _) = Open(host);
        Toggle(view);
        await view.PlayViewIdle();
        Assert.Equal(0, host.Reads);                                   // offline

        host.State = host.State with { Link = LiveLink.Ready };        // the pedal connects
        view.Refresh();
        await view.PlayViewIdle();
        Assert.Equal(1, host.Reads);

        view.Refresh();
        view.Refresh();
        await view.PlayViewIdle();
        Assert.Equal(1, host.Reads);                                   // nothing changed

        host.State = host.State with { Active = 2 };                   // a footswitch or the app recalled Scene C
        view.Refresh();
        await view.PlayViewIdle();
        Assert.Equal(2, host.Reads);
        Assert.Equal("C", TextOf(view, "PlayViewScene"));

        Named<Button>(view, "PlayViewRefresh").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await view.PlayViewIdle();
        Assert.Equal(3, host.Reads);
        view.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_read_is_shown_as_text_and_is_not_repeated_on_every_tick()
    {
        var host = new FakeHost { Fails = new IOException("La GP-200 no respondió.") };
        var (view, _) = Open(host);
        Toggle(view);
        await view.PlayViewIdle();
        Assert.Equal("La GP-200 no respondió.", TextOf(view, "PlayViewStatus"));
        view.Refresh();
        view.Refresh();
        await view.PlayViewIdle();
        Assert.Equal(1, host.Reads);

        host.Fails = null;
        Named<Button>(view, "PlayViewRefresh").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await view.PlayViewIdle();
        Assert.Equal(2, host.Reads);
        Assert.Equal("Scene A", TextOf(view, "PlayViewTap1"));
        view.Close();
    }

    [AvaloniaFact]
    public async Task Play_View_is_read_only_no_tile_takes_a_click_and_nothing_is_recalled()
    {
        var (view, host) = Open();
        Toggle(view);
        await view.PlayViewIdle();
        var panel = Named<Control>(view, "LivePlayViewPanel");
        var buttons = panel.GetVisualDescendants().OfType<Button>().Select(b => b.Name).ToList();
        Assert.Equal(["PlayViewRefresh"], buttons); // the one control reads again, it writes nothing
        foreach (var tile in panel.GetVisualDescendants().OfType<Border>().Where(b => b.Name?.StartsWith("PlayViewTile", StringComparison.Ordinal) == true))
            Assert.False(tile.Focusable);
        Assert.Empty(host.Recalls);
        view.Close();
    }

    [AvaloniaFact]
    public async Task The_texts_follow_the_language()
    {
        var host = new FakeHost { Data = SampleData() with { Template = "Scenes" } };
        var (view, _) = Open(host, language: "en");
        Toggle(view);
        await view.PlayViewIdle();
        Assert.Equal("Refresh", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "PlayViewRefresh")));
        Assert.Equal("Scene", TextOf(view, "PlayViewSceneCaption"));
        view.Close();
    }

    [AvaloniaFact]
    public async Task The_window_reads_through_the_footswitch_seam_only_with_a_pedal_that_is_not_busy()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        Assert.Null(await window.ReadPlayViewAsync()); // no live session: the real host says "not connected" and nothing is read

        var fake = new FakeFootswitch { Connected = false };
        window.PlayViewSourceForTest = () => fake;
        Assert.Null(await window.ReadPlayViewAsync());
        fake.Connected = true;
        fake.Busy = true;                               // a live edit or bank write owns the pedal
        Assert.Null(await window.ReadPlayViewAsync());
        Assert.Empty(fake.Calls);

        fake.Busy = false;
        var data = await window.ReadPlayViewAsync();
        Assert.Equal(8, data!.Tiles.Count);
        Assert.Equal("settings", fake.Calls[0]);
        window.Close();
    }
}
