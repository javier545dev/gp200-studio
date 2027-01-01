// Our own (redesign T6): small dialogs for preset management (confirm, choose a slot, rename with a 16-character counter).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal static class LibraryDialogs
{
    static Window Dialog(string title, Control content, out StackPanel buttons, double width = 440)
    {
        buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var root = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
        root.Children.Add(content);
        root.Children.Add(buttons);
        return new Window { Title = title, Width = width, SizeToContent = SizeToContent.Height, CanResize = false, Background = UiTheme.Surface1, Content = root, WindowStartupLocation = WindowStartupLocation.CenterOwner };
    }

    static Button Choice(string text, bool primary, Action action)
    {
        // Fable review section 10: the factory's .btn (30 high, 0 12, radius 8, centred label; primary amber).
        var button = UiButtons.Text(ButtonKind.Header, text, primary);
        button.Click += (_, _) => action();
        return button;
    }

    internal static async Task<bool> ConfirmAsync(Window owner, string message)
    {
        bool result = false;
        var dialog = Dialog(MacText.T("Confirmar"), new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text }, out var buttons);
        buttons.Children.Add(Choice(MacText.T("Cancelar"), false, () => dialog.Close()));
        buttons.Children.Add(Choice(MacText.T("Continuar"), true, () => { result = true; dialog.Close(); }));
        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>
    /// roadmap-songs-live S11: the ONE confirmation of "Cargar canción…" / "Cargar setlist…": a long list (a setlist names every slot, song and the preset it
    /// overwrites) in a scrolling, wider dialog with its own title and confirm button. True only for the confirm button.
    /// </summary>
    internal static async Task<bool> ConfirmListAsync(Window owner, string title, string message, string confirm)
    {
        bool result = false;
        var text = new TextBlock { Name = "ConfirmText", Text = message, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text };
        var scroll = new ScrollViewer { MaxHeight = 440, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = text };
        var dialog = Dialog(title, scroll, out var buttons, 560);
        buttons.Children.Add(Choice(MacText.T("Cancelar"), false, () => dialog.Close()));
        buttons.Children.Add(Choice(confirm, true, () => { result = true; dialog.Close(); }));
        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>A themed message with one "Cerrar" button (the result of a song load: what was written, verified and not applied).</summary>
    internal static async Task InfoAsync(Window owner, string title, string message)
    {
        var text = new TextBlock { Name = "InfoText", Text = message, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text };
        var scroll = new ScrollViewer { MaxHeight = 440, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = text };
        var dialog = Dialog(title, scroll, out var buttons, 560);
        buttons.Children.Add(Choice(MacText.T("Cerrar"), true, () => dialog.Close()));
        await dialog.ShowDialog(owner);
    }

    internal static async Task<int?> AskSlotAsync(Window owner, string title)
    {
        int? result = null;
        var positions = Enumerable.Range(0, 256).Select(BankService.Position).ToList();
        var combo = new ComboBox { ItemsSource = positions, SelectedIndex = -1, PlaceholderText = MacText.T("Elige una posición"), MinWidth = 140 };
        Avalonia.Automation.AutomationProperties.SetName(combo, MacText.T("Posición en la GP-200"));
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock { Text = MacText.T("Posición en la GP-200"), Foreground = UiTheme.Text2 });
        content.Children.Add(combo);
        var dialog = Dialog(title, content, out var buttons);
        buttons.Children.Add(Choice(MacText.T("Cancelar"), false, () => dialog.Close()));
        buttons.Children.Add(Choice(MacText.T("Aceptar"), true, () => { result = combo.SelectedIndex >= 0 ? combo.SelectedIndex : null; dialog.Close(); }));
        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>usb-fixes S6: the complete backups, newest first (already ordered); returns the chosen folder or null.</summary>
    internal static async Task<string?> ChooseBackupAsync(Window owner, IReadOnlyList<BackupChoice> choices)
    {
        string? result = null;
        var list = new ListBox { Name = "BackupChoices", ItemsSource = choices.Select(c => c.Label).ToList(), SelectedIndex = 0, MaxHeight = 260 };
        Avalonia.Automation.AutomationProperties.SetName(list, MacText.T("Respaldo para restaurar"));
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(new TextBlock { Text = MacText.T("Elige el respaldo completo que quieres restaurar (el más reciente arriba)."), Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(list);
        var dialog = Dialog(MacText.T("Restaurar un respaldo…"), content, out var buttons);
        buttons.Children.Add(Choice(MacText.T("Cancelar"), false, () => dialog.Close()));
        buttons.Children.Add(Choice(MacText.T("Aceptar"), true, () => { result = list.SelectedIndex >= 0 ? choices[list.SelectedIndex].Folder : null; dialog.Close(); }));
        await dialog.ShowDialog(owner);
        return result;
    }

    /// <summary>T6, S7: the name of a new custom tag (up to <see cref="TagStore.MaxNameLength"/> characters); null when cancelled.</summary>
    internal static async Task<string?> AskTagNameAsync(Window owner)
    {
        string? result = null;
        var box = new TextBox { Name = "TagNameBox", MaxLength = TagStore.MaxNameLength };
        Avalonia.Automation.AutomationProperties.SetName(box, MacText.T("Nombre de la etiqueta (hasta 20 caracteres)"));
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(new TextBlock { Text = MacText.T("Nombre de la etiqueta (hasta 20 caracteres)"), Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(box);
        var dialog = Dialog(MacText.T("Nueva etiqueta"), content, out var buttons);
        void Accept() { result = box.Text; dialog.Close(); }
        box.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; Accept(); } };
        buttons.Children.Add(Choice(MacText.T("Cancelar"), false, () => dialog.Close()));
        buttons.Children.Add(Choice(MacText.T("Añadir"), true, Accept));
        dialog.Opened += (_, _) => box.Focus();
        await dialog.ShowDialog(owner);
        return result;
    }

    internal static async Task<string?> AskNameAsync(Window owner, string current)
    {
        string? result = null;
        var box = new TextBox { Text = current, MaxLength = 16 };
        var counter = new TextBlock { Foreground = UiTheme.Text3, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        void Count() => counter.Text = $"{(box.Text ?? "").Length} / 16";
        box.TextChanged += (_, _) => Count();
        Count();
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(new TextBlock { Text = MacText.T("Nombre del preset (hasta 16 caracteres, sin acentos)"), Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(box);
        content.Children.Add(counter);
        var dialog = Dialog(MacText.T("Renombrar"), content, out var buttons);
        buttons.Children.Add(Choice(MacText.T("Cancelar"), false, () => dialog.Close()));
        buttons.Children.Add(Choice(MacText.T("Renombrar"), true, () => { result = box.Text; dialog.Close(); }));
        await dialog.ShowDialog(owner);
        return result;
    }
}
