// odd/tasks/firmware-0.8.5.md T5 (S7a): the "Play View" mode of "En vivo". It mirrors the pedal's own Play View (Custom 0.8.5: "See all eight footswitch
// assignments and the active Scene at a glance"): eight footswitch tiles with what each does now, their ON/OFF LED colors where the firmware has them,
// the active Scene and the Scene names. Read-only: the tiles take no clicks and nothing is written. The data comes from ILiveHost.ReadPlayViewAsync (the
// Footswitch area's own read path); it is read when the mode is switched on, when the pedal connects, after the active Scene changes, when the view comes
// back after another area, on "Actualizar" and now and then (the pedal's own footswitches can change it).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed partial class LiveStageView
{
    /// <summary>How soon a change may be read again, and how often a quiet view re-reads (tests shorten the first).</summary>
    internal TimeSpan PlayViewMinGap { get; set; } = TimeSpan.FromSeconds(1);
    internal TimeSpan PlayViewInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Completes when the last started Play View read has finished (tests await it).</summary>
    internal Task PlayViewIdle() => playTask;

    internal bool PlayViewOn => playViewOn;

    bool playViewOn, playOnline, playNeedsRead, playReading;
    int? playActive;
    DateTime playReadAt = DateTime.MinValue;
    Task playTask = Task.CompletedTask;
    PlayViewData? playData;
    string? playMessage;

    Border playViewPanel = null!;
    readonly TextBlock playTemplate = new() { Name = "PlayViewTemplate", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock playScene = new() { Name = "PlayViewScene", FontSize = 64, LineHeight = 70, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock playSceneName = new() { Name = "PlayViewSceneName", FontSize = 28, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock playStatus = new() { Name = "PlayViewStatus", FontSize = 13, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
    readonly Border[] playTiles = new Border[8];
    readonly TextBlock[] playTap = new TextBlock[8], playHold = new TextBlock[8];
    readonly Border[] playOn = new Border[8], playOff = new Border[8];
    readonly Border[] playChips = new Border[8];
    readonly TextBlock[] playChipNames = new TextBlock[8];
    Button playRefresh = null!;

    Control BuildPlayViewPanel()
    {
        playRefresh = AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Actualizar"), "PlayViewRefresh");
        playRefresh.VerticalAlignment = VerticalAlignment.Center;
        playRefresh.Click += (_, _) => { playNeedsRead = true; playReadAt = DateTime.MinValue; RefreshPlayView(); };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(playTemplate);
        Grid.SetColumn(playRefresh, 1);
        header.Children.Add(playRefresh);

        var active = new Border
        {
            Name = "PlayViewActive", Background = UiTheme.Surface2, BorderBrush = UiTheme.Accent, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 12),
            Margin = new Thickness(0, 12, 0, 12),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 24,
                Children =
                {
                    new TextBlock { Name = "PlayViewSceneCaption", Text = MacText.T("Escena"), FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center },
                    playScene, playSceneName,
                },
            },
        };

        var tiles = new UniformGrid { Name = "PlayViewTiles", Columns = 4, Rows = 2 };
        for (int i = 0; i < 8; i++) tiles.Children.Add(BuildTile(i));

        var chips = new UniformGrid { Name = "PlayViewChips", Rows = 1, Columns = 8, Margin = new Thickness(0, 12, 0, 0) };
        for (int i = 0; i < 8; i++) chips.Children.Add(BuildChip(i));

        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        void Place(Control control, int row) { Grid.SetRow(control, row); body.Children.Add(control); }
        Place(header, 0);
        Place(active, 1);
        Place(tiles, 2);
        Place(chips, 3);
        playStatus.Margin = new Thickness(0, 10, 0, 0);
        Place(playStatus, 4);

        playViewPanel = new Border { Name = "LivePlayViewPanel", IsVisible = false, Child = body };
        return playViewPanel;
    }

    Border BuildTile(int index)
    {
        int n = index + 1;
        playTap[index] = new TextBlock { Name = $"PlayViewTap{n}", FontSize = 22, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
        playHold[index] = new TextBlock { Name = $"PlayViewHold{n}", FontSize = 13, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        playOn[index] = Led($"PlayViewOn{n}");
        playOff[index] = Led($"PlayViewOff{n}");
        var leds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { playOn[index], playOff[index] } };
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        top.Children.Add(new TextBlock { Text = $"FS {n}", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text3 });
        Grid.SetColumn(leds, 1);
        top.Children.Add(leds);
        var hold = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "HOLD", FontSize = 10.5, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center }, playHold[index] } };
        var tile = new Border
        {
            Name = $"PlayViewTile{n}", Margin = new Thickness(4), Padding = new Thickness(14, 10), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2),
            Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, MinHeight = 92, Tag = false,
            Child = new StackPanel { Spacing = 6, Children = { top, playTap[index], hold } },
        };
        playTiles[index] = tile;
        return tile;
    }

    /// <summary>An 14 px LED dot: colored for a firmware color, an empty ring for Default; hidden where the firmware has no colors.</summary>
    static Border Led(string name) => new() { Name = name, Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), IsVisible = false };

    static void PaintLed(Border dot, string caption, PlayViewLed? led)
    {
        dot.IsVisible = led is not null;
        if (led is null) return;
        dot.Background = led.Rgb == 0 ? Brushes.Transparent : new SolidColorBrush(Color.FromUInt32(0xff000000 | led.Rgb));
        dot.BorderBrush = led.Rgb == 0 || led.Id == 1 ? UiTheme.Text3 : Brushes.Transparent;
        ToolTip.SetTip(dot, $"{caption}: {led.Name}");
    }

    Border BuildChip(int index)
    {
        string letter = LiveScenes.Letter(index);
        playChipNames[index] = new TextBlock { Name = $"PlayViewChip{letter}Name", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center };
        return playChips[index] = new Border
        {
            Name = $"PlayViewChip{letter}", Margin = new Thickness(3, 0), Padding = new Thickness(6, 6), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = UiTheme.Line,
            Child = new StackPanel { Children = { new TextBlock { Text = letter, FontSize = 18, FontWeight = FontWeight.ExtraBold, Foreground = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center }, playChipNames[index] } },
        };
    }

    /// <summary>Switches the mode: the pedal's view instead of the stage and the recall buttons (the recall shortcuts keep working).</summary>
    internal void SetPlayView(bool on)
    {
        if (playViewOn == on) return;
        if (on && concertOn) SetConcertMode(false); // one mode at a time
        playViewOn = on;
        playViewButton.Classes.Set("primary", on);
        playViewPanel.IsVisible = on;
        stageRow.IsVisible = !on;
        sceneRow.IsVisible = !on;
        if (on)
        {
            state = host.State;
            playOnline = state.Link != LiveLink.Offline;
            playActive = state.Link == LiveLink.Ready ? state.Active : null;
            playNeedsRead = playOnline;
            playReadAt = DateTime.MinValue;
        }
        RefreshPlayView();
    }

    /// <summary>Decides whether the pedal must be read again, then repaints the mode from the last read and the host's state.</summary>
    void RefreshPlayView()
    {
        if (!playViewOn) return;
        bool online = state.Link != LiveLink.Offline;
        int? active = state.Link == LiveLink.Ready ? state.Active : null;
        if (online && !playOnline) playNeedsRead = true;   // the pedal connected
        if (online && playActive != active) playNeedsRead = true; // another Scene: the footswitch LEDs and marks follow it
        playOnline = online;
        playActive = active;
        var now = DateTime.UtcNow;
        if (online && !playNeedsRead && now - playReadAt >= PlayViewInterval) playNeedsRead = true;
        if (online && playNeedsRead && !playReading && now - playReadAt >= PlayViewMinGap) StartPlayRead(now);
        PaintPlayView(online, active);
    }

    void StartPlayRead(DateTime now)
    {
        playReading = true;
        playNeedsRead = false;
        playReadAt = now;
        playTask = ReadPlayViewAsync();
    }

    async Task ReadPlayViewAsync()
    {
        try
        {
            var data = await host.ReadPlayViewAsync();
            if (data is null) playNeedsRead = true; // the host cannot read now (a live edit is being sent): try again at the next tick
            else (playData, playMessage) = (data, null);
        }
        catch (Exception error) when (error is not OutOfMemoryException) { playMessage = error.Message; }
        finally
        {
            playReading = false;
            if (playViewOn) PaintPlayView(state.Link != LiveLink.Offline, state.Link == LiveLink.Ready ? state.Active : null);
        }
    }

    void PaintPlayView(bool online, int? active)
    {
        playTemplate.Text = online && playData is not null ? playData.Template : "";
        playTemplate.IsVisible = playTemplate.Text.Length > 0;
        playRefresh.IsEnabled = online && !playReading;
        bool ready = state.Link == LiveLink.Ready;
        playScene.Text = !ready ? "—" : active is int a ? LiveScenes.Letter(a) : "BASE";
        playSceneName.Text = !ready ? "" : active is int shown ? ShownName(shown) ?? "" : MacText.T("Preset guardado");
        for (int i = 0; i < 8; i++)
        {
            var tile = playData is not null && online ? playData.Tiles.ElementAtOrDefault(i) : null;
            playTap[i].Text = tile?.Tap ?? "—";
            playHold[i].Text = tile?.Hold ?? "—";
            PaintLed(playOn[i], "ON", tile?.On);
            PaintLed(playOff[i], "OFF", tile?.Off);
            bool marked = ready && tile is not null && (active is int scene ? tile.Scene == scene : tile.IsBase);
            playTiles[i].Tag = marked;
            playTiles[i].BorderBrush = marked ? UiTheme.Accent : UiTheme.Line;
            playTiles[i].Background = marked ? UiTheme.AccentBg : UiTheme.Surface1;

            bool exists = i < state.SceneCount;
            bool current = ready && active == i;
            playChips[i].IsVisible = exists;
            playChips[i].BorderBrush = current ? UiTheme.Accent : UiTheme.Line;
            playChips[i].Background = current ? UiTheme.AccentBg : Brushes.Transparent;
            playChipNames[i].Text = ShownName(i) ?? "";
        }
        playStatus.Foreground = playMessage is null ? UiTheme.Text2 : UiTheme.Danger;
        playStatus.Text = playMessage
            ?? (!online ? MacText.T("Conecta la GP-200 con firmware Custom 0.8.5 para ver Play View.")
                : playData?.Notice ?? (playData is null ? MacText.T("Leyendo la pedalera…") : ""));
        playStatus.IsVisible = playStatus.Text.Length > 0;
    }
}
