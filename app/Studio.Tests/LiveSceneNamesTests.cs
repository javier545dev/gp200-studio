using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S3): "En vivo" and practice mode show the Scene names the pedal stores (Custom 0.8.5). A pedal name
/// takes priority over the song spec's label; a scene the pedal leaves with its letter keeps the spec label; 0.8.4 (no names) is unchanged.
/// A fake host and a fake clock: nothing opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class LiveSceneNamesTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    sealed class Clock : IPracticeClock
    {
        public TimeSpan Now { get; set; }
        public void At(double seconds) => Now = TimeSpan.FromTicks((long)Math.Round(seconds * 1000) * TimeSpan.TicksPerMillisecond);
    }

    static readonly LiveSceneNote[] Notes =
    [
        new("A", "Dry rhythm: MOD off, DLY Mix 8."), new("B", "Lead line: DST on, DLY Mix 25."),
        new("C", "Big chorus: MOD Depth 65."), new("D", "Solo boost: VOL +10."),
    ];

    sealed class Host(LiveState state) : ILiveHost
    {
        public LiveState State { get; set; } = state;
        public List<int> Recalls { get; } = [];
        public Task RecallAsync(int scene)
        {
            Recalls.Add(scene);
            State = State with { Active = State.Active == scene ? null : scene };
            return Task.CompletedTask;
        }
    }

    static LiveState Ready(IReadOnlyList<string?>? names, IReadOnlyList<LiveSceneNote>? notes = null, int? active = null, PracticeSong? song = null) =>
        new("Chocolate", null, notes ?? Notes, LiveLink.Ready, active, 8, song, names);

    static readonly string?[] Named = ["Lead", null, "Clean", null, null, null, null, null];

    static EditorWindow Open()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static LiveStageView Show(ILiveHost host, EditorWindow window, Clock? clock = null)
    {
        var view = new LiveStageView(host);
        if (clock is not null) view.PracticeClock = clock;
        window.AreaFactoryForTest = key => key == LiveStageView.WindowKey ? view : null;
        Assert.True(window.NavigateAsync(LiveStageView.WindowKey).GetAwaiter().GetResult());
        window.UpdateLayout();
        return view;
    }

    static T ByName<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    static string? TextOf(Visual root, string name) => ByName<TextBlock>(root, name).Text;

    /// <summary>The name TextBlock under a scene button (the second child of its stack, after the big letter).</summary>
    static string? ButtonName(Visual root, string letter) =>
        ((StackPanel)ByName<Button>(root, $"LiveScene{letter}").Content!).Children.OfType<TextBlock>().Last() is { IsVisible: true } name ? name.Text : null;

    [AvaloniaFact]
    public void The_current_and_next_scene_show_the_pedal_name_before_the_song_label()
    {
        var window = Open();
        var view = Show(new Host(Ready(Named, active: 0)), window);

        Assert.Equal("Lead", TextOf(view, "LiveCurrentLabel"));                    // pedal "Lead" over the spec's "Dry rhythm"
        Assert.Equal("MOD off, DLY Mix 8.", TextOf(view, "LiveCurrentDetail"));    // what the spec says it changes stays
        Assert.Equal("A", TextOf(view, "LiveCurrentScene"));
        Assert.Equal("Lead line", TextOf(view, "LiveNextLabel"));                  // B has only its letter on the pedal: the spec label
        window.Close();
    }

    [AvaloniaFact]
    public void Scene_buttons_show_pedal_names_then_spec_labels_then_the_bare_letter()
    {
        var window = Open();
        var view = Show(new Host(Ready(Named)), window);

        Assert.Equal("Lead", ButtonName(view, "A"));
        Assert.Equal("Lead line", ButtonName(view, "B"));
        Assert.Equal("Clean", ButtonName(view, "C"));   // the pedal names C; the spec's "Big chorus" loses
        Assert.Equal("Solo boost", ButtonName(view, "D"));
        Assert.Null(ButtonName(view, "E"));             // neither: the letter alone
        Assert.Contains("Lead", ToolTip.GetTip(ByName<Button>(view, "LiveSceneA"))?.ToString());
        window.Close();
    }

    [AvaloniaFact]
    public void A_pedal_name_shows_without_any_song_spec_and_does_not_change_the_scene_order()
    {
        var window = Open();
        var host = new Host(new("Local", null, [], LiveLink.Ready, null, 8, null, ["Clean", null, "Drive", null, null, null, null, null]));
        var view = Show(host, window);

        Assert.Equal("Clean", ButtonName(view, "A"));
        Assert.Equal("Drive", ButtonName(view, "C"));
        Assert.Null(ButtonName(view, "B"));
        // Without a spec every scene stays reachable in order: naming two of them does not make them the only two.
        Assert.Equal(2, LiveScenes.Next(1, 8, []));
        window.Close();
    }

    [AvaloniaFact]
    public void Without_names_the_view_is_exactly_what_0_8_4_showed()
    {
        var window = Open();
        var view = Show(new Host(Ready(null, active: 0)), window);
        Assert.Equal("Dry rhythm", TextOf(view, "LiveCurrentLabel"));
        Assert.Equal("Lead line", TextOf(view, "LiveNextLabel"));
        Assert.Equal("Dry rhythm", ButtonName(view, "A"));
        Assert.Equal("Big chorus", ButtonName(view, "C"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Practice_mode_names_a_derived_section_after_the_pedal_and_adds_the_pedal_name_to_an_authored_one()
    {
        var spec = new JsonObject
        {
            ["song"] = "x", ["bpm"] = 120,
            ["scenes"] = new JsonObject
            {
                ["A"] = new JsonObject { ["label"] = "Dry rhythm: MOD off" },
                ["B"] = new JsonObject { ["label"] = "Lead line: DST on" },
                ["C"] = new JsonObject { ["label"] = "Big chorus: MOD on" },
            },
            ["sections"] = new JsonArray
            {
                new JsonObject { ["label"] = "Dry rhythm", ["scene"] = "A", ["bars"] = 1 },   // equals scene A's own label: derived
                new JsonObject { ["label"] = "Estrofa", ["scene"] = "B", ["bars"] = 1 },      // authored
                new JsonObject { ["label"] = "Big chorus", ["scene"] = "C", ["bars"] = 1 },   // derived, but the pedal has no name for C
            },
        };
        var song = PracticeSong.FromSpec(spec);
        var window = Open();
        var clock = new Clock();
        var host = new Host(Ready(["Lead", "Clean", null, null, null, null, null, null], song: song));
        var view = Show(host, window, clock);
        await view.StartPracticeAsync();

        clock.At(2.0 + 0.01); // after the one-bar count-in at 120 BPM: section 0 starts
        await view.PracticeTickAsync();
        Assert.Equal("Lead", TextOf(view, "LivePracticeNow"));            // derived label -> the pedal's name
        Assert.Equal("Estrofa · Clean", TextOf(view, "LivePracticeNext")); // authored label keeps its words, plus the scene's name

        clock.At(2.0 + 2.0 + 0.01);
        await view.PracticeTickAsync();
        Assert.Equal("Estrofa · Clean", TextOf(view, "LivePracticeNow"));
        Assert.Equal("Big chorus", TextOf(view, "LivePracticeNext"));     // no pedal name: the spec label as before
        window.Close();
    }
}
