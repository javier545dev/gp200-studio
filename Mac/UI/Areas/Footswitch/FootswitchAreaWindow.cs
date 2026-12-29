// Ported from Editor/Source/UI/SceneFootswitchSettings.cs (Goaltoday, WPF; the footswitch tab of SettingsWindow):
// FS mode, footswitch template (Patch/Stomp/User, plus Scenes when the Custom firmware answers), template reset and the
// TAP/HOLD assignments, every write confirmed and read back by the upstream services.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>Scene FS assignments as read from the pedal (actions per slot; status 0 = ready).</summary>
internal sealed record SceneTable(IReadOnlyList<int> Actions, int Status);

/// <summary>What the Footswitch window needs from the app (and tests replace).</summary>
internal interface IFootswitchHost
{
    bool Connected { get; }
    bool Busy { get; }
    /// <summary>The Custom (MX42) profile is active.</summary>
    bool IsMx42 { get; }
    Task<bool> ConfirmAsync(string message);
    Task<DeviceSettings> ReadSettingsAsync();
    /// <summary>Reads the Scene FS table; throws when the firmware does not answer it.</summary>
    Task<SceneTable> ReadSceneTableAsync();
    /// <summary>Scene status of the active preset (4 = scenes off), null when it could not be read.</summary>
    Task<int?> ReadSceneStatusAsync();
    /// <summary>Turns the scene footswitch mode on or off; returns the status the pedal reports.</summary>
    Task<int> SetSceneModeAsync(bool scenes);
    Task<DeviceSettings> ApplyAsync(DeviceSettingChange change);
    /// <summary>Upstream reset of one stock template (it saves the previous state in Backups first).</summary>
    Task<DeviceSettings> ResetTemplateAsync(int template);
    /// <summary>Upstream Scene FS write of one slot (backup, single send, verified readback).</summary>
    Task<SceneTable> SetSceneAsync(int slot, int action);
}

internal sealed class FootswitchAreaWindow : AreaWindow
{
    static readonly string[] SceneActions = [.. DeviceSettings.Actions, "Scene A", "Scene B", "Scene C", "Scene D", "Capture"];
    static readonly string[] Combinations = ["FS1 + FS5", "FS5 + FS6", "FS6 + FS7", "FS7 + FS8"];

    readonly IFootswitchHost host;
    // Layout: odd/tasks/fable-review-areas.md 2.5 (empty state until read, toolbar row, tiles that are the cards).
    readonly StackPanel page = AreaKit.Stack();
    readonly ScrollViewer scroll;
    readonly TextBlock status = AreaControls.Status("FootswitchStatus");
    readonly Button read = AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Leer GP-200"), "ReadFootswitch");
    readonly Button readEmpty = AreaKit.Primary(new Button { Name = "ReadFootswitchEmpty", Content = MacText.T("Leer GP-200") });
    DeviceSettings? state;
    SceneTable? table;
    string? sceneError;
    int? sceneStatus;
    int editingTemplate;
    bool busy;
    Task pending = Task.CompletedTask;

    internal Task Idle() => pending;

    bool HasSceneControl => host.IsMx42 || table?.Status is 0 or 1;

    /// <summary>Upstream SceneFootswitch.Template: a scene status means Scenes (3), else the stock template, else unknown (-1).</summary>
    internal static int TemplateFor(int stock, int? sceneStatus) =>
        sceneStatus is >= 0 and <= 3 or 5 or >= 6 and <= 9 ? 3 : stock is >= 0 and <= 2 ? stock : -1;

    internal FootswitchAreaWindow(IFootswitchHost host)
        : base("Footswitch", MacText.T("Qué hace cada footswitch en TAP y en HOLD"), 880, 700, Icons.Footswitch)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Asignación de footswitch"); // window list name; the header shows the short title
        AddHeaderAction(read);
        scroll = ScrollBody(page);
        UseStatus(status);
        ShowConnection();
        Say(host.Connected ? MacText.T("Ajustes no leídos.") : MacText.T("GP-200 desconectada."));
        Render();
        read.Click += (_, _) => ReadNow();
        readEmpty.Click += (_, _) => ReadNow();
        Opened += (_, _) => { if (host.Connected) ReadNow(); };
        Closing += (_, e) =>
        {
            if (!busy) return;
            e.Cancel = true;
            Say(MacText.T("Espera a que termine la lectura o verificación en curso."));
        };
    }

    void ReadNow() => pending = Work(async () => { await ReadAll(); Render(); return MacText.T("Asignaciones leídas de GP-200."); });

    /// <summary>Status bar text; danger only for a real error (being offline or a refusal is not one).</summary>
    void Say(string text, bool error = false) => SetStatus(text, error);

    async Task ReadAll()
    {
        state = await host.ReadSettingsAsync();
        table = null;
        sceneError = null;
        sceneStatus = null;
        // Upstream probes the device directly: a validated Scene FS reply is the capability.
        try
        {
            if (!host.IsMx42) throw new NotSupportedException(MacText.T("Las escenas requieren el perfil Custom (MX42)."));
            table = await host.ReadSceneTableAsync();
            if (table.Status != 0) sceneError = MacText.T("La configuración Scene FS no está lista. Vuelve a leer.");
        }
        catch (Exception ex) { sceneError = ex.Message; }
        if (HasSceneControl) sceneStatus = await host.ReadSceneStatusAsync();
        editingTemplate = TemplateFor(state.Global(24), sceneStatus);
    }

    async Task Work(Func<Task<string>> action)
    {
        if (busy) return;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { Say(refusal); return; }
        busy = true;
        read.IsEnabled = readEmpty.IsEnabled = page.IsEnabled = false;
        Say(MacText.T("Comunicando con GP-200…"));
        try { Say(await action()); }
        catch (Exception ex)
        {
            // As upstream: after a failure the assignments must be read again before editing.
            state = null;
            Render();
            Say(ex.Message, error: true);
        }
        finally
        {
            busy = false;
            read.IsEnabled = page.IsEnabled = true;
            readEmpty.IsEnabled = host.Connected;
            ShowConnection();
        }
    }

    void ShowConnection() => SetConnection(host.Connected);

    /// <summary>A capital section label 6 px above tiles that are themselves the cards (no frame around them).</summary>
    void Group(string title, Control content)
    {
        var section = new StackPanel { Spacing = 6 };
        section.Children.Add(AreaKit.SectionLabel(title));
        section.Children.Add(content);
        page.Children.Add(section);
    }

    /// <summary>Common gate of every write: not busy, connected, no live edit, and confirmed by the user.</summary>
    async Task<bool> MayWrite(string question)
    {
        await Task.Yield(); // leave the control's change event before the panel is rebuilt
        if (busy) return false;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { Render(); Say(refusal); return false; }
        if (await host.ConfirmAsync(question)) return true;
        Render();
        Say(AreaControls.Cancelled);
        return false;
    }

    void Request(Func<DeviceSettingChange> make) => pending = ApplyAsync(make);

    async Task ApplyAsync(Func<DeviceSettingChange> make)
    {
        DeviceSettingChange change;
        try { change = make(); }
        catch (ArgumentOutOfRangeException ex) { Say(ex.Message, error: true); return; }
        if (!await MayWrite(AreaControls.Confirm(change.Description))) return;
        await Work(async () => { state = await host.ApplyAsync(change); Render(); return MacText.T("Verificado: ") + change.Description; });
    }

    string[] TemplateLabels()
    {
        var labels = new List<string> { MacText.T("Modo Patch"), MacText.T("Modo Stomp"), MacText.T("Modo User") };
        if (HasSceneControl) labels.Add(MacText.T("Escenas"));
        return [.. labels];
    }

    async Task ChangeTemplate(int selected)
    {
        var labels = TemplateLabels();
        if (!await MayWrite(string.Format(CultureInfo.CurrentCulture, MacText.T("¿Cambiar la plantilla de footswitch a {0}?"), labels[selected]))) return;
        await Work(async () =>
        {
            if (host.IsMx42 || HasSceneControl)
            {
                if (!HasSceneControl) throw new NotSupportedException(MacText.T("El modo Scenes no está verificado para esta generación."));
                int actual = await host.SetSceneModeAsync(selected == 3);
                if (selected == 3 && actual == 4 || selected != 3 && actual != 4) throw new IOException(MacText.T("La GP-200 no confirmó el cambio de modo de escenas."));
            }
            if (selected < 3) state = await host.ApplyAsync(DeviceSettings.SetGlobal(24, selected));
            await ReadAll();
            if (editingTemplate != selected) throw new IOException(MacText.T("La plantilla releída no coincide con el modo pedido."));
            Render();
            return MacText.T("Modo Footswitch confirmado.");
        });
    }

    async Task ResetTemplate(int template, string label)
    {
        if (!await MayWrite(string.Format(CultureInfo.CurrentCulture, MacText.T("¿Restablecer las asignaciones de {0}? Se guardará una copia previa en Backups."), label))) return;
        await Work(async () =>
        {
            state = await host.ResetTemplateAsync(template);
            Render();
            return MacText.T("Solicitud de reset enviada; plantilla releída. Copia previa en Backups.");
        });
    }

    async Task SetScene(int slot, int action, string description)
    {
        if (!await MayWrite(AreaControls.Confirm(description))) return;
        await Work(async () =>
        {
            table = await host.SetSceneAsync(slot, action);
            Render();
            return MacText.T("Asignación comprobada.");
        });
    }

    /// <summary>A footswitch tile: a card (s1, line, radius 10, padding 12) with its name as a cap.</summary>
    static (Border Tile, StackPanel Rows) Tile(string title)
    {
        var rows = new StackPanel { Spacing = 6 };
        rows.Children.Add(AreaKit.SectionLabel(title));
        return (AreaKit.Panel(rows), rows);
    }

    /// <summary>Tiles in 4 even columns, 10 apart, so the TAP/HOLD pickers line up.</summary>
    static Grid Tiles(string name, IReadOnlyList<Border> tiles)
    {
        var grid = new Grid { Name = name, ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 10, RowSpacing = 10 };
        for (int i = 0; i < tiles.Count; i++)
        {
            if (i % 4 == 0) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(tiles[i], i / 4);
            Grid.SetColumn(tiles[i], i % 4);
            grid.Children.Add(tiles[i]);
        }
        return grid;
    }

    /// <summary>"TAP"/"HOLD" as a 40 wide cap, then the select stretched.</summary>
    static Grid TileRow(string label, Control value)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("40,*") };
        var cap = AreaKit.SectionLabel(label);
        cap.Width = 40;
        cap.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(cap);
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        return row;
    }

    static ComboBox Stretch(ComboBox combo)
    {
        combo.Width = double.NaN;
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        return combo;
    }

    /// <summary>A toolbar caption: the row's label restyled as a cap, sized to its text, 8 px before the select.</summary>
    static DockPanel ToolbarItem(DockPanel row)
    {
        row.Margin = new Thickness(0);
        row.VerticalAlignment = VerticalAlignment.Center;
        var label = row.Children.OfType<TextBlock>().First();
        label.Text = label.Text?.ToUpper(CultureInfo.CurrentCulture);
        label.FontSize = 10.5;
        label.FontWeight = FontWeight.Bold;
        label.LetterSpacing = 0.9;
        label.Width = double.NaN;
        label.Margin = new Thickness(0, 0, 8, 0);
        return row;
    }

    void Render()
    {
        page.Children.Clear();
        if (state is not { } s)
        {
            var empty = AreaKit.Empty(Icons.Footswitch, MacText.T("Ajustes no leídos"),
                host.Connected ? MacText.T("Lee la GP-200 para ver y cambiar sus footswitches.") : MacText.T("Conecta la GP-200 en la ventana principal primero."),
                readEmpty);
            empty.Name = "FootswitchEmpty";
            readEmpty.IsEnabled = host.Connected && !busy;
            // The scroll body keeps a 16 px right gutter; the same margin keeps the empty state centred.
            Body = new Border { Child = empty, Margin = new Thickness(0, 0, 16, 0) };
            return;
        }
        Body = scroll;

        // Toolbar row (no card): FS Mode, Template, then Reset template… on the right.
        var toolbar = new Grid { Name = "FootswitchToolbar", Height = 30, ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
        toolbar.Children.Add(ToolbarItem(AreaControls.Choice("Global35", "FS Mode", ["Wait", "Initial"], s.Global(35), 0, v => Request(() => DeviceSettings.SetGlobal(35, v)), 70, 120)));
        var labels = TemplateLabels();
        var template = AreaControls.Combo("FootswitchTemplate", labels, Math.Min(editingTemplate, labels.Length - 1), 160);
        int shown = editingTemplate;
        template.SelectionChanged += (_, _) =>
        {
            int selected = template.SelectedIndex;
            if (selected >= 0 && selected != shown) pending = ChangeTemplate(selected);
        };
        var templateRow = ToolbarItem(AreaControls.Row(MacText.T("Plantilla"), template, 70));
        templateRow.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(templateRow, 1);
        toolbar.Children.Add(templateRow);
        if (editingTemplate is >= 0 and <= 2)
        {
            var reset = AreaKit.DangerText(new Button { Name = "ResetTemplate", Content = MacText.T("Restablecer plantilla…"), VerticalAlignment = VerticalAlignment.Center });
            int current = editingTemplate;
            string label = labels[current];
            reset.Click += (_, _) => pending = ResetTemplate(current, label);
            Grid.SetColumn(reset, 3);
            toolbar.Children.Add(reset);
        }
        page.Children.Add(toolbar);

        if (editingTemplate < 0)
        {
            page.Children.Add(AreaKit.Notice(MacText.T("Modo Footswitch desconocido conservado. Relee el equipo antes de editar asignaciones."), onBackground: true));
            return;
        }
        if (editingTemplate == 3)
            page.Children.Add(AreaKit.Notice(table?.Status == 0
                ? MacText.T("Scene FS · Asignaciones leídas de GP-200. Se usa su persistencia de ajustes globales. Capture: mantén pulsado mientras eliges una escena.")
                : MacText.T("Las asignaciones requieren firmware con soporte USB Scene FS. Pulsa Leer GP-200 después de instalarlo. ") + sceneError, onBackground: true));

        var switches = new List<Border>();
        for (int i = 0; i < 8; i++)
        {
            int slot = i * 2;
            var (tile, rows) = Tile($"FS {i + 1}");
            if (editingTemplate == 3)
            {
                rows.Children.Add(ScenePicker(slot, "TAP", $"Scene{i}Tap", table?.Actions.Count == 22));
                rows.Children.Add(ScenePicker(slot + 1, "HOLD", $"Scene{i}Hold", table?.Actions.Count == 22));
            }
            else
            {
                rows.Children.Add(Assignment(s, slot, "TAP", $"Fs{i}Tap"));
                rows.Children.Add(Assignment(s, slot + 1, "HOLD", $"Fs{i}Hold"));
            }
            switches.Add(tile);
        }
        Group(MacText.T("Footswitches"), Tiles("FootswitchTiles", switches));

        bool wide = table?.Actions.Count == 22;
        if (editingTemplate == 3 && wide)
        {
            string[] names = [.. Combinations, "EXT 1", "EXT 2"];
            var extra = new List<Border>();
            for (int j = 0; j < 6; j++)
            {
                var (tile, rows) = Tile(names[j]);
                rows.Children.Add(ScenePicker(16 + j, "TAP", $"SceneExtra{j}", wide));
                extra.Add(tile);
            }
            Group(MacText.T("Combinaciones y EXT"), Tiles("FootswitchCombinations", extra));
        }

        if (editingTemplate != 3)
        {
            var combinations = new List<Border>();
            for (int j = 0; j < 4; j++)
            {
                var (tile, rows) = Tile(Combinations[j]);
                rows.Children.Add(Assignment(s, 16 + j, "TAP", $"Combo{j}"));
                combinations.Add(tile);
            }
            Group(MacText.T("Combinaciones"), Tiles("FootswitchCombinations", combinations));
        }
    }

    /// <summary>
    /// A TAP/HOLD choice bound to a device value (as AreaControls.Choice, minimum 0): an unknown value is shown and
    /// preserved, never sent back.
    /// </summary>
    Control Assignment(DeviceSettings s, int slot, string action, string name)
    {
        int template = editingTemplate;
        int current = s.Footswitch(template, slot);
        var options = DeviceSettings.Actions.Select(UiText.T).ToArray();
        bool known = current >= 0 && current < options.Length;
        var combo = Stretch(AreaControls.Combo(name, options, known ? current : -1));
        Control value = combo;
        if (!known)
        {
            combo.IsEnabled = false;
            ToolTip.SetTip(combo, MacText.T("Valor desconocido conservado: ") + current.ToString(CultureInfo.InvariantCulture));
            var pair = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
            pair.Children.Add(combo);
            var raw = new TextBlock { Text = current.ToString(CultureInfo.InvariantCulture), Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(raw, 1);
            pair.Children.Add(raw);
            value = pair;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0 && combo.SelectedIndex != current) Request(() => DeviceSettings.SetFootswitch(template, slot, combo.SelectedIndex));
        };
        Avalonia.Automation.AutomationProperties.SetName(combo, action);
        return TileRow(action, value);
    }

    Control ScenePicker(int index, string label, string name, bool wide)
    {
        var options = SceneActions.Select((text, id) => (id, text: UiText.T(text))).ToList();
        if (wide)
        {
            if (index >= 16) options.RemoveAll(x => x.id == 31);
            for (int j = 0; j < 4; j++) options.Add((47 + j, $"Scene {(char)('E' + j)}"));
            options.Add((35, "BASE"));
            for (int j = 0; j < 11; j++) options.Add((36 + j, $"{j + 1:00} " + MacText.T("Bloque")));
            options.Add((63, MacText.T("Heredar")));
        }
        int value = table?.Status == 0 ? table.Actions[index] : -1;
        var combo = Stretch(AreaControls.Combo(name, options.Select(x => x.text), options.FindIndex(x => x.id == value)));
        combo.IsEnabled = value >= 0;
        combo.SelectionChanged += (_, _) =>
        {
            int choice = combo.SelectedIndex;
            if (choice < 0 || table is null || options[choice].id == value) return;
            pending = SetScene(index, options[choice].id, $"Scene FS {index + 1} = {options[choice].text}");
        };
        Avalonia.Automation.AutomationProperties.SetName(combo, label);
        return TileRow(label, combo);
    }
}
