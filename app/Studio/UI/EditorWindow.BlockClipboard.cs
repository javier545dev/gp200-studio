using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>
/// Block copy / paste (odd/tasks/live-studio-ideas.md T4, S5): "Copiar bloque" / "Pegar bloque" in the block's right-click menu (the custom
/// <see cref="HeaderMenu"/>) and on Cmd+Shift+C / Cmd+Shift+V for the selected block. The paste goes through <c>Edit</c>, the path every hand edit
/// of the model or a parameter takes: a live edit is queued for the pedal, a local preset gets an undo step and the unsaved-changes mark, and the
/// normal save / write flow stores it. Nothing here talks to the pedal.
/// </summary>
public sealed partial class EditorWindow
{
    const string CopyBlockLabel = "Copiar bloque", PasteBlockLabel = "Pegar bloque";
    // Drawn in a 16 box like the header's icons.
    const string CopyIcon = "M5.5 5.5h7.5v8H5.5zM3 10.5V2.5h7";
    const string PasteIcon = "M4 3.5h8v10H4zM6.5 2h3v3h-3zM6 8.5h4M6 11h4";

    readonly BlockClipboard blockClipboard = new();
    readonly ConditionalWeakTable<ChainBlock, object> blockMenuTiles = new();

    /// <summary>The menu of the block right-clicked last (tests open its rows).</summary>
    internal HeaderMenu? BlockMenuForTest { get; private set; }
    internal BlockClipboard BlockClipboardForTest => blockClipboard;
    internal bool CurrentDirtyForTest => current?.Dirty == true;
    /// <summary>Tests: a hand edit through the editor's own edit path.</summary>
    internal void EditForTest(Action<PresetDocument> action) => Guard(() => Edit(action));
    /// <summary>Tests: whether the open preset counts as having scenes (null = ask the window).</summary>
    internal bool? HasScenesForTest { get; set; }
    internal void CopyBlockForTest() => CopyBlock(selectedModule);
    internal void PasteBlockForTest() => PasteBlock(selectedModule);

    /// <summary>The preset as the next edit will see it (the queued live edit when there is one), the same source <c>Edit</c> starts from.</summary>
    PresetDocument? EditSource() => current is null ? null : current == liveEntry && liveEdits.Desired is not null ? liveEdits.Desired : current.Document;

    void CopyBlock(byte module)
    {
        if (EditSource() is not { } document)
        {
            status.Text = MacText.T("Abre un preset para copiar o pegar un bloque.");
            return;
        }
        if (!document.Chain.Contains(module))
        {
            status.Text = MacText.T("Selecciona un bloque de la cadena para copiar o pegar.");
            return;
        }
        status.Text = blockClipboard.Copy(document.GetEffect(module), Catalog).Message;
    }

    void PasteBlock(byte module)
    {
        if (EditSource() is not { } document)
        {
            status.Text = MacText.T("Abre un preset para copiar o pegar un bloque.");
            return;
        }
        if (!document.Chain.Contains(module))
        {
            status.Text = MacText.T("Selecciona un bloque de la cadena para copiar o pegar.");
            return;
        }
        BlockResult? result = null;
        // Same rules as the effect picker: a model the firmware marks unverified is not offered, so it is not pasted either.
        Func<AlgorithmInfo, bool> locked = model => Firmware.Mark(model) == PickerMark.Unverified;
        Guard(() => result = blockClipboard.Paste(document.GetEffect(module), Catalog, locked, Edit));
        if (result is not { } outcome) return; // the edit threw: Guard already reported it and nothing changed
        string message = outcome.Message;
        // The scene bank is not touched here: whatever the app does with a block's scene values when its model changes by hand happens now too.
        if (outcome.Done && PresetHasScenes()) message += " " + MacText.T("Este preset tiene escenas: los valores de escena del bloque siguen el mismo comportamiento que al cambiar el modelo a mano.");
        status.Text = message;
    }

    bool PresetHasScenes()
    {
        if (HasScenesForTest is { } forced) return forced;
        if (current is null) return false;
        if (ScenesFor(current)?.Scenes.Any() == true || LocalSceneCount(current) > 0) return true;
        return current.DeviceSlot is int slot && ((ILibraryHost)this).SceneCounts.GetValueOrDefault(slot) > 0;
    }

    /// <summary>Cmd+Shift+C / Cmd+Shift+V (Ctrl on other systems) while the editor is shown and a block is selected.</summary>
    void OnBlockClipboardKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || activeArea is not null || e.Source is TextBox) return;
        var modifiers = e.KeyModifiers;
        bool command = modifiers.HasFlag(KeyModifiers.Meta) || modifiers.HasFlag(KeyModifiers.Control);
        if (!command || !modifiers.HasFlag(KeyModifiers.Shift) || modifiers.HasFlag(KeyModifiers.Alt)) return;
        if (e.Key == Key.C) CopyBlock(selectedModule);
        else if (e.Key == Key.V) PasteBlock(selectedModule);
        else return;
        e.Handled = true;
    }

    /// <summary>Right-click on a block of the chain (called for each rebuilt flow): the menu acts on that block, whatever is selected.</summary>
    void AttachBlockMenus(SignalFlowView flow)
    {
        foreach (var tile in flow.Tiles)
        {
            if (!blockMenuTiles.TryAdd(tile, tile)) continue;
            byte module = tile.Module;
            tile.ContextRequested += (_, e) =>
            {
                e.Handled = true;
                ShowBlockMenu(module, tile);
            };
        }
    }

    void ShowBlockMenu(byte module, Control anchor)
    {
        if (workspace is not { } host) return;
        BlockMenuForTest?.Close();
        var items = new List<HeaderMenuItem>
        {
            new(MacText.T(CopyBlockLabel), CopyIcon, () => CopyBlock(module), "⌘⇧C"),
            new(MacText.T(PasteBlockLabel), PasteIcon, () => PasteBlock(module), "⌘⇧V"),
        };
        var menu = new HeaderMenu(anchor, items, MacText.T("Opciones del bloque"), PlacementMode.Bottom, verticalOffset: 4);
        host.Children.Add(menu.Popup);
        menu.Popup.Closed += (_, _) => Dispatcher.UIThread.Post(() => host.Children.Remove(menu.Popup));
        BlockMenuForTest = menu;
        menu.Open();
    }
}
