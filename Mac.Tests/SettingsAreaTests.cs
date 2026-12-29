using System.Buffers.Binary;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/visual-close.md T5 (S1-S4): the Settings area, driven through a fake device host.</summary>
[Collection("UiLanguage")]
public sealed class SettingsAreaTests : IDisposable
{
    readonly string original = UiText.Language;
    public void Dispose() => UiText.Language = original;

    internal static DeviceSettings Settings(int fsTemplate = 0, int inputMode = 1, int tempo = 120, Action<int, byte[]>? footswitch = null)
    {
        var globals = new byte[72];
        void Put(int selector, int value)
        {
            var definition = DeviceSettings.Globals.Single(g => g.Selector == selector);
            if (selector is 12 or 40) globals[definition.Offset] = (byte)value;
            else BinaryPrimitives.WriteInt16LittleEndian(globals.AsSpan(definition.Offset), (short)value);
        }
        Put(2, inputMode);
        Put(24, fsTemplate);
        var drum = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(drum.AsSpan(2), (ushort)tempo);
        var templates = Enumerable.Range(0, 3).Select(t =>
        {
            var value = new byte[40];
            footswitch?.Invoke(t, value);
            return new WireRecord(0x100e, value);
        });
        return new DeviceSettings([new(0x1007, globals), new(0x1004, new byte[124]), .. templates, new(0x1002, drum), new(0x1000, new byte[2])]);
    }

    sealed class Host : ISettingsHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public DeviceSettings State { get; set; } = Settings();
        public bool ConfirmAnswer { get; set; } = true;
        public Exception? FailWith { get; set; }
        public int Reads { get; private set; }
        public List<string> Confirmations { get; } = [];
        public List<DeviceSettingChange> Applied { get; } = [];
        public List<string> Languages { get; } = [];
        public Task<DeviceSettings> ReadAsync() { Reads++; return Task.FromResult(State); }
        public Task<DeviceSettings> ApplyAsync(DeviceSettingChange change)
        {
            if (FailWith is not null) throw FailWith;
            Applied.Add(change);
            return Task.FromResult(State);
        }
        public Task<bool> ConfirmAsync(string message) { Confirmations.Add(message); return Task.FromResult(ConfirmAnswer); }
        public void SetLanguage(string language) { Languages.Add(language); MacText.SetLanguage(language, persist: false); }
    }

    internal static IEnumerable<Control> Controls(Window window)
    {
        var seen = new HashSet<Control>();
        var queue = new Queue<Control>([window]);
        while (queue.Count > 0)
        {
            var control = queue.Dequeue();
            if (!seen.Add(control)) continue;
            foreach (var child in control.GetLogicalChildren().OfType<Control>()) queue.Enqueue(child);
            if (control is ContentControl { Content: Control content }) queue.Enqueue(content);
        }
        return seen;
    }

    internal static T Named<T>(Window window, string name) where T : Control => Controls(window).OfType<T>().Single(c => c.Name == name);
    internal static void Click(Window window, string name) => Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    internal static void Commit(TextBox box, string text)
    {
        box.Text = text;
        box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
    }

    static async Task<(SettingsAreaWindow Window, Host Host)> Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new SettingsAreaWindow(host);
        window.Show();
        await window.Idle();
        return (window, host);
    }

    static string Status(Window window) => Named<TextBlock>(window, "SettingsStatus").Text ?? "";

    [AvaloniaFact]
    public async Task Opens_reading_the_pedal_with_the_expected_controls()
    {
        var (window, host) = await Open();
        Assert.Equal(1, host.Reads);
        Assert.Equal("GP-200 · Ajustes", window.Title);
        Assert.NotNull(Named<Button>(window, "ReadSettings"));
        Assert.Equal(1, Named<ComboBox>(window, "Global2").SelectedIndex);
        Assert.Equal("120", Named<TextBox>(window, "DrumTempo").Text);
        Assert.NotNull(Named<ComboBox>(window, "Global30"));
        Assert.NotNull(Named<ComboBox>(window, "Global19"));
        Assert.NotNull(Named<Button>(window, "DrumPlay"));
        Assert.Equal(1, Named<ComboBox>(window, "SettingsLanguage").SelectedIndex);
        Assert.Equal("Ajustes leídos de GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_without_connection_and_leaves_the_pedal_untouched()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        Click(window, "ReadSettings");
        await window.Idle();
        Assert.Equal(0, host.Reads);
        window.Close();

        (window, host) = await Open();
        host.Connected = false;
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Conecta la GP-200 para leer o cambiar los ajustes.", Status(window));
        Assert.Equal(1, Named<ComboBox>(window, "Global2").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Refuses_while_a_live_edit_is_running()
    {
        var (window, host) = await Open();
        host.Busy = true;
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Espera a que termine la edición en vivo de la GP-200.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declined_confirmation_writes_nothing()
    {
        var (window, host) = await Open(new Host { ConfirmAnswer = false });
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        Assert.Equal(["¿Enviar a la GP-200: Input Mode = 2?"], host.Confirmations);
        Assert.Empty(host.Applied);
        Assert.Equal("Cambio cancelado; no se envió nada.", Status(window));
        Assert.Equal(1, Named<ComboBox>(window, "Global2").SelectedIndex);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Confirmed_write_sends_the_exact_change_and_shows_the_readback()
    {
        var (window, host) = await Open();
        Named<ComboBox>(window, "Global2").SelectedIndex = 2;
        await window.Idle();
        var expected = DeviceSettings.SetGlobal(2, 2);
        var change = Assert.Single(host.Applied);
        Assert.Equal(expected.Description, change.Description);
        Assert.Equal(expected.Record.Type, change.Record.Type);
        Assert.Equal(expected.Record.Value, change.Record.Value);
        Assert.Equal("Verificado: Input Mode = 2", Status(window));

        Commit(Named<TextBox>(window, "DrumTempo"), "140");
        await window.Idle();
        Assert.Equal(DeviceSettings.SetDrum(2, 140).Record.Value, host.Applied[^1].Record.Value);

        Click(window, "DrumPlay");
        await window.Idle();
        Assert.Equal("Drum Play", host.Applied[^1].Description);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_write_is_shown()
    {
        var (window, host) = await Open(new Host { FailWith = new IOException("El estado leído no confirma el ajuste.") });
        Named<ComboBox>(window, "Global2").SelectedIndex = 0;
        await window.Idle();
        Assert.Equal("El estado leído no confirma el ajuste.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Out_of_range_or_invalid_numbers_are_rejected_without_writing()
    {
        var (window, host) = await Open();
        Commit(Named<TextBox>(window, "DrumTempo"), "300");
        await window.Idle();
        Assert.Equal("Introduce un valor entre 40 y 250.", Status(window));
        Commit(Named<TextBox>(window, "DrumTempo"), "abc");
        await window.Idle();
        Assert.Equal("Introduce un valor entre 40 y 250.", Status(window));
        Commit(Named<TextBox>(window, "DrumTempo"), "100.5");
        await window.Idle();
        Assert.Empty(host.Confirmations);
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_language_switch_changes_the_window_text()
    {
        var (window, host) = await Open();
        Named<ComboBox>(window, "SettingsLanguage").SelectedIndex = 0;
        await window.Idle();
        Assert.Equal(["en"], host.Languages);
        Assert.Equal("en", UiText.Language);
        Assert.Equal("GP-200 · Settings", window.Title);
        Assert.Equal("Read GP-200", Named<Button>(window, "ReadSettings").Content);
        Assert.Empty(host.Applied);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Settings_use_the_area_window_chrome()
    {
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaWindow>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "SettingsStatus");
        // Reading is the main action (header, amber); nothing in Settings is destructive.
        Assert.Contains("primary", Named<Button>(window, "ReadSettings").Classes);
        Assert.DoesNotContain(Controls(window).OfType<Button>(), b => b.Classes.Contains("danger"));
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }
}
