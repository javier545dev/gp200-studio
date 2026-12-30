// Our own (odd/tasks/visual-close.md T5): compact artboard-04 building blocks shared by the Settings, Profile and
// Footswitch areas, plus the guard every pedal write goes through.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal static class AreaControls
{
    // Sizes, colours and radii of buttons, text boxes and combo boxes come from the AreaKit styles of the window.

    internal static TextBlock Note(string text) => AreaKit.Hint(text);

    internal static TextBlock Status(string name) => new()
    {
        Name = name, FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 8),
    };

    /// <summary>A button; its text is centred by the kit styles and its place is decided by the container.</summary>
    internal static Button Action(string name, string text, bool primary = false)
    {
        var button = new Button { Name = name, Content = text };
        return primary ? AreaKit.Primary(button) : button;
    }

    /// <summary>
    /// A setting row (fable-review-areas.md G6): 32 high, label on the left (12.5 tx2), control right-aligned. Rows in one
    /// card are separated by <see cref="Divide"/>.
    /// </summary>
    internal static DockPanel Row(string title, Control control, double labelWidth = 180)
    {
        var row = new DockPanel { Height = 32 };
        var label = new TextBlock { Text = title, Width = labelWidth, FontSize = 12.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        control.HorizontalAlignment = HorizontalAlignment.Right;
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(control);
        return row;
    }

    /// <summary>Puts a 1 px line rule between the rows of a card (G6).</summary>
    internal static void Divide(Panel rows)
    {
        for (int i = rows.Children.Count - 1; i > 0; i--)
            rows.Children.Insert(i, new Border { Height = 1, Background = UiTheme.Line });
    }

    internal static ComboBox Combo(string name, IEnumerable<string> options, int index, double width = 200) => new()
    {
        Name = name, ItemsSource = options.ToArray(), SelectedIndex = index, Width = width,
    };

    /// <summary>
    /// A choice bound to a device value. An unknown value (outside <paramref name="options"/>) is shown and preserved, never
    /// rewritten; picking another option calls <paramref name="changed"/> with the device value (index + minimum).
    /// </summary>
    internal static DockPanel Choice(string name, string title, IReadOnlyList<string> options, int current, int minimum, Action<int> changed, double labelWidth = 180, double width = 200)
    {
        int index = current - minimum;
        bool known = index >= 0 && index < options.Count;
        var combo = Combo(name, options, known ? index : -1, width);
        var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        host.Children.Add(combo);
        if (!known)
        {
            combo.IsEnabled = false;
            host.Children.Add(new TextBlock { Text = current.ToString(CultureInfo.InvariantCulture), Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
            ToolTip.SetTip(combo, MacText.T("Valor desconocido conservado: ") + current.ToString(CultureInfo.InvariantCulture));
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0 && combo.SelectedIndex != index) changed(combo.SelectedIndex + minimum);
        };
        Avalonia.Automation.AutomationProperties.SetName(combo, title);
        return Row(title, host, labelWidth);
    }

    /// <summary>
    /// A number field committed with Enter or when it loses focus. Out-of-range, non-numeric or (for integers) fractional
    /// text calls <paramref name="rejected"/> with "Introduce un valor entre min y max." and nothing else.
    /// </summary>
    internal static DockPanel Number(string name, string title, float current, float min, float max, bool integer, Action<float> changed, Action<string> rejected)
    {
        var box = new TextBox
        {
            Name = name, Text = current.ToString("G9", CultureInfo.CurrentCulture), Width = 88,
        };
        string shown = box.Text;
        void Commit()
        {
            // Only text that differs from the value read from the pedal is a request; an unchanged field never writes.
            if ((box.Text ?? "") == shown) return;
            string text = (box.Text ?? "").Trim().Replace(',', '.');
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value) || value < min || value > max
                || (integer && value != MathF.Truncate(value)))
            {
                rejected(string.Format(CultureInfo.CurrentCulture, MacText.T("Introduce un valor entre {0} y {1}."), min, max));
                return;
            }
            if (value != current) changed(value);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Commit();
        };
        box.LostFocus += (_, _) => Commit();
        // The range sits on the left of the field (11 tx3), so the field keeps the right edge of the row.
        var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        host.Children.Add(new TextBlock
        {
            Text = string.Create(CultureInfo.CurrentCulture, $"{min} … {max}"), FontSize = 11, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center,
        });
        host.Children.Add(box);
        Avalonia.Automation.AutomationProperties.SetName(box, title);
        return Row(title, host);
    }

    internal static string NotConnected => MacText.T("Conecta la GP-200 para leer o cambiar los ajustes.");
    internal static string LiveEditRunning => MacText.T("Espera a que termine la edición en vivo de la GP-200.");
    internal static string Cancelled => MacText.T("Cambio cancelado; no se envió nada.");
    internal static string Confirm(string description) => string.Format(CultureInfo.CurrentCulture, MacText.T("¿Enviar a la GP-200: {0}?"), description);

    /// <summary>Why a pedal operation must not start now, or null when it may.</summary>
    internal static string? Refusal(bool connected, bool liveBusy) => !connected ? NotConnected : liveBusy ? LiveEditRunning : null;
}
