// Ported from Editor/Source/UI/EditorWindow.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>macOS composition root for the shared Core document and device services.</summary>
public sealed partial class EditorWindow : Window
{
    static readonly IBrush BackgroundBrush = Brush.Parse("#10151C");
    static readonly IBrush PanelBrush = Brush.Parse("#19212C");
    static readonly IBrush TextBrush = Brush.Parse("#EAF0F7");
    static readonly IBrush Muted = Brush.Parse("#91A1B4");
    readonly List<LibraryEntry> entries = [];
    readonly ListBox library = new();
    readonly TextBlock status = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock subtitle = new() { FontSize = 11, Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    readonly SceneToolbar sceneToolbar = new();
    readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    readonly LiveEditCoordinator liveEdits = new();
    readonly DevicePollSchedule devicePollSchedule = new();
    EditorWorkspace? workspace;
    LibraryEntry? current;
    LiveEditing? live;
    LibraryEntry? liveEntry;
    byte selectedModule;
    bool rendering;
    bool liveBusy;
    bool polling;
    DateTime nextConnect;
    DateTime nextSceneStatus;

    public EditorWindow(string[] paths, bool autoConnect = true)
    {
        Title = "GP200 Replica · Editor local";
        Width = 1380;
        Height = 930;
        MinWidth = 1080;
        MinHeight = 760;
        Background = BackgroundBrush;
        Foreground = TextBrush;

        foreach (var path in paths.Where(path => path.EndsWith(".prst", StringComparison.OrdinalIgnoreCase)))
            TryLoad(path);
        if (entries.Count == 0)
            LoadBundledPreset();

        Content = BuildModernShell();
        if (current is not null)
            RenderDocument();
        else
            RenderEmpty();
        SetDisconnected();

        autoReconnect = autoConnect;
        refreshTimer.Tick += async (_, _) => await RefreshDeviceAsync();
        Loaded += async (_, _) =>
        {
            refreshTimer.Start();
            if (autoReconnect)
                await TryAutoConnectAsync();
        };
        Closed += (_, _) => refreshTimer.Stop();
    }

    internal int ChainBlockCount => workspace?.ChainBlockCount ?? 0;
    internal SceneToolbar SceneToolbar => sceneToolbar;
    internal PresetDocument? CurrentDocument => current?.Document;
    internal RotaryKnob? FirstKnob => workspace?.FirstKnob;
    internal string StatusText => status.Text ?? string.Empty;
    Catalog Catalog => current?.SceneFile?.Catalog ?? current?.PresetCatalog ?? CatalogRuntime.Current;

    internal bool UndoLastChange() => History(redo: false);
    internal bool RedoLastChange() => History(redo: true);

    bool History(bool redo)
    {
        if (current is null)
            return false;
        var from = redo ? current.Redo : current.Undo;
        var to = redo ? current.Undo : current.Redo;
        if (from.Count == 0)
            return false;
        var candidate = new PresetDocument(from.Peek());
        if (current == liveEntry && live is not null)
        {
            _ = CommitLiveAsync(current, candidate, redo);
            return true;
        }
        to.Push(current.Document.ToBytes());
        current.Document = new PresetDocument(from.Pop());
        RenderDocument();
        status.Text = UiText.T(redo ? "Cambio rehecho." : "Cambio deshecho.");
        return true;
    }

    void TryLoad(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            if (entries.Any(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Path, fullPath)))
                return;
            var bytes = File.ReadAllBytes(fullPath);
            var document = new PresetDocument(bytes);
            entries.Add(new LibraryEntry { Path = fullPath, Original = bytes, Document = document, PresetCatalog = Catalog.LocalInputCatalog(document) });
            current ??= entries[^1];
        }
        catch (Exception error)
        {
            status.Text = error.Message;
        }
    }

    void LoadBundledPreset()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "clear-default-gp200-1.8.2.prst");
        if (File.Exists(path))
            TryLoad(path);
    }

    Control BuildModernShell()
    {
        var root = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(BuildHeader());

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("4,12,1.3*") };
        Grid.SetRow(body, 1);
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var workspaceHost = new ContentControl { Tag = "workspace-host" };
        left.Children.Add(workspaceHost);
        var chainNote = new TextBlock
        {
            Text = UiText.T("Cadena de señal · 11 bloques. Selecciona un bloque para editar sus parámetros."),
            Foreground = Muted,
            Margin = new Thickness(8, 8, 8, 0)
        };
        Grid.SetRow(chainNote, 1);
        left.Children.Add(chainNote);
        body.Children.Add(left);
        var sidebar = BuildLibrarySidebar();
        Grid.SetColumn(sidebar, 2);
        body.Children.Add(sidebar);
        root.Children.Add(body);

        status.Margin = new Thickness(4, 10, 4, 0);
        Grid.SetRow(status, 2);
        root.Children.Add(status);
        return root;
    }

    Control BuildHeader()
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var brand = new StackPanel { Spacing = 2 };
        brand.Children.Add(title);
        brand.Children.Add(subtitle);
        header.Children.Add(brand);
        sceneToolbar.HorizontalAlignment = HorizontalAlignment.Center;
        sceneToolbar.Execute = ExecuteToolbarSceneAsync;
        sceneToolbar.Failed = error => status.Text = error.Message;
        Grid.SetColumn(sceneToolbar, 1);
        header.Children.Add(sceneToolbar);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(ActionButton(UiText.T("Importar"), () => _ = ImportAsync()));
        actions.Children.Add(ActionButton(UiText.T("Guardar"), () => _ = SaveAsync(SaveMode.Save)));
        actions.Children.Add(ActionButton(UiText.T("Guardar como"), () => _ = SaveAsync(SaveMode.SaveAs)));
        actions.Children.Add(ActionButton(UiText.T("Exportar"), () => _ = SaveAsync(SaveMode.Export)));
        actions.Children.Add(ActionButton(UiText.T("Conectar"), () => _ = ToggleLiveAsync()));
        actions.Children.Add(ActionButton(UiText.T("Deshacer"), () => UndoLastChange()));
        actions.Children.Add(ActionButton(UiText.T("Rehacer"), () => RedoLastChange()));
        Grid.SetColumn(actions, 2);
        header.Children.Add(actions);
        return new Border { Padding = new Thickness(14), Background = PanelBrush, CornerRadius = new CornerRadius(9), Child = header, Margin = new Thickness(0, 0, 0, 12) };
    }

    Control BuildLibrarySidebar()
    {
        var panel = new DockPanel { Background = PanelBrush, LastChildFill = true };
        var top = new StackPanel { Margin = new Thickness(12), Spacing = 7 };
        top.Children.Add(new TextBlock { Text = UiText.T("PRESETS"), FontSize = 15, FontWeight = FontWeight.SemiBold });
        top.Children.Add(new TextBlock { Text = UiText.T("Biblioteca local"), Foreground = Muted, FontSize = 11 });
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);
        library.Margin = new Thickness(8);
        library.Background = PanelBrush;
        library.Foreground = TextBrush;
        library.SelectionChanged += (_, _) =>
        {
            if (!rendering && library.SelectedItem is LibraryEntry entry && entry != current)
            {
                current = entry;
                RenderDocument();
            }
        };
        panel.Children.Add(library);
        return new Border { Background = PanelBrush, CornerRadius = new CornerRadius(9), Child = panel };
    }

    Button ActionButton(string label, Action action)
    {
        var button = new Button { Content = label, Background = Brush.Parse("#263442"), Foreground = TextBrush, Padding = new Thickness(11, 8), BorderBrush = Brush.Parse("#3A4858") };
        button.Click += (_, _) => action();
        return button;
    }

    void RenderEmpty()
    {
        title.Text = UiText.T("Un espacio para tu sonido");
        subtitle.Text = UiText.T("Abre un preset para explorar bloques, parámetros y asignaciones.");
    }

    void RenderDocument()
    {
        if (current is null || Content is not Grid root)
            return;
        rendering = true;
        try
        {
            var document = current.Document;
            var catalog = Catalog;
            selectedModule = document.Chain.Contains(selectedModule) ? selectedModule : document.Chain[0];
            if (catalog.Find(selectedModule, document.GetEffect(selectedModule).Code)?.Parameters.Count == 0)
                selectedModule = document.Chain.FirstOrDefault(module => catalog.Find(module, document.GetEffect(module).Code)?.Parameters.Count > 0);
            title.Text = document.Name + (current.Dirty ? "  •" : string.Empty);
            subtitle.Text = $"{(current == liveEntry && live is not null ? "EN VIVO" : "LOCAL")} · {document.Index / 4 + 1:00}-{(char)('A' + document.Index % 4)} · {document.Tempo} BPM";
            library.ItemsSource = entries;
            library.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LibraryEntry.DisplayLabel));
            library.SelectedItem = current;
            workspace = new EditorWorkspace(document, catalog, selectedModule, SelectModule, SetParameter, ResetParameter, SetBypass, MoveBlock);
            var body = (Grid)root.Children[1];
            var left = (Grid)body.Children[0];
            ((ContentControl)left.Children[0]).Content = workspace;
        }
        finally
        {
            rendering = false;
        }
    }

    void SelectModule(byte module) { selectedModule = module; RenderDocument(); }

    void SetParameter(byte module, int slot, float value)
    {
        if (rendering || current is null)
            return;
        var source = current == liveEntry && liveEdits.Desired is not null ? liveEdits.Desired : current.Document;
        if (BitConverter.SingleToInt32Bits(source.GetEffect(module).Parameters[slot]) != BitConverter.SingleToInt32Bits(value))
            Edit(document => document.SetParameter(module, slot, value, Catalog));
    }

    void ResetParameter(byte module, int slot)
    {
        if (current is null)
            return;
        var parameter = Catalog.Find(module, current.Document.GetEffect(module).Code)?.Parameters.FirstOrDefault(item => item.Slot == slot);
        if (parameter is not null)
            Edit(document => document.SetParameter(module, slot, Catalog.DefaultValue(parameter.Default), Catalog));
    }

    void SetBypass(byte module, bool enabled) => Edit(document =>
    {
        var effect = document.GetEffect(module);
        document.SetEffect(module, enabled, effect.Parameters);
    });

    void MoveBlock(byte module, int target)
    {
        if (current is null)
            return;
        var order = current.Document.Chain.ToList();
        var from = order.IndexOf(module);
        if (from < 0 || target < 0 || target >= order.Count || from == target)
            return;
        order.RemoveAt(from);
        order.Insert(target, module);
        Edit(document => document.SetChain(order.ToArray()));
    }

    void Edit(Action<PresetDocument> action)
    {
        if (current is null)
            return;
        var before = (current == liveEntry && liveEdits.Desired is not null ? liveEdits.Desired : current.Document).ToBytes();
        var candidate = new PresetDocument(before);
        action(candidate);
        if (candidate.ToBytes().SequenceEqual(before))
            return;
        if (current == liveEntry && live is not null)
        {
            QueueLive(candidate);
            return;
        }
        current.Undo.Push(before);
        current.Redo.Clear();
        current.Document = candidate;
        status.Text = UiText.T("Cambio aplicado a la copia local. Puedes deshacerlo o exportar otro archivo.");
        RenderDocument();
    }

    async Task TryAutoConnectAsync()
    {
        if (live is not null || DateTime.UtcNow < nextConnect)
            return;
        nextConnect = DateTime.UtcNow.AddSeconds(3);
        if (ReadOnlyMidi.IsDeviceAvailable())
            await ToggleLiveAsync(automatic: true);
        else
            SetDisconnected();
    }

    async Task ToggleLiveAsync(bool automatic = false)
    {
        if (liveBusy)
            return;
        if (live is not null)
        {
            if (!automatic)
                autoReconnect = false;
            live = null;
            liveEntry = null;
            liveEdits.Clear();
            SetDisconnected();
            RenderDocument();
            return;
        }
        liveBusy = true;
        status.Text = UiText.T("Conectando y leyendo el preset activo…");
        try
        {
            var connected = await LiveEditing.ConnectAsync();
            live = connected;
            if (!automatic)
                autoReconnect = true;
            OpenSnapshot(connected.Baseline);
            // ConnectAsync performs the MX42 capability probe and records EightScenes in DeviceSession.
            status.Text = CatalogRuntime.Current.IsMx42
                ? "MX42 conectado · edición en vivo y escenas detectadas."
                : UiText.T("EN VIVO · Parámetros, bypass y cadena se envían con lectura de verificación.");
            await RefreshSceneToolbarAsync(force: true);
        }
        catch (Exception error)
        {
            live = null;
            liveEntry = null;
            SetDisconnected(error.Message);
            if (!automatic)
                await UiDialogs.ShowAsync(this, error.Message, UiText.T("Conexión GP-200"));
        }
        finally
        {
            liveBusy = false;
        }
    }

    void OpenSnapshot(PresetDocument document)
    {
        var entry = entries.FirstOrDefault(item => item.DeviceSlot == document.Index);
        if (entry is null)
        {
            var bytes = document.ToBytes();
            entry = new LibraryEntry
            {
                Path = $"GP-200 · {BankService.Position(document.Index)}",
                Original = bytes,
                Document = document,
                EditingBaseline = bytes,
                DeviceSnapshot = true,
                DeviceSlot = document.Index
            };
            entries.Add(entry);
        }
        else
        {
            entry.Document = document;
            entry.EditingBaseline = document.ToBytes();
        }
        current = liveEntry = entry;
        current.Undo.Clear();
        current.Redo.Clear();
        RenderDocument();
    }

    void QueueLive(PresetDocument candidate)
    {
        if (live is null || liveEntry is null)
            return;
        liveEdits.Validate(live, candidate);
        devicePollSchedule.Activity(DateTime.UtcNow);
        liveEdits.Queue(candidate);
        if (!liveEdits.Running)
            _ = PumpLiveAsync(live, liveEntry);
    }

    async Task PumpLiveAsync(LiveEditing session, LibraryEntry entry)
    {
        if (liveBusy)
            return;
        liveBusy = true;
        try
        {
            await liveEdits.RunAsync(session, entry,
                () => status.Text = UiText.T("Enviando edición en tiempo real…"),
                () => status.Text = UiText.T("GP-200 · Edición confirmada por lectura. Pendiente de guardar."));
            if (live == session && current == entry)
                RenderDocument();
        }
        catch (Exception error)
        {
            if (live == session)
            {
                live = null;
                liveEntry = null;
                SetDisconnected(error.Message);
            }
        }
        finally
        {
            liveBusy = false;
        }
    }

    async Task CommitLiveAsync(LibraryEntry entry, PresetDocument candidate, bool redo)
    {
        if (live is null || liveBusy)
            return;
        var session = live;
        liveBusy = true;
        try
        {
            await liveEdits.CommitAsync(session, entry, candidate, redo);
            if (live == session && current == entry)
                RenderDocument();
        }
        catch (Exception error)
        {
            if (live == session)
            {
                live = null;
                liveEntry = null;
                SetDisconnected(error.Message);
            }
        }
        finally { liveBusy = false; }
    }

    // Off when the window was created without auto-connect or the user disconnected; a manual Connect turns it back on.
    bool autoReconnect;
    internal bool AutoReconnectEnabled => autoReconnect;

    async Task RefreshDeviceAsync()
    {
        if (live is null)
        {
            if (autoReconnect)
                await TryAutoConnectAsync();
            return;
        }
        await RefreshSceneToolbarAsync();
        if (polling || liveBusy || !devicePollSchedule.Due(DateTime.UtcNow) || liveEntry is null)
            return;
        polling = true;
        var session = live;
        try
        {
            var actual = await session.ReadCurrentAsync();
            if (live != session || liveEntry is null)
                return;
            var changed = !PresetComparison.EquivalentFunctional(actual, liveEntry.Document, Catalog);
            if (changed)
            {
                liveEntry.Document = actual;
                session.AcceptSnapshot(actual);
                if (current == liveEntry)
                    RenderDocument();
                status.Text = UiText.T("GP-200 · Estado actualizado desde la pedalera.");
            }
            devicePollSchedule.Complete(DateTime.UtcNow, changed);
        }
        catch (Exception error)
        {
            if (live == session)
            {
                live = null;
                liveEntry = null;
                SetDisconnected(error.Message);
            }
        }
        finally { polling = false; }
    }

    async Task RefreshSceneToolbarAsync(bool force = false)
    {
        var session = live;
        var entry = liveEntry;
        sceneToolbar.Session(Catalog.IsMx42, session is not null && entry is not null, entry?.DeviceSlot);
        sceneToolbar.Pause(liveBusy || liveEdits.Running || polling || current != entry);
        if (session is null || entry?.DeviceSlot is not int slot || !Catalog.IsMx42 || (!force && DateTime.UtcNow < nextSceneStatus))
            return;
        try
        {
            var result = await SceneMailbox.Command(slot, session.Baseline.GetEffect(10).Code, 0, null);
            if (live == session && liveEntry == entry)
                sceneToolbar.Confirm(result);
        }
        catch
        {
            sceneToolbar.Confirm(null);
        }
        finally { nextSceneStatus = DateTime.UtcNow.AddSeconds(2); }
    }

    async Task<int> ExecuteToolbarSceneAsync(int command)
    {
        if (live is null || liveEntry is null || current != liveEntry || liveBusy || liveEdits.Running)
            throw new InvalidOperationException(UiText.T("Conecta la edición en vivo del preset activo."));
        var session = live;
        var entry = liveEntry;
        liveBusy = true;
        try
        {
            var evidence = Path.Combine(AppPaths.Evidence, $"scene-toolbar-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.json");
            var (actual, returnedToBase) = await SceneMailbox.ToolbarCommand(session.Baseline, command, evidence);
            var after = await session.ReadCurrentAsync();
            if (after.Index != entry.DeviceSlot)
                throw new IOException("Active preset changed during Scene command.");
            session.AcceptSnapshot(after);
            entry.Document = after;
            if (SceneMailbox.IsCapture(command))
                entry.MarkSceneCaptured();
            RenderDocument();
            status.Text = returnedToBase ? "BASE" : SceneMailbox.IsCapture(command)
                ? UiText.T($"Escena {(char)('A' + SceneMailbox.Index(command))} capturada. Guardar conserva las escenas.")
                : $"Scene {(char)('A' + SceneMailbox.Index(command))}";
            return actual;
        }
        finally { liveBusy = false; }
    }

    async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiText.T("Importar preset"),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("GP-200 preset") { Patterns = ["*.prst"] }]
        });
        foreach (var file in files)
        {
            var path = file.TryGetLocalPath();
            if (path is not null)
                TryLoad(path);
            else
                await using (var stream = await file.OpenReadAsync())
                    AddImportedBytes(await ReadAllBytesAsync(stream), file.Name);
        }
        RenderDocument();
    }

    internal enum SaveMode { Save, SaveAs, Export }

    async Task SaveAsync(SaveMode mode)
    {
        if (current is null)
            return;
        if (mode == SaveMode.Save && current.Path.EndsWith(".prst", StringComparison.OrdinalIgnoreCase) && File.Exists(current.Path))
        {
            await File.WriteAllBytesAsync(current.Path, current.Document.ToBytes());
            current.Original = current.Document.ToBytes();
            status.Text = UiText.T("Preset guardado.");
            RenderDocument();
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = mode == SaveMode.Export ? UiText.T("Exportar preset") : UiText.T("Guardar preset como"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(current.Path) + "-replica.prst",
            DefaultExtension = "prst",
            FileTypeChoices = [new FilePickerFileType("GP-200 preset") { Patterns = ["*.prst"] }]
        });
        if (file is null)
            return;
        await using (var stream = await file.OpenWriteAsync())
            await stream.WriteAsync(current.Document.ToBytes());
        if (mode == SaveMode.Export || file.TryGetLocalPath() is not { } local)
        {
            status.Text = UiText.T("Copia exportada: ") + file.Name;
            return;
        }
        AdoptSavedPath(local);
        status.Text = UiText.T("Preset guardado como: ") + file.Name;
        RenderDocument();
    }

    // Save As makes the new file the current entry, so a later Save writes there and not to the old source.
    internal void AdoptSavedPath(string path)
    {
        if (current is null)
            return;
        var bytes = current.Document.ToBytes();
        var adopted = new LibraryEntry { Path = Path.GetFullPath(path), Original = bytes, Document = new PresetDocument(bytes), PresetCatalog = current.PresetCatalog };
        int index = entries.IndexOf(current);
        if (index >= 0)
            entries[index] = adopted;
        else
            entries.Add(adopted);
        current = adopted;
    }

    internal string? CurrentPath => current?.Path;
    internal Task SaveCurrentForTestAsync() => SaveAsync(SaveMode.Save);

    internal byte[] ExportCurrentBytes() => current?.Document.ToBytes() ?? throw new InvalidOperationException("No document is open.");
    internal void RequestDragReorderForTest(byte module, int target) => workspace?.RequestMove(module, target);

    internal void AddImportedBytes(byte[] bytes, string name = "imported.prst")
    {
        var document = new PresetDocument(bytes);
        var path = Path.GetFullPath(name);
        entries.Add(new LibraryEntry { Path = path, Original = bytes, Document = document, PresetCatalog = Catalog.LocalInputCatalog(document) });
        current = entries[^1];
    }

    static async Task<byte[]> ReadAllBytesAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    internal Task ShowUnavailableWindowAsync(string windowName) => MacUnavailableDialog.ShowAsync(this, windowName);

    void SetDisconnected(string? error = null)
    {
        Title = "GP200 Replica · Editor local";
        status.Text = error is null
            ? UiText.T("Sin dispositivo conectado. Conecta una GP-200 para edición en vivo.")
            : UiText.T("Sin dispositivo conectado. ") + error;
    }
}
