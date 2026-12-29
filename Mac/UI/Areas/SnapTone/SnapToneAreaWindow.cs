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
}

/// <summary>
/// Port of Goaltoday's <c>SnapToneImportWindow</c>: archive a NAM or CLO in the SnapTone library, convert NAM to CLO with the
/// native worker (Tone Match always on, optional corrective IR and reference WAV) and optionally upload it to a slot.
/// </summary>
internal sealed class SnapToneAreaWindow : AreaWindow
{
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
    readonly ComboBox target = new() { Name = "SnapToneTarget", HorizontalAlignment = HorizontalAlignment.Stretch };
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
        : base("SnapTone", MacText.T("Convierte un NAM a CLO y cárgalo en un slot"), 860, 520, Icons.SnapTone)
    {
        this.host = host;
        Title = MacText.T("Cargar SnapTone"); // window list name; the header shows the short title
        MinWidth = 760;
        MinHeight = 480;

        useIr.Name = "SnapToneUseIr";
        useReference.Name = "SnapToneUseReference";
        cancel.Content = MacText.T("Cancelar");
        source.Watermark = MacText.T("Elige un archivo NAM o CLO.");
        target.PlaceholderText = MacText.T("Pulsa «Leer slots» para ver los destinos.");

        var read = AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Leer slots"), "SnapToneRead");
        Register(read, Refresh);
        AddHeaderAction(read);
        SetConnection(host.Connected);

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
            if (await host.PickFileAsync(this, MacText.T("IR correctivo"), "WAV", ["*.wav"]) is { } path) { ir.Text = path; useIr.IsChecked = true; job = null; }
        });
        irRow.Name = "SnapToneIrRow";
        conversion.Children.Add(irRow);
        conversion.Children.Add(useReference);
        var referenceRow = Row(reference, "SnapToneBrowseReference", MacText.T("Examinar…"), async () =>
        {
            if (await host.PickFileAsync(this, MacText.T("WAV de referencia para Tone Match"), "WAV", ["*.wav"]) is { } path) { reference.Text = path; useReference.IsChecked = true; job = null; }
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
        destination.Children.Add(AreaKit.Field(MacText.T("Slot de destino"), target));
        destination.Children.Add(AreaKit.Field(MacText.T("Nombre"), name, MacText.T("1–16 caracteres: letras, números, espacios, _ o -")));

        // LIBRARY: a preference, so last and small: path, Choose… and Open on one row, one hint under it.
        library.Text = host.LibraryRoot;
        library.Bind(ToolTip.TipProperty, library.GetObservable(TextBlock.TextProperty));
        var choose = AreaKit.Small(new Button { Name = "SnapToneChooseLibrary", Content = MacText.T("Elegir…"), VerticalAlignment = VerticalAlignment.Center });
        Register(choose, async () =>
        {
            if (await host.PickFolderAsync(this, Directory.Exists(library.Text) ? library.Text : null) is { } folder)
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
        ScrollBody(page);

        // Footer: progress + Cancel (only while converting) on the left; Convert only, then the amber Load.
        cancel.Click += (_, _) => cancellation?.Cancel();
        var progressSlot = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        progressSlot.Children.Add(bar);
        progressSlot.Children.Add(cancel);
        SetFooter(progressSlot,
            Action("SnapToneConvert", MacText.T("Solo convertir"), () => Run(false)),
            AreaKit.Primary(Action("SnapToneLoad", MacText.T("Cargar"), () => Run(true))));
        UseStatus(status);

        if (host.Connected) pending = Guarded(Refresh);
        else Say(MacText.T("GP-200 desconectada: solo está disponible «Solo convertir»."));
        if (!host.ConverterAvailable) Say(MacText.T("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO."), error: true);
        Closing += (_, args) =>
        {
            if (!busy) return;
            args.Cancel = true;
            Say(uploading ? MacText.T("Espera a que termine la carga.") : MacText.T("Cancela la conversión antes de cerrar."));
        };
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
        if (await host.PickFileAsync(this, MacText.T("Elige un archivo NAM o CLO."), "NAM / CLO", ["*.nam", "*.clo"]) is not { } path) return;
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

    async Task Refresh()
    {
        if (RefuseDevice(write: false)) return;
        int slot = (target.SelectedItem as SnapToneSlot)?.Index ?? 0;
        var values = await host.ReadSlotsAsync();
        target.ItemsSource = values;
        target.SelectedItem = values.FirstOrDefault(s => s.Index == slot);
        host.CatalogRead(values);
    }

    async Task Run(bool load)
    {
        if (load && RefuseDevice(write: true)) return;
        if (!File.Exists(source.Text)) throw new FileNotFoundException(MacText.T("Elige un archivo NAM o CLO."));
        var slot = target.SelectedItem as SnapToneSlot;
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
            if (!await host.ConfirmAsync(this, question)) return;
        }

        busy = true;
        foreach (var a in actions) a.IsEnabled = false;
        target.IsEnabled = name.IsEnabled = useIr.IsEnabled = useReference.IsEnabled = false;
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
            target.IsEnabled = name.IsEnabled = true;
            useIr.IsEnabled = useReference.IsEnabled = nam;
            cancellation.Dispose();
            cancellation = null;
        }
    }
}
