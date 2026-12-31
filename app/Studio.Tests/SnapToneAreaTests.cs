using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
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
        public Exception? ReadFailure { get; set; }
        /// <summary>The connection the pedal is in; a new object is a new connection (the pedal may have changed).</summary>
        public object Session { get; set; } = new();
        readonly SessionSlots<SnapToneSlot> remembered = new();
        public IReadOnlyList<SnapToneSlot>? RememberedSlots => remembered.Fresh(Connected ? Session : null);
        public void ForgetSlots() => remembered.Forget();
        public void Set(int slot, string name) => Slots[slot] = new SnapToneSlot(slot, 0, name);
        public List<string> Questions { get; } = [];
        public List<SnapToneJob> Conversions { get; } = [];
        public List<(SnapToneJob Job, int Slot, string Name)> Loads { get; } = [];
        public List<string> Opened { get; } = [];
        public List<IReadOnlyList<SnapToneSlot>> Published { get; } = [];
        public SnapToneSlot[] Slots { get; } = Enumerable.Range(0, 10).Select(i => new SnapToneSlot(i, (ushort)(i < 3 ? 0 : 1), i < 3 ? $"Tone {i + 1}" : "Empty")).ToArray();

        public void SaveLibraryRoot(string path) => LibraryRoot = path;
        public Task<IReadOnlyList<SnapToneSlot>> ReadSlotsAsync()
        {
            Reads++;
            if (ReadFailure is not null) throw ReadFailure;
            return Task.FromResult<IReadOnlyList<SnapToneSlot>>(Slots.ToArray());
        }
        public TaskCompletionSource? Gate { get; set; }
        public async Task ConvertAsync(SnapToneJob job, IProgress<string> progress, CancellationToken token)
        {
            Conversions.Add(job);
            if (Gate is not null) await Gate.Task;
        }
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
        public void CatalogRead(IReadOnlyList<SnapToneSlot> slots)
        {
            Published.Add(slots);
            remembered.Store(Connected ? Session : null, slots, 10);
        }
    }

    string Library => Path.Combine(folder, "library");

    static T Named<T>(Control window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static async Task Click(SnapToneAreaWindow window, string button)
    {
        Named<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
    }

    /// <summary>The text of a plain button or of an icon button (icon + text).</summary>
    static string? Label(Button button) => button.Content as string
        ?? (button.Content as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text
        ?? Avalonia.Automation.AutomationProperties.GetName(button);

    static string Status(Control window) => Named<TextBlock>(window, "SnapToneStatus").Text ?? "";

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
        Named<ListBox>(window, "SnapToneSlots").SelectedIndex = slot;
        return window;
    }

    /// <summary>The cells of one list row, built by the list's own template (no layout needed).</summary>
    static string[] RowTexts(ListBox list, object item)
    {
        var row = list.ItemTemplate!.Build(item)!;
        return row.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();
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
        Assert.Equal("Recargar", Label(Named<Button>(window, "SnapToneRead")));
        Assert.Equal(Library, Named<TextBlock>(window, "SnapToneLibrary").Text);
        Assert.Equal(10, Named<ListBox>(window, "SnapToneSlots").ItemCount);
        Assert.Equal(1, host.Reads);
        Assert.Single(host.Published);
        Assert.False(Named<TextBlock>(window, "SnapToneConverterNote").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_connected_reads_the_slots_by_itself_and_lists_them()
    {
        var host = new Host(Library);
        var window = await Open(host);
        Assert.Equal(1, host.Reads);
        Assert.Single(host.Published);
        var list = Named<ListBox>(window, "SnapToneSlots");
        Assert.Equal(10, list.ItemCount);
        Assert.False(Named<Border>(window, "SnapToneEmpty").IsVisible);
        Assert.Equal("10 de 10", Named<TextBlock>(window, "SnapToneCount").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_offline_reads_nothing_and_shows_the_unread_state_without_an_error()
    {
        var host = new Host(Library) { Connected = false };
        var window = await Open(host);
        Assert.Equal(0, host.Reads);
        Assert.Equal("GP-200 desconectada: solo está disponible «Solo convertir».", Status(window));
        Assert.Equal(UiTheme.Text2, Named<TextBlock>(window, "SnapToneStatus").Foreground);
        Assert.Equal(0, Named<ListBox>(window, "SnapToneSlots").ItemCount);
        Assert.True(Named<Border>(window, "SnapToneEmpty").IsVisible);
        Assert.False(Named<Button>(window, "SnapToneReadEmpty").IsEnabled);
        Assert.Equal("0 de 10", Named<TextBlock>(window, "SnapToneCount").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_again_in_the_same_connection_shows_the_slots_without_reading_again()
    {
        var host = new Host(Library);
        (await Open(host)).Close();
        host.Set(4, "Changed");
        var again = await Open(host);
        Assert.Equal(1, host.Reads);
        var list = Named<ListBox>(again, "SnapToneSlots");
        Assert.Equal(10, list.ItemCount);
        Assert.Equal("AMP 5 · Empty", list.Items.Cast<object>().ElementAt(4).ToString()); // what this session read, not the pedal's news
        again.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_after_the_pedal_changed_reads_again()
    {
        var host = new Host(Library);
        (await Open(host)).Close();
        host.Session = new object(); // reconnected: another connection
        host.Set(4, "Changed");
        var again = await Open(host);
        Assert.Equal(2, host.Reads);
        Assert.Equal("AMP 5 · Changed", Named<ListBox>(again, "SnapToneSlots").Items.Cast<object>().ElementAt(4).ToString());
        again.Close();
    }

    [AvaloniaFact]
    public async Task An_upload_leaves_the_new_names_remembered_and_a_failed_one_forgets_them()
    {
        var host = new Host(Library);
        var window = await Ready(host, 7);
        Named<TextBox>(window, "SnapToneName").Text = "Lead";
        await Click(window, "SnapToneLoad");
        window.Close();
        int reads = host.Reads;
        var again = await Open(host);
        Assert.Equal(reads, host.Reads);
        Assert.Equal("DST 3 · Lead", Named<ListBox>(again, "SnapToneSlots").Items.Cast<object>().ElementAt(7).ToString());
        host.LoadFailure = new IOException("SnapTone upload was not positively confirmed.");
        host.Picks.Enqueue(Nam());
        await Click(again, "SnapToneBrowseSource");
        await Click(again, "SnapToneLoad");
        again.Close();
        var last = await Open(host);
        Assert.Equal(reads + 1, host.Reads);
        last.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_arrival_read_is_shown_and_the_next_visit_tries_again()
    {
        var host = new Host(Library) { ReadFailure = new IOException("Sin respuesta de la GP-200.") };
        var window = await Open(host);
        Assert.StartsWith("Sin respuesta de la GP-200.", Status(window));
        window.Close();
        host.ReadFailure = null;
        var again = await Open(host);
        Assert.Equal(2, host.Reads);
        Assert.Equal(10, Named<ListBox>(again, "SnapToneSlots").ItemCount);
        again.Close();
    }

    [AvaloniaFact]
    public async Task The_header_reload_button_is_icon_only_and_reads_the_slots_again()
    {
        var host = new Host(Library);
        var window = await Open(host);
        var reload = Named<Button>(Named<Grid>(window, "AreaHeader"), "SnapToneRead");
        Assert.Equal("Recargar", ToolTip.GetTip(reload));
        Assert.Equal("Recargar", Avalonia.Automation.AutomationProperties.GetName(reload));
        Assert.Empty(reload.GetLogicalDescendants().OfType<TextBlock>());
        host.Set(6, "Fresh");
        await Click(window, "SnapToneRead");
        Assert.Equal(2, host.Reads);
        Assert.Equal("DST 2 · Fresh", Named<ListBox>(window, "SnapToneSlots").Items.Cast<object>().ElementAt(6).ToString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_reload_button_follows_the_english_language()
    {
        var window = await Open(new Host(Library), "en");
        var reload = Named<Button>(window, "SnapToneRead");
        Assert.Equal("Reload", ToolTip.GetTip(reload));
        Assert.Equal("Reload", Avalonia.Automation.AutomationProperties.GetName(reload));
        Assert.Equal("10 of 10", Named<TextBlock>(window, "SnapToneCount").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_rows_show_number_name_and_occupied_or_empty_from_the_inventory()
    {
        var window = await Open(new Host(Library));
        var list = Named<ListBox>(window, "SnapToneSlots");
        var items = list.Items.Cast<object>().ToList();
        Assert.Equal(["AMP 1", "Tone 1"], RowTexts(list, items[0]));
        Assert.Equal(["AMP 3", "Tone 3"], RowTexts(list, items[2]));
        Assert.Equal(["AMP 4", "vacío"], RowTexts(list, items[3])); // empty: italic "vacío", not the stored name
        Assert.Equal(["DST 5", "vacío"], RowTexts(list, items[9]));
        var cell = Assert.IsType<Grid>(list.ItemTemplate!.Build(items[3])).Children.OfType<TextBlock>().Last();
        Assert.Equal(Avalonia.Media.FontStyle.Italic, cell.FontStyle);
        var name = Assert.IsType<Grid>(list.ItemTemplate!.Build(items[0])).Children.OfType<TextBlock>().Last();
        Assert.Equal(Avalonia.Media.FontStyle.Normal, name.FontStyle);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_rows_say_empty_in_english()
    {
        var window = await Open(new Host(Library), "en");
        var list = Named<ListBox>(window, "SnapToneSlots");
        Assert.Equal(["AMP 4", "empty"], RowTexts(list, list.Items.Cast<object>().ElementAt(3)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Selecting_a_slot_sets_the_destination_and_enables_the_load()
    {
        var host = new Host(Library);
        var window = await Open(host);
        var list = Named<ListBox>(window, "SnapToneSlots");
        var load = Named<Button>(window, "SnapToneLoad");
        var convert = Named<Button>(window, "SnapToneConvert");
        Assert.Equal(0, list.SelectedIndex); // the read keeps the first slot selected, like the IR list
        Assert.Equal("AMP 1 · Tone 1", Named<TextBlock>(window, "SnapToneTarget").Text);
        Assert.True(load.IsEnabled);
        list.SelectedIndex = 7;
        Assert.Equal("DST 3 · Empty", Named<TextBlock>(window, "SnapToneTarget").Text);
        Assert.True(load.IsEnabled);
        list.SelectedIndex = -1;
        Assert.Equal("Selecciona un slot de la lista.", Named<TextBlock>(window, "SnapToneTarget").Text);
        Assert.False(load.IsEnabled);
        Assert.True(convert.IsEnabled); // converting needs no slot
        window.Close();
    }

    [AvaloniaFact]
    public async Task Offline_the_load_is_disabled_and_convert_only_stays_available()
    {
        var window = await Open(new Host(Library) { Connected = false });
        Assert.False(Named<Button>(window, "SnapToneLoad").IsEnabled);
        Assert.True(Named<Button>(window, "SnapToneConvert").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_and_the_actions_wait_while_an_upload_runs()
    {
        var host = new Host(Library) { Gate = new TaskCompletionSource() };
        var window = await Ready(host, 5);
        Named<Button>(window, "SnapToneLoad").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.False(Named<ListBox>(window, "SnapToneSlots").IsEnabled);
        Assert.False(Named<Button>(window, "SnapToneLoad").IsEnabled);
        Assert.False(Named<Button>(window, "SnapToneRead").IsEnabled);
        host.Gate.SetResult();
        await window.Idle();
        Assert.True(Named<ListBox>(window, "SnapToneSlots").IsEnabled);
        Assert.True(Named<Button>(window, "SnapToneLoad").IsEnabled);
        Assert.True(Named<Button>(window, "SnapToneRead").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_list_pane_matches_the_ir_one()
    {
        var window = await Open(new Host(Library));
        var pane = Named<Border>(window, "SnapToneSlotsPane");
        Assert.Same(UiTheme.Surface1, pane.Background);
        Assert.Equal(new Thickness(0, 0, 1, 0), pane.BorderThickness);
        Assert.Equal(288, pane.Width);
        Assert.Contains("SLOTS SNAPTONE", pane.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text?.ToUpperInvariant()));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Choosing_a_nam_fills_the_name_with_its_first_sixteen_ascii_characters()
    {
        var host = new Host(Library);
        var window = await Ready(host, 0);
        Assert.Equal("ML MEGA Rec Lead", Named<TextBox>(window, "SnapToneName").Text);
        Assert.True(Named<ToggleButton>(window, "SnapToneUseIr").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_a_connection_loading_is_refused_and_nothing_is_touched()
    {
        var host = new Host(Library) { Connected = false };
        var window = await Open(host);
        Assert.Equal("GP-200 desconectada: solo está disponible «Solo convertir».", Status(window));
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
        Assert.Equal("DST 3 · My Lead", Named<ListBox>(window, "SnapToneSlots").SelectedItem?.ToString());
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
        Named<ListBox>(window, "SnapToneSlots").SelectedIndex = -1;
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
        Named<ToggleButton>(window, "SnapToneUseIr").IsChecked = true;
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
        Assert.Equal(other, Named<TextBlock>(window, "SnapToneLibrary").Text);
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
        Assert.Equal("Reload", Label(Named<Button>(window, "SnapToneRead")));
        Assert.Equal("Read slots", Label(Named<Button>(window, "SnapToneReadEmpty")));
        Assert.Equal("Cancel", Named<Button>(window, "SnapToneCancel").Content);
        Assert.Equal("GP-200 disconnected: only “Convert only” is available.", MacText.T("GP-200 desconectada: solo está disponible «Solo convertir»."));
        window.Close();
    }

    static IEnumerable<string?> Texts(Control root) => root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text);

    [AvaloniaFact]
    public async Task SnapTone_has_the_review_composition_two_columns_and_a_footer()
    {
        var window = await Open(new Host(Library));
        // S3 + header: short title, icon, subtitle, live chip, plain Read with a 14 px icon.
        Assert.Equal("SnapTone", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        Assert.Equal("Convierte un NAM a CLO y cárgalo en un slot", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        var read = Named<Button>(window, "SnapToneRead");
        Assert.DoesNotContain("primary", read.Classes);
        Assert.Equal(14, Assert.Single(read.GetLogicalDescendants().OfType<Viewbox>()).Width);
        // Size: 860x520, min 760x480, no max height.
        Assert.Equal((1040, 520, 900, 480), (window.DesignWidth, window.DesignHeight, window.MinWidth, window.MinHeight));
        Assert.True(double.IsPositiveInfinity(window.MaxHeight));
        // S2 + S8: scroll body, two columns *,16,*.
        Assert.NotNull(Named<ScrollViewer>(window, "AreaScroll"));
        var page = Named<Grid>(window, "SnapTonePage");
        Assert.Equal("1*,16,1*", page.ColumnDefinitions.ToString());
        var left = page.Children.Single(c => Grid.GetColumn(c) == 0);
        var right = page.Children.Single(c => Grid.GetColumn(c) == 2);
        Assert.Equal(["ORIGEN", "CONVERSIÓN"], left.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.FontSize == 10.5).Select(t => t.Text));
        Assert.Equal(["DESTINO", "BIBLIOTECA"], right.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.FontSize == 10.5).Select(t => t.Text));
        // S9: short captions, the name rule as a note.
        Assert.Contains("Archivo NAM o CLO", Texts(left));
        Assert.Contains("Slot de destino", Texts(right));
        Assert.Contains("Nombre", Texts(right));
        Assert.Contains("1–16 caracteres: letras, números, espacios, _ o -", Texts(right));
        // S7: library = one row of path text and two small buttons, then one hint.
        var path = Named<TextBlock>(window, "SnapToneLibrary");
        Assert.Equal(11.5, path.FontSize);
        Assert.Equal(UiTheme.Text2, path.Foreground);
        Assert.Equal(Library, ToolTip.GetTip(path));
        Assert.Contains("small", Named<Button>(window, "SnapToneChooseLibrary").Classes);
        var open = Named<Button>(window, "SnapToneOpenLibrary");
        Assert.Contains("small", open.Classes);
        Assert.Equal("Abrir", open.Content);
        Assert.Same(path.Parent, open.Parent);
        // S1: Convert only (plain) and Load (amber, last) in the footer.
        var footer = Named<Border>(window, "AreaFooter");
        Assert.True(footer.IsVisible);
        var buttons = footer.GetLogicalDescendants().OfType<Button>().Where(b => b.Name != "SnapToneCancel").ToList();
        Assert.Equal(["SnapToneConvert", "SnapToneLoad"], buttons.Select(b => b.Name));
        Assert.DoesNotContain("primary", buttons[0].Classes);
        Assert.Contains("primary", buttons[1].Classes);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Conversion_file_rows_show_only_when_their_switch_is_on()
    {
        var window = await Open(new Host(Library));
        var conversion = Named<StackPanel>(window, "SnapToneConversion");
        // S6: the Tone Match hint opens the CONVERSION card.
        Assert.Equal("Tone Match siempre está activado en la conversión NAM.", conversion.GetLogicalDescendants().OfType<TextBlock>().First(t => t.FontSize == 11.5).Text);
        // S5: switches without "(optional)".
        var ir = Named<ToggleButton>(window, "SnapToneUseIr");
        var reference = Named<ToggleButton>(window, "SnapToneUseReference");
        Assert.Contains("toggle", ir.Classes);
        Assert.Equal("IR correctivo", ir.Content);
        Assert.Equal("WAV de referencia para Tone Match", reference.Content);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<CheckBox>(), _ => true);
        // S4: a file row only while its switch is on.
        Assert.False(Named<Control>(window, "SnapToneIrRow").IsVisible);
        Assert.False(Named<Control>(window, "SnapToneReferenceRow").IsVisible);
        ir.IsChecked = true;
        Assert.True(Named<Control>(window, "SnapToneIrRow").IsVisible);
        Assert.False(Named<Control>(window, "SnapToneReferenceRow").IsVisible);
        reference.IsChecked = true;
        Assert.True(Named<Control>(window, "SnapToneReferenceRow").IsVisible);
        ir.IsChecked = false;
        Assert.False(Named<Control>(window, "SnapToneIrRow").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Cancel_is_a_small_footer_button_visible_only_while_converting()
    {
        var host = new Host(Library) { Connected = false, Gate = new TaskCompletionSource() };
        var window = await Open(host);
        var cancel = Named<Button>(window, "SnapToneCancel");
        Assert.Contains(Named<Border>(window, "AreaFooter").GetLogicalDescendants().OfType<Button>(), b => b == cancel);
        Assert.Contains("small", cancel.Classes);
        Assert.Equal("Cancelar", cancel.Content);
        Assert.False(cancel.IsVisible);
        host.Picks.Enqueue(Nam());
        await Click(window, "SnapToneBrowseSource");
        Named<Button>(window, "SnapToneConvert").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(cancel.IsVisible);
        host.Gate.SetResult();
        await window.Idle();
        Assert.False(cancel.IsVisible);
        Assert.Single(host.Conversions);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_missing_converter_is_a_notice_and_an_error_status()
    {
        var window = await Open(new Host(Library) { ConverterAvailable = false });
        var note = Named<TextBlock>(window, "SnapToneConverterNote");
        var notice = Assert.IsType<Border>(note.Parent);
        Assert.Equal(7, notice.CornerRadius.TopLeft);
        Assert.Equal(11, note.FontSize);
        var left = Named<Grid>(window, "SnapTonePage").Children.Single(c => Grid.GetColumn(c) == 0);
        Assert.Same(notice, ((StackPanel)left).Children[0]);
        Assert.Equal("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO.", Status(window));
        Assert.Equal(UiTheme.Danger, Named<TextBlock>(window, "SnapToneStatus").Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_window_uses_the_area_kit_header_status_bar_and_action_roles()
    {
        var window = await Open(new Host(Library));
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "SnapToneStatus");
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b.Name == "SnapToneRead");
        Assert.Contains("primary", Named<Button>(window, "SnapToneLoad").Classes);
        // The loader has no destructive action: cancelling a conversion keeps every file.
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Button>(), b => b.Classes.Contains("danger"));
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        window.Close();
    }
}
