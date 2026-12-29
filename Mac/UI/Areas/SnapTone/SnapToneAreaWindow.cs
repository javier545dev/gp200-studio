using Avalonia;
using Avalonia.Controls;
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
    readonly TextBox source = Field("SnapToneSource"), ir = Field("SnapToneIr"), reference = Field("SnapToneReference"), library = Field("SnapToneLibrary");
    readonly TextBox name = new() { Name = "SnapToneName", MaxLength = 16 };
    readonly CheckBox useIr = new() { Name = "SnapToneUseIr" }, useReference = new() { Name = "SnapToneUseReference" };
    readonly ComboBox target = new() { Name = "SnapToneTarget", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock status = new() { Name = "SnapToneStatus" };
    readonly TextBlock converterNote = new() { Name = "SnapToneConverterNote", TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Danger, FontSize = 12 };
    readonly ProgressBar bar = new() { Height = 4, IsVisible = false, Foreground = UiTheme.Accent };
    readonly Button cancel = new() { Name = "SnapToneCancel", IsEnabled = false };
    readonly List<Button> actions = [];
    CancellationTokenSource? cancellation;
    bool busy, uploading;
    SnapToneJob? job;
    Task pending = Task.CompletedTask;

    /// <summary>Completes when the last started action has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal SnapToneAreaWindow(ISnapToneHost host)
        : base(MacText.T("Cargar SnapTone"), MacText.T("Convierte un NAM a CLO y cárgalo en un slot SnapTone."), 700, 780)
    {
        this.host = host;
        Title = MacText.T("Cargar SnapTone"); // window list name
        MaxHeight = 900;

        useIr.Content = MacText.T("IR correctivo (opcional)");
        useReference.Content = MacText.T("WAV de referencia para Tone Match (opcional)");
        cancel.Content = MacText.T("Cancelar conversión");
        source.Watermark = MacText.T("Elige un archivo NAM o CLO.");
        target.PlaceholderText = MacText.T("Pulsa «Leer slots» para ver los destinos.");

        AddHeaderAction(Action("SnapToneRead", MacText.T("Leer slots"), Refresh));
        SetChip(host.Connected ? MacText.T("Conectada") : MacText.T("Sin conexión"), host.Connected);

        // 1. What you load: the NAM or CLO file.
        var file = new StackPanel { Spacing = 10 };
        converterNote.Text = MacText.T("Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO.");
        converterNote.IsVisible = !host.ConverterAvailable;
        file.Children.Add(converterNote);
        file.Children.Add(AreaKit.Field("NAM / CLO", Row(source, "SnapToneBrowseSource", MacText.T("Examinar…"), ChooseSource)));
        file.Children.Add(AreaKit.Hint(MacText.T("Tone Match siempre está activado en la conversión NAM.")));

        // 2. How a NAM is converted (optional WAVs).
        var conversion = new StackPanel { Spacing = 8 };
        conversion.Children.Add(useIr);
        conversion.Children.Add(Row(ir, "SnapToneBrowseIr", MacText.T("Examinar…"), async () =>
        {
            if (await host.PickFileAsync(this, MacText.T("IR correctivo (opcional)"), "WAV", ["*.wav"]) is { } path) { ir.Text = path; useIr.IsChecked = true; job = null; }
        }));
        useReference.Margin = new Thickness(0, 6, 0, 0);
        conversion.Children.Add(useReference);
        conversion.Children.Add(Row(reference, "SnapToneBrowseReference", MacText.T("Examinar…"), async () =>
        {
            if (await host.PickFileAsync(this, MacText.T("WAV de referencia para Tone Match (opcional)"), "WAV", ["*.wav"]) is { } path) { reference.Text = path; useReference.IsChecked = true; job = null; }
        }));
        useIr.IsCheckedChanged += (_, _) => job = null;
        useReference.IsCheckedChanged += (_, _) => job = null;

        // 3. Where the files are archived.
        library.Text = host.LibraryRoot;
        var archive = new StackPanel { Spacing = 10 };
        archive.Children.Add(AreaKit.Field(MacText.T("Carpeta de la biblioteca"), Row(library, "SnapToneChooseLibrary", MacText.T("Elegir…"), async () =>
        {
            if (await host.PickFolderAsync(this, Directory.Exists(library.Text) ? library.Text : null) is { } folder)
            {
                library.Text = folder;
                host.SaveLibraryRoot(folder);
                job = null;
            }
        })));
        archive.Children.Add(AreaKit.Hint(MacText.T("El NAM original, el CLO generado, las opciones WAV y los registros se guardan en la biblioteca.")));
        archive.Children.Add(AreaKit.Actions(right: true, Action("SnapToneOpenLibrary", MacText.T("Abrir biblioteca"), () =>
        {
            Directory.CreateDirectory(library.Text!);
            host.OpenFolder(library.Text!);
            return Task.CompletedTask;
        })));

        // 4. Where it goes on the pedal, and the actions.
        var destination = new StackPanel { Spacing = 10 };
        destination.Children.Add(AreaKit.Field(MacText.T("Slot de destino"), target));
        destination.Children.Add(AreaKit.Field(MacText.T("Nombre (1–16 caracteres ASCII)"), name));
        destination.Children.Add(bar);
        cancel.Click += (_, _) => cancellation?.Cancel();
        destination.Children.Add(AreaKit.Actions(right: true,
            cancel,
            Action("SnapToneConvert", MacText.T("Solo convertir"), () => Run(false)),
            AreaKit.Primary(Action("SnapToneLoad", MacText.T("Cargar"), () => Run(true)))));

        var page = new StackPanel { Spacing = 14 };
        page.Children.Add(AreaKit.Section(MacText.T("Archivo"), file));
        page.Children.Add(AreaKit.Section(MacText.T("Conversión NAM"), conversion));
        page.Children.Add(AreaKit.Section(MacText.T("Biblioteca"), archive));
        page.Children.Add(AreaKit.Section(MacText.T("Destino"), destination));
        Body = new ScrollViewer { Content = page };
        UseStatus(status);

        if (host.Connected) pending = Guarded(Refresh);
        else status.Text = MacText.T("Sin conexión: solo está disponible «Solo convertir».");
        Closing += (_, args) =>
        {
            if (!busy) return;
            args.Cancel = true;
            status.Text = uploading ? MacText.T("Espera a que termine la carga.") : MacText.T("Cancela la conversión antes de cerrar.");
        };
    }

    static TextBox Field(string id) => new() { Name = id, IsReadOnly = true };

    Button Action(string id, string label, Func<Task> action)
    {
        var button = new Button { Name = id, Content = label };
        actions.Add(button);
        button.Click += (_, _) => { if (!busy) pending = Guarded(action); };
        return button;
    }

    async Task Guarded(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { status.Text = error.Message + (job is null ? "" : "\n" + job.Directory); }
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
        if (!host.Connected) { status.Text = MacText.T("Conecta la GP-200 para cargar un SnapTone."); return true; }
        if (write && host.LiveEditRunning) { status.Text = MacText.T("Espera a que termine la edición en vivo antes de escribir en la pedalera."); return true; }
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
        cancel.IsEnabled = true;
        var progress = new Progress<string>(text => { if (busy) status.Text = MacText.T(text); });
        try
        {
            job ??= SnapToneLibrary.Archive(library.Text!, source.Text!, nam && useIr.IsChecked == true ? ir.Text : null, nam && useReference.IsChecked == true ? reference.Text : null);
            if (job.Clo is null) await host.ConvertAsync(job, progress, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            cancel.IsEnabled = false;
            if (load)
            {
                uploading = true;
                await host.LoadAsync(job, slot!.Index, requested, progress);
                uploading = false;
                await Refresh();
            }
            string text = (load ? MacText.T("Catálogo SnapTone confirmado. Archivos guardados en:") : MacText.T("Conversión completada. Archivos guardados en:")) + "\n" + job.Directory;
            if (job.Conversion is { } metric && metric.TryGetProperty("rmseDb", out var rmse)) text += $"\nTone Match RMSE: {rmse.GetDouble():F3} dB";
            status.Text = text;
        }
        catch (OperationCanceledException)
        {
            status.Text = MacText.T("Conversión cancelada. Los archivos originales se conservan.");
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
            cancel.IsEnabled = false;
            foreach (var a in actions) a.IsEnabled = true;
            target.IsEnabled = name.IsEnabled = true;
            useIr.IsEnabled = useReference.IsEnabled = nam;
            cancellation.Dispose();
            cancellation = null;
        }
    }
}
