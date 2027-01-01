using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>
/// EXP assignments (odd/tasks/live-studio-ideas.md T5, S6): "Expresión (EXP)…" in the menu of the preset header (right-click on the preset name) and on
/// Cmd+Shift+E opens <see cref="ExpressionWindow"/> for the open preset. "Aplicar" goes through <c>Edit</c>, the path every hand edit takes: a live
/// preset is queued for the pedal (the upstream <c>LiveEditing</c> sends the EXP destination and end-point frames), a local or offline one gets an undo
/// step and the unsaved-changes mark, and the normal Guardar / Guardar como / Exportar flow stores it. Nothing here talks to the pedal by itself.
/// </summary>
public sealed partial class EditorWindow
{
    const string ExpressionLabel = "Expresión (EXP)…";
    // Drawn in a 16 box like the header's icons: a rocker pedal.
    const string ExpressionIcon = "M4 13.5l1.6-9h4.8l1.6 9zM6.2 10.5h3.6";

    ExpressionWindow? expressionWindow;

    /// <summary>The open dialog, if any (tests read and drive its rows).</summary>
    internal ExpressionWindow? ExpressionWindowForTest => expressionWindow;
    /// <summary>The menu of the preset header opened last (tests open its rows).</summary>
    internal HeaderMenu? PresetMenuForTest { get; private set; }
    internal void OpenExpressionForTest() => OpenExpression();

    /// <summary>Where an edit of the open preset goes: the pedal (its live preset), or the local document only.</summary>
    ExpressionMode ExpressionModeNow => live is null ? ExpressionMode.Offline : current is not null && current == liveEntry ? ExpressionMode.Live : ExpressionMode.Local;

    void OpenExpression()
    {
        if (EditSource() is not { } document || current is null)
        {
            status.Text = MacText.T("Abre un preset para editar su expresión (EXP).");
            return;
        }
        expressionWindow?.Close();
        var mode = ExpressionModeNow;
        var window = new ExpressionWindow(document, Catalog, Edit, mode, document.Name, outcome => OnExpressionApplied(outcome, mode));
        expressionWindow = window;
        window.Closed += (_, _) => { if (ReferenceEquals(expressionWindow, window)) expressionWindow = null; };
        _ = window.ShowDialog(this);
    }

    /// <summary>The change is already through <c>Edit</c> (history, unsaved mark, live queue): this says what happened and what is left to do.</summary>
    void OnExpressionApplied(ExpressionOutcome outcome, ExpressionMode mode) =>
        status.Text = outcome.Message + " " + (mode == ExpressionMode.Live
            ? MacText.T("Se envía a la GP-200: pulsa Guardar para conservarlo en su memoria.")
            : MacText.T("Cambio aplicado a la copia local: puedes deshacerlo; guarda o exporta para conservarlo."));

    /// <summary>Right-click on the preset name in the header.</summary>
    void AttachPresetMenu(Panel names) => names.ContextRequested += (_, e) =>
    {
        e.Handled = true;
        ShowPresetMenu(names);
    };

    void ShowPresetMenu(Panel anchor)
    {
        PresetMenuForTest?.Close();
        var items = new List<HeaderMenuItem> { new(MacText.T(ExpressionLabel), ExpressionIcon, OpenExpression, "⌘⇧E") };
        var menu = new HeaderMenu(anchor, items, MacText.T("Opciones del preset"), PlacementMode.BottomEdgeAlignedLeft, verticalOffset: 4);
        anchor.Children.Add(menu.Popup);
        menu.Popup.Closed += (_, _) => Dispatcher.UIThread.Post(() => anchor.Children.Remove(menu.Popup));
        PresetMenuForTest = menu;
        menu.Open();
    }

    /// <summary>Cmd+Shift+E (Ctrl on other systems) while the editor is shown.</summary>
    void OnExpressionKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || activeArea is not null || e.Source is TextBox) return;
        var modifiers = e.KeyModifiers;
        bool command = modifiers.HasFlag(KeyModifiers.Meta) || modifiers.HasFlag(KeyModifiers.Control);
        if (!command || !modifiers.HasFlag(KeyModifiers.Shift) || modifiers.HasFlag(KeyModifiers.Alt) || e.Key != Key.E) return;
        OpenExpression();
        e.Handled = true;
    }
}
