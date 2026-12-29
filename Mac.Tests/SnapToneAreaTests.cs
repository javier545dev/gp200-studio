using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

public sealed class SnapToneAreaTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-snaptone-").FullName;
    readonly string language = UiText.Language;
    public void Dispose()
    {
        UiText.Language = language;
        Directory.Delete(folder, recursive: true);
    }

    sealed class Host(string library) : ISnapToneHost
    {
        public bool Connected { get; set; } = true;
        public bool LiveEditRunning { get; set; }
        public bool ConverterAvailable { get; set; } = true;
        public string LibraryRoot { get; private set; } = library;
        public bool Answer { get; set; } = true;
        public Queue<string?> Picks { get; } = new();
        public Exception? LoadFailure { get; set; }
        public int Reads { get; private set; }
        public List<string> Questions { get; } = [];
        public List<SnapToneJob> Conversions { get; } = [];
        public List<(SnapToneJob Job, int Slot, string Name)> Loads { get; } = [];
        public List<string> Opened { get; } = [];
        public List<IReadOnlyList<SnapToneSlot>> Published { get; } = [];
        public SnapToneSlot[] Slots { get; } = Enumerable.Range(0, 10).Select(i => new SnapToneSlot(i, (ushort)(i < 3 ? 0 : 1), i < 3 ? $"Tone {i + 1}" : "Empty")).ToArray();

        public void SaveLibraryRoot(string path) => LibraryRoot = path;
        public Task<IReadOnlyList<SnapToneSlot>> ReadSlotsAsync() { Reads++; return Task.FromResult<IReadOnlyList<SnapToneSlot>>(Slots.ToArray()); }
        public Task ConvertAsync(SnapToneJob job, IProgress<string> progress, CancellationToken token) { Conversions.Add(job); return Task.CompletedTask; }
        public Task LoadAsync(SnapToneJob job, int slot, string name, IProgress<string> progress)
        {
            if (LoadFailure is not null) throw LoadFailure;
            Loads.Add((job, slot, name));
            Slots[slot] = new SnapToneSlot(slot, 0, name);
            return Task.CompletedTask;
        }
        public Task<bool> ConfirmAsync(Window owner, string message) { Questions.Add(message); return Task.FromResult(Answer); }
        public Task<string?> PickFileAsync(Window owner, string title, string typeName, IReadOnlyList<string> patterns) => Task.FromResult(Picks.Dequeue());
        public Task<string?> PickFolderAsync(Window owner, string? start) => Task.FromResult(Picks.Dequeue());
        public void OpenFolder(string path) => Opened.Add(path);
        public void CatalogRead(IReadOnlyList<SnapToneSlot> slots) => Published.Add(slots);
    }

    string Library => Path.Combine(folder, "library");

    static T Named<T>(Window window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static async Task Click(SnapToneAreaWindow window, string button)
    {
        Named<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
    }

    static string Status(Window window) => Named<TextBlock>(window, "SnapToneStatus").Text ?? "";

    async Task<SnapToneAreaWindow> Open(Host host, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new SnapToneAreaWindow(host);
        window.Show();
        await window.Idle();
        return window;
    }

    string Nam(string name = "ML MEGA Rec Lead.nam")
    {
        string path = Path.Combine(folder, name);
        File.WriteAllText(path, "{\"version\":\"0.5.0\"}");
        return path;
    }

    async Task<SnapToneAreaWindow> Ready(Host host, int slot)
    {
        var window = await Open(host);
        host.Picks.Enqueue(Nam());
        await Click(window, "SnapToneBrowseSource");
        Named<ComboBox>(window, "SnapToneTarget").SelectedIndex = slot;
        return window;
    }

    int Jobs() => Directory.Exists(Library) ? Directory.GetDirectories(Library).Length : 0;

    [AvaloniaFact]
    public async Task Opens_with_the_source_slot_name_and_actions_and_reads_the_slots()
    {
        var host = new Host(Library);
        var window = await Open(host);
        Assert.Equal("Cargar SnapTone", window.Title);
        Assert.Equal(16, Named<TextBox>(window, "SnapToneName").MaxLength);
        Assert.Equal("Solo convertir", Named<Button>(window, "SnapToneConvert").Content);
        Assert.Equal("Cargar", Named<Button>(window, "SnapToneLoad").Content);
        Assert.Equal("Leer slots", Named<Button>(window, "SnapToneRead").Content);
        Assert.Equal(Library, Named<TextBox>(window, "SnapToneLibrary").Text);
        Assert.Equal(10, Named<ComboBox>(window, "SnapToneTarget").ItemCount);
        Assert.Equal(1, host.Reads);
        Assert.Single(host.Published);
        Assert.False(Named<TextBlock>(window, "SnapToneConverterNote").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Choosing_a_nam_fills_the_name_with_its_first_sixteen_ascii_characters()
    {
        var host = new Host(Library);
        var window = await Ready(host, 0);
        Assert.Equal("ML MEGA Rec Lead", Named<TextBox>(window, "SnapToneName").Text);
        Assert.True(Named<CheckBox>(window, "SnapToneUseIr").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_a_connection_loading_is_refused_and_nothing_is_touched()
    {
        var host = new Host(Library) { Connected = false };
        var window = await Open(host);
        Assert.Equal("Sin conexión: solo está disponible «Solo convertir».", Status(window));
        host.Picks.Enqueue(Nam());
        await Click(window, "SnapToneBrowseSource");
        await Click(window, "SnapToneLoad");
        Assert.Equal("Conecta la GP-200 para cargar un SnapTone.", Status(window));
        await Click(window, "SnapToneRead");
        Assert.Equal("Conecta la GP-200 para cargar un SnapTone.", Status(window));
        Assert.Equal(0, host.Reads);
        Assert.Empty(host.Questions);
        Assert.Empty(host.Conversions);
        Assert.Empty(host.Loads);
        Assert.Equal(0, Jobs());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_running_live_edit_blocks_the_load()
    {
        var host = new Host(Library);
        var window = await Ready(host, 5);
        host.LiveEditRunning = true;
        await Click(window, "SnapToneLoad");
        Assert.Equal("Espera a que termine la edición en vivo antes de escribir en la pedalera.", Status(window));
        Assert.Empty(host.Questions);
        Assert.Empty(host.Loads);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declining_the_confirmation_writes_nothing()
    {
        var host = new Host(Library) { Answer = false };
        var window = await Ready(host, 1);
        await Click(window, "SnapToneLoad");
        Assert.Equal(["¿Sobrescribir el slot SnapTone?\nAMP 2 · Tone 2"], host.Questions);
        Assert.Empty(host.Conversions);
        Assert.Empty(host.Loads);
        Assert.Equal(0, Jobs());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_confirmed_load_converts_uploads_with_the_exact_slot_and_name_and_rereads()
    {
        var host = new Host(Library);
        var window = await Ready(host, 7);
        Named<TextBox>(window, "SnapToneName").Text = "  My Lead ";
        await Click(window, "SnapToneLoad");
        Assert.Equal(["¿Cargar «My Lead» en el slot SnapTone DST 3 · Empty?"], host.Questions);
        var job = Assert.Single(host.Conversions);
        var load = Assert.Single(host.Loads);
        Assert.Same(job, load.Job);
        Assert.Equal(7, load.Slot);
        Assert.Equal("My Lead", load.Name);
        Assert.Equal(2, host.Reads);
        Assert.Equal(1, Jobs());
        Assert.Equal("Catálogo SnapTone confirmado. Archivos guardados en:\n" + job.Directory, Status(window));
        Assert.Equal("DST 3 · My Lead", Named<ComboBox>(window, "SnapToneTarget").SelectedItem?.ToString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Convert_only_works_offline_and_never_uploads()
    {
        var host = new Host(Library) { Connected = false };
        var window = await Open(host);
        host.Picks.Enqueue(Nam());
        await Click(window, "SnapToneBrowseSource");
        await Click(window, "SnapToneConvert");
        var job = Assert.Single(host.Conversions);
        Assert.Empty(host.Loads);
        Assert.Equal("Conversión completada. Archivos guardados en:\n" + job.Directory, Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_upload_is_shown_in_the_window()
    {
        var host = new Host(Library) { LoadFailure = new IOException("SnapTone upload was not positively confirmed.") };
        var window = await Ready(host, 4);
        await Click(window, "SnapToneLoad");
        Assert.StartsWith("SnapTone upload was not positively confirmed.", Status(window));
        Assert.True(Named<Button>(window, "SnapToneLoad").IsEnabled);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("Ñandú")]
    [InlineData("Seventeen chars!!")]
    public async Task An_invalid_name_is_rejected_before_any_write(string name)
    {
        var host = new Host(Library);
        var window = await Ready(host, 4);
        Named<TextBox>(window, "SnapToneName").MaxLength = 0;
        Named<TextBox>(window, "SnapToneName").Text = name;
        await Click(window, "SnapToneLoad");
        Assert.Equal("Nombre (1–16 caracteres ASCII)", Status(window));
        Assert.Empty(host.Questions);
        Assert.Empty(host.Loads);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Loading_without_a_source_or_destination_is_rejected()
    {
        var host = new Host(Library);
        var window = await Open(host);
        await Click(window, "SnapToneLoad");
        Assert.Equal("Elige un archivo NAM o CLO.", Status(window));
        host.Picks.Enqueue(Nam());
        await Click(window, "SnapToneBrowseSource");
        Named<ComboBox>(window, "SnapToneTarget").SelectedIndex = -1;
        await Click(window, "SnapToneLoad");
        Assert.Equal("Lee los slots y elige un destino primero.", Status(window));
        Assert.Empty(host.Questions);
        Assert.Empty(host.Loads);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_checked_corrective_ir_without_a_file_is_rejected()
    {
        var host = new Host(Library);
        var window = await Ready(host, 4);
        Named<CheckBox>(window, "SnapToneUseIr").IsChecked = true;
        await Click(window, "SnapToneConvert");
        Assert.Equal("Selecciona un WAV de IR correctivo.", Status(window));
        Assert.Empty(host.Conversions);
        Assert.Equal(0, Jobs());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_missing_native_converter_is_explained_instead_of_failing()
    {
        var host = new Host(Library) { ConverterAvailable = false };
        var window = await Open(host);
        var note = Named<TextBlock>(window, "SnapToneConverterNote");
        Assert.True(note.IsVisible);
        Assert.Equal("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO.", note.Text);
        host.Picks.Enqueue(Nam());
        await Click(window, "SnapToneBrowseSource");
        await Click(window, "SnapToneConvert");
        Assert.Equal("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO.", Status(window));
        Assert.Empty(host.Conversions);
        Assert.Equal(0, Jobs());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Choosing_the_library_folder_saves_it()
    {
        var host = new Host(Library);
        var window = await Open(host);
        string other = Path.Combine(folder, "other");
        host.Picks.Enqueue(other);
        await Click(window, "SnapToneChooseLibrary");
        Assert.Equal(other, host.LibraryRoot);
        Assert.Equal(other, Named<TextBox>(window, "SnapToneLibrary").Text);
        await Click(window, "SnapToneOpenLibrary");
        Assert.Equal([other], host.Opened);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_follows_the_english_language()
    {
        var window = await Open(new Host(Library), "en");
        Assert.Equal("Load SnapTone", window.Title);
        Assert.Equal("Convert only", Named<Button>(window, "SnapToneConvert").Content);
        Assert.Equal("Load", Named<Button>(window, "SnapToneLoad").Content);
        Assert.Equal("Read slots", Named<Button>(window, "SnapToneRead").Content);
        Assert.Equal("Cancel conversion", Named<Button>(window, "SnapToneCancel").Content);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_uses_the_area_kit_header_status_bar_and_action_roles()
    {
        var window = await Open(new Host(Library));
        Assert.IsAssignableFrom<AreaWindow>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "SnapToneStatus");
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b.Name == "SnapToneRead");
        Assert.Contains("primary", Named<Button>(window, "SnapToneLoad").Classes);
        // The loader has no destructive action: cancelling a conversion keeps every file.
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("danger"));
        Assert.True(Named<Border>(window, "AreaChip").IsVisible);
        window.Close();
    }
}
