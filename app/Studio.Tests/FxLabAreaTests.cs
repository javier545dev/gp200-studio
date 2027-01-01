using System.Buffers.Binary;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

public sealed class FxLabAreaTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-fxlab-").FullName;
    readonly string language = UiText.Language;

    public void Dispose()
    {
        MacText.SetLanguage(language, persist: false);
        Directory.Delete(folder, recursive: true);
    }

    sealed class Host : IFxLabHost
    {
        public bool Connected { get; set; } = true;
        public bool Busy { get; set; }
        public bool Confirm { get; set; } = true;
        public string? Pick { get; set; }
        public Exception? ReadError { get; set; }
        public Exception? InstallError { get; set; }
        public int Reads { get; private set; }
        public int AfterWrites { get; private set; }
        public List<string> Confirms { get; } = [];
        public List<(string Package, uint Key)> Installs { get; } = [];
        public IReadOnlyList<FxLabSlot> Slots { get; set; } =
        [
            new(5, "005   DST  ·  Green OD", null, null, 4096, InUse: false, Disabled: false),
            new(6, "006   DST  ·  Blue Fuzz", "Old Fx", 0xEB000001, 4096, InUse: false, Disabled: false),
            new(7, "007   DST  ·  Red Drive", null, null, 4096, InUse: true, Disabled: false),
            new(8, "008   DST  ·  Tiny", null, null, 100, InUse: false, Disabled: false),
        ];

        public Task<IReadOnlyList<FxLabSlot>> ReadAsync()
        {
            Reads++;
            return ReadError is { } error ? Task.FromException<IReadOnlyList<FxLabSlot>>(error) : Task.FromResult(Slots);
        }

        public Task InstallAsync(FxLabPackage package, FxLabSlot slot, Action<int> progress)
        {
            if (InstallError is { } error) return Task.FromException(error);
            Installs.Add((package.Name, slot.Key));
            progress(package.Length);
            return Task.CompletedTask;
        }

        public Task<string?> PickPackageAsync(Window owner) => Task.FromResult(Pick);
        public Task<bool> ConfirmAsync(Window owner, string message) { Confirms.Add(message); return Task.FromResult(Confirm); }
        public Task AfterPedalWriteAsync() { AfterWrites++; return Task.CompletedTask; }
    }

    /// <summary>A minimal valid FXL1 envelope (1080 bytes, 148 bytes stored).</summary>
    string Package(string name = "TestFx", string file = "test.fxlab", int size = 1080)
    {
        var bytes = new byte[size];
        void Word(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), value);
        if (size >= 1080)
        {
            Word(0, 0x314c5846); Word(4, (uint)size); Word(12, 36); Word(20, (uint)size - 16); Word(24, 1024); Word(28, (uint)size - 1040); Word(72, 76);
            Encoding.ASCII.GetBytes(name).CopyTo(bytes, 92);
        }
        string path = Path.Combine(folder, file);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    static T Named<T>(Control window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static void Click(Control window, string name) => Named<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    static string Status(Control window) => Named<TextBlock>(window, "FxLabStatus").Text ?? "";

    static async Task<(FxLabAreaWindow Window, Host Host)> Open(Host? host = null, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        host ??= new Host();
        var window = new FxLabAreaWindow(host);
        window.Show();
        await window.Idle();
        return (window, host);
    }

    /// <summary>Loads <paramref name="path"/> through Browse and selects the row of <paramref name="key"/>.</summary>
    static async Task Choose(FxLabAreaWindow window, Host host, string path, uint? key = 5)
    {
        host.Pick = path;
        Click(window, "FxLabBrowse");
        await window.Idle();
        if (key is null) return;
        var list = Named<ListBox>(window, "FxLabList");
        list.SelectedItem = list.Items.OfType<ListBoxItem>().Single(i => ((FxLabSlot)i.Tag!).Key == key);
    }

    [AvaloniaFact]
    public async Task Opens_with_the_expected_controls_and_reads_the_pedal()
    {
        var (window, host) = await Open();
        Assert.Equal("Cargar FX Lab", window.Title);
        Assert.Equal(1, host.Reads);
        foreach (var name in new[] { "FxLabBrowse", "FxLabRefresh", "FxLabInstall" }) Named<Button>(window, name);
        Assert.Equal("Solo disponibles", Named<ToggleButton>(window, "FxLabAvailableOnly").Content);
        Assert.True(Named<ToggleButton>(window, "FxLabAvailableOnly").IsChecked);
        Named<TextBox>(window, "FxLabFilter");
        Assert.Equal("Elige un archivo .fxlab", Named<TextBlock>(window, "FxLabFile").Text);
        Assert.Equal("El preset activo reserva sus efectos también en bypass.", Status(window));
        // Without a package every free, unused destination is listed; the one in use is hidden.
        Assert.Equal("3 / 4", Named<TextBlock>(window, "FxLabCount").Text);
        Assert.False(Named<Button>(window, "FxLabInstall").IsEnabled);

        Named<ToggleButton>(window, "FxLabAvailableOnly").IsChecked = false;
        Click(window, "FxLabRefresh");
        await window.Idle();
        Assert.Equal("4 / 4", Named<TextBlock>(window, "FxLabCount").Text);
        Named<TextBox>(window, "FxLabFilter").Text = "fuzz";
        Assert.Equal("1 / 4", Named<TextBlock>(window, "FxLabCount").Text);
    }

    [AvaloniaFact]
    public async Task A_package_hides_the_destinations_without_room()
    {
        var (window, host) = await Open();
        await Choose(window, host, Package());
        Assert.Equal("TestFx   ·   test.fxlab", Named<TextBlock>(window, "FxLabFile").Text);
        Assert.Equal("Capacidad necesaria   148 B", Named<TextBlock>(window, "FxLabDetails").Text);
        Assert.Equal("Elige un destino. El cambio afecta a todos los presets.", Status(window));
        Assert.Equal("2 / 4", Named<TextBlock>(window, "FxLabCount").Text);
        Assert.True(Named<Button>(window, "FxLabInstall").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Refuses_without_a_connection_and_leaves_the_pedal_untouched()
    {
        var (window, host) = await Open(new Host { Connected = false });
        Assert.Equal(0, host.Reads);
        Assert.Equal("Conecta la GP-200 para usar FX Lab.", Status(window));
        Click(window, "FxLabRefresh");
        await window.Idle();
        Assert.Equal(0, host.Reads);

        // The connection drops after reading: installing is refused before asking.
        host.Connected = true;
        Click(window, "FxLabRefresh");
        await window.Idle();
        await Choose(window, host, Package());
        host.Connected = false;
        Click(window, "FxLabInstall");
        await window.Idle();
        Assert.Equal("Conecta la GP-200 para usar FX Lab.", Status(window));
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Installs);
        Assert.Equal(0, host.AfterWrites);
    }

    [AvaloniaFact]
    public async Task Refuses_while_a_live_edit_is_running()
    {
        var (window, host) = await Open();
        await Choose(window, host, Package());
        host.Busy = true;
        Click(window, "FxLabInstall");
        await window.Idle();
        Assert.Equal("Espera a que termine la edición en vivo.", Status(window));
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Installs);
    }

    [AvaloniaFact]
    public async Task Declined_confirmation_writes_nothing()
    {
        var (window, host) = await Open(new Host { Confirm = false });
        await Choose(window, host, Package());
        Click(window, "FxLabInstall");
        await window.Idle();
        var message = Assert.Single(host.Confirms);
        Assert.StartsWith("005   DST  ·  Green OD\nStock   →   TestFx\n\nEl cambio es global.", message);
        Assert.EndsWith("¿Instalar?", message);
        Assert.Empty(host.Installs);
        Assert.Equal(0, host.AfterWrites);
        Assert.Equal(1, host.Reads);
    }

    [AvaloniaFact]
    public async Task Confirmed_install_sends_the_package_to_the_chosen_destination_and_rereads()
    {
        var (window, host) = await Open();
        await Choose(window, host, Package(), key: 6);
        Click(window, "FxLabInstall");
        await window.Idle();
        Assert.StartsWith("006   DST  ·  Blue Fuzz\nOld Fx   →   TestFx\n\n", Assert.Single(host.Confirms));
        Assert.Equal([("TestFx", 6u)], host.Installs);
        Assert.Equal("TestFx instalado y verificado en 006.", Status(window));
        Assert.Equal(2, host.Reads);
        Assert.Equal(1, host.AfterWrites);
        Assert.False(Named<ProgressBar>(window, "FxLabProgress").IsVisible);
    }

    [AvaloniaFact]
    public async Task Failures_are_shown_in_the_window()
    {
        var host = new Host { ReadError = new NotSupportedException("Connect a GP-200 with compatible Custom firmware.") };
        var (window, _) = await Open(host);
        Assert.Equal("Connect a GP-200 with compatible Custom firmware.", Status(window));
        Assert.Equal("0 / 0", Named<TextBlock>(window, "FxLabCount").Text);

        host.ReadError = null;
        host.InstallError = new IOException("FX Lab 6 (4) · Device busy or destination in use, including bypassed blocks.");
        Click(window, "FxLabRefresh");
        await window.Idle();
        await Choose(window, host, Package());
        Click(window, "FxLabInstall");
        await window.Idle();
        Assert.Equal("FX Lab 6 (4) · Device busy or destination in use, including bypassed blocks.", Status(window));
        Assert.Equal("0 / 0", Named<TextBlock>(window, "FxLabCount").Text);
        Assert.Equal(1, host.AfterWrites);
        Assert.True(Named<Button>(window, "FxLabRefresh").IsEnabled);
    }

    [AvaloniaFact]
    public async Task Invalid_files_are_rejected_and_nothing_is_written()
    {
        var (window, host) = await Open();
        await Choose(window, host, Package(file: "notes.txt"), key: null);
        Assert.Equal("Choose a .fxlab package.", Status(window));
        Assert.Equal("notes.txt", Named<TextBlock>(window, "FxLabFile").Text);
        Assert.False(Named<Button>(window, "FxLabInstall").IsEnabled);

        await Choose(window, host, Package(file: "short.fxlab", size: 40), key: null);
        Assert.Equal("Unsupported FX Lab file size.", Status(window));

        await Choose(window, host, Package(name: "", file: "noname.fxlab"), key: null);
        Assert.Equal("Invalid FX Lab name.", Status(window));

        File.WriteAllBytes(Path.Combine(folder, "broken.fxlab"), new byte[1080]);
        await Choose(window, host, Path.Combine(folder, "broken.fxlab"), key: null);
        Assert.Equal("Invalid FXL1 envelope.", Status(window));
        Assert.False(Named<Button>(window, "FxLabInstall").IsEnabled);
        Assert.Empty(host.Confirms);
        Assert.Empty(host.Installs);
    }

    [AvaloniaFact]
    public async Task Text_switches_between_spanish_and_english()
    {
        var (spanish, _) = await Open();
        Assert.Equal("Instalar", Named<Button>(spanish, "FxLabInstall").Content);
        Assert.Equal("Actualizar", AutomationProperties.GetName(Named<Button>(spanish, "FxLabRefresh")));

        var (english, _) = await Open(language: "en");
        Assert.Equal("Load FX Lab", english.Title);
        Assert.Equal("Install", Named<Button>(english, "FxLabInstall").Content);
        Assert.Equal("Refresh", AutomationProperties.GetName(Named<Button>(english, "FxLabRefresh")));
        Assert.Equal("Available only", Named<ToggleButton>(english, "FxLabAvailableOnly").Content);
        Assert.Equal("The active preset reserves its effects even in bypass.", Status(english));
    }

    [AvaloniaFact]
    public async Task Uses_the_area_window_look_and_says_what_to_do_when_the_list_is_empty()
    {
        var (window, _) = await Open();
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Equal("Cargar FX Lab", window.Title);
        var bar = Named<Grid>(window, "AreaStatusBar");
        Assert.Contains(bar.GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "FxLabStatus");
        Assert.Contains("primary", Named<Button>(window, "FxLabInstall").Classes);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("danger"));
        // Refresh lives in the header, next to the connection chip.
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b.Name == "FxLabRefresh");
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        Assert.False(Named<Border>(window, "FxLabEmpty").IsVisible);

        // Fable F9: the kit's empty state with the FX Lab icon and a Refresh action, disabled while offline (K6.5).
        var (offline, _) = await Open(new Host { Connected = false });
        var empty = Named<Border>(offline, "FxLabEmpty");
        Assert.True(empty.IsVisible);
        var texts = empty.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Ningún destino leído", texts);
        Assert.Contains("Conecta la GP-200 y actualiza.", texts);
        Assert.Single(empty.GetLogicalDescendants().OfType<Viewbox>(), v => v.Width == 20);
        var action = Assert.Single(empty.GetLogicalDescendants().OfType<Button>());
        Assert.Equal("Actualizar", AutomationProperties.GetName(action));
        Assert.Contains("primary", action.Classes);
        Assert.False(action.IsEnabled);
    }

    // Fable 2.4 F1-F8, F10: header, package card, notice, toggle on the label row, the table is the card with its
    // header inside, Install in the footer with the progress bar, tx2 status, row colours, 780×640.
    [AvaloniaFact]
    public async Task Follows_the_review_composition_with_the_table_as_the_card_and_install_in_the_footer()
    {
        var (window, _) = await Open();
        Assert.Equal("FX Lab", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.Equal("Instala un paquete .fxlab en un destino de la pedalera", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        Assert.Equal(780, window.DesignWidth);
        Assert.Equal(640, window.DesignHeight);

        var refresh = Named<Button>(window, "FxLabRefresh");
        Assert.DoesNotContain("primary", refresh.Classes);
        Assert.Equal(14, Assert.Single(refresh.GetLogicalDescendants().OfType<Viewbox>()).Width);

        var footer = Named<Border>(window, "AreaFooter");
        Assert.True(footer.IsVisible);
        Assert.Contains(footer.GetLogicalDescendants().OfType<Button>(), b => b.Name == "FxLabInstall");
        Assert.Contains(footer.GetLogicalDescendants().OfType<ProgressBar>(), b => b.Name == "FxLabProgress");

        var file = Named<TextBlock>(window, "FxLabFile");
        Assert.Equal(12.5, file.FontSize);
        Assert.Equal(FontWeight.SemiBold, file.FontWeight);
        Assert.Same(UiTheme.Text, file.Foreground);
        var details = Named<TextBlock>(window, "FxLabDetails");
        Assert.Equal(11.5, details.FontSize);
        Assert.Same(UiTheme.Text2, details.Foreground);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Instala solo paquetes de fuentes de confianza.");

        var toggle = Named<ToggleButton>(window, "FxLabAvailableOnly");
        Assert.Contains("toggle", toggle.Classes);

        // The list is itself the card: one frame (s1, radius 10, no padding) holding the header row and the rows.
        var list = Named<ListBox>(window, "FxLabList");
        Assert.Empty(list.Styles);
        var frames = list.GetLogicalAncestors().OfType<Border>().Where(b => b.BorderThickness != default && b.CornerRadius != default).ToList();
        var table = Assert.Single(frames);
        Assert.Equal(new Thickness(0), table.Padding);
        Assert.Same(UiTheme.Surface1, table.Background);
        Assert.Equal(new CornerRadius(10), table.CornerRadius);
        var headers = table.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Destino", headers);
        Assert.Contains("Estado", headers);

        // Status column: Live for free, tx2 for occupied (replace), tx3 for unavailable; no row opacity.
        toggle.IsChecked = false;
        TextBlock State(string label) => list.Items.OfType<ListBoxItem>().Single(i => ((FxLabSlot)i.Tag!).Label.StartsWith(label, StringComparison.Ordinal))
            .GetLogicalDescendants().OfType<TextBlock>().Last();
        Assert.Same(UiTheme.Live, State("005").Foreground);
        Assert.Same(UiTheme.Text2, State("006").Foreground);
        Assert.Same(UiTheme.Text3, State("007").Foreground);
        Assert.All(list.Items.OfType<ListBoxItem>(), i => Assert.Equal(1, i.Opacity));
        Assert.True(Named<TextBlock>(window, "FxLabCount").Parent is Border { IsVisible: true });

        // Offline is not an error: tx2 status, and the count chip stays hidden until destinations are read.
        var (offline, _) = await Open(new Host { Connected = false });
        Assert.Same(UiTheme.Text2, Named<TextBlock>(offline, "FxLabStatus").Foreground);
        Assert.True(Named<TextBlock>(offline, "FxLabCount").Parent is Border { IsVisible: false });
    }

    // ---------- odd/tasks/firmware-0.8.5.md S7d: the peak DSP estimate of a local package ----------

    static string Sha(string path) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    string Report(string package, string json, string? file = null)
    {
        string path = Path.Combine(Path.GetDirectoryName(package)!, file ?? "report.json");
        File.WriteAllText(path, json);
        return path;
    }

    static string Dsp(Control window) => Named<TextBlock>(window, "FxLabDsp").Text ?? "";

    [AvaloniaFact]
    public async Task A_package_without_a_report_says_the_estimate_is_not_given()
    {
        var (window, host) = await Open();
        Assert.False(Named<TextBlock>(window, "FxLabDsp").IsVisible); // nothing chosen yet
        await Choose(window, host, Package());
        Assert.True(Named<TextBlock>(window, "FxLabDsp").IsVisible);
        Assert.Equal("DSP estimado: no indicado", Dsp(window));
    }

    [AvaloniaFact]
    public async Task The_report_next_to_the_package_gives_its_peak_DSP_when_it_is_the_packages_own()
    {
        var (window, host) = await Open();
        string path = Package();
        Report(path, $$"""{"sdk":"1.2","name":"TestFx","sha256":"{{Sha(path).ToUpperInvariant()}}","peakMode":"changes","peakPct":2.8408498352613223}""");
        await Choose(window, host, path);
        Assert.Equal("DSP estimado: pico 2.8 %", Dsp(window));
        Assert.Equal("Capacidad necesaria   148 B", Named<TextBlock>(window, "FxLabDetails").Text); // the details line is unchanged
    }

    [AvaloniaFact]
    public async Task A_report_named_after_the_package_is_used_too()
    {
        var (window, host) = await Open();
        string path = Package(file: "Other.fxlab");
        Report(path, $$"""{"sha256":"{{Sha(path)}}","peakPct":12}""", "Other.report.json");
        await Choose(window, host, path);
        Assert.Equal("DSP estimado: pico 12.0 %", Dsp(window));
    }

    [AvaloniaFact]
    public async Task A_report_of_another_build_or_a_damaged_one_is_not_trusted()
    {
        var (window, host) = await Open();
        string path = Package();
        Report(path, $$"""{"sha256":"{{new string('0', 64)}}","peakPct":2.8}""");
        await Choose(window, host, path);
        Assert.Equal("DSP estimado: no indicado", Dsp(window)); // the SHA-256 is not the package's

        Report(path, $$"""{"sha256":"{{Sha(path)}}"}""");
        await Choose(window, host, path);
        Assert.Equal("DSP estimado: no indicado", Dsp(window)); // no peakPct

        Report(path, $$"""{"sha256":"{{Sha(path)}}","peakPct":"high"}""");
        await Choose(window, host, path);
        Assert.Equal("DSP estimado: no indicado", Dsp(window)); // not a number

        Report(path, "{ not json");
        await Choose(window, host, path);
        Assert.Equal("DSP estimado: no indicado", Dsp(window));
        Assert.DoesNotContain("json", Status(window), StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task The_estimate_line_follows_the_language_and_an_invalid_package_hides_it()
    {
        var (window, host) = await Open(language: "en");
        await Choose(window, host, Package());
        Assert.Equal("DSP estimate: not stated", Dsp(window));

        await Choose(window, host, Package(file: "notes.txt"), key: null);
        Assert.False(Named<TextBlock>(window, "FxLabDsp").IsVisible);
    }
}
