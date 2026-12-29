using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Xunit;
using static Gp200.Replica.SettingsAreaTests;

namespace Gp200.Replica;

/// <summary>odd/tasks/visual-close.md T5 (S1-S4): footswitch assignments, driven through a fake device host.</summary>
[Collection("UiLanguage")]
public sealed class FootswitchAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    sealed class Host : IFootswitchHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public bool IsMx42 { get; set; }
        public bool FollowTemplate { get; set; } = true;
        public DeviceSettings State { get; set; } = Settings(footswitch: (t, v) => { v[20] = 1; v[21] = 7; });
        public SceneTable Table { get; set; } = new(Enumerable.Range(0, 16).Select(i => i % 2 == 0 ? 27 : 0).ToArray(), 0);
        public int? SceneStatus { get; set; }
        public bool ConfirmAnswer { get; set; } = true;
        public Exception? FailWith { get; set; }
        public int Reads { get; private set; }
        public List<string> Confirmations { get; } = [];
        public List<string> Calls { get; } = [];
        public List<DeviceSettingChange> Applied { get; } = [];

        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public Task<DeviceSettings> ReadSettingsAsync() { Reads++; return Task.FromResult(State); }
        public Task<SceneTable> ReadSceneTableAsync() => Task.FromResult(Table);
        public Task<int?> ReadSceneStatusAsync() => Task.FromResult(SceneStatus);
        public Task<int> SetSceneModeAsync(bool scenes)
        {
            Calls.Add($"scene-mode {scenes}");
            SceneStatus = scenes ? 0 : 4;
            return Task.FromResult(SceneStatus.Value);
        }
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change)
        {
            if (FailWith is not null) throw FailWith;
            Applied.Add(change);
            if (FollowTemplate && change.Record.Type == 0x1008 && change.Record.Value[0] == 24) State = Settings(fsTemplate: change.Record.Value[2]);
            return Task.FromResult(State);
        }
        public Task<DeviceSettings> ResetTemplateAsync(int template)
        {
            if (FailWith is not null) throw FailWith;
            Calls.Add($"reset {template}");
            return Task.FromResult(State);
        }
        public Task<SceneTable> SetSceneAsync(int slot, int action)
        {
            Calls.Add($"scene {slot} {action}");
            var actions = Table.Actions.ToArray();
            actions[slot] = action;
            Table = Table with { Actions = actions };
            return Task.FromResult(Table);
        }
    }

    static async Task<(FootswitchAreaWindow Window, Host Host)> Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new FootswitchAreaWindow(host);
        window.Show();
        await window.Idle();
        return (window, host);
    }

    static string Status(Window window) => Named<TextBlock>(window, "FootswitchStatus").Text ?? "";

    [AvaloniaFact]
    public async Task Opens_a_stock_template_with_its_assignments()
    {
        var (window, host) = await Open();
        Assert.Equal(1, host.Reads);
        Assert.Equal("GP-200 · Asignación de footswitch", window.Title);
        var template = Named<ComboBox>(window, "FootswitchTemplate");
        Assert.Equal(3, template.ItemCount);
        Assert.Equal(0, template.SelectedIndex);
        Assert.Equal(1, Named<ComboBox>(window, "Fs0Tap").SelectedIndex);
        Assert.Equal(7, Named<ComboBox>(window, "Fs0Hold").SelectedIndex);
        Assert.NotNull(Named<ComboBox>(window, "Fs7Hold"));
        Assert.NotNull(Named<ComboBox>(window, "Combo3"));
        Assert.NotNull(Named<ComboBox>(window, "Global35"));
        Assert.NotNull(Named<Button>(window, "ResetTemplate"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Opens_scene_assignments_on_the_custom_profile()
    {
        var (window, _) = await Open(new Host { IsMx42 = true, SceneStatus = 0 });
        var template = Named<ComboBox>(window, "FootswitchTemplate");
        Assert.Equal(4, template.ItemCount);
        Assert.Equal(3, template.SelectedIndex);
        Assert.Equal(27, Named<ComboBox>(window, "Scene0Tap").SelectedIndex);
        Assert.DoesNotContain(SettingsAreaTests.Controls(window), c => c.Name == "ResetTemplate");
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_without_connection_and_leaves_the_pedal_untouched()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        window.Close();

        (window, host) = await Open();
        host.Connected = false;
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        Click(window, "ResetTemplate");
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Empty(host.Calls);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_while_a_live_edit_is_running()
    {
        var (window, host) = await Open();
        host.Busy = true;
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        await window.Idle();
        Assert.Empty(host.Applied);
        Assert.Equal("Espera a que termine la edición en vivo de la GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declined_confirmation_writes_nothing()
    {
        var (window, host) = await Open(new Host { ConfirmAnswer = false });
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        await window.Idle();
        Click(window, "ResetTemplate");
        await window.Idle();
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 1;
        await window.Idle();
        Assert.Equal(3, host.Confirmations.Count);
        Assert.Equal("¿Enviar a la GP-200: FS 1/1 = Tuner?", host.Confirmations[0]);
        Assert.Equal("¿Restablecer las asignaciones de Modo Patch? Se guardará una copia previa en Backups.", host.Confirmations[1]);
        Assert.Equal("¿Cambiar la plantilla de footswitch a Modo Stomp?", host.Confirmations[2]);
        Assert.Empty(host.Applied);
        Assert.Empty(host.Calls);
        Assert.Equal(1, Named<ComboBox>(window, "Fs0Tap").SelectedIndex);
        Assert.Equal(0, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Confirmed_writes_call_the_services_with_the_exact_arguments()
    {
        var (window, host) = await Open();
        Named<ComboBox>(window, "Fs0Tap").SelectedIndex = 7;
        await window.Idle();
        var expected = DeviceSettings.SetFootswitch(0, 0, 7);
        Assert.Equal(expected.Record.Value, Assert.Single(host.Applied).Record.Value);
        Assert.Equal("Verificado: FS 1/1 = Tuner", Status(window));

        Click(window, "ResetTemplate");
        await window.Idle();
        Assert.Equal(["reset 0"], host.Calls);

        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 2;
        await window.Idle();
        Assert.Equal(DeviceSettings.SetGlobal(24, 2).Record.Value, host.Applied[^1].Record.Value);
        Assert.Equal("Modo Footswitch confirmado.", Status(window));
        Assert.Equal(2, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Scene_mode_and_scene_assignments_use_the_scene_services()
    {
        var (window, host) = await Open(new Host { IsMx42 = true, SceneStatus = 4 });
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 3;
        await window.Idle();
        Assert.Equal(["scene-mode True"], host.Calls);
        Assert.Empty(host.Applied);
        Assert.Equal(3, Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex);

        Named<ComboBox>(window, "Scene0Hold").SelectedIndex = 28;
        await window.Idle();
        Assert.Equal("scene 1 28", host.Calls[^1]);
        Assert.Equal("Asignación comprobada.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Failures_and_unconfirmed_readback_are_shown()
    {
        var (window, host) = await Open(new Host { FailWith = new IOException("Otra plantilla cambió durante el reset.") });
        Click(window, "ResetTemplate");
        await window.Idle();
        Assert.Equal("Otra plantilla cambió durante el reset.", Status(window));
        window.Close();

        (window, host) = await Open(new Host { FollowTemplate = false });
        Named<ComboBox>(window, "FootswitchTemplate").SelectedIndex = 1;
        await window.Idle();
        Assert.Equal("La plantilla releída no coincide con el modo pedido.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Shows_english_text_when_the_editor_is_in_english()
    {
        var (window, _) = await Open(language: "en");
        Assert.Equal("GP-200 · Footswitch assignments", window.Title);
        Assert.Equal("Patch Mode", Named<ComboBox>(window, "FootswitchTemplate").SelectedItem);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Footswitch_uses_the_area_window_chrome()
    {
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaWindow>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "FootswitchStatus");
        Assert.Contains("primary", Named<Button>(window, "ReadFootswitch").Classes);
        // Resetting a template replaces its assignments: destructive.
        Assert.Contains("danger", Named<Button>(window, "ResetTemplate").Classes);
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }
}
