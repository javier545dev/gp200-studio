// Ported from Editor/Source/UI/SceneToolbar.cs @ b7c6615; restyled as the scene bar of artboard 04 (main-fidelity S3).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// Scene bar: BASE and A-H. With a Custom GP-200 connected the letters recall (click) and capture (right click) the
/// pedal's scenes; Core owns the mailbox transaction and readback. Without it they preview the scenes of the song spec.
/// </summary>
internal sealed class SceneToolbar : StackPanel
{
    internal readonly CheckBox Toggle = new() { Tag = "scene-toggle", IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FontSize = 12 };
    internal readonly StackPanel Choices = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    internal readonly Button BaseButton = SceneButton("BASE");
    internal readonly Button[] Buttons = new Button[8];
    /// <summary>Dashed amber frame over each letter, shown while the pedal's active scene has uncaptured edits (Fable review S5).</summary>
    internal readonly Avalonia.Controls.Shapes.Rectangle[] EditingFrames = Enumerable.Range(0, 8).Select(_ => EditingFrame()).ToArray();
    /// <summary>Raised when the scene shown on the chain changes (null = BASE), so the window can redraw the summary.</summary>
    internal Action<string?>? ShownChanged { get; set; }
    internal Func<int, Task<int>> Execute { get; set; } = _ => throw new InvalidOperationException("Disconnected");
    internal Action<Exception>? Failed { get; set; }
    /// <summary>Shows a scene of the song spec on the chain (null = BASE) when no Custom GP-200 drives the bar.</summary>
    internal Action<string?>? Preview { get; set; }
    internal int? Status { get; private set; }
    internal int? Slot { get; private set; }
    bool connected;
    bool busy;
    bool paused;
    int? previewed;
    bool editing;
    string? lastShown;
    HashSet<string> stored = [];
    Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
    readonly string?[] shownNames = new string?[8];
    // Custom 0.8.5 (odd/tasks/firmware-0.8.5.md T2): the names the pedal stores for the Scenes of the active bank, and whether this
    // firmware has them at all. A pedal name takes priority over the song spec's label; the letter stays when there is neither.
    PedalSceneNames? pedalNames;
    bool namesSupported;
    readonly Grid[] sceneHosts = new Grid[8];
    HeaderMenu? openMenu;

    internal SceneToolbar()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        Toggle.Content = MacText.T("Activar escenas");
        Choices.Children.Add(BaseButton);
        Children.Add(Choices);
        Children.Add(Toggle);
        Toggle.Click += async (_, _) => await Run(Status == ScenesOff ? 2 : 1);
        ToolTip.SetTip(BaseButton, MacText.T("BASE es el preset guardado."));
        BaseButton.Click += async (_, _) => await ReturnToBase();
        for (var index = 0; index < Buttons.Length; index++)
        {
            var scene = index;
            var button = SceneButton(((char)('A' + index)).ToString());
            button.Tag = $"scene-{index}";
            ToolTip.SetTip(button, SceneTip);
            button.Click += async (_, _) => await Pick(scene);
            var captureGesture = false;
            button.AddHandler(PointerPressedEvent, (_, eventArgs) =>
            {
                if (!eventArgs.GetCurrentPoint(button).Properties.IsRightButtonPressed)
                    return;
                captureGesture = true;
                eventArgs.Pointer.Capture(button);
                eventArgs.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            button.AddHandler(PointerReleasedEvent, async (_, eventArgs) =>
            {
                var capture = captureGesture && button.Bounds.Contains(eventArgs.GetPosition(button));
                captureGesture = false;
                if (eventArgs.Pointer.Captured == button)
                    eventArgs.Pointer.Capture(null);
                if (!capture)
                    return;
                eventArgs.Handled = true;
                await OnSceneContextAsync(scene);
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            button.AddHandler(PointerCaptureLostEvent, (_, _) => captureGesture = false);
            Buttons[index] = button;
            // The frame sits over the button (an Avalonia Border has no dashed stroke); it never takes the pointer.
            Choices.Children.Add(sceneHosts[index] = new Grid { Children = { button, EditingFrames[index] } });
        }
        Refresh();
    }

    // Artboard 04 .sc through the button factory (Fable review S3, section 10): 28 high, 0 10, radius 7, 12/800.
    static Button SceneButton(string label)
    {
        var button = UiButtons.Shape(new Button { Content = label }, ButtonKind.Scene);
        // Paint keeps per-state colours in the button's resources; the shared "ui" hover style would turn the amber
        // active scene grey, so scene buttons take the factory's shape without its colour class.
        button.Classes.Remove("ui");
        return button;
    }

    static Avalonia.Controls.Shapes.Rectangle EditingFrame() => new()
    {
        Stroke = UiTheme.Accent, StrokeThickness = 1, StrokeDashArray = [3, 2], RadiusX = 7, RadiusY = 7,
        IsVisible = false, IsHitTestVisible = false,
    };

    // Upstream SceneToolbar.cs:59: enabled=Status!=4. Status 4 means Scenes mode is off.
    // BASE is status 5 (SceneMailbox.StatusFor(255)), so recall stays enabled from BASE.
    internal const int ScenesOff = 4;

    /// <summary>Widest a scene name gets (L6); below <see cref="NameMinWidth"/> the letters show alone.</summary>
    internal const double NameMaxWidth = 150, NameMinWidth = 36;
    const double NameGap = 6;

    internal static int RecallCommandFor(int scene) => scene is >= 0 and < 4 ? 3 + scene : scene is >= 4 and < 8 ? 7 + scene : throw new ArgumentOutOfRangeException(nameof(scene));
    internal static int CaptureCommandFor(int scene) => scene is >= 0 and < 4 ? 7 + scene : scene is >= 4 and < 8 ? 11 + scene : throw new ArgumentOutOfRangeException(nameof(scene));

    /// <summary>True when the connected Custom GP-200 drives the bar (its scene state is known).</summary>
    bool DeviceDriven => connected && Status.HasValue;

    /// <summary>The scene shown on the chain: the pedal's active scene, or the previewed one; null for BASE.</summary>
    internal string? ShownScene => ActiveIndex is int index ? ((char)('A' + index)).ToString() : null;

    int? ActiveIndex => DeviceDriven
        ? Enumerable.Range(0, Buttons.Length).Select(i => (int?)i).FirstOrDefault(i => Status == SceneMailbox.StatusFor(i!.Value))
        : previewed;

    /// <summary>
    /// A parameter edit was sent to the pedal. While one of its scenes is active the edit is not in that scene until it
    /// is captured (right click), so the letter shows the dashed editing state.
    /// </summary>
    internal void MarkEdited()
    {
        if (!DeviceDriven || ActiveIndex is null) return;
        editing = true;
        Refresh();
    }

    /// <summary>
    /// The scene letters the song spec stores (the others are shown dimmed) and the name it gives each one, shown next
    /// to the letter of every stored scene (artboard 04 .sc: "A Ritmo seco").
    /// </summary>
    internal void SetStored(IEnumerable<string> ids, IReadOnlyDictionary<string, string>? labels = null)
    {
        stored = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, label) in labels ?? new Dictionary<string, string>())
            if (!string.IsNullOrWhiteSpace(label)) names[id] = label.Trim();
        Refresh();
        InvalidateMeasure();
    }

    // Named content of each letter: a row with the letter and its name (built on first use).
    readonly StackPanel?[] namedRows = new StackPanel?[8];
    readonly TextBlock?[] plainLabels = new TextBlock?[8];
    readonly Dictionary<string, double> naturalWidths = [];
    double nameCap = NameMaxWidth;
    bool namesShown = true;

    string SceneTip => namesSupported
        ? MacText.T("Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar o poner nombre. Guarda para conservar las escenas y sus nombres.")
        : MacText.T("Pulsa para recuperar. Pulsa de nuevo la escena activa para volver a BASE. Clic derecho para capturar. Guarda para conservar las escenas.");

    /// <summary>
    /// .sc content: the bare letter (the factory's centred TextBlock), or for a stored, named scene a row of
    /// <b>letter</b>, 6 px, name (11.5 px / 600, ellipsis, at most 150 px) in the button's own ink. The full name is in
    /// the tooltip, so it stays readable when the bar trims it.
    /// </summary>
    /// <summary>The scene's short name for its button: song specs write "Name: what changes"; the rest goes to the tooltip.</summary>
    internal static string ShortName(string label)
    {
        int cut = label.IndexOfAny([':', '—']);
        return (cut > 0 ? label[..cut] : label).Trim();
    }

    void Label(int index, string? name)
    {
        var button = Buttons[index];
        string letter = ((char)('A' + index)).ToString();
        Avalonia.Automation.AutomationProperties.SetName(button, name is null ? $"{MacText.T("Escena")} {letter}" : $"{MacText.T("Escena")} {letter} {name}");
        // The tooltip follows the firmware too (it mentions the name entry only where it exists).
        ToolTip.SetTip(button, name is null ? SceneTip : $"{MacText.T("Escena")} {letter}: {name}\n{SceneTip}");
        if (shownNames[index] == name && button.Content is Control) return;
        plainLabels[index] ??= button.Content as TextBlock;
        shownNames[index] = name;
        if (name is null)
        {
            if (plainLabels[index] is { } plain) button.Content = plain;
            return;
        }
        var row = namedRows[index] ??= new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = NameGap, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = letter, FontWeight = FontWeight.ExtraBold, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock
                {
                    Tag = "scene-name", FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        var block = (TextBlock)row.Children[1];
        block.Text = ShortName(name);
        Fit(block);
        button.Content = row;
    }

    IEnumerable<TextBlock> NameBlocks() => Enumerable.Range(0, Buttons.Length)
        .Where(i => shownNames[i] is not null && namedRows[i] is not null).Select(i => (TextBlock)namedRows[i]!.Children[1]);

    double NaturalWidth(TextBlock block)
    {
        string text = block.Text ?? "";
        if (naturalWidths.TryGetValue(text, out var width)) return width;
        using var layout = new Avalonia.Media.TextFormatting.TextLayout(text, new Typeface(block.FontFamily, block.FontStyle, block.FontWeight), block.FontSize, null);
        return naturalWidths[text] = Math.Ceiling(layout.WidthIncludingTrailingWhitespace);
    }

    void ApplyNames(double cap, bool shown)
    {
        nameCap = cap;
        namesShown = shown;
        foreach (var block in NameBlocks()) Fit(block);
    }

    // A trimmed name takes the whole cap (an ellipsis ends at a glyph and would leave the gap to the explanation).
    void Fit(TextBlock block)
    {
        double width = NaturalWidth(block) > nameCap ? nameCap : double.NaN;
        if (block.MaxWidth != nameCap) block.MaxWidth = nameCap;
        if (!block.Width.Equals(width)) block.Width = width;
        if (block.IsVisible != namesShown) block.IsVisible = namesShown;
    }

    /// <summary>
    /// L6: when the bar gives less room than the names need, they shrink together (the shortest keep their width) down
    /// to <see cref="NameMinWidth"/>; below that the letters show alone. Computed from the text widths, so the same
    /// room always gives the same names and the layout settles in one pass.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        var blocks = NameBlocks().ToList();
        var size = base.MeasureOverride(availableSize);
        if (blocks.Count == 0) return size;
        double cap = NameMaxWidth;
        bool shown = true;
        if (!double.IsInfinity(availableSize.Width))
        {
            double current = blocks.Where(b => b.IsVisible).Sum(b => b.DesiredSize.Width + NameGap);
            double room = availableSize.Width - (size.Width - current) - blocks.Count * NameGap;
            var widths = blocks.Select(b => Math.Min(NaturalWidth(b), NameMaxWidth)).OrderBy(w => w).ToList();
            if (widths.Sum() > room)
            {
                cap = 0;
                double left = room;
                for (int i = 0; i < widths.Count; i++)
                {
                    int rest = widths.Count - i;
                    if (widths[i] * rest > left) { cap = Math.Floor(left / rest); break; }
                    left -= widths[i];
                }
                shown = cap >= NameMinWidth;
                if (!shown) cap = NameMaxWidth;
            }
        }
        if (cap == nameCap && shown == namesShown) return size;
        ApplyNames(cap, shown);
        return base.MeasureOverride(availableSize);
    }

    /// <summary>Back to BASE without notifying (the chain was rebuilt for another preset).</summary>
    internal void ResetPreview()
    {
        previewed = null;
        editing = false;
        Refresh();
    }

    internal void Session(bool custom, bool ready, int? slot)
    {
        if (!ready || Slot != slot)
        {
            Status = null;
            pedalNames = null;
            bankWatch.Forget();
        }
        Slot = slot;
        connected = custom && ready;
        Refresh();
    }

    internal void Confirm(int? status)
    {
        if (status is < 0 or > 9)
            throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
        Refresh();
    }

    internal void Pause(bool value)
    {
        paused = value;
        Refresh();
    }

    internal Task CaptureForTestAsync(int scene, bool releasedInside) => releasedInside ? Run(CaptureCommandFor(scene)) : Task.CompletedTask;
    internal Task ToggleForTestAsync() => Run(Status == ScenesOff ? 2 : 1);
    internal Task ReturnToBaseForTestAsync() => ReturnToBase();

    async Task Pick(int scene)
    {
        if (DeviceDriven)
        {
            await Run(RecallCommandFor(scene));
            return;
        }
        previewed = previewed == scene ? null : scene;
        editing = false;
        Refresh();
        Preview?.Invoke(ShownScene);
    }

    async Task ReturnToBase()
    {
        if (DeviceDriven)
        {
            // Upstream gesture: recalling the active scene again returns the pedal to BASE.
            if (ActiveIndex is int active)
                await Run(RecallCommandFor(active));
            return;
        }
        previewed = null;
        editing = false;
        Refresh();
        Preview?.Invoke(null);
    }

    async Task Run(int command)
    {
        if (busy || paused || !connected || Status is null || (command >= 11 && !Mx42SceneUsb.Universal))
        {
            Refresh();
            return;
        }
        if (command >= 3 && Status == ScenesOff)
            return;
        busy = true;
        Refresh();
        try
        {
            var result = await Execute(command);
            if (command >= 3) editing = false; // a recall leaves the edits, a capture stores them
            Confirm(result);
        }
        catch (Exception error)
        {
            Confirm(null);
            Failed?.Invoke(error);
        }
        finally
        {
            busy = false;
            Refresh();
        }
    }

    // ---------- Scene names stored on the pedal (Custom 0.8.5, S3) ----------

    /// <summary>The firmware stores Scene names: right-click then offers "Nombre de escena…" next to the capture.</summary>
    internal bool NamesSupported
    {
        get => namesSupported;
        set
        {
            if (namesSupported == value) return;
            namesSupported = value;
            if (!value) pedalNames = null;
            Refresh();
        }
    }

    // S7b (odd/tasks/firmware-0.8.5.md): the names read carries the bank's generation and Scene count; a change of either for the same preset means the bank
    // was saved on the pedal. Raised only when the user is not editing scenes here and no command is running (else it is reported at the next idle sight).
    readonly SceneBankWatch bankWatch = new();

    /// <summary>Raised when the pedal saved another Scene bank for the preset the bar shows; the window refreshes what it shows of the bank.</summary>
    internal Action? BankChanged { get; set; }

    /// <summary>The bank generation a names read reports (upstream <c>SceneLabels.Generation</c>); tests replace it, names they build carry none.</summary>
    internal Func<PedalSceneNames, uint?> GenerationOf { get; set; } = names => names.Source?.Generation;

    /// <summary>The active Scene has parameter edits that were not captured yet (the dashed frame): the user is editing scenes in the app.</summary>
    internal bool Editing => editing;

    /// <summary>The names read from the pedal for the active bank; ignored when they belong to another preset than the bar's.</summary>
    internal void SetPedalNames(PedalSceneNames? value)
    {
        pedalNames = value is not null && value.Slot == Slot ? value : null;
        Refresh();
        if (pedalNames is not { } names || !DeviceDriven || GenerationOf(names) is not uint generation) return;
        // A read made by the app's own command (the rename's verified names) is not news: it becomes the baseline. While the window is sending
        // something or the user has uncaptured scene edits, a change waits for the next idle read instead.
        if (busy) bankWatch.Forget();
        if (bankWatch.Observe(names.Slot, generation, names.Count, mayRefresh: busy || !paused && !editing))
            BankChanged?.Invoke();
    }

    /// <summary>The name the pedal stores for each Scene A-H of the shown bank (null = letter only); null while the bar is not driven by the pedal.</summary>
    internal IReadOnlyList<string?>? PedalNames => DeviceDriven && pedalNames is { } names && names.Slot == Slot ? names.Names : null;

    /// <summary>Raised with the Scene (0 = A) and the wire ID the user picked (0 = the letter alone); the window confirms and writes it.</summary>
    internal Func<int, byte, Task>? Rename { get; set; }

    string? PedalNameFor(int index) => DeviceDriven && pedalNames is { } names && names.Slot == Slot ? names.NameOf(index) : null;

    /// <summary>Why "Nombre de escena…" is off for <paramref name="scene"/>, or null when it can be used.</summary>
    string? RenameBlockedReason(int scene)
    {
        if (busy || paused) return MacText.T("Espera a que termine la operación en curso.");
        if (pedalNames is null) return MacText.T("Los nombres de escena de este preset aún no se han leído de la GP-200.");
        if (pedalNames.Count == 0) return MacText.T("Este preset no tiene escenas: captura una escena primero.");
        if (scene >= pedalNames.Count) return string.Format(MacText.T("Este preset solo tiene las escenas A … {0}."), (char)('A' + pedalNames.Count - 1));
        return null;
    }

    /// <summary>What a right click on a scene letter does: on firmware with Scene names a menu (capture, name); otherwise the capture itself.</summary>
    async Task OnSceneContextAsync(int scene)
    {
        if (!(namesSupported && DeviceDriven))
        {
            await Run(CaptureCommandFor(scene));
            return;
        }
        OpenMenu(BuildSceneMenu(scene), scene);
    }

    HeaderMenu BuildSceneMenu(int scene)
    {
        char letter = (char)('A' + scene);
        string? blocked = RenameBlockedReason(scene);
        var items = new List<HeaderMenuItem>
        {
            new(string.Format(MacText.T("Capturar escena {0}"), letter), null, () => _ = Run(CaptureCommandFor(scene))),
            new(MacText.T("Nombre de escena…"), null, () => OpenMenu(BuildNamePicker(scene), scene), Enabled: blocked is null, Tooltip: blocked),
        };
        return new HeaderMenu(Buttons[scene], items, string.Format(MacText.T("Opciones de la escena {0}"), letter), PlacementMode.BottomEdgeAlignedLeft, verticalOffset: 4);
    }

    /// <summary>"Solo la letra" and the 31 names of the firmware, the Scene's current one marked; scrolls (33 rows do not fit a window).</summary>
    HeaderMenu BuildNamePicker(int scene)
    {
        byte current = pedalNames is { } names && scene < names.Ids.Length ? names.Ids[scene] : (byte)0;
        var items = new List<HeaderMenuItem>();
        for (int id = 0; id < SceneNameCatalog.Ids.Count; id++)
        {
            byte pick = (byte)id;
            items.Add(new(id == 0 ? MacText.T("Solo la letra") : SceneNameCatalog.Ids[id], null, () => _ = RenameAsync(scene, pick), Selected: id == current));
        }
        return new HeaderMenu(Buttons[scene], items, string.Format(MacText.T("Nombre de la escena {0}"), (char)('A' + scene)), PlacementMode.BottomEdgeAlignedLeft, verticalOffset: 4, maxHeight: 320);
    }

    void OpenMenu(HeaderMenu menu, int scene)
    {
        openMenu?.Close();
        var host = sceneHosts[scene];
        host.Children.Add(menu.Popup);
        menu.Popup.Closed += (_, _) =>
        {
            if (openMenu == menu) openMenu = null;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => host.Children.Remove(menu.Popup));
        };
        openMenu = menu;
        menu.Open();
    }

    async Task RenameAsync(int scene, byte id)
    {
        if (Rename is null || busy) return;
        busy = true;
        Refresh();
        try { await Rename(scene, id); }
        catch (Exception error) { Failed?.Invoke(error); }
        finally
        {
            busy = false;
            Refresh();
        }
    }

    internal HeaderMenu? OpenMenuForTest => openMenu;
    internal Task SceneContextForTestAsync(int scene) => OnSceneContextAsync(scene);
    internal HeaderMenu BuildSceneMenuForTest(int scene) => BuildSceneMenu(scene);
    internal HeaderMenu BuildNamePickerForTest(int scene) => BuildNamePicker(scene);

    void Refresh()
    {
        var enabled = Status.HasValue ? Status != ScenesOff : connected && Toggle.IsChecked == true;
        Toggle.IsChecked = enabled;
        Toggle.IsEnabled = connected && Status.HasValue && !busy && !paused;
        Toggle.IsVisible = connected;
        var device = DeviceDriven;
        var active = ActiveIndex;
        if (active is null || !device) editing = false;
        for (var index = 0; index < Buttons.Length; index++)
        {
            var available = index < 4 || Mx42SceneUsb.Universal;
            var empty = !device && !stored.Contains(((char)('A' + index)).ToString());
            var edited = editing && active == index;
            Paint(Buttons[index], active == index, empty, edited);
            var letter = ((char)('A' + index)).ToString();
            Label(index, PedalNameFor(index) ?? (stored.Contains(letter) ? names.GetValueOrDefault(letter) : null));
            EditingFrames[index].IsVisible = edited;
            Buttons[index].IsEnabled = !device || (enabled && Toggle.IsEnabled && available);
        }
        Paint(BaseButton, active is null, empty: false, edited: false);
        BaseButton.IsEnabled = !device || (!busy && !paused);
        var shown = ShownScene;
        if (shown != lastShown)
        {
            lastShown = shown;
            ShownChanged?.Invoke(shown);
        }
    }

    /// <summary>
    /// Artboard 04: amber when pressed, outlined on s2 when stored, transparent and dimmed when empty; while the pressed
    /// scene is being edited: acc-bg, acc text and the dashed frame instead of the solid border.
    /// </summary>
    static void Paint(Button button, bool pressed, bool empty, bool edited)
    {
        IBrush background = edited ? UiTheme.AccentBg : pressed ? UiTheme.Accent : empty ? Brushes.Transparent : UiTheme.Surface2;
        IBrush border = edited ? Brushes.Transparent : pressed ? UiTheme.Accent : empty ? UiTheme.Line : UiTheme.Line2;
        IBrush foreground = edited ? UiTheme.Accent : pressed ? UiTheme.AccentInk : empty ? UiTheme.Text3 : UiTheme.Text;
        button.Background = background;
        button.BorderBrush = border;
        button.Foreground = foreground;
        button.Padding = new Thickness(empty && !pressed ? 9 : 10, 0);
        // Fluent replaces the local brushes while hovered or pressed: keep the state colours there too.
        button.Resources["ButtonBackgroundPointerOver"] = pressed ? background : UiTheme.Surface3;
        button.Resources["ButtonBackgroundPressed"] = pressed ? background : UiTheme.Surface3;
        button.Resources["ButtonForegroundPointerOver"] = foreground;
        button.Resources["ButtonForegroundPressed"] = foreground;
        button.Resources["ButtonBorderBrushPointerOver"] = border;
        button.Resources["ButtonBorderBrushPressed"] = border;
        button.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushDisabled"] = UiTheme.Line;
        button.Resources["ButtonForegroundDisabled"] = UiTheme.Text3;
    }
}
