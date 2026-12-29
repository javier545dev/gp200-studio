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
    internal static void Style(Window window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        window.MinWidth = Math.Min(width, 520);
        window.MinHeight = Math.Min(height, 360);
        window.Background = UiTheme.Surface1;
        window.Foreground = UiTheme.Text;
        window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    internal static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Accent, Margin = new Thickness(0, 12, 0, 6),
    };

    internal static TextBlock Note(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6), MaxWidth = 720,
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    internal static TextBlock Status(string name) => new()
    {
        Name = name, FontSize = 12, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14, 8),
    };

    internal static Button Action(string name, string text, bool primary = false) => new()
    {
        Name = name, Content = text, FontSize = 12, Padding = new Thickness(12, 5), HorizontalAlignment = HorizontalAlignment.Left,
        Background = primary ? UiTheme.Accent : UiTheme.Surface3, Foreground = primary ? UiTheme.AccentInk : UiTheme.Text,
        BorderBrush = UiTheme.Line2, BorderThickness = new Thickness(1), CornerRadius = UiTheme.RadiusSmall,
    };

    internal static DockPanel Row(string title, Control control, double labelWidth = 180)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3) };
        var label = new TextBlock { Text = title, Width = labelWidth, FontSize = 12, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        row.Children.Add(control);
        return row;
    }

    internal static ComboBox Combo(string name, IEnumerable<string> options, int index, double width = 220) => new()
    {
        Name = name, ItemsSource = options.ToArray(), SelectedIndex = index, Width = width, FontSize = 12,
        HorizontalAlignment = HorizontalAlignment.Left, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2,
    };

    /// <summary>
    /// A choice bound to a device value. An unknown value (outside <paramref name="options"/>) is shown and preserved, never
    /// rewritten; picking another option calls <paramref name="changed"/> with the device value (index + minimum).
    /// </summary>
    internal static DockPanel Choice(string name, string title, IReadOnlyList<string> options, int current, int minimum, Action<int> changed, double labelWidth = 180, double width = 220)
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
            Name = name, Text = current.ToString("G9", CultureInfo.CurrentCulture), Width = 110, FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Left, Background = UiTheme.Surface2, BorderBrush = UiTheme.Line2,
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
        var host = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        host.Children.Add(box);
        host.Children.Add(new TextBlock
        {
            Text = string.Create(CultureInfo.CurrentCulture, $"{min} … {max}"), FontSize = 11, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center,
        });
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
