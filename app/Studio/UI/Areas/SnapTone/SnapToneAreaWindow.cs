using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>What the SnapTone loader needs from the app (and tests replace).</summary>
internal interface ISnapToneHost
{
    bool Connected { get; }
    /// <summary>True while a live preset edit is being sent; uploads wait for it.</summary>
    bool LiveEditRunning { get; }
    /// <summary>Whether the native <c>GP200ConversionWorker</c> ships next to the app (needed only for NAM files).</summary>
    bool ConverterAvailable { get; }
    string LibraryRoot { get; }
    void SaveLibraryRoot(string path);
    /// <summary>Reads the 10 SnapTone catalog slots (type 0x1012).</summary>
    Task<IReadOnlyList<SnapToneSlot>> ReadSlotsAsync();
    /// <summary>Converts the archived NAM into a CLO with the native worker.</summary>
    Task ConvertAsync(SnapToneJob job, IProgress<string> progress, CancellationToken token);
    /// <summary>Uploads the job's CLO to <paramref name="slot"/> and confirms it in the catalog (never retried).</summary>
    Task LoadAsync(SnapToneJob job, int slot, string name, IProgress<string> progress);
    Task<bool> ConfirmAsync(Window owner, string message);
    Task<string?> PickFileAsync(Window owner, string title, string typeName, IReadOnlyList<string> patterns);
    Task<string?> PickFolderAsync(Window owner, string? start);
    void OpenFolder(string path);
    /// <summary>The freshly read catalog, so the editor shows the new SnapTone names.</summary>
    void CatalogRead(IReadOnlyList<SnapToneSlot> slots);
    /// <summary>The slots already read in this connection and not written since, or null (then arriving reads the pedal).</summary>
    IReadOnlyList<SnapToneSlot>? RememberedSlots => null;
    /// <summary>An upload is about to change the slots: what was remembered is stale until the next read.</summary>
    void ForgetSlots() { }
}

/// <summary>
/// Port of Goaltoday's <c>SnapToneImportWindow</c>: archive a NAM or CLO in the SnapTone library, convert NAM to CLO with the
/// native worker (Tone Match always on, optional corrective IR and reference WAV) and optionally upload it to a slot.
/// </summary>
internal sealed class SnapToneAreaWindow : AreaView
{
    internal override bool IsBusy => busy;
    internal override string BusyMessage => uploading ? MacText.T("Espera a que termine la carga.") : MacText.T("Cancela la conversión antes de cerrar.");

    readonly ISnapToneHost host;
    readonly TextBox source = Field("SnapToneSource"), ir = Field("SnapToneIr"), reference = Field("SnapToneReference");
    // Layout: odd/tasks/fable-review-areas.md 2.3 (two columns, switches, library as one small row, footer actions).
    readonly TextBlock library = new()
    {
        Name = "SnapToneLibrary", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.PathSegmentEllipsis,
    };
    readonly TextBox name = new() { Name = "SnapToneName", MaxLength = 16 };
    readonly ToggleButton useIr = AreaKit.Toggle(MacText.T("IR correctivo")), useReference = AreaKit.Toggle(MacText.T("WAV de referencia para Tone Match"));
    // The slots as a list, like the IR bank (studio-ir-snaptone-lists.md S3); the selected row is the upload destination.
    readonly ListBox list = AreaKit.SlotList<SnapToneSlot>("SnapToneSlots", SlotRow);
    readonly Border empty = new() { Name = "SnapToneEmpty", Padding = new Thickness(16) };
    readonly TextBlock count = new() { Name = "SnapToneCount", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock target = new() { Name = "SnapToneTarget", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Button emptyRead;
    readonly Button loadButton;
    readonly TextBlock status = new() { Name = "SnapToneStatus" };
    readonly Border converterNote = AreaKit.Notice(MacText.T("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO."), onBackground: true);
    readonly ProgressBar bar = new() { Height = 4, Width = 180, IsVisible = false, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
    readonly Button cancel = AreaKit.Small(new Button { Name = "SnapToneCancel", IsVisible = false, VerticalAlignment = VerticalAlignment.Center });
    readonly List<Button> actions = [];
    CancellationTokenSource? cancellation;
    bool busy, uploading;
    SnapToneJob? job;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the last started action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal SnapToneAreaWindow(ISnapToneHost host)
        : base("SnapTone", MacText.T("Convierte un NAM a CLO y cárgalo en un slot"), 1040, 520)
    {
        this.host = host;
        Title = MacText.T("Cargar SnapTone"); // window list name; the header shows the short title
        MinWidth = 900;
        MinHeight = 480;

        useIr.Name = "SnapToneUseIr";
        useReference.Name = "SnapToneUseReference";
        cancel.Content = MacText.T("Cancelar");
        source.Watermark = MacText.T("Elige un archivo NAM o CLO.");
        target.Text = MacText.T("Selecciona un slot de la lista.");

        var read = AreaKit.ReloadButton("SnapToneRead"); // the header reload: icon only, same read as the empty state's
        Register(read, Refresh);
        AddHeaderAction(read);
        emptyRead = AreaKit.Primary(AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Leer slots"), "SnapToneReadEmpty"));
        Register(emptyRead, Refresh);
        empty.Child = AreaKit.Empty(Icons.SnapTone, MacText.T("Slots no leídos"), MacText.T("Lee los slots para ver los 10 slots SnapTone."), emptyRead);

        // Left column. SOURCE: the NAM or CLO file.
        ((TextBlock)converterNote.Child!).Name = "SnapToneConverterNote";
        converterNote.IsVisible = converterNote.Child!.IsVisible = !host.ConverterAvailable;
        var sourceCard = AreaKit.Field(MacText.T("Archivo NAM o CLO"), Row(source, "SnapToneBrowseSource", MacText.T("Examinar…"), ChooseSource));

        // CONVERSION: Tone Match note, then each switch with its file row (shown only while the switch is on).
        var conversion = new StackPanel { Name = "SnapToneConversion", Spacing = 10 };
        conversion.Children.Add(AreaKit.Hint(MacText.T("Tone Match siempre está activado en la conversión NAM.")));
        conversion.Children.Add(useIr);
        var irRow = Row(ir, "SnapToneBrowseIr", MacText.T("Examinar…"), async () =>
        {
            if (await host.PickFileAsync(OwnerWindow, MacText.T("IR correctivo"), "WAV", ["*.wav"]) is { } path) { ir.Text = path; useIr.IsChecked = true; job = null; }
        });
        irRow.Name = "SnapToneIrRow";
        conversion.Children.Add(irRow);
        conversion.Children.Add(useReference);
        var referenceRow = Row(reference, "SnapToneBrowseReference", MacText.T("Examinar…"), async () =>
        {
            if (await host.PickFileAsync(OwnerWindow, MacText.T("WAV de referencia para Tone Match"), "WAV", ["*.wav"]) is { } path) { reference.Text = path; useReference.IsChecked = true; job = null; }
        });
        referenceRow.Name = "SnapToneReferenceRow";
        conversion.Children.Add(referenceRow);
        irRow.IsVisible = referenceRow.IsVisible = false;
        useIr.IsCheckedChanged += (_, _) => { job = null; irRow.IsVisible = useIr.IsChecked == true; };
        useReference.IsCheckedChanged += (_, _) => { job = null; referenceRow.IsVisible = useReference.IsChecked == true; };

        var left = AreaKit.Stack(
            converterNote,
            AreaKit.Section(MacText.T("Origen"), sourceCard),
            AreaKit.Section(MacText.T("Conversión"), conversion));

        // Right column. DESTINATION: slot and name.
        var destination = new StackPanel { Spacing = 10 };
        destination.Children.Add(AreaKit.Field(MacText.T("Slot de destino"), target, MacText.T("Elige el slot en la lista de la izquierda.")));
        destination.Children.Add(AreaKit.Field(MacText.T("Nombre"), name, MacText.T("1–16 caracteres: letras, números, espacios, _ o -")));

        // LIBRARY: a preference, so last and small: path, Choose… and Open on one row, one hint under it.
        library.Text = host.LibraryRoot;
        library.Bind(ToolTip.TipProperty, library.GetObservable(TextBlock.TextProperty));
        var choose = AreaKit.Small(new Button { Name = "SnapToneChooseLibrary", Content = MacText.T("Elegir…"), VerticalAlignment = VerticalAlignment.Center });
        Register(choose, async () =>
        {
            if (await host.PickFolderAsync(OwnerWindow, Directory.Exists(library.Text) ? library.Text : null) is { } folder)
            {
                library.Text = folder;
                host.SaveLibraryRoot(folder);
                job = null;
            }
        });
        var open = AreaKit.Small(new Button { Name = "SnapToneOpenLibrary", Content = MacText.T("Abrir"), VerticalAlignment = VerticalAlignment.Center });
        Register(open, () =>
        {
            Directory.CreateDirectory(library.Text!);
            host.OpenFolder(library.Text!);
            return Task.CompletedTask;
        });
        var libraryRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        libraryRow.Children.Add(library);
        Grid.SetColumn(choose, 1);
        libraryRow.Children.Add(choose);
        Grid.SetColumn(open, 2);
        libraryRow.Children.Add(open);
        var archive = new StackPanel { Spacing = 8 };
        archive.Children.Add(libraryRow);
        archive.Children.Add(AreaKit.Hint(MacText.T("El NAM original, el CLO generado, las opciones WAV y los registros se guardan en la biblioteca.")));

        var right = AreaKit.Stack(
            AreaKit.Section(MacText.T("Destino"), destination),
            AreaKit.Section(MacText.T("Biblioteca"), archive));

        var page = new Grid { Name = "SnapTonePage", ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        page.Children.Add(left);
        Grid.SetColumn(right, 2);
        page.Children.Add(right);
        // Split like the IR area: the slot list on the left, the loader (source, conversion, destination, library) scrolling on the right.
        var scroll = ScrollBody(page);
        Body = null;
        FullBleed();
        scroll.Margin = new Thickness(16, 16, 0, 16);
        var pane = AreaKit.SlotPane("SnapToneSlotsPane", MacText.T("Slots SnapTone"), count, list, empty);
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("288,*") };
        split.Children.Add(pane);
        Grid.SetColumn(scroll, 1);
        split.Children.Add(scroll);
        Body = split;

        // Footer: progress + Cancel (only while converting) on the left; Convert only, then the amber Load.
        cancel.Click += (_, _) => cancellation?.Cancel();
        var progressSlot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        progressSlot.Children.Add(bar);
        progressSlot.Children.Add(cancel);
        loadButton = AreaKit.Primary(Action("SnapToneLoad", MacText.T("Cargar"), () => Run(true)));
        SetFooter(progressSlot, Action("SnapToneConvert", MacText.T("Solo convertir"), () => Run(false)), loadButton);
        UseStatus(status);

        list.SelectionChanged += (_, _) => { ShowTarget(); Enable(); };
        ShowCount(0);
        Enable();
        if (!host.Connected) Say(MacText.T("GP-200 desconectada: solo está disponible «Solo convertir»."));
        if (!host.ConverterAvailable) Say(MacText.T("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO."), error: true);
        // Arriving reads the slots by itself (S3); offline keeps the unread state and its note.
        Opened += (_, _) => { if (host.Connected) pending = Guarded(Arrive); };
    }

    /// <summary>A slot row: the pedal's own label ("AMP 1" .. "DST 5"), then the name, or italic "vacío" for an empty slot.</summary>
    static Control SlotRow(SnapToneSlot slot) => AreaKit.SlotRow(Label(slot), slot.Name, IsEmpty(slot), 50);

    static string Label(SnapToneSlot slot) => $"{(slot.Index < 5 ? "AMP" : "DST")} {slot.Index % 5 + 1}";

    /// <summary>The same rule as the overwrite question: only state 0 holds a SnapTone.</summary>
    static bool IsEmpty(SnapToneSlot slot) => slot.State != 0;

    void ShowCount(int slots) => count.Text = string.Format(MacText.T("{0} de 10"), slots);

    void ShowTarget() => target.Text = list.SelectedItem is SnapToneSlot slot ? slot.ToString() : MacText.T("Selecciona un slot de la lista.");

    /// <summary>The upload needs the pedal and a selected slot; reading needs neither a slot nor a source file. Everything waits while one runs.</summary>
    void Enable()
    {
        loadButton.IsEnabled = !busy && host.Connected && list.SelectedItem is SnapToneSlot;
        emptyRead.IsEnabled = !busy && host.Connected;
    }

    static TextBox Field(string id) => new() { Name = id, IsReadOnly = true };

    /// <summary>Status bar text; danger only for a real error.</summary>
    void Say(string text, bool error = false) => SetStatus(text, error);

    Button Action(string id, string label, Func<Task> action) => Register(new Button { Name = id, Content = label }, action);

    /// <summary>Every action button is disabled while one runs and starts its work through <see cref="Guarded"/>.</summary>
    Button Register(Button button, Func<Task> action)
    {
        actions.Add(button);
        button.Click += (_, _) => { if (!busy) pending = Guarded(action); };
        return button;
    }

    async Task Guarded(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { Say(error.Message + (job is null ? "" : "\n" + job.Directory), error: true); }
    }

    /// <summary>A path box with its browse button on the right.</summary>
    DockPanel Row(TextBox box, string id, string action, Func<Task> choose)
    {
        var row = new DockPanel();
        var button = Action(id, action, choose);
        button.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(box);
        return row;
    }

    static bool IsNam(string? path) => Path.GetExtension(path ?? "").Equals(".nam", StringComparison.OrdinalIgnoreCase);

    async Task ChooseSource()
    {
        if (await host.PickFileAsync(OwnerWindow, MacText.T("Elige un archivo NAM o CLO."), "NAM / CLO", ["*.nam", "*.clo"]) is not { } path) return;
        source.Text = path;
        job = null;
        name.Text = new string(Path.GetFileNameWithoutExtension(path).Where(c => c >= 32 && c <= 126).Take(16).ToArray());
        useIr.IsEnabled = useReference.IsEnabled = IsNam(path);
    }

    bool RefuseDevice(bool write)
    {
        if (!host.Connected) { Say(MacText.T("Conecta la GP-200 para cargar un SnapTone.")); return true; }
        if (write && host.LiveEditRunning) { Say(MacText.T("Espera a que termine la edición en vivo antes de escribir en la pedalera.")); return true; }
        return false;
    }

    /// <summary>Shows the slots in the list, keeping the selected slot (or the first).</summary>
    void Show(IReadOnlyList<SnapToneSlot> values)
    {
        int slot = (list.SelectedItem as SnapToneSlot)?.Index ?? 0;
        list.ItemsSource = values;
        empty.IsVisible = values.Count == 0;
        ShowCount(values.Count);
        list.SelectedItem = values.FirstOrDefault(s => s.Index == slot);
        ShowTarget();
        Enable();
    }

    /// <summary>On arrival: the slots this connection already read and nobody wrote since, else a fresh read.</summary>
    async Task Arrive()
    {
        if (host.RememberedSlots is { } remembered) Show(remembered);
        else await Refresh();
    }

    async Task Refresh()
    {
        if (RefuseDevice(write: false)) return;
        var values = await host.ReadSlotsAsync();
        Show(values);
        host.CatalogRead(values);
    }

    async Task Run(bool load)
    {
        if (load && RefuseDevice(write: true)) return;
        if (!File.Exists(source.Text)) throw new FileNotFoundException(MacText.T("Elige un archivo NAM o CLO."));
        var slot = list.SelectedItem as SnapToneSlot;
        string requested = (name.Text ?? "").Trim();
        bool nam = IsNam(source.Text);
        if (load)
        {
            if (slot is null) throw new InvalidOperationException(MacText.T("Lee los slots y elige un destino primero."));
            if (requested.Length is < 1 or > 16 || requested.Any(c => c < 32 || c > 126)) throw new ArgumentException(MacText.T("Nombre (1–16 caracteres ASCII)"));
        }
        if (nam && useIr.IsChecked == true && !File.Exists(ir.Text)) throw new FileNotFoundException(MacText.T("Selecciona un WAV de IR correctivo."));
        if (nam && useReference.IsChecked == true && !File.Exists(reference.Text)) throw new FileNotFoundException(MacText.T("Selecciona un WAV de referencia para Tone Match."));
        if (nam && job?.Clo is null && !host.ConverterAvailable)
            throw new FileNotFoundException(MacText.T("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO."));
        if (load)
        {
            string question = slot!.State == 0
                ? MacText.T("¿Sobrescribir el slot SnapTone?") + "\n" + slot
                : string.Format(MacText.T("¿Cargar «{0}» en el slot SnapTone {1}?"), requested, slot);
            if (!await host.ConfirmAsync(OwnerWindow, question)) return;
        }

        busy = true;
        foreach (var a in actions) a.IsEnabled = false;
        list.IsEnabled = name.IsEnabled = useIr.IsEnabled = useReference.IsEnabled = false;
        bar.IsVisible = true;
        bar.IsIndeterminate = true;
        cancellation = new CancellationTokenSource();
        cancel.IsVisible = true;
        var progress = new Progress<string>(text => { if (busy) Say(MacText.T(text)); });
        try
        {
            job ??= SnapToneLibrary.Archive(library.Text!, source.Text!, nam && useIr.IsChecked == true ? ir.Text : null, nam && useReference.IsChecked == true ? reference.Text : null);
            if (job.Clo is null) await host.ConvertAsync(job, progress, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            cancel.IsVisible = false;
            if (load)
            {
                uploading = true;
                host.ForgetSlots(); // the upload changes the slots: what was remembered is stale until the next read
                await host.LoadAsync(job, slot!.Index, requested, progress);
                uploading = false;
                await Refresh();
            }
            string text = (load ? MacText.T("Catálogo SnapTone confirmado. Archivos guardados en:") : MacText.T("Conversión completada. Archivos guardados en:")) + "\n" + job.Directory;
            if (job.Conversion is { } metric && metric.TryGetProperty("rmseDb", out var rmse)) text += $"\nTone Match RMSE: {rmse.GetDouble():F3} dB";
            Say(text);
        }
        catch (OperationCanceledException)
        {
            Say(MacText.T("Conversión cancelada. Los archivos originales se conservan."));
            job = null;
        }
        catch
        {
            if (job?.Clo is null) job = null;
            throw;
        }
        finally
        {
            busy = uploading = false;
            bar.IsIndeterminate = false;
            bar.IsVisible = false;
            cancel.IsVisible = false;
            foreach (var a in actions) a.IsEnabled = true;
            list.IsEnabled = name.IsEnabled = true;
            useIr.IsEnabled = useReference.IsEnabled = nam;
            Enable();
            cancellation.Dispose();
            cancellation = null;
        }
    }
}
