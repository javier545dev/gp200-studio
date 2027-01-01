using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

public sealed class FirmwareWindowTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-firmware-").FullName;
    public void Dispose() => Directory.Delete(folder, recursive: true);

    const string Listing = """[{"name":"GP200_Custom_0.8.5.html","type":"file"},{"name":"GP200_Custom_0.8.4_R1.html","type":"file"}]""";

    sealed class Host(string folder, bool rateLimited = false) : IFirmwareHost
    {
        public string? BackupResult { get; set; } = "/tmp/backup-1";
        public int Backups { get; private set; }
        public List<string> Launched { get; } = [];
        public string Page { get; set; } = "<!DOCTYPE html><html><body>patcher</body></html>";
        public UpdateChecker Updates { get; } = new(
            (uri, _) => rateLimited ? throw new HttpRequestException("Response status code does not indicate success: 403 (rate limit exceeded).")
                : Task.FromResult(uri.Host == "api.github.com" ? (uri.ToString().Contains("contents") ? Listing : "[]") : ""),
            Path.Combine(folder, "updates.json"), () => DateTime.UtcNow);
        public string PedalState => "No conectada";
        public string DownloadRoot => Path.Combine(folder, "GP200 Firmware");
        public string? ValetonApp => null;
        public Task<string> GetAsync(Uri uri, CancellationToken token) => Task.FromResult(Page);
        public Task<string?> BackupAllAsync() { Backups++; return Task.FromResult(BackupResult); }
        public void Launch(string target, string? application = null) => Launched.Add(application is null ? target : $"{application}: {target}");
    }

    static T Named<T>(Control window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static async Task<(FirmwareWindow Window, Host Host)> Open(string folder, bool rateLimited = false)
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(folder, rateLimited);
        var window = new FirmwareWindow(host);
        window.Show();
        await window.Loaded;
        return (window, host);
    }

    [AvaloniaFact]
    public async Task Download_and_install_stay_locked_until_there_is_a_backup()
    {
        var (window, host) = await Open(folder);
        Assert.Equal("Custom 0.8.5", Named<TextBlock>(window, "FirmwareLatest").Text);
        Assert.False(Named<Button>(window, "DownloadPatcher").IsEnabled);
        Assert.False(Named<Button>(window, "OpenValeton").IsEnabled);
        Assert.False(Named<Button>(window, "MarkInstalled").IsEnabled);

        host.BackupResult = null; // backup failed or the pedal is not connected
        Named<Button>(window, "BackupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
        Assert.False(Named<Button>(window, "DownloadPatcher").IsEnabled);

        host.BackupResult = "/tmp/backup-1";
        Named<Button>(window, "BackupButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
        Assert.Equal(2, host.Backups);
        Assert.True(Named<Button>(window, "DownloadPatcher").IsEnabled);
        Assert.True(Named<Button>(window, "OpenValeton").IsEnabled);
        Assert.Equal("Respaldo guardado en /tmp/backup-1", Named<TextBlock>(window, "FirmwareStatus").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Stating_an_existing_backup_also_unlocks_the_steps()
    {
        var (window, _) = await Open(folder);
        Named<CheckBox>(window, "HaveBackup").IsChecked = true;
        Assert.True(Named<Button>(window, "DownloadPatcher").IsEnabled);
        Named<CheckBox>(window, "HaveBackup").IsChecked = false;
        Assert.False(Named<Button>(window, "DownloadPatcher").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_patcher_is_downloaded_into_its_version_folder_and_opened_in_Chrome()
    {
        var (window, host) = await Open(folder);
        Named<CheckBox>(window, "HaveBackup").IsChecked = true;
        Named<Button>(window, "DownloadPatcher").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
        string file = Path.Combine(host.DownloadRoot, "Custom 0.8.5", "GP200_Custom_0.8.5.html");
        Assert.Equal(host.Page, File.ReadAllText(file));
        Assert.Equal($"Google Chrome: {file}", Assert.Single(host.Launched));

        // Valeton's official software is not installed: its download page opens instead.
        Named<Button>(window, "OpenValeton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(UpdateFeed.ValetonPage.ToString(), host.Launched[1]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_download_that_is_not_the_patcher_page_is_refused()
    {
        var (window, host) = await Open(folder);
        host.Page = "404: Not Found";
        Named<CheckBox>(window, "HaveBackup").IsChecked = true;
        Named<Button>(window, "DownloadPatcher").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
        Assert.False(Directory.Exists(Path.Combine(host.DownloadRoot, "Custom 0.8.5")));
        Assert.Empty(host.Launched);
        Assert.Equal("La descarga no es el generador de firmware esperado.", Named<TextBlock>(window, "FirmwareStatus").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Marking_the_install_records_the_version()
    {
        var (window, host) = await Open(folder);
        Assert.Equal("Sin marcar", Named<TextBlock>(window, "FirmwareInstalled").Text);
        Assert.Equal("Esta app está hecha para Custom 0.8.4 R1", Named<TextBlock>(window, "FirmwareTarget").Text);
        Named<CheckBox>(window, "HaveBackup").IsChecked = true;
        Named<Button>(window, "MarkInstalled").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Custom 0.8.5", Named<TextBlock>(window, "FirmwareInstalled").Text);
        Assert.False(Named<TextBlock>(window, "FirmwareTarget").IsVisible);
        Assert.Equal("Custom 0.8.5", host.Updates.MarkedFirmware!.Label);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_automatic_check_switch_is_saved_and_reported()
    {
        var (window, host) = await Open(folder);
        var toggle = Named<ToggleButton>(window, "AutoCheck");
        Assert.Contains("toggle", toggle.Classes);
        Assert.IsNotType<CheckBox>(toggle);
        Assert.Equal("Buscar versiones nuevas automáticamente", toggle.Content);
        Assert.True(toggle.IsChecked);
        bool? reported = null;
        window.AutoCheckChanged += on => reported = on;
        toggle.IsChecked = false;
        Assert.False(host.Updates.AutoCheck);
        Assert.False(reported);
        toggle.IsChecked = true;
        Assert.True(host.Updates.AutoCheck);
        Assert.True(reported);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_assistant_uses_the_area_window_chrome()
    {
        var (window, _) = await Open(folder);
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Equal("Instalar firmware Custom", window.Title);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "FirmwareStatus");
        // The amber button follows the current step (fable-review-areas.md U5); no destructive action.
        Assert.Contains("primary", Named<Button>(window, "BackupButton").Classes);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("danger"));
        // studio-area-header-cleanup.md S2: the main header is the only connection indicator.
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Control>(), c => c.Name == "AreaChip");
        window.Close();
    }

    static string[] Texts(Control root) => root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();

    // odd/tasks/fable-review-areas.md 2.7 (U1, U3, U4, U6, U8, U9, U10): header, notice, versions card, one step list, footer.
    [AvaloniaFact]
    public async Task Firmware_is_a_versions_card_and_one_list_of_four_steps()
    {
        var (window, _) = await Open(folder);
        Assert.Equal("Firmware", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.Equal("Guía para instalar el firmware Custom", Named<TextBlock>(window, "AreaSubtitle").Text);
        // studio-area-header-cleanup.md S1-S2: no area icon (the rail shows it), no connection chip.
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Control>(), c => c.Name is "AreaIcon" or "AreaChip");
        Assert.Equal(660, window.DesignWidth);
        Assert.Equal(720, window.DesignHeight);

        // Header: plain "Check now" with the read icon (14 px).
        var check = Named<Button>(window, "CheckFirmware");
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b == check);
        Assert.DoesNotContain("primary", check.Classes);
        Assert.Equal(14, check.GetLogicalDescendants().OfType<Viewbox>().Single().Width);
        Assert.Contains("Buscar ahora", Texts(check));

        // U8: scrolling body with the kit gutters; U9: the intro is a notice.
        Assert.NotNull(Named<ScrollViewer>(window, "AreaScroll"));
        var notice = Named<Border>(window, "FirmwareNotice");
        Assert.Equal(new Avalonia.CornerRadius(7), notice.CornerRadius);
        Assert.Equal("Esta app nunca escribe firmware. Lo instala el software oficial de Valeton, así que un error aquí no puede inutilizar la pedalera.", Texts(notice).Single());

        // U3, U6: unnumbered VERSIONS card, keys without colon, 11.5 tx2, width 150.
        var texts = Texts(window);
        Assert.Contains("VERSIONES", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("1. ", StringComparison.Ordinal) || t.EndsWith(':'));
        foreach (var key in new[] { "Pedalera", "Instalado", "Última versión Custom" })
        {
            var block = window.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == key);
            Assert.Equal(11.5, block.FontSize);
            Assert.Equal(UiTheme.Text2, block.Foreground);
            Assert.Equal(150, block.Width);
        }
        Assert.Equal("No conectada", Named<TextBlock>(window, "FirmwarePedal").Text);

        // U4: one step list (a table panel) with four rows, each with badge, title, text and its button on the row.
        var steps = Named<Border>(window, "FirmwareSteps");
        Assert.Equal(new Avalonia.Thickness(0), steps.Padding);
        Assert.True(steps.ClipToBounds);
        string[] titles = ["Respaldar", "Conseguir el firmware de Valeton", "Generar el .bin Custom", "Instalar"];
        string[] buttons = ["BackupButton", "ValetonPage", "DownloadPatcher", "OpenValeton"];
        string[] labels = ["Respaldar 256 presets", "Abrir página de descargas", "Abrir generador", "Descargar software de Valeton"];
        for (int i = 0; i < 4; i++)
        {
            var row = Named<Grid>(window, $"FirmwareStep{i + 1}");
            Assert.Contains(row.GetLogicalAncestors(), a => a == steps);
            var badge = Named<Border>(window, $"FirmwareBadge{i + 1}");
            Assert.Equal(20, badge.Width);
            Assert.Equal(20, badge.Height);
            Assert.Contains((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Texts(badge));
            Assert.Contains(titles[i], Texts(row));
            var button = Named<Button>(window, buttons[i]);
            Assert.Contains(row.GetLogicalDescendants(), c => c == button);
            Assert.Contains(labels[i], Texts(button).Append(button.Content as string ?? ""));
        }
        Assert.Equal(14, Named<Button>(window, "BackupButton").GetLogicalDescendants().OfType<Viewbox>().Single().Width);
        Assert.Contains(Named<Grid>(window, "FirmwareStep1").GetLogicalDescendants().OfType<Control>(), c => c.Name == "HaveBackup");

        // U10: footer with the guide (ghost) on the left and "Mark as installed" (plain) on the right.
        var footer = Named<Border>(window, "AreaFooter");
        Assert.True(footer.IsVisible);
        var guide = Named<Button>(window, "FirmwareGuide");
        Assert.Contains("ghost", guide.Classes);
        Assert.Equal("Guía de Goaltoday", guide.Content);
        var mark = Named<Button>(window, "MarkInstalled");
        Assert.Equal("Marcar como instalado", mark.Content);
        Assert.DoesNotContain("primary", mark.Classes);
        Assert.Contains(footer.GetLogicalDescendants().OfType<Button>(), b => b == guide);
        Assert.Contains(footer.GetLogicalDescendants().OfType<Button>(), b => b == mark);
        window.Close();
    }

    // U5: one amber button, on the current step; done steps get a live badge, the current one an accent badge.
    [AvaloniaFact]
    public async Task The_amber_button_follows_the_current_step()
    {
        var (window, _) = await Open(folder);
        string[] buttons = ["BackupButton", "ValetonPage", "DownloadPatcher", "OpenValeton"];
        void Current(int step)
        {
            for (int i = 0; i < 4; i++)
                Assert.Equal(i == step, Named<Button>(window, buttons[i]).Classes.Contains("primary"));
            Assert.Single(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("primary"));
            for (int i = 0; i < 4; i++)
            {
                var badge = Named<Border>(window, $"FirmwareBadge{i + 1}");
                if (i < step) Assert.Equal(UiTheme.Live, badge.BorderBrush);
                else if (i == step) Assert.Equal(UiTheme.Accent, badge.Background);
                else Assert.Equal(UiTheme.Line2, badge.BorderBrush);
            }
        }
        Current(0);
        Named<CheckBox>(window, "HaveBackup").IsChecked = true;
        Current(1);
        Named<Button>(window, "ValetonPage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Current(2);
        Named<Button>(window, "DownloadPatcher").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
        Current(3);
        window.Close();
    }

    // U2: a failed check never prints the exception text; it is an error line.
    [AvaloniaFact]
    public async Task A_failed_check_shows_a_plain_message()
    {
        var (window, _) = await Open(folder, rateLimited: true);
        var status = Named<TextBlock>(window, "FirmwareStatus");
        Assert.Equal("No se pudo buscar actualizaciones (límite de consultas). Inténtalo más tarde.", status.Text);
        Assert.Equal(UiTheme.Danger, status.Foreground);
        window.Close();
    }

    // odd/tasks/firmware-0.8.5.md S7e: the guide describes the Custom 0.8.5 path next to the four steps.
    [AvaloniaFact]
    public async Task The_guide_describes_the_0_8_5_path_and_the_app_still_never_flashes()
    {
        var (window, _) = await Open(folder);
        var notes = Named<StackPanel>(window, "Firmware085Notes");
        string Note(string name) => Named<TextBlock>(window, name).Text!;
        Assert.Contains(notes.GetLogicalDescendants().OfType<Control>(), c => c.Name == "Firmware085Usb");

        // The web installer updates over USB only on the V1.0.6 update interface; anything else is refused by the installer.
        Assert.Contains("V1.0.6", Note("Firmware085Usb"));
        Assert.Contains("USB", Note("Firmware085Usb"));
        Assert.Contains("Unsupported update interface", Note("Firmware085Usb"));
        // Coming from an older Custom: the installer's "First migration" .fxlab files.
        Assert.Contains("First migration", Note("Firmware085Migration"));
        Assert.Contains(".fxlab", Note("Firmware085Migration"));
        // Fallback: "Download BIN" and Valeton's official app in update mode.
        Assert.Contains("Download BIN", Note("Firmware085Fallback"));
        Assert.Contains("software oficial de Valeton", Note("Firmware085Fallback"));
        Assert.Contains("modo actualización", Note("Firmware085Fallback"));
        // Back up first; this app never flashes.
        Assert.Contains("respaldo", Note("Firmware085Backup"));
        Assert.Contains("nunca escribe firmware", Note("Firmware085Backup"));
        // The four steps are unchanged.
        Assert.Equal(4, Named<Border>(window, "FirmwareSteps").GetLogicalDescendants().OfType<Grid>().Count(g => g.Name?.StartsWith("FirmwareStep", StringComparison.Ordinal) == true));
        window.Close();
    }
}
