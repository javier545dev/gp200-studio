using System.Buffers.Binary;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Xunit;

namespace Gp200.Replica;

public sealed class IrAreaTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-ir-").FullName;
    readonly string language = UiText.Language;
    public void Dispose()
    {
        UiText.Language = language;
        Directory.Delete(folder, recursive: true);
    }

    sealed class Host : IIrHost
    {
        public bool Connected { get; set; } = true;
        public bool LiveEditRunning { get; set; }
        public bool Answer { get; set; } = true;
        public string? Wav { get; set; }
        public Exception? SendFailure { get; set; }
        public int Reads { get; private set; }
        public Exception? ReadFailure { get; set; }
        /// <summary>The connection the pedal is in; a new object is a new connection (the pedal may have changed).</summary>
        public object Session { get; set; } = new();
        readonly SessionSlots<IrSlot> remembered = new();
        public IReadOnlyList<IrSlot>? RememberedSlots => remembered.Fresh(Connected ? Session : null);
        public void ForgetSlots() => remembered.Forget();
        public void Set(int slot, string name) => slots[slot] = (0, name);
        public List<WireRecord> Sent { get; } = [];
        public List<string> Questions { get; } = [];
        public List<(int Slot, string Name)> Confirmations { get; } = [];
        public List<IReadOnlyList<IrSlot>> Published { get; } = [];
        readonly (ushort State, string Name)[] slots = Enumerable.Range(0, 20).Select(i => ((ushort)0, $"Cab {i + 1}")).ToArray();

        public Task<IReadOnlyList<WireRecord>> ReadCatalogAsync()
        {
            Reads++;
            if (ReadFailure is not null) throw ReadFailure;
            IReadOnlyList<WireRecord> records = slots.Select((s, i) =>
            {
                var value = new byte[24];
                BinaryPrimitives.WriteUInt16LittleEndian(value, (ushort)i);
                BinaryPrimitives.WriteUInt16LittleEndian(value.AsSpan(2), s.State);
                Encoding.ASCII.GetBytes(s.Name).CopyTo(value, 8);
                return new WireRecord(0x1009, value);
            }).ToList();
            return Task.FromResult(records);
        }

        public Task SendAsync(WireRecord record)
        {
            if (SendFailure is not null) throw SendFailure;
            Sent.Add(record);
            int slot = BinaryPrimitives.ReadUInt16LittleEndian(record.Value);
            switch (record.Type)
            {
                case 0x100c: slots[slot].Name = Encoding.ASCII.GetString(record.Value, 4, 16).TrimEnd('\0'); break;
                case 0x1008: slots[BinaryPrimitives.ReadUInt16LittleEndian(record.Value.AsSpan(2))] = (1, ""); break;
                case 0x100a: slots[slot] = (0, Encoding.ASCII.GetString(record.Value, 8, 16).TrimEnd('\0')); break;
            }
            return Task.CompletedTask;
        }

        public async Task<IrSlot> ConfirmImportAsync(int slot, string name)
        {
            Confirmations.Add((slot, name));
            return IrService.Catalog(await ReadCatalogAsync()).Single(s => s.Index == slot);
        }

        public Task<bool> ConfirmAsync(Window owner, string message) { Questions.Add(message); return Task.FromResult(Answer); }
        public Task<string?> PickWavAsync(Window owner) => Task.FromResult(Wav);
        public void CatalogRead(IReadOnlyList<IrSlot> catalog)
        {
            Published.Add(catalog);
            remembered.Store(Connected ? Session : null, catalog, 20);
        }
    }

    static T Named<T>(Control window, string name) where T : Control =>
        window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    static async Task Click(IrAreaWindow window, string button)
    {
        Named<Button>(window, button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await window.Idle();
    }

    static string Status(Control window) => Named<TextBlock>(window, "IrStatus").Text ?? "";

    static IrAreaWindow Open(Host host, string language = "es")
    {
        MacText.SetLanguage(language, persist: false);
        var window = new IrAreaWindow(host);
        window.Show();
        return window;
    }

    /// <summary>Opens the area and waits for the read it starts on arrival.</summary>
    static async Task<IrAreaWindow> Arrive(Host host, string language = "es")
    {
        var window = Open(host, language);
        await window.Idle();
        return window;
    }

    static async Task<IrAreaWindow> OpenRead(Host host, int slot)
    {
        var window = await Arrive(host);
        Named<ListBox>(window, "IrSlots").SelectedIndex = slot;
        return window;
    }

    string Wav(int frames, int rate = 44100, short channels = 1)
    {
        string path = Path.Combine(folder, $"ir-{frames}-{rate}-{channels}.wav");
        using var writer = new BinaryWriter(File.Create(path));
        int data = frames * channels * 2;
        writer.Write("RIFF"u8.ToArray()); writer.Write(36 + data); writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray()); writer.Write(16); writer.Write((short)1); writer.Write(channels); writer.Write(rate);
        writer.Write(rate * channels * 2); writer.Write((short)(channels * 2)); writer.Write((short)16);
        writer.Write("data"u8.ToArray()); writer.Write(data);
        for (int i = 0; i < frames * channels; i++) writer.Write((short)(i == 0 ? 20000 : 1000 - i % 2000));
        return path;
    }

    [AvaloniaFact]
    public void Opens_with_the_slot_list_the_name_field_and_the_four_actions()
    {
        var window = Open(new Host());
        Assert.Equal("GP-200 · Banco User IR", window.Title);
        Assert.Equal(16, Named<TextBox>(window, "IrName").MaxLength);
        Assert.Equal("Recargar", Label(Named<Button>(window, "IrRead")));
        Assert.Equal("Renombrar", Named<Button>(window, "IrRename").Content);
        Assert.Equal("Importar WAV…", Named<Button>(window, "IrImport").Content);
        Assert.Equal("Eliminar contenido del slot…", Named<Button>(window, "IrDelete").Content);
        Assert.NotNull(Named<ListBox>(window, "IrSlots"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_connected_reads_the_twenty_slots_by_itself_and_publishes_the_names()
    {
        var host = new Host();
        var window = await Arrive(host);
        Assert.Equal(1, host.Reads);
        Assert.Equal(20, Named<ListBox>(window, "IrSlots").ItemCount);
        Assert.Equal("Recibidos 20/20 slots. Estado leído del dispositivo.", Status(window));
        Assert.False(Named<Border>(window, "IrEmpty").IsVisible);
        Assert.Single(host.Published);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_offline_reads_nothing_and_shows_the_offline_state_without_an_error()
    {
        var host = new Host { Connected = false };
        var window = await Arrive(host);
        Assert.Equal(0, host.Reads);
        Assert.Equal("Conecta la GP-200 para usar el banco IR.", Status(window));
        Assert.Same(UiTheme.Text2, Named<TextBlock>(window, "IrStatus").Foreground);
        Assert.True(Named<Border>(window, "IrEmpty").IsVisible);
        Assert.Equal(0, Named<ListBox>(window, "IrSlots").ItemCount);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_again_in_the_same_connection_shows_the_slots_without_reading_again()
    {
        var host = new Host();
        (await Arrive(host)).Close();
        host.Set(4, "Changed");
        var again = await Arrive(host);
        Assert.Equal(1, host.Reads);
        var list = Named<ListBox>(again, "IrSlots");
        Assert.Equal(20, list.ItemCount);
        Assert.Equal("USER IR 05 · Cab 5", list.Items.Cast<object>().ElementAt(4).ToString()); // what this session read, not the pedal's news
        Assert.Equal("Recibidos 20/20 slots. Estado leído del dispositivo.", Status(again));
        Assert.False(Named<Border>(again, "IrEmpty").IsVisible);
        again.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_after_the_pedal_changed_reads_again()
    {
        var host = new Host();
        (await Arrive(host)).Close();
        host.Session = new object(); // reconnected: another connection, the bank may have changed meanwhile
        host.Set(4, "Changed");
        var again = await Arrive(host);
        Assert.Equal(2, host.Reads);
        Assert.Equal("USER IR 05 · Changed", Named<ListBox>(again, "IrSlots").Items.Cast<object>().ElementAt(4).ToString());
        again.Close();
    }

    [AvaloniaFact]
    public async Task Arriving_after_a_failed_write_reads_again()
    {
        var host = new Host();
        var window = await OpenRead(host, 1);
        host.SendFailure = new IOException("El driver MIDI no se liberó correctamente.");
        await Click(window, "IrDelete");
        window.Close();
        host.SendFailure = null;
        var again = await Arrive(host);
        Assert.Equal(2, host.Reads);
        again.Close();
    }

    [AvaloniaFact]
    public async Task A_verified_write_leaves_the_new_names_remembered_for_the_next_arrival()
    {
        var host = new Host();
        var window = await OpenRead(host, 3);
        Named<TextBox>(window, "IrName").Text = "New Cab";
        await Click(window, "IrRename");
        window.Close();
        int reads = host.Reads;
        var again = await Arrive(host);
        Assert.Equal(reads, host.Reads);
        Assert.Equal("USER IR 04 · New Cab", Named<ListBox>(again, "IrSlots").Items.Cast<object>().ElementAt(3).ToString());
        again.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_arrival_read_is_shown_and_the_next_visit_tries_again()
    {
        var host = new Host { ReadFailure = new IOException("Sin respuesta de la GP-200.") };
        var window = await Arrive(host);
        Assert.Equal("Sin respuesta de la GP-200.", Status(window));
        window.Close();
        host.ReadFailure = null;
        var again = await Arrive(host);
        Assert.Equal(2, host.Reads);
        Assert.Equal(20, Named<ListBox>(again, "IrSlots").ItemCount);
        again.Close();
    }

    [AvaloniaFact]
    public async Task The_header_reload_button_is_icon_only_and_reads_the_slots_again()
    {
        var host = new Host();
        var window = await Arrive(host);
        var reload = Named<Button>(Named<Grid>(window, "AreaHeader"), "IrRead");
        Assert.Equal("Recargar", ToolTip.GetTip(reload));
        Assert.Equal("Recargar", AutomationProperties.GetName(reload));
        Assert.Empty(reload.GetLogicalDescendants().OfType<TextBlock>());
        Assert.Equal(14, Assert.Single(reload.GetLogicalDescendants().OfType<Viewbox>()).Width);
        host.Set(6, "Fresh");
        await Click(window, "IrRead");
        Assert.Equal(2, host.Reads);
        Assert.Equal("USER IR 07 · Fresh", Named<ListBox>(window, "IrSlots").Items.Cast<object>().ElementAt(6).ToString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_reload_button_follows_the_english_language()
    {
        var window = await Arrive(new Host(), "en");
        var reload = Named<Button>(window, "IrRead");
        Assert.Equal("Reload", ToolTip.GetTip(reload));
        Assert.Equal("Reload", AutomationProperties.GetName(reload));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Without_a_connection_nothing_is_read_or_written()
    {
        var host = new Host { Connected = false };
        var window = Open(host);
        Assert.Equal("Conecta la GP-200 para usar el banco IR.", Status(window)); // said on opening, not only after a click
        foreach (var button in new[] { "IrRead", "IrRename", "IrImport", "IrDelete" })
        {
            await Click(window, button);
            Assert.Equal("Conecta la GP-200 para usar el banco IR.", Status(window));
        }
        Assert.Equal(0, host.Reads);
        Assert.Empty(host.Sent);
        Assert.Empty(host.Questions);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_running_live_edit_blocks_writes()
    {
        var host = new Host();
        var window = await OpenRead(host, 2);
        host.LiveEditRunning = true;
        await Click(window, "IrDelete");
        Assert.Equal("Espera a que termine la edición en vivo antes de escribir en la pedalera.", Status(window));
        Assert.Empty(host.Sent);
        Assert.Empty(host.Questions);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declining_the_rename_writes_nothing()
    {
        var host = new Host { Answer = false };
        var window = await OpenRead(host, 3);
        Named<TextBox>(window, "IrName").Text = "New Cab";
        await Click(window, "IrRename");
        Assert.Equal(["¿Renombrar USER IR 4 a «New Cab»?"], host.Questions);
        Assert.Empty(host.Sent);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_confirmed_rename_sends_the_rename_record_and_verifies_it()
    {
        var host = new Host();
        var window = await OpenRead(host, 3);
        Named<TextBox>(window, "IrName").Text = "New Cab   ";
        await Click(window, "IrRename");
        var sent = Assert.Single(host.Sent);
        var expected = IrService.Rename(3, "New Cab");
        Assert.Equal(expected.Type, sent.Type);
        Assert.Equal(expected.Value, sent.Value);
        Assert.Equal("Nombre verificado mediante lectura del banco IR.", Status(window));
        Assert.Equal("USER IR 04 · New Cab", Named<ListBox>(window, "IrSlots").SelectedItem?.ToString());
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_confirmed_delete_sends_the_delete_record_and_confirms_the_empty_slot()
    {
        var host = new Host();
        var window = await OpenRead(host, 5);
        await Click(window, "IrDelete");
        Assert.Equal(["Eliminar «Cab 6» de USER IR 6?"], host.Questions);
        var sent = Assert.Single(host.Sent);
        Assert.Equal(IrService.Delete(5).Value, sent.Value);
        Assert.Equal("Slot IR vacío confirmado mediante lectura del catálogo.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_confirmed_import_sends_the_converted_wav_and_checks_the_catalog()
    {
        string wav = Wav(2000);
        var host = new Host { Wav = wav };
        var window = await OpenRead(host, 7);
        Named<TextBox>(window, "IrName").Text = "Room";
        await Click(window, "IrImport");
        Assert.Equal(["Importar «Room» en USER IR 8?\nSe conservarán 1024 muestras y se descartarán 976.\nSe sobrescribirá el contenido del slot."], host.Questions);
        var sent = Assert.Single(host.Sent);
        Assert.Equal(IrService.ReadWav(wav, 7, "Room", useLeftChannelForStereo24: true).Record.Value, sent.Value);
        Assert.Equal([(7, "Room")], host.Confirmations);
        Assert.StartsWith("El catálogo refleja el IR importado.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Declining_the_import_writes_nothing()
    {
        var host = new Host { Wav = Wav(500), Answer = false };
        var window = await OpenRead(host, 0);
        await Click(window, "IrImport");
        Assert.Single(host.Questions);
        Assert.Empty(host.Sent);
        Assert.Empty(host.Confirmations);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_failed_write_is_shown_in_the_window()
    {
        var host = new Host { SendFailure = new IOException("El driver MIDI no se liberó correctamente.") };
        var window = await OpenRead(host, 1);
        await Click(window, "IrDelete");
        Assert.Equal("El driver MIDI no se liberó correctamente.", Status(window));
        Assert.True(Named<Button>(window, "IrDelete").IsEnabled);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("Ñandú")]
    [InlineData("Seventeen chars!!")]
    public async Task An_invalid_name_is_rejected_before_any_write(string name)
    {
        var host = new Host { Wav = Wav(500) };
        var window = await OpenRead(host, 0);
        Named<TextBox>(window, "IrName").MaxLength = 0;
        Named<TextBox>(window, "IrName").Text = name;
        await Click(window, "IrRename");
        Assert.Equal("Nombre de 1 a 16 caracteres ASCII imprimibles.", Status(window));
        await Click(window, "IrImport");
        Assert.Equal("Nombre de 1 a 16 caracteres ASCII imprimibles.", Status(window));
        Assert.Empty(host.Sent);
        Assert.Empty(host.Questions);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_file_that_is_not_a_wav_is_rejected_before_asking()
    {
        string bogus = Path.Combine(folder, "bogus.wav");
        File.WriteAllText(bogus, "not a riff file at all");
        var host = new Host { Wav = bogus };
        var window = await OpenRead(host, 0);
        await Click(window, "IrImport");
        Assert.Equal("Se requiere un WAV RIFF PCM.", Status(window));
        Assert.Empty(host.Questions);
        Assert.Empty(host.Sent);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Acting_after_a_failed_read_asks_to_read_and_select_first()
    {
        var host = new Host { ReadFailure = new IOException("Sin respuesta de la GP-200.") };
        var window = await Arrive(host);
        await Click(window, "IrDelete");
        Assert.Equal("Lee el banco y selecciona un slot IR.", Status(window));
        Assert.Empty(host.Sent);
        window.Close();
    }

    [AvaloniaFact]
    public void The_window_follows_the_english_language()
    {
        var window = Open(new Host(), "en");
        Assert.Equal("GP-200 · User IR bank", window.Title);
        Assert.Equal("Reload", Label(Named<Button>(window, "IrRead")));
        Assert.Equal("Read bank", Label(Named<Button>(window, "IrReadEmpty")));
        Assert.Equal("Rename", Named<Button>(window, "IrRename").Content);
        Assert.Equal("Import WAV…", Named<Button>(window, "IrImport").Content);
        Assert.Equal("Clear slot contents…", Named<Button>(window, "IrDelete").Content);
        window.Close();
    }

    [AvaloniaFact]
    public void The_window_uses_the_area_kit_header_status_bar_and_action_roles()
    {
        var window = Open(new Host());
        Assert.IsAssignableFrom<AreaView>(window);
        Assert.Contains(Named<Grid>(window, "AreaStatusBar").GetLogicalDescendants().OfType<TextBlock>(), t => t.Name == "IrStatus");
        Assert.Contains(Named<Grid>(window, "AreaHeader").GetLogicalDescendants().OfType<Button>(), b => b.Name == "IrRead");
        Assert.Contains("primary", Named<Button>(window, "IrImport").Classes);
        Assert.Contains("danger-text", Named<Button>(window, "IrDelete").Classes);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Border>(), b => b.Name == "AreaChip");
        window.Close();
    }
    static string Label(Button button) => AutomationProperties.GetName(button) is { Length: > 0 } name ? name : button.Content as string ?? "";

    // Fable 2.2 I1-I8: "IR" with its icon, full-bleed library pane (288, s1, right line) with the cap and count row,
    // the kit's empty state before reading, slot cards hidden and every write button disabled until a slot is
    // selected, name and Rename on one row with the rule as a note, Clear alone as danger-text under the cards.
    [AvaloniaFact]
    public async Task Follows_the_review_composition_with_the_library_pane_and_the_slot_detail()
    {
        var host = new Host { Connected = false }; // the unread state: arriving connected reads by itself
        var window = Open(host);
        Assert.Equal("IR", Named<TextBlock>(window, "AreaTitle").Text);
        Assert.Equal("20 slots de usuario · 1024 muestras", Named<TextBlock>(window, "AreaSubtitle").Text);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<Viewbox>(), v => v.Name == "AreaIcon");
        var read = Named<Button>(window, "IrRead");
        Assert.DoesNotContain("primary", read.Classes);
        Assert.Equal(14, Assert.Single(read.GetLogicalDescendants().OfType<Viewbox>()).Width);

        var pane = Named<Border>(window, "IrLibrary");
        Assert.Same(UiTheme.Surface1, pane.Background);
        Assert.Equal(new Thickness(0, 0, 1, 0), pane.BorderThickness);
        Assert.Equal(288, pane.Width);
        Assert.Equal("0 de 20", Named<TextBlock>(window, "IrCount").Text);
        var empty = Named<Border>(window, "IrEmpty");
        Assert.True(empty.IsVisible);
        var emptyTexts = empty.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Banco no leído", emptyTexts);
        Assert.Contains("Lee el banco para ver los 20 slots.", emptyTexts);
        Assert.Equal("Leer banco", Label(Assert.Single(empty.GetLogicalDescendants().OfType<Button>())));
        Assert.True(Named<TextBlock>(window, "IrNoSelection").IsVisible);
        Assert.False(Named<Control>(window, "IrDetail").IsVisible);
        foreach (var button in new[] { "IrRename", "IrImport", "IrDelete" }) Assert.False(Named<Button>(window, button).IsEnabled);

        host.Connected = true;
        await Click(window, "IrRead");
        Assert.False(empty.IsVisible);
        Assert.Equal("20 de 20", Named<TextBlock>(window, "IrCount").Text);
        // Reading keeps the previous behaviour of selecting a slot (the first one); pick slot 3.
        Named<ListBox>(window, "IrSlots").SelectedIndex = 2;
        Assert.True(Named<Control>(window, "IrDetail").IsVisible);
        Assert.False(Named<TextBlock>(window, "IrNoSelection").IsVisible);
        foreach (var button in new[] { "IrRename", "IrImport", "IrDelete" }) Assert.True(Named<Button>(window, button).IsEnabled);
        var detail = Named<Control>(window, "IrDetail");
        var texts = detail.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("SLOT 03", texts);
        Assert.Contains("Nombre", texts);
        Assert.Contains("1–16 caracteres: letras, números, espacios, _ o -", texts);
        // Name field and Rename share one row.
        var row = Assert.IsType<Grid>(Named<TextBox>(window, "IrName").Parent);
        Assert.Contains(row.Children, c => c.Name == "IrRename");
        var delete = Named<Button>(window, "IrDelete");
        Assert.Contains("danger-text", delete.Classes);
        Assert.DoesNotContain("danger", delete.Classes);
        Assert.Equal(Avalonia.Layout.HorizontalAlignment.Left, delete.HorizontalAlignment);
        Assert.Same(UiTheme.Text2, Named<TextBlock>(window, "IrStatus").Foreground);
        window.Close();
    }

    [AvaloniaFact]
    public void Offline_every_write_button_is_disabled_and_the_empty_action_too()
    {
        var window = Open(new Host { Connected = false });
        foreach (var button in new[] { "IrRename", "IrImport", "IrDelete" }) Assert.False(Named<Button>(window, button).IsEnabled);
        var action = Assert.Single(Named<Border>(window, "IrEmpty").GetLogicalDescendants().OfType<Button>());
        Assert.Contains("primary", action.Classes);
        Assert.False(action.IsEnabled);
        Assert.Same(UiTheme.Text2, Named<TextBlock>(window, "IrStatus").Foreground);
        window.Close();
    }
}
