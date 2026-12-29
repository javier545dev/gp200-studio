using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

public sealed class FirmwareWindowTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-firmware-").FullName;
    public void Dispose() => Directory.Delete(folder, recursive: true);

    const string Listing = """[{"name":"GP200_Custom_0.8.5.html","type":"file"},{"name":"GP200_Custom_0.8.4_R1.html","type":"file"}]""";

    sealed class Host(string folder) : IFirmwareHost
    {
        public string? BackupResult { get; set; } = "/tmp/backup-1";
        public int Backups { get; private set; }
        public List<string> Launched { get; } = [];
        public string Page { get; set; } = "<!DOCTYPE html><html><body>patcher</body></html>";
        public UpdateChecker Updates { get; } = new(
            (uri, _) => Task.FromResult(uri.Host == "api.github.com" ? (uri.ToString().Contains("contents") ? Listing : "[]") : ""),
            Path.Combine(folder, "updates.json"), () => DateTime.UtcNow);
        public string PedalState => "No conectada";
        public string DownloadRoot => Path.Combine(folder, "GP200 Firmware");
        public string? ValetonApp => null;
        public Task<string> GetAsync(Uri uri, CancellationToken token) => Task.FromResult(Page);
        public Task<string?> BackupAllAsync() { Backups++; return Task.FromResult(BackupResult); }
        public void Launch(string target, string? application = null) => Launched.Add(application is null ? target : $"{application}: {target}");
    }

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static async Task<(FirmwareWindow Window, Host Host)> Open(string folder)
    {
        MacText.SetLanguage("es", persist: false);
        var host = new Host(folder);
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
        Assert.Equal("Sin marcar (esta app está hecha para Custom 0.8.4 R1)", Named<TextBlock>(window, "FirmwareInstalled").Text);
        Named<CheckBox>(window, "HaveBackup").IsChecked = true;
        Named<Button>(window, "MarkInstalled").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Custom 0.8.5", Named<TextBlock>(window, "FirmwareInstalled").Text);
        Assert.Equal("Custom 0.8.5", host.Updates.MarkedFirmware!.Label);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_automatic_check_switch_is_saved_and_reported()
    {
        var (window, host) = await Open(folder);
        var toggle = Named<CheckBox>(window, "AutoCheck");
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
        Assert.IsAssignableFrom<AreaWindow>(window);
        Assert.Equal("Instalar firmware Custom", window.Title);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "FirmwareStatus");
        // Installing with Valeton's software is the main action; the assistant has no destructive action.
        Assert.Contains("primary", Named<Button>(window, "OpenValeton").Classes);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("danger"));
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }
}
