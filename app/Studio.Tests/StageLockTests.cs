using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>
/// odd/tasks/live-studio-ideas.md T1 / S2: the stage lock of the Live concert show. While locked, the show's buttons, song list, picker and keys
/// are ignored (the fake host records every pedal call and must stay silent), the show still follows the pedal (concert-mode S6), and only a
/// deliberate action unlocks: holding the lock control for <see cref="LiveStageView.LockHoldMs"/> or Cmd+L. Nothing here opens MIDI.
/// </summary>
[Collection("UiLanguage")]
public sealed class StageLockTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    static ConcertShow Sample() => new("The 1975 example set",
    [
        new ConcertShowSong(36, "10-A", "The Sound", "02 The Sound", 120, "", [new("Verse", "A"), new("Chorus", "B")]),
        new ConcertShowSong(37, "10-B", "Chocolate", "75 Chocolate", 100, "", [new("Intro", "BASE"), new("Verse", "A"), new("Chorus", "C")]),
        new ConcertShowSong(38, "10-C", "Robbers", "03 Robbers", null, "", [new("Intro", "BASE"), new("Chorus", "B")]),
    ]);

    static IReadOnlyList<PedalSlot> PedalSlots() =>
        [.. Enumerable.Range(0, 256).Select(slot => slot switch
        {
            36 => new PedalSlot(36, "02 The Sound", false),
            37 => new PedalSlot(37, "75 Chocolate", false),
            38 => new PedalSlot(38, "03 Robbers", false),
            _ => new PedalSlot(slot, "", true),
        })];

    sealed class LockHost : ILiveHost
    {
        public LiveState State { get; set; } = new("The Sound", null, [], LiveLink.Ready, null, 8, DeviceSlot: 36);
        public List<string> Calls { get; } = [];
        public LiveConcertChoice[] Choices { get; } = [new("example", "example.json")];
        public IReadOnlyList<LiveConcertChoice> Concerts => Choices;
        public ConcertShow OpenConcert(LiveConcertChoice choice) { Calls.Add("open"); return Sample(); }
        public Task<bool> SelectSlotAsync(int slot)
        {
            Calls.Add($"select:{slot}");
            State = State with { DeviceSlot = slot, Active = null };
            return Task.FromResult(true);
        }
        public Task RecallAsync(int scene)
        {
            Calls.Add($"recall:{scene}");
            State = State with { Active = State.Active == scene ? null : scene };
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync()
        {
            Calls.Add("read-slots");
            return Task.FromResult<IReadOnlyList<PedalSlot>?>(PedalSlots());
        }
    }

    static EditorWindow Open(string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    static async Task<LiveStageView> Opened(LockHost host, EditorWindow window)
    {
        var view = new LiveStageView(host);
        window.AreaFactoryForTest = key => key == LiveStageView.WindowKey ? view : null;
        Assert.True(await window.NavigateAsync(LiveStageView.WindowKey));
        window.UpdateLayout();
        view.SetConcertMode(true);
        await view.OpenConcertAsync(host.Choices[0]);
        window.UpdateLayout();
        host.Calls.Clear();
        return view;
    }

    static T Named<T>(Visual root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    static string? TextOf(Visual root, string name) => Named<TextBlock>(root, name).Text;

    static void Click(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers, Source = window });

    static readonly DateTime T0 = new(2027, 1, 1, 20, 0, 0, DateTimeKind.Utc);

    [AvaloniaFact]
    public async Task The_lock_toggle_locks_and_shows_a_clear_indicator()
    {
        var window = Open();
        var view = await Opened(new LockHost(), window);
        Assert.False(view.StageLocked);
        Assert.False(Named<Control>(view, "LiveConcertLockBanner").IsVisible);
        Assert.Equal("Bloquear", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveConcertLock")));
        Click(Named<Button>(view, "LiveConcertLock"));
        window.UpdateLayout();
        Assert.True(view.StageLocked);
        Assert.True(Named<Control>(view, "LiveConcertLockBanner").IsVisible);
        Assert.Contains("BLOQUEADO", TextOf(view, "LiveConcertLockText"));
        Assert.Contains("cmd+L", TextOf(view, "LiveConcertLockText"), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Mantén pulsado", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveConcertLock")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Locked_buttons_and_the_song_list_and_the_check_do_nothing_and_call_no_pedal()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.SetStageLock(true);
        window.UpdateLayout();
        var start = view.ConcertPosition;
        foreach (var name in new[] { "LiveConcertNextSectionButton", "LiveConcertNextSongButton", "LiveConcertPrevSection", "LiveConcertPrevSong", "LiveConcertCheck" })
        {
            var button = Named<Button>(view, name);
            Assert.False(button.IsEnabled);
            Click(button);
            await view.ConcertIdle();
        }
        var songs = Named<ListBox>(view, "LiveConcertSongs");
        songs.SelectedIndex = 2; // a tap on the song list
        await view.ConcertIdle();
        await view.ConcertNextSectionAsync();
        await view.ConcertJumpAsync(1);
        await view.ConcertCheckAsync();
        Assert.Empty(host.Calls);
        Assert.Equal(start, view.ConcertPosition);
        Assert.Equal(0, songs.SelectedIndex); // the list snaps back to the current song
        Assert.Equal("The Sound", TextOf(view, "LiveConcertSong"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Locked_keys_are_swallowed_and_call_no_pedal()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.SetStageLock(true);
        foreach (var key in new[] { Key.Right, Key.Space, Key.Left, Key.Down, Key.N, Key.PageDown, Key.Up, Key.P, Key.PageUp, Key.D3, Key.B })
        {
            Press(window, key);
            await view.ConcertIdle();
        }
        Assert.Empty(host.Calls);
        Assert.Equal(new ShowPosition(0, -1), view.ConcertPosition);
        Assert.True(view.StageLocked);
        Assert.True(view.HandleKey(Key.Right, KeyModifiers.None)); // consumed, so nothing else reacts to it
        window.Close();
    }

    [AvaloniaFact]
    public async Task Locked_the_show_still_follows_the_pedal_without_sending_anything()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.SetStageLock(true);
        host.State = host.State with { DeviceSlot = 38, Active = null };
        view.Refresh();
        Assert.Equal(new ShowPosition(2, 0), view.ConcertPosition);
        Assert.Equal("Robbers", TextOf(view, "LiveConcertSong"));
        Assert.Equal("Canción 3 de 3", TextOf(view, "LiveConcertCounter"));
        host.State = host.State with { Active = 1 }; // scene B
        view.Refresh();
        Assert.Equal(new ShowPosition(2, 1), view.ConcertPosition);
        Assert.Empty(host.Calls);
        Assert.True(view.StageLocked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Cmd_L_unlocks_and_then_the_show_answers_again_and_it_locks_again()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        Press(window, Key.L, KeyModifiers.Meta); // unlocked: Cmd+L locks
        Assert.True(view.StageLocked);
        Press(window, Key.Right);
        Assert.Empty(host.Calls);
        Press(window, Key.L, KeyModifiers.Meta);
        Assert.False(view.StageLocked);
        Assert.False(Named<Control>(view, "LiveConcertLockBanner").IsVisible);
        Press(window, Key.Right);
        await view.ConcertIdle();
        Assert.Equal(["recall:0"], host.Calls);
        Press(window, Key.L); // a plain L is not the shortcut
        Assert.False(view.StageLocked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Holding_the_lock_for_the_full_time_unlocks_with_progress_and_a_short_press_does_not()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.SetStageLock(true);
        window.UpdateLayout();
        var progress = Named<ProgressBar>(view, "LiveConcertLockProgress");
        Assert.False(progress.IsVisible);

        // A short press (released before 1.5 s) keeps the lock and resets the progress.
        view.BeginLockHold(T0);
        view.AdvanceLockHold(T0.AddMilliseconds(600));
        Assert.True(progress.IsVisible);
        Assert.InRange(progress.Value, 35, 45);
        view.AdvanceLockHold(T0.AddMilliseconds(1400));
        Assert.True(view.StageLocked);
        view.EndLockHold();
        Assert.True(view.StageLocked);
        Assert.False(progress.IsVisible);
        Assert.Equal(0, progress.Value);

        // Another press starts from zero: it does not inherit the time of the first one.
        view.BeginLockHold(T0.AddSeconds(5));
        view.AdvanceLockHold(T0.AddSeconds(5).AddMilliseconds(1000));
        Assert.True(view.StageLocked);

        // Held for the whole time: unlocked, progress gone.
        view.AdvanceLockHold(T0.AddSeconds(5).AddMilliseconds(LiveStageView.LockHoldMs));
        Assert.False(view.StageLocked);
        Assert.False(progress.IsVisible);
        Assert.False(Named<Control>(view, "LiveConcertLockBanner").IsVisible);
        Assert.Empty(host.Calls);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_hold_only_counts_while_locked_and_a_tap_on_the_lock_button_does_not_unlock()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.BeginLockHold(T0); // not locked: nothing to hold
        view.AdvanceLockHold(T0.AddSeconds(3));
        Assert.False(view.StageLocked);
        Assert.False(Named<ProgressBar>(view, "LiveConcertLockProgress").IsVisible);

        Click(Named<Button>(view, "LiveConcertLock"));
        Assert.True(view.StageLocked);
        Click(Named<Button>(view, "LiveConcertLock")); // a plain click of the locked control is a short press
        Click(Named<Button>(view, "LiveConcertLock"));
        Assert.True(view.StageLocked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_real_press_and_quick_release_on_the_lock_button_keeps_it_locked()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.SetStageLock(true);
        window.UpdateLayout();
        var button = Named<Button>(view, "LiveConcertLock");
        var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        Assert.True(Named<ProgressBar>(view, "LiveConcertLockProgress").IsVisible || view.LockHoldActive);
        window.MouseUp(center, MouseButton.Left);
        Assert.True(view.StageLocked);
        Assert.False(view.LockHoldActive);
        Assert.False(Named<ProgressBar>(view, "LiveConcertLockProgress").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Leaving_the_show_or_the_area_resets_the_lock()
    {
        var window = Open();
        var host = new LockHost();
        var view = await Opened(host, window);
        view.SetStageLock(true);
        view.SetConcertMode(false);
        Assert.False(view.StageLocked);
        view.SetConcertMode(true);
        Assert.False(view.StageLocked);

        view.SetStageLock(true);
        Assert.True(await window.NavigateAsync(null)); // leaves the Live area
        Assert.False(view.StageLocked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_lock_is_translated_to_english()
    {
        var window = Open("en");
        var view = await Opened(new LockHost(), window);
        Assert.Equal("Lock", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveConcertLock")));
        view.SetStageLock(true);
        window.UpdateLayout();
        Assert.Contains("LOCKED", TextOf(view, "LiveConcertLockText"));
        Assert.Contains("1.5", TextOf(view, "LiveConcertLockText"));
        Assert.Contains("Cmd+L", TextOf(view, "LiveConcertLockText"));
        Assert.StartsWith("Hold", Avalonia.Automation.AutomationProperties.GetName(Named<Button>(view, "LiveConcertLock")));
        window.Close();
    }
}
