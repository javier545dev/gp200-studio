// Ported from Editor/Source/UI/EditorWindow.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>
/// Avalonia translation of the upstream editor shell. Device operations stay in Gp200.Core;
/// this shell deliberately remains usable with no MIDI endpoint present.
/// </summary>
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
    readonly Stack<byte[]> undo = new();
    readonly Stack<byte[]> redo = new();
    EditorWorkspace? workspace;
    LibraryEntry? current;
    byte selectedModule;
    bool rendering;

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

        // Connecting is intentionally deferred to the Core live-edit seam. Constructing the UI
        // must never probe MIDI or throw when CoreMIDI has no GP-200 endpoint.
        status.Text = autoConnect
            ? UiText.T("Sin dispositivo conectado. Conecta una GP-200 para edición en vivo.")
            : UiText.T("Sin dispositivo conectado.");
    }

    internal int ChainBlockCount => workspace?.ChainBlockCount ?? 0;
    internal SceneToolbar SceneToolbar => sceneToolbar;
    internal PresetDocument? CurrentDocument => current?.Document;
    internal RotaryKnob? FirstKnob => workspace?.FirstKnob;

    internal bool UndoLastChange()
    {
        if (current is null || undo.Count == 0)
            return false;
        redo.Push(current.Document.ToBytes());
        current.Document = new PresetDocument(undo.Pop());
        RenderDocument();
        status.Text = UiText.T("Cambio deshecho.");
        return true;
    }

    internal bool RedoLastChange()
    {
        if (current is null || redo.Count == 0)
            return false;
        undo.Push(current.Document.ToBytes());
        current.Document = new PresetDocument(redo.Pop());
        RenderDocument();
        status.Text = UiText.T("Cambio rehecho.");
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
        if (!File.Exists(path))
            return;
        TryLoad(path);
    }

    Control BuildModernShell()
    {
        var root = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var header = BuildHeader();
        root.Children.Add(header);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("4,12,1.3*") };
        Grid.SetRow(body, 1);
        var left = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var workspaceHost = new ContentControl();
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

        // The document workspace is retained in the root so refreshes replace only its content.
        workspaceHost.Tag = "workspace-host";
        return root;
    }

    Control BuildHeader()
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var brand = new StackPanel { Spacing = 2 };
        brand.Children.Add(title);
        brand.Children.Add(subtitle);
        brand.Children.Add(new TextBlock { Text = "○  GP-200 USB · disconnected", FontSize = 12, Foreground = Muted });
        header.Children.Add(brand);

        sceneToolbar.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(sceneToolbar, 1);
        header.Children.Add(sceneToolbar);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(ActionButton(UiText.T("Deshacer"), () => UndoLastChange()));
        actions.Children.Add(ActionButton(UiText.T("Rehacer"), () => RedoLastChange()));
        actions.Children.Add(ActionButton("Settings", () => _ = ShowUnavailableWindowAsync("SettingsWindow")));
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
        top.Children.Add(new UnavailableWindows(this));
        DockPanel.SetDock(top, Dock.Top);
        panel.Children.Add(top);

        library.Margin = new Thickness(8);
        library.Background = PanelBrush;
        library.Foreground = TextBrush;
        library.SelectionChanged += (_, _) =>
        {
            if (rendering || library.SelectedItem is not LibraryEntry entry || entry == current)
                return;
            current = entry;
            undo.Clear();
            redo.Clear();
            RenderDocument();
        };
        panel.Children.Add(library);
        return new Border { Background = PanelBrush, CornerRadius = new CornerRadius(9), Child = panel };
    }

    Button ActionButton(string label, Action action)
    {
        var button = new Button
        {
            Content = label,
            Background = Brush.Parse("#263442"),
            Foreground = TextBrush,
            Padding = new Thickness(11, 8),
            BorderBrush = Brush.Parse("#3A4858")
        };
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
            var catalog = current.SceneFile?.Catalog ?? current.PresetCatalog ?? CatalogRuntime.Current;
            selectedModule = document.Chain.Contains(selectedModule) ? selectedModule : document.Chain[0];
            if (catalog.Find(selectedModule, document.GetEffect(selectedModule).Code)?.Parameters.Count == 0)
                selectedModule = document.Chain.FirstOrDefault(module => catalog.Find(module, document.GetEffect(module).Code)?.Parameters.Count > 0);
            title.Text = document.Name + (current.Dirty ? "  •" : string.Empty);
            subtitle.Text = $"LOCAL · {document.Index / 4 + 1:00}-{(char)('A' + document.Index % 4)} · {document.Tempo} BPM";
            library.ItemsSource = entries;
            library.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(LibraryEntry.DisplayLabel));
            library.SelectedItem = current;

            workspace = new EditorWorkspace(
                document,
                catalog,
                selectedModule,
                SelectModule,
                SetParameter,
                ResetParameter);
            var body = (Grid)root.Children[1];
            var left = (Grid)body.Children[0];
            ((ContentControl)left.Children[0]).Content = workspace;
        }
        finally
        {
            rendering = false;
        }
    }

    void SelectModule(byte module)
    {
        selectedModule = module;
        RenderDocument();
    }

    void SetParameter(byte module, int slot, float value)
    {
        if (rendering || current is null)
            return;
        var old = current.Document.GetEffect(module).Parameters[slot];
        if (BitConverter.SingleToInt32Bits(old) == BitConverter.SingleToInt32Bits(value))
            return;
        Edit(document => document.SetParameter(module, slot, value, current.PresetCatalog ?? CatalogRuntime.Current));
    }

    void ResetParameter(byte module, int slot)
    {
        if (current is null)
            return;
        var catalog = current.PresetCatalog ?? CatalogRuntime.Current;
        var algorithm = catalog.Find(module, current.Document.GetEffect(module).Code);
        var parameter = algorithm?.Parameters.FirstOrDefault(item => item.Slot == slot);
        if (parameter is not null)
            Edit(document => document.SetParameter(module, slot, Catalog.DefaultValue(parameter.Default), catalog));
    }

    void Edit(Action<PresetDocument> action)
    {
        if (current is null)
            return;
        var before = current.Document.ToBytes();
        var candidate = new PresetDocument(before);
        action(candidate);
        if (candidate.ToBytes().SequenceEqual(before))
            return;
        undo.Push(before);
        redo.Clear();
        current.Document = candidate;
        status.Text = UiText.T("Cambio aplicado a la copia local. Puedes deshacerlo o exportar otro archivo.");
        RenderDocument();
    }

    internal Task ShowUnavailableWindowAsync(string windowName) => MacUnavailableDialog.ShowAsync(this, windowName);
}
