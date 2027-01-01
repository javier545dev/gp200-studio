// "En vivo" show mode "Concierto" (odd/tasks/concert-mode.md T4 / S5): pick a concert of presets/concerts/ and play it as a show. The stage is replaced by the
// current song (big title, slot, BPM, "canción N de M"), the current and next section with their scene, the song's notes, the next song and four big buttons
// (Siguiente/Sección anterior, Siguiente/Canción anterior) plus a list to jump to any song. Everything the pedal is asked goes through ILiveHost and is
// read-only: changing song selects the slot through the path of a click on a preset, changing section recalls the scene through the live view's own
// recall; nothing is ever written. Offline (or with scenes off) the show still moves, as a rehearsal: no pedal call is made that cannot work.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed partial class LiveStageView
{
    /// <summary>A list: three lines, the last shorter.</summary>
    internal const string ConcertIcon = "M2.5,4h11M2.5,8h11M2.5,12h6.5";

    ConcertShow? concert;
    ShowPosition concertPos;
    bool concertOn, concertBusy, paintingConcert;
    IReadOnlyList<ConcertSlotMismatch> slotWarnings = [];
    IReadOnlyList<ConcertSlotMismatch>? shownWarnings;
    string? checkResult;
    IReadOnlyList<LiveConcertChoice> concertChoices = [];
    Task concertTask = Task.CompletedTask;

    // S6, the show follows the pedal: the last (slot, scene) the show looked at, the hint the last follow left and whether the view is on screen.
    readonly record struct FollowObservation(int? Slot, string? Scene);
    FollowObservation? followSeen;
    ConcertFollowHint? followHint;
    bool attached;

    Button concertButton = null!;
    Border concertPanel = null!;
    ComboBox concertPicker = null!;
    Button concertCheck = null!, prevSongButton = null!, prevSectionButton = null!, nextSectionButton = null!, nextSongButton = null!;
    ListBox concertSongs = null!;
    Border concertNotesCard = null!;
    readonly StackPanel concertWarnings = new() { Name = "LiveConcertWarnings", Spacing = 4 };
    readonly TextBlock concertName = new() { Name = "LiveConcertName", FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock concertSong = new() { Name = "LiveConcertSong", FontSize = 56, LineHeight = 64, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock concertSlot = new() { Name = "LiveConcertSlot", FontSize = 30, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock concertCounter = new() { Name = "LiveConcertCounter", FontSize = 22, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock concertSection = new() { Name = "LiveConcertSection", FontSize = 34, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock concertSectionScene = new() { Name = "LiveConcertSectionScene", FontSize = 72, LineHeight = 80, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock concertNextSection = new() { Name = "LiveConcertNextSection", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock concertNextSectionScene = new() { Name = "LiveConcertNextSectionScene", FontSize = 48, LineHeight = 54, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock concertNextSong = new() { Name = "LiveConcertNextSong", FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock concertNotes = new() { Name = "LiveConcertNotes", FontSize = 20, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock concertHint = new() { Name = "LiveConcertHint", FontSize = 15, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock concertFollowHint = new() { Name = "LiveConcertFollowHint", FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Accent, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    readonly TextBlock concertCheckResult = new() { Name = "LiveConcertCheckResult", FontSize = 15, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock concertKeys = new() { Name = "LiveConcertKeys", FontSize = 13, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap };

    /// <summary>True while the show replaces the stage.</summary>
    internal bool ConcertOn => concertOn;

    /// <summary>Where the show is (song, section; section -1 = before the first one, the pedal on BASE). Meaningless until a concert is open.</summary>
    internal ShowPosition ConcertPosition => concertPos;

    /// <summary>Completes when the last move started from a key, the song list or the picker has finished (tests await it).</summary>
    internal Task ConcertIdle() => concertTask;

    Border BuildConcertPanel()
    {
        concertButton = AreaKit.IconButton(ConcertIcon, MacText.T("Concierto"), "LiveConcert");
        concertButton.Click += (_, _) => SetConcertMode(!concertOn);
        AddHeaderAction(concertButton);

        concertPicker = new ComboBox
        {
            Name = "LiveConcertPicker", MinWidth = 260, PlaceholderText = MacText.T("Elige un concierto"),
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<LiveConcertChoice>((choice, _) => new TextBlock { Text = choice?.Name ?? "" }),
        };
        concertPicker.SelectionChanged += (_, _) =>
        {
            if (!paintingConcert && concertPicker.SelectedItem is LiveConcertChoice choice) concertTask = OpenConcertAsync(choice);
        };
        concertCheck = AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Comprobar la GP-200"), "LiveConcertCheck");
        concertCheck.Click += (_, _) => concertTask = ConcertCheckAsync();

        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        concertName.Margin = new Thickness(16, 0, 0, 0);
        concertCheck.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(concertCheck, 1);
        Grid.SetColumn(concertName, 2);
        bar.Children.Add(concertPicker);
        bar.Children.Add(concertCheck);
        bar.Children.Add(concertName);
        var lockControl = BuildLockButton();
        lockControl.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(lockControl, 3);
        bar.Children.Add(lockControl);

        var songLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { concertSlot, concertCounter } };

        var now = new Border
        {
            Name = "LiveConcertNow", Background = UiTheme.Surface2, BorderBrush = UiTheme.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 16),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    Caption(MacText.T("Sección actual")),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24, Children = { concertSectionScene, concertSection } },
                },
            },
        };
        var next = new Border
        {
            Name = "LiveConcertNext", Margin = new Thickness(16, 0, 0, 0), Background = UiTheme.Surface1, BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 16),
            Child = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    Caption(MacText.T("Siguiente sección")),
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { concertNextSectionScene, concertNextSection } },
                    Caption(MacText.T("Siguiente canción")),
                    concertNextSong,
                },
            },
        };
        var cards = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*"), Margin = new Thickness(0, 20, 0, 0) };
        Grid.SetColumn(next, 1);
        cards.Children.Add(now);
        cards.Children.Add(next);

        concertNotesCard = new Border
        {
            Name = "LiveConcertNotesCard", Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(18, 12), Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), IsVisible = false,
            Child = new StackPanel { Spacing = 2, Children = { Caption(MacText.T("Notas de la canción")), concertNotes } },
        };
        concertWarnings.Margin = new Thickness(0, 12, 0, 0);
        concertCheckResult.Margin = new Thickness(0, 8, 0, 0);
        concertHint.Margin = new Thickness(0, 8, 0, 0);
        concertFollowHint.Margin = new Thickness(0, 8, 0, 0);
        concertKeys.Text = MacText.T("→ o Espacio: sección siguiente · ←: sección anterior · ↓, N o PageDown: canción siguiente · ↑, P o PageUp: canción anterior · F11: pantalla completa · Cmd+L: bloquear o desbloquear");
        concertKeys.Margin = new Thickness(0, 12, 0, 0);

        var info = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { bar, concertSong, songLine, cards, concertNotesCard, concertWarnings, concertFollowHint, concertCheckResult, concertHint },
        };

        prevSongButton = ConcertButton("LiveConcertPrevSong", MacText.T("Canción anterior"), () => concertTask = ConcertPreviousSongAsync());
        prevSectionButton = ConcertButton("LiveConcertPrevSection", MacText.T("Sección anterior"), () => concertTask = ConcertPreviousSectionAsync());
        nextSectionButton = ConcertButton("LiveConcertNextSectionButton", MacText.T("Siguiente sección"), () => concertTask = ConcertNextSectionAsync());
        nextSectionButton.Classes.Add("primary");
        nextSongButton = ConcertButton("LiveConcertNextSongButton", MacText.T("Siguiente canción"), () => concertTask = ConcertNextSongAsync());
        var buttons = new UniformGrid { Name = "LiveConcertButtons", Rows = 1, Columns = 4, Margin = new Thickness(0, 12, 0, 0) };
        foreach (var button in new[] { prevSongButton, prevSectionButton, nextSectionButton, nextSongButton }) buttons.Children.Add(button);

        var left = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto") };
        var scroll = new ScrollViewer { Content = info, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(scroll, 1);
        Grid.SetRow(buttons, 2);
        Grid.SetRow(concertKeys, 3);
        left.Children.Add(lockBanner);
        left.Children.Add(scroll);
        left.Children.Add(buttons);
        left.Children.Add(concertKeys);

        concertSongs = new ListBox { Name = "LiveConcertSongs", Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        concertSongs.SelectionChanged += (_, _) =>
        {
            if (paintingConcert) return;
            if (stageLocked) { RefreshConcert(); return; } // a tap on the list while locked: the selection snaps back to the current song
            if (concertSongs.SelectedIndex is >= 0 and var index && index != concertPos.Song) concertTask = ConcertJumpAsync(index);
        };
        var list = new Border
        {
            Name = "LiveConcertList", Width = 300, Margin = new Thickness(24, 0, 0, 0), Padding = new Thickness(12), Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Child = new DockPanel { LastChildFill = true, Children = { Docked(Caption(MacText.T("Canciones")), Avalonia.Controls.Dock.Top), concertSongs } },
        };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(list, 1);
        body.Children.Add(left);
        body.Children.Add(list);
        return concertPanel = new Border { Name = "LiveConcertPanel", IsVisible = false, Child = body };
    }

    static Button ConcertButton(string name, string text, Action click)
    {
        var button = new Button
        {
            Name = name, Height = 72, MinHeight = 72, Margin = new Thickness(4, 0), Padding = new Thickness(8, 4), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2),
            Content = new TextBlock { Text = text, FontSize = 18, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
        };
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        button.Click += (_, _) => click();
        return button;
    }

    // ---------- Mode ----------

    /// <summary>Switches the mode: the show instead of the stage and the recall buttons. Excludes Play View (one mode at a time).</summary>
    internal void SetConcertMode(bool on)
    {
        if (concertOn == on) return;
        if (on && playViewOn) SetPlayView(false);
        concertOn = on;
        if (!on) SetStageLock(false); // the lock lives only while the show is open
        concertButton.Classes.Set("primary", on);
        concertPanel.IsVisible = on;
        stageRow.IsVisible = !on;
        sceneRow.IsVisible = !on;
        hint.IsVisible = !on;
        if (on)
        {
            if (session is not null) _ = StopPracticeAsync(); // one thing at a time on stage
            state = host.State;
            concertChoices = host.Concerts;
            paintingConcert = true;
            concertPicker.ItemsSource = concertChoices;
            paintingConcert = false;
        }
        RefreshPractice();
        RefreshConcert();
        SyncConcertFollowing();
    }

    /// <summary>S6: tells the host whether the show is open on screen, so the editor polls the scene status faster while it is.</summary>
    void SyncConcertFollowing() => host.SetConcertFollowing(concertOn && concert is not null && attached);

    // ---------- Following the pedal (S6) ----------

    /// <summary>What the pedal shows the app: its slot and, only while the scene status is reliable (scenes on), its active scene ("BASE" or a letter).</summary>
    static FollowObservation Observe(LiveState from) =>
        new(from.DeviceSlot, from.Link == LiveLink.Ready ? from.Active is int scene ? LiveScenes.Letter(scene) : "BASE" : null);

    /// <summary>
    /// The show moves along with what the app observes of the pedal (<see cref="ConcertShow.Follow"/>): it only updates its position and hint, it never
    /// selects a slot or recalls a scene. It reacts to a <i>change</i> of the observation, and a move the show made itself counts as already seen (see
    /// <see cref="MoveAsync"/>), so a stale status after its own selection cannot move it a second time. Nothing while a move is in flight.
    /// </summary>
    void FollowPedal()
    {
        if (!concertOn || concert is not { } show || concertBusy) return;
        var seen = Observe(state);
        if (followSeen == seen) return;
        followSeen = seen;
        var result = show.Follow(concertPos, seen.Slot, seen.Scene);
        followHint = result.Hint;
        if (result.Move is { } move) concertPos = move;
    }

    // ---------- Opening and checking ----------

    /// <summary>
    /// Opens a concert file through the host (an invalid one is reported in the status bar and changes nothing), starts on its first song and, with a pedal
    /// connected, reads its slot names and warns about each slot that does not hold the expected song. Nothing is sent to the pedal.
    /// </summary>
    internal async Task OpenConcertAsync(LiveConcertChoice choice)
    {
        if (concertBusy || stageLocked) return;
        ConcertShow opened;
        try { opened = host.OpenConcert(choice); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetStatus(string.Format(MacText.T("No se pudo abrir el concierto: {0}"), error.Message), error: true);
            return;
        }
        if (opened.Songs.Count == 0) return;
        concert = opened;
        concertPos = opened.Start(0);
        slotWarnings = [];
        checkResult = null;
        state = host.State;
        (followSeen, followHint) = (Observe(state), null); // where the pedal is when the show opens is not a change: it starts on its first song
        ShowSongList(opened);
        RefreshConcert();
        SyncConcertFollowing();
        await ConcertCheckAsync();
    }

    void ShowSongList(ConcertShow show)
    {
        paintingConcert = true;
        concertSongs.ItemsSource = show.Songs.Select((song, index) => $"{index + 1}. {song.Title}  ·  {song.Position}").ToList();
        paintingConcert = false;
    }

    /// <summary>
    /// Reads the pedal's slot names (one read through the host) and lists each concert slot that does not hold its song; offline it reads nothing.
    /// Warnings only: loading the concert is another action.
    /// </summary>
    internal async Task ConcertCheckAsync()
    {
        if (concert is not { } show || concertBusy || stageLocked) return;
        state = host.State;
        if (state.Link == LiveLink.Offline)
        {
            (slotWarnings, checkResult) = ([], null);
            RefreshConcert();
            return;
        }
        concertBusy = true;
        RefreshConcert();
        try
        {
            var slots = await host.ReadPedalSlotsAsync();
            if (!ReferenceEquals(concert, show)) return;
            if (slots is null) (slotWarnings, checkResult) = ([], MacText.T("No se pudieron leer los presets de la GP-200 ahora; vuelve a comprobar."));
            else
            {
                // T8: a pedal preset of the concert is titled by the name the pedal has at its slot.
                var titled = show.WithPedalNames(slots);
                if (!ReferenceEquals(titled, show))
                {
                    concert = show = titled;
                    ShowSongList(titled);
                }
                slotWarnings = ConcertSlotCheck.Mismatches(show, slots);
                checkResult = slotWarnings.Count == 0 ? MacText.T("Los presets de la GP-200 coinciden con el concierto.") : null;
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            (slotWarnings, checkResult) = ([], MacText.T("No se pudieron leer los presets de la GP-200 ahora; vuelve a comprobar."));
            SetStatus(error.Message, error: true);
        }
        finally
        {
            concertBusy = false;
            RefreshConcert();
        }
    }

    // ---------- Moves ----------

    internal Task ConcertNextSectionAsync() => concert is { } show ? MoveAsync(show.NextSection(concertPos)) : Task.CompletedTask;
    internal Task ConcertPreviousSectionAsync() => concert is { } show ? MoveAsync(show.PreviousSection(concertPos)) : Task.CompletedTask;
    internal Task ConcertNextSongAsync() => concert is { } show ? MoveAsync(show.NextSong(concertPos)) : Task.CompletedTask;
    internal Task ConcertPreviousSongAsync() => concert is { } show ? MoveAsync(show.PreviousSong(concertPos)) : Task.CompletedTask;

    /// <summary>Goes to the start of song <paramref name="song"/> (0-based); the song that is already shown and numbers outside the concert do nothing.</summary>
    internal Task ConcertJumpAsync(int song) => concert is { } show && song != concertPos.Song ? MoveAsync(show.JumpTo(song)) : Task.CompletedTask;

    /// <summary>
    /// Moves the show to <paramref name="target"/> after the pedal did what it needs. With a pedal (connected, any scenes state): a different song, or a
    /// pedal that is on another preset, selects the song's slot first (the path of a click on a preset; the show stays where it was when the pedal does not
    /// confirm). With scenes on, the section's scene is recalled (BASE = recalling the active scene again; nothing when it is already there). Offline,
    /// or with scenes off, the show only moves. A scene this pedal does not have is refused before anything is sent. One move at a time.
    /// </summary>
    async Task MoveAsync(ShowPosition? target)
    {
        if (target is not { } to || concert is not { } show || concertBusy || stageLocked) return;
        state = host.State;
        var song = show.Songs[to.Song];
        bool online = state.Link != LiveLink.Offline;
        string scene = show.SceneAt(to);
        int? sceneIndex = scene == "BASE" ? null : LiveScenes.IndexOf(scene);
        if (state.Link == LiveLink.Ready && sceneIndex is int wanted && wanted >= state.SceneCount)
        {
            SetStatus(string.Format(MacText.T("Esta GP-200 no tiene la escena {0}."), scene), error: true);
            return;
        }
        var before = state;
        concertBusy = true;
        RefreshConcert();
        try
        {
            bool selected = false;
            if (online && (to.Song != concertPos.Song || before.DeviceSlot != song.Slot))
            {
                if (!await host.SelectSlotAsync(song.Slot))
                {
                    SetStatus(string.Format(MacText.T("No se pudo seleccionar {0} en la GP-200."), song.Position), error: true);
                    return;
                }
                selected = true;
            }
            if (before.Link == LiveLink.Ready)
            {
                // A fresh preset starts on BASE; otherwise compare with the scene the pedal reports.
                int? active = selected ? null : before.Active;
                if (sceneIndex is int index) { if (active != index) await host.RecallAsync(index); }
                else if (active is int current) await host.RecallAsync(current);
            }
            concertPos = to;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetStatus(error.Message, error: true);
        }
        finally
        {
            concertBusy = false;
            state = host.State;
            (followSeen, followHint) = (Observe(state), null); // what the pedal reports after the show's own move is not a follow
            RefreshConcert();
        }
    }

    // ---------- Keyboard ----------

    /// <summary>Shortcuts of the show: → or Space next section, ← previous section, ↓ / N / PageDown next song, ↑ / P / PageUp previous song. False for every other key.</summary>
    bool HandleConcertKey(Key key)
    {
        switch (key)
        {
            case Key.Right or Key.Space: concertTask = ConcertNextSectionAsync(); return true;
            case Key.Left: concertTask = ConcertPreviousSectionAsync(); return true;
            case Key.Down or Key.N or Key.PageDown: concertTask = ConcertNextSongAsync(); return true;
            case Key.Up or Key.P or Key.PageUp: concertTask = ConcertPreviousSongAsync(); return true;
            default: return false;
        }
    }

    // ---------- Painting ----------

    void RefreshConcert()
    {
        if (!concertOn) return;
        var show = concert;
        bool has = show is not null;
        bool free = has && !concertBusy && !stageLocked;
        concertPicker.IsEnabled = !concertBusy && !stageLocked;
        concertSongs.IsHitTestVisible = !stageLocked;
        concertCheck.IsEnabled = free && state.Link != LiveLink.Offline;
        concertName.Text = show?.Name ?? "";

        if (show is null)
        {
            concertSong.Text = MacText.T("Elige un concierto para empezar.");
            foreach (var text in new[] { concertSlot, concertCounter, concertSection, concertSectionScene, concertNextSection, concertNextSectionScene, concertNextSong }) text.Text = "";
            concertNotesCard.IsVisible = false;
        }
        else
        {
            var song = show.Songs[concertPos.Song];
            var section = show.SectionAt(concertPos);
            var nextSection = show.NextSection(concertPos);
            var nextSong = show.NextSong(concertPos);
            concertSong.Text = song.Title;
            concertSlot.Text = song.Bpm is int bpm ? $"{song.Position} · {bpm} BPM" : song.Position;
            concertCounter.Text = string.Format(MacText.T("Canción {0} de {1}"), concertPos.Song + 1, show.Songs.Count);
            concertSection.Text = section?.Label ?? MacText.T("Preset guardado");
            concertSectionScene.Text = show.SceneAt(concertPos);
            concertNextSection.Text = nextSection is { } ns ? show.SectionAt(ns)!.Label : MacText.T("Fin de la canción");
            concertNextSectionScene.Text = nextSection is { } nss ? show.SceneAt(nss) : "—";
            concertNextSong.Text = nextSong is { } nx ? $"{show.Songs[nx.Song].Title} · {show.Songs[nx.Song].Position}" : "—";
            concertNotes.Text = song.Notes;
            concertNotesCard.IsVisible = song.Notes.Length > 0;
            paintingConcert = true;
            if (concertSongs.SelectedIndex != concertPos.Song) concertSongs.SelectedIndex = concertPos.Song;
            paintingConcert = false;
            prevSectionButton.IsEnabled = free && show.PreviousSection(concertPos) is not null;
            nextSectionButton.IsEnabled = free && nextSection is not null;
            prevSongButton.IsEnabled = free && show.PreviousSong(concertPos) is not null;
            nextSongButton.IsEnabled = free && nextSong is not null;
        }
        if (show is null) prevSectionButton.IsEnabled = nextSectionButton.IsEnabled = prevSongButton.IsEnabled = nextSongButton.IsEnabled = false;

        if (!ReferenceEquals(shownWarnings, slotWarnings))
        {
            shownWarnings = slotWarnings;
            concertWarnings.Children.Clear();
            foreach (var mismatch in slotWarnings)
                concertWarnings.Children.Add(new TextBlock { Name = "LiveConcertWarning", Text = mismatch.Text(), FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap });
        }
        concertWarnings.IsVisible = slotWarnings.Count > 0;
        concertCheckResult.Text = checkResult ?? "";
        concertCheckResult.IsVisible = concertCheckResult.Text.Length > 0;
        concertHint.Text = ConcertHint(show);
        concertHint.IsVisible = concertHint.Text.Length > 0;
        concertFollowHint.Text = followHint?.Text() ?? "";
        concertFollowHint.IsVisible = concertFollowHint.Text.Length > 0;
    }

    /// <summary>What the show needs the performer to know about the pedal right now ("" = nothing).</summary>
    string ConcertHint(ConcertShow? show)
    {
        if (concertChoices.Count == 0 && show is null) return MacText.T("No hay conciertos en presets/concerts/.");
        if (state.Link == LiveLink.Offline) return MacText.T("Sin conexión: ensayo de solo lectura, no se toca la GP-200.");
        if (state.Link == LiveLink.ScenesOff) return MacText.T("Las escenas están desactivadas. Actívalas en el editor (Activar escenas).");
        if (show is not null && state.DeviceSlot != show.Songs[concertPos.Song].Slot)
            return string.Format(MacText.T("La GP-200 no está en esta canción: al avanzar se selecciona {0}."), show.Songs[concertPos.Song].Position);
        return "";
    }
}
