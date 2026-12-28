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
    bool sceneStatusPolling;
    DateTime nextConnect;
    DateTime nextSceneStatus;
    DateTime lastSceneCommand;
    internal string? SavePathForTest { get; set; }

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

        HookLanguageButton();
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
    internal Control? ParameterControlForTest(int slot) => workspace?.ParameterControlForTest(slot);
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

    void TryLoad(string path, bool reportFailure = false)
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
            if (reportFailure)
                ReportError(error, MacText.T("Importar preset"));
            else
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

        // Upstream ModernWorkspace.cs:51: 4* | 12 px | 1.3* (the "*" was lost in the first translation).
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("4*,12,1.3*") };
        Grid.SetRow(body, 1);
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var workspaceHost = new ContentControl { Tag = "workspace-host" };
        left.Children.Add(workspaceHost);
        var chainNote = new TextBlock
        {
            Text = MacText.T("Cadena de señal · 11 bloques. Selecciona un bloque para editar sus parámetros."),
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
        sceneToolbar.Failed = error => ReportError(error, MacText.T("Escenas"));
        Grid.SetColumn(sceneToolbar, 1);
        header.Children.Add(sceneToolbar);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(ActionButton(MacText.T("Importar"), () => _ = GuardAsync(ImportAsync, MacText.T("Importar"))));
        actions.Children.Add(ActionButton(UiText.T("Guardar"), () => _ = GuardAsync(() => SaveAsync(SaveMode.Save), UiText.T("Guardar"))));
        actions.Children.Add(ActionButton(UiText.T("Guardar como"), () => _ = GuardAsync(() => SaveAsync(SaveMode.SaveAs), UiText.T("Guardar"))));
        actions.Children.Add(ActionButton(MacText.T("Exportar"), () => _ = GuardAsync(() => SaveAsync(SaveMode.Export), MacText.T("Exportar"))));
        LanguageButton.Content = UiText.Language == "en" ? "ES" : "EN";
        ToolTip.SetTip(LanguageButton, MacText.T("Idioma: cambiar a inglés"));
        (LanguageButton.Parent as Panel)?.Children.Remove(LanguageButton); // reused across shell rebuilds
        actions.Children.Add(LanguageButton);
        actions.Children.Add(ActionButton(MacText.T("Preset con IA"), () => new AiDraftWindow(openInEditor: (bytes, name) => { AddImportedBytes(bytes, name); RenderDocument(); }).Show(this)));
        actions.Children.Add(ActionButton(MacText.T("Conectar"), () => _ = GuardAsync(() => ToggleLiveAsync(), UiText.T("Conexión GP-200"))));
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
        top.Children.Add(new TextBlock { Text = MacText.T("PRESETS"), FontSize = 15, FontWeight = FontWeight.SemiBold });
        top.Children.Add(new TextBlock { Text = MacText.T("Biblioteca local"), Foreground = Muted, FontSize = 11 });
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
        button.Click += (_, _) => Guard(action);
        return button;
    }

    void Guard(Action action)
    {
        try { action(); }
        catch (Exception error) { ReportError(error, MacText.T("GP200 Replica")); }
    }

    async Task GuardAsync(Func<Task> action, string caption)
    {
        try { await action(); }
        catch (Exception error) { ReportError(error, caption); }
    }

    internal void InvokeGuardForTest(Action action) => Guard(action);

    internal void ReportError(Exception error, string caption)
    {
        status.Text = error.Message;
        if (IsVisible)
            _ = UiDialogs.ShowAsync(this, error.Message, caption);
    }

    void RenderEmpty()
    {
        title.Text = UiText.T("Un espacio para tu sonido");
        subtitle.Text = MacText.T("Abre un preset para explorar bloques, parámetros y asignaciones.");
    }

    /// <summary>ES/EN switch: saves the choice and rebuilds the shell in the new language.</summary>
    internal readonly Button LanguageButton = new() { MinWidth = 40 };
    bool languageHooked;

    void SwitchLanguage(bool persist)
    {
        MacText.SetLanguage(UiText.Language == "en" ? "es" : "en", persist);
        var keepStatus = status.Text;
        // The shell reuses controls kept in fields (status, library, toolbar...): take the old tree apart first.
        Dismantle(Content as Control);
        Content = BuildModernShell();
        if (current is not null) RenderDocument(); else RenderEmpty();
        if (live is null) SetDisconnected();
        else status.Text = keepStatus;
    }

    static void Dismantle(Control? control)
    {
        switch (control)
        {
            case Panel panel:
                var children = panel.Children.ToList();
                panel.Children.Clear();
                foreach (var child in children) Dismantle(child);
                break;
            case Decorator decorator:
                var inner = decorator.Child;
                decorator.Child = null;
                Dismantle(inner);
                break;
            case ContentControl host:
                var content = host.Content as Control;
                host.Content = null;
                Dismantle(content);
                break;
        }
    }

    internal void SwitchLanguageForTest() => SwitchLanguage(persist: false);

    void HookLanguageButton()
    {
        if (languageHooked) return;
        languageHooked = true;
        LanguageButton.Click += (_, _) => SwitchLanguage(persist: true);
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
            // Upstream EditorWindow.cs:251 refreshes each label before binding; DisplayLabel is empty until then.
            foreach (var entry in entries) entry.RefreshDisplayLabel();
            library.ItemsSource = entries;
            library.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LibraryEntry.DisplayLabel));
            library.SelectedItem = current;
            workspace = new EditorWorkspace(document, catalog, selectedModule,
                module => Guard(() => SelectModule(module)),
                (module, slot, value) => Guard(() => SetParameter(module, slot, value)),
                (module, slot) => Guard(() => ResetParameter(module, slot)),
                (module, enabled) => Guard(() => SetBypass(module, enabled)),
                (module, target) => Guard(() => MoveBlock(module, target)));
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
            Edit(document =>
            {
                var active = document.GetEffect(module);
                var value = !parameter.Power && parameter.Bind is >= 0 and < 15 && active.Parameters[parameter.Bind] > 0
                    ? 4 : Catalog.DefaultValue(parameter.Default);
                document.SetParameter(module, slot, value, Catalog);
            });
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
        if (AppPreferences.ProfileSelectionRequired || live is not null || DateTime.UtcNow < nextConnect)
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
        if (AppPreferences.ProfileSelectionRequired)
        {
            var error = new InvalidOperationException(AppPreferences.LoadWarning ?? "Select device profile before connecting.");
            status.Text = error.Message;
            if (!automatic)
                ReportError(error, MacText.T("Perfil de dispositivo"));
            return;
        }
        if (live is not null)
        {
            if (!automatic)
                autoReconnect = false;
            DeviceSession.Current.Reset();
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
                : MacText.T("EN VIVO · Parámetros, bypass y cadena se envían con lectura de verificación.");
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
            PumpQueuedLive();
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

    void PumpQueuedLive()
    {
        if (!liveBusy && live is { } session && liveEntry is { } entry && liveEdits.Pending is not null && !liveEdits.Running)
            _ = PumpLiveAsync(session, entry);
    }

    async Task PumpLiveAsync(LiveEditing session, LibraryEntry entry)
    {
        if (liveBusy || liveEdits.Running)
            return;
        liveBusy = true;
        try
        {
            await liveEdits.RunAsync(session, entry,
                () => status.Text = UiText.T("Enviando edición en tiempo real…"),
                () => status.Text = MacText.T("GP-200 · Edición confirmada por lectura. Pendiente de guardar."));
            if (live == session && current == entry)
                RenderDocument();
        }
        catch (Exception error)
        {
            HandleLiveFailure(session, error, UiText.T("Edición en vivo"));
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    void HandleLiveFailure(LiveEditing session, Exception error, string caption)
    {
        // A policy rejection means nothing was sent; keep the verified session connected.
        if (error is NotSupportedException)
        {
            ReportError(error, caption);
            return;
        }
        if (live == session)
        {
            live = null;
            liveEntry = null;
            SetDisconnected(error.Message);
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
            HandleLiveFailure(session, error, UiText.T("Edición en vivo"));
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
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
        var entry = liveEntry;
        try
        {
            var actual = await session.ReadCurrentAsync();
            // The read may have yielded to a queued edit; do not apply stale data over it.
            if (live != session || liveEntry != entry || liveBusy || liveEdits.Running || liveEdits.Pending is not null)
                return;
            var changed = actual.Index != entry.DeviceSlot || !PresetComparison.EquivalentFunctional(actual, entry.Document, Catalog);
            if (changed)
            {
                session.AcceptSnapshot(actual);
                if (actual.Index != entry.DeviceSlot)
                {
                    if (entry.Dirty)
                    {
                        var backup = Path.Combine(AppPaths.Backups, "departed-working");
                        Directory.CreateDirectory(backup);
                        await File.WriteAllBytesAsync(Path.Combine(backup, $"{BankService.Position(entry.Document.Index)}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.prst"), entry.WorkingCopy().ToBytes());
                    }
                    entry.DiscardSceneChanges();
                    entry.Document = new PresetDocument(entry.Original);
                    entry.EditingBaseline = null;
                    entry.Undo.Clear();
                    entry.Redo.Clear();
                    OpenSnapshot(actual);
                }
                else
                {
                    entry.Document = actual;
                    if (current == entry)
                        RenderDocument();
                }
                status.Text = UiText.T("GP-200 · Estado actualizado desde la pedalera.");
            }
            devicePollSchedule.Complete(DateTime.UtcNow, changed);
        }
        catch (Exception error)
        {
            HandleLiveFailure(session, error, MacText.T("Lectura GP-200"));
        }
        finally
        {
            polling = false;
            PumpQueuedLive();
        }
    }

    async Task<int?> PollSceneStatusAsync(Func<Task<int>> read)
    {
        if (sceneStatusPolling)
            return null;
        sceneStatusPolling = true;
        try { return await read(); }
        finally { sceneStatusPolling = false; }
    }

    internal Task<int?> PollSceneStatusForTestAsync(Func<Task<int>> read) => PollSceneStatusAsync(read);

    async Task RefreshSceneToolbarAsync(bool force = false)
    {
        var session = live;
        var entry = liveEntry;
        sceneToolbar.Session(Catalog.IsMx42, session is not null && entry is not null, entry?.DeviceSlot);
        sceneToolbar.Pause(liveBusy || liveEdits.Running || polling || current != entry);
        if (session is null || entry?.DeviceSlot is not int slot || !Catalog.IsMx42 || sceneStatusPolling || (!force && DateTime.UtcNow < nextSceneStatus))
            return;
        try
        {
            var result = await PollSceneStatusAsync(() => SceneMailbox.Command(slot, session.Baseline.GetEffect(10).Code, 0, null));
            if (result.HasValue && live == session && liveEntry == entry && !liveBusy && !liveEdits.Running)
                sceneToolbar.Confirm(result);
        }
        catch { sceneToolbar.Confirm(null); }
        finally { nextSceneStatus = DateTime.UtcNow.AddSeconds(2); }
    }

    async Task<int> ExecuteToolbarSceneAsync(int command)
    {
        Mx42Policy.RequireScenes();
        if (live is null || liveEntry is null || current != liveEntry || liveBusy || liveEdits.Running || liveEdits.Pending is not null)
            throw new InvalidOperationException(UiText.T("Espera a que termine la edición pendiente."));
        liveBusy = true;
        var session = live;
        var entry = liveEntry;
        try
        {
            var pollDeadline = DateTime.UtcNow.AddSeconds(5);
            while (polling || sceneStatusPolling)
            {
                if (DateTime.UtcNow > pollDeadline)
                    throw new TimeoutException(MacText.T("La GP-200 no respondió a tiempo. No se envió el comando de escena."));
                await Task.Delay(15);
            }
            var wait = lastSceneCommand.AddMilliseconds(500) - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait);
            var before = await session.ReadCurrentAsync();
            if (before.Index != entry.DeviceSlot)
                throw new IOException("Active preset changed. No Scene command sent.");
            var evidence = Path.Combine(AppPaths.Evidence, $"scene-toolbar-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}.json");
            lastSceneCommand = DateTime.UtcNow;
            var (actual, returnedToBase) = await SceneMailbox.ToolbarCommand(before, command, evidence);
            var after = await session.ReadCurrentAsync();
            if (after.Index != before.Index)
                throw new IOException("Active preset changed during Scene command. No command was repeated.");
            if ((command >= 3 && !returnedToBase && actual != SceneMailbox.StatusFor(SceneMailbox.Index(command))) ||
                (command == 1 && actual != SceneToolbar.ScenesOff) || (command == 2 && actual == SceneToolbar.ScenesOff))
                throw new IOException("The GP-200 did not confirm the requested Scene operation. No command was repeated.");
            session.AcceptSnapshot(after);
            entry.Document = after;
            if (SceneMailbox.IsCapture(command))
                entry.MarkSceneCaptured();
            liveEdits.Clear();
            RenderDocument();
            status.Text = returnedToBase ? "BASE" : SceneMailbox.IsCapture(command)
                ? UiText.T($"Escena {(char)('A' + SceneMailbox.Index(command))} capturada. Guardar conserva las escenas.")
                : actual == SceneToolbar.ScenesOff ? "Scenes OFF" : "Scenes ON";
            return actual;
        }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    async Task ImportAsync()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = MacText.T("Importar preset"), AllowMultiple = true,
                FileTypeFilter = [new FilePickerFileType("GP-200 preset") { Patterns = ["*.prst"] }]
            });
            foreach (var file in files)
            {
                var path = file.TryGetLocalPath();
                if (path is not null)
                    TryLoad(path, reportFailure: true);
                else
                    await using (var stream = await file.OpenReadAsync())
                        AddImportedBytes(await ReadAllBytesAsync(stream), file.Name);
            }
            RenderDocument();
        }
        catch (Exception error) { ReportError(error, MacText.T("Importar preset")); }
    }

    internal enum SaveMode { Save, SaveAs, Export }

    static bool IsBundledPresetPath(string path)
    {
        var data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data")) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(data, StringComparison.OrdinalIgnoreCase);
    }

    // Only a .prst holds exactly PresetDocument bytes; a .gpscene container must never be overwritten by Save.
    internal static bool CanOverwrite(string path) => path.EndsWith(".prst", StringComparison.OrdinalIgnoreCase) &&
        !IsBundledPresetPath(path) && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) == 0;

    static async Task WriteNewAsync(string path, byte[] bytes)
    {
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true);
        await stream.WriteAsync(bytes);
    }

    async Task SaveAsync(SaveMode mode)
    {
        if (current is null)
            return;
        var bytes = current.Document.ToBytes();
        if (mode == SaveMode.Save && CanOverwrite(current.Path))
        {
            await File.WriteAllBytesAsync(current.Path, bytes);
            current.Original = bytes;
            status.Text = MacText.T("Preset guardado.");
            RenderDocument();
            return;
        }
        // Bundled/read-only files always take the Save As path and are never overwritten.
        if (SavePathForTest is { } testPath)
        {
            await WriteNewAsync(testPath, bytes);
            if (mode != SaveMode.Export)
                AdoptSavedPath(testPath);
            status.Text = MacText.T("Preset guardado como: ") + Path.GetFileName(testPath);
            RenderDocument();
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = mode == SaveMode.Export ? MacText.T("Exportar preset") : MacText.T("Guardar preset como"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(current.Path) + "-replica.prst", DefaultExtension = "prst",
            FileTypeChoices = [new FilePickerFileType("GP-200 preset") { Patterns = ["*.prst"] }]
        });
        if (file is null)
            return;
        if (file.TryGetLocalPath() is { } local)
            await WriteNewAsync(local, bytes);
        else
            await using (var stream = await file.OpenWriteAsync())
                await stream.WriteAsync(bytes);
        if (mode == SaveMode.Export || file.TryGetLocalPath() is not { } saved)
        {
            status.Text = UiText.T("Copia exportada: ") + file.Name;
            return;
        }
        AdoptSavedPath(saved);
        status.Text = MacText.T("Preset guardado como: ") + file.Name;
        RenderDocument();
    }

    // Save As makes the new file the current entry, so a later Save writes there and not to the old source.
    internal void AdoptSavedPath(string path)
    {
        if (current is null)
            return;
        var prior = current;
        var bytes = prior.Document.ToBytes();
        var adopted = new LibraryEntry
        {
            Path = Path.GetFullPath(path), Original = bytes, Document = new PresetDocument(bytes), PresetCatalog = prior.PresetCatalog,
            DeviceSnapshot = prior.DeviceSnapshot, DeviceSlot = prior.DeviceSlot, EditingBaseline = prior.EditingBaseline
        };
        int index = entries.IndexOf(prior);
        if (index >= 0)
            entries[index] = adopted;
        else
            entries.Add(adopted);
        current = adopted;
        if (liveEntry == prior)
            liveEntry = adopted;
    }

    internal string? CurrentPath => current?.Path;
    internal Task SaveCurrentForTestAsync(string? path = null)
    {
        SavePathForTest = path;
        return SaveAsync(SaveMode.Save);
    }
    internal static bool IsBundledPresetPathForTest(string path) => IsBundledPresetPath(path);

    internal byte[] ExportCurrentBytes() => current?.Document.ToBytes() ?? throw new InvalidOperationException("No document is open.");
    internal void RequestDragReorderForTest(byte module, int target) => workspace?.RequestMove(module, target);
    internal void SelectModuleForTest(byte module) => SelectModule(module);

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
            ? MacText.T("Sin dispositivo conectado. Conecta una GP-200 para edición en vivo.")
            : MacText.T("Sin dispositivo conectado. ") + error;
    }
}
