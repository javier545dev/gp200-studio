// Ported from Editor/Source/UI/SceneFootswitchSettings.cs (Goaltoday, WPF; the footswitch tab of SettingsWindow):
// FS mode, footswitch template (Patch/Stomp/User, plus Scenes when the Custom firmware answers), template reset and the
// TAP/HOLD assignments, every write confirmed and read back by the upstream services.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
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

internal sealed class FootswitchAreaWindow : Window
{
    static readonly string[] SceneActions = [.. DeviceSettings.Actions, "Scene A", "Scene B", "Scene C", "Scene D", "Capture"];
    static readonly string[] Combinations = ["FS1 + FS5", "FS5 + FS6", "FS6 + FS7", "FS7 + FS8"];

    readonly IFootswitchHost host;
    readonly StackPanel body = new() { Margin = new Thickness(16, 8, 16, 16) };
    readonly TextBlock status = AreaControls.Status("FootswitchStatus");
    readonly Button read = AreaControls.Action("ReadFootswitch", "", primary: true);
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
    {
        this.host = host;
        AreaControls.Style(this, 820, 640);
        read.Margin = new Thickness(16, 12, 16, 4);
        var layout = new DockPanel();
        DockPanel.SetDock(read, Dock.Top);
        layout.Children.Add(read);
        var footer = new Border { Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = status };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(new ScrollViewer { Content = body });
        Content = layout;
        Title = MacText.T("GP-200 · Asignación de footswitch");
        read.Content = MacText.T("Leer GP-200");
        status.Text = MacText.T("Pulsa Leer GP-200 para cargar los ajustes actuales.");
        Render();
        read.Click += (_, _) => pending = Work(async () => { await ReadAll(); Render(); return MacText.T("Asignaciones leídas de GP-200."); });
        Opened += (_, _) => pending = Work(async () => { await ReadAll(); Render(); return MacText.T("Asignaciones leídas de GP-200."); });
        Closing += (_, e) =>
        {
            if (!busy) return;
            e.Cancel = true;
            status.Text = MacText.T("Espera a que termine la lectura o verificación en curso.");
        };
    }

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
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { status.Text = refusal; return; }
        busy = true;
        read.IsEnabled = body.IsEnabled = false;
        status.Text = MacText.T("Comunicando con GP-200…");
        try { status.Text = await action(); }
        catch (Exception ex)
        {
            // As upstream: after a failure the assignments must be read again before editing.
            state = null;
            Render();
            status.Text = ex.Message;
        }
        finally
        {
            busy = false;
            read.IsEnabled = body.IsEnabled = true;
        }
    }

    /// <summary>Common gate of every write: not busy, connected, no live edit, and confirmed by the user.</summary>
    async Task<bool> MayWrite(string question)
    {
        await Task.Yield(); // leave the control's change event before the panel is rebuilt
        if (busy) return false;
        if (AreaControls.Refusal(host.Connected, host.Busy) is { } refusal) { Render(); status.Text = refusal; return false; }
        if (await host.ConfirmAsync(question)) return true;
        Render();
        status.Text = AreaControls.Cancelled;
        return false;
    }

    void Request(Func<DeviceSettingChange> make) => pending = ApplyAsync(make);

    async Task ApplyAsync(Func<DeviceSettingChange> make)
    {
        DeviceSettingChange change;
        try { change = make(); }
        catch (ArgumentOutOfRangeException ex) { status.Text = ex.Message; return; }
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

    static StackPanel Card(string title)
    {
        var card = new StackPanel { Width = 176, Margin = new Thickness(0, 0, 8, 8) };
        card.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(0, 0, 0, 4) });
        return card;
    }

    static Border Framed(Control card) => new()
    {
        Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), CornerRadius = UiTheme.RadiusSmall,
        Padding = new Thickness(8), Margin = new Thickness(0, 0, 8, 8), Child = card,
    };

    void Render()
    {
        body.Children.Clear();
        if (state is not { } s)
        {
            body.Children.Add(AreaControls.Note(MacText.T("Pulsa Leer GP-200 para cargar los ajustes actuales.")));
            return;
        }
        var controls = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        controls.Children.Add(AreaControls.Choice("Global35", "FS Mode", ["Wait", "Initial"], s.Global(35), 0, v => Request(() => DeviceSettings.SetGlobal(35, v)), 70, 110));
        var labels = TemplateLabels();
        var template = AreaControls.Combo("FootswitchTemplate", labels, Math.Min(editingTemplate, labels.Length - 1), 150);
        int shown = editingTemplate;
        template.SelectionChanged += (_, _) =>
        {
            int selected = template.SelectedIndex;
            if (selected >= 0 && selected != shown) pending = ChangeTemplate(selected);
        };
        var templateRow = AreaControls.Row(MacText.T("Plantilla"), template, 70);
        templateRow.Margin = new Thickness(16, 3, 0, 3);
        controls.Children.Add(templateRow);
        if (editingTemplate is >= 0 and <= 2)
        {
            var reset = AreaControls.Action("ResetTemplate", MacText.T("Restablecer plantilla…"));
            reset.Margin = new Thickness(12, 0, 0, 0);
            int current = editingTemplate;
            string label = labels[current];
            reset.Click += (_, _) => pending = ResetTemplate(current, label);
            controls.Children.Add(reset);
        }
        body.Children.Add(controls);

        if (editingTemplate < 0)
        {
            body.Children.Add(AreaControls.Note(MacText.T("Modo Footswitch desconocido conservado. Relee el equipo antes de editar asignaciones.")));
            return;
        }
        if (editingTemplate == 3)
            body.Children.Add(AreaControls.Note(table?.Status == 0
                ? MacText.T("Scene FS · Asignaciones leídas de GP-200. Se usa su persistencia de ajustes globales. Capture: mantén pulsado mientras eliges una escena.")
                : MacText.T("Las asignaciones requieren firmware con soporte USB Scene FS. Pulsa Leer GP-200 después de instalarlo. ") + sceneError));

        bool wide = table?.Actions.Count == 22;
        if (editingTemplate == 3 && wide)
        {
            string[] names = [.. Combinations, "EXT 1", "EXT 2"];
            var extra = new WrapPanel();
            for (int j = 0; j < 6; j++)
            {
                var card = Card(names[j]);
                card.Children.Add(ScenePicker(16 + j, "TAP", $"SceneExtra{j}", wide));
                extra.Children.Add(Framed(card));
            }
            body.Children.Add(extra);
        }

        var switches = new WrapPanel();
        for (int i = 0; i < 8; i++)
        {
            int slot = i * 2;
            var card = Card($"FS {i + 1}");
            if (editingTemplate == 3)
            {
                card.Children.Add(ScenePicker(slot, "TAP", $"Scene{i}Tap", wide));
                card.Children.Add(ScenePicker(slot + 1, "HOLD", $"Scene{i}Hold", wide));
            }
            else
            {
                card.Children.Add(Assignment(s, slot, "TAP", $"Fs{i}Tap"));
                card.Children.Add(Assignment(s, slot + 1, "HOLD", $"Fs{i}Hold"));
            }
            switches.Children.Add(Framed(card));
        }
        body.Children.Add(switches);

        if (editingTemplate != 3)
        {
            var combinations = new WrapPanel();
            for (int j = 0; j < 4; j++)
            {
                var card = Card(Combinations[j]);
                card.Children.Add(Assignment(s, 16 + j, "TAP", $"Combo{j}"));
                combinations.Children.Add(Framed(card));
            }
            body.Children.Add(combinations);
        }
    }

    Control Assignment(DeviceSettings s, int slot, string action, string name)
    {
        int template = editingTemplate;
        return AreaControls.Choice(name, action, DeviceSettings.Actions.Select(UiText.T).ToArray(), s.Footswitch(template, slot), 0,
            a => Request(() => DeviceSettings.SetFootswitch(template, slot, a)), 44, 124);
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
        var combo = AreaControls.Combo(name, options.Select(x => x.text), options.FindIndex(x => x.id == value), 124);
        combo.IsEnabled = value >= 0;
        combo.SelectionChanged += (_, _) =>
        {
            int choice = combo.SelectedIndex;
            if (choice < 0 || table is null || options[choice].id == value) return;
            pending = SetScene(index, options[choice].id, $"Scene FS {index + 1} = {options[choice].text}");
        };
        Avalonia.Automation.AutomationProperties.SetName(combo, label);
        var row = AreaControls.Row(label, combo, 44);
        return row;
    }
}
