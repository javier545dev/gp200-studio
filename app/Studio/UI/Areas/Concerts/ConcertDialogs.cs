// Our own (odd/tasks/concert-mode.md T3, S4): the themed dialogs of the "Conciertos" area: the name of a concert (new / rename), a yes-no confirmation
// (delete, discard) and the picker that adds songs from the songs files. They gather a choice and nothing else; the area does the work, so tests replace
// the three of them through the view's seams and never open a real window except to check these dialogs themselves.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Gp200.Ai.Concert;
using Gp200.Replica.Concerts;

namespace Gp200.Replica;

/// <summary>Base of the three: a fixed-width window on the app's surface colour with the area kit's buttons and fields.</summary>
internal abstract class ConcertDialogWindow : Window
{
    protected ConcertDialogWindow(string title, double width)
    {
        DropdownStyles.Install();
        Styles.Add(AreaKit.CreateStyles());
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = UiTheme.Surface1;
        Foreground = UiTheme.Text;
        FontSize = 13;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    protected static Button Choice(string text, string name, bool primary = false, bool danger = false)
    {
        var button = new Button { Name = name, Content = text };
        if (primary) AreaKit.Primary(button);
        if (danger) AreaKit.Danger(button);
        return button;
    }

    protected static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in buttons) panel.Children.Add(button);
        return panel;
    }
}

/// <summary>The name of a concert: a text box with the 64-character counter; OK only while <c>validate</c> (the length rule, then the caller's) has nothing to say.</summary>
internal sealed class ConcertNameDialog : ConcertDialogWindow
{
    readonly Func<string, string?> validate;

    internal TextBox NameBox { get; }
    internal TextBlock CountText { get; }
    internal TextBlock ErrorText { get; }
    internal Button OkButton { get; }
    internal Button CancelButton { get; }

    /// <summary>The name the user confirmed, or null (cancelled, or the window was closed).</summary>
    internal string? Result { get; private set; }

    internal ConcertNameDialog(string title, string current, Func<string, string?> validate, string? okText = null)
        : base(title, 440)
    {
        this.validate = validate;
        NameBox = new TextBox { Name = "ConcertNameBox", Text = current, MaxLength = ConcertFile.NameMax + 16 };
        Avalonia.Automation.AutomationProperties.SetName(NameBox, MacText.T("Nombre del concierto"));
        CountText = new TextBlock { Name = "ConcertNameCount", FontSize = 11.5, Foreground = UiTheme.Text3, HorizontalAlignment = HorizontalAlignment.Right };
        ErrorText = new TextBlock { Name = "ConcertNameError", FontSize = 11.5, Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap, MinHeight = 16 };
        CancelButton = Choice(MacText.T("Cancelar"), "ConcertNameCancel");
        OkButton = Choice(okText ?? MacText.T("Aceptar"), "ConcertNameOk", primary: true);
        CancelButton.Click += (_, _) => Close();
        OkButton.Click += (_, _) => Accept();
        NameBox.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Check(); };
        NameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && OkButton.IsEnabled) { e.Handled = true; Accept(); }
            else if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        };
        var root = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = MacText.T("Nombre del concierto (hasta 64 caracteres)"), Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
        root.Children.Add(NameBox);
        root.Children.Add(CountText);
        root.Children.Add(ErrorText);
        root.Children.Add(Buttons(CancelButton, OkButton));
        Content = root;
        Check();
        Opened += (_, _) => { NameBox.Focus(); NameBox.SelectAll(); };
    }

    void Check()
    {
        string text = NameBox.Text ?? "";
        CountText.Text = $"{text.Length} / {ConcertFile.NameMax}";
        string trimmed = text.Trim();
        string? problem = trimmed.Length is < 1 or > ConcertFile.NameMax ? $"name must be 1-{ConcertFile.NameMax} characters" : validate(text);
        ErrorText.Text = trimmed.Length == 0 ? "" : problem ?? "";   // an empty box only disables OK: nothing to scold yet
        OkButton.IsEnabled = problem is null;
    }

    void Accept()
    {
        Result = NameBox.Text?.Trim();
        Close();
    }
}

/// <summary>A themed question with two buttons (delete, discard). True only for the confirm button.</summary>
internal sealed class ConcertConfirmDialog : ConcertDialogWindow
{
    internal Button OkButton { get; }
    internal Button CancelButton { get; }
    internal bool Confirmed { get; private set; }

    internal ConcertConfirmDialog(string title, string message, string confirm, bool danger = true)
        : base(title, 460)
    {
        var text = new TextBlock { Name = "ConcertConfirmText", Text = message, TextWrapping = TextWrapping.Wrap, Foreground = UiTheme.Text };
        CancelButton = Choice(MacText.T("Cancelar"), "ConcertConfirmCancel");
        OkButton = Choice(confirm, "ConcertConfirmOk", primary: !danger, danger: danger);
        CancelButton.Click += (_, _) => Close();
        OkButton.Click += (_, _) => { Confirmed = true; Close(); };
        var root = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
        root.Children.Add(text);
        root.Children.Add(Buttons(CancelButton, OkButton));
        Content = root;
    }

    internal static async Task<bool> AskAsync(Window owner, string title, string message, string confirm, bool danger = true)
    {
        var dialog = new ConcertConfirmDialog(title, message, confirm, danger);
        await dialog.ShowDialog(owner);
        return dialog.Confirmed;
    }
}

/// <summary>
/// Adds songs from the songs files of the repository (presets/songs/*.json through <see cref="ConcertCatalog"/>): the file, then the songs to add, any
/// number. Returns them in the list's order as <see cref="SongPick"/>s.
/// </summary>
internal sealed class ConcertSongPicker : ConcertDialogWindow
{
    readonly ConcertCatalog catalog;

    internal ComboBox FileBox { get; }
    internal ListBox SongList { get; }
    internal TextBlock Hint { get; }
    internal Button OkButton { get; }
    internal Button CancelButton { get; }

    /// <summary>The songs to add (empty when cancelled).</summary>
    internal IReadOnlyList<SongPick> Result { get; private set; } = [];

    internal ConcertSongPicker(ConcertCatalog catalog)
        : base(MacText.T("Añadir canciones"), 560)
    {
        this.catalog = catalog;
        var files = catalog.Files();
        FileBox = new ComboBox { Name = "PickerFile", HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = files.Select(f => string.IsNullOrWhiteSpace(f.Artist) ? f.FileName : $"{f.FileName} · {f.Artist}").ToList() };
        Avalonia.Automation.AutomationProperties.SetName(FileBox, MacText.T("Archivo de canciones"));
        SongList = new ListBox { Name = "PickerSongs", SelectionMode = SelectionMode.Multiple, MinHeight = 200, MaxHeight = 320 };
        Avalonia.Automation.AutomationProperties.SetName(SongList, MacText.T("Canciones del archivo"));
        Hint = new TextBlock { Name = "PickerHint", FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
        CancelButton = Choice(MacText.T("Cancelar"), "PickerCancel");
        OkButton = Choice(MacText.T("Añadir"), "PickerOk", primary: true);
        OkButton.IsEnabled = false;
        CancelButton.Click += (_, _) => Close();
        OkButton.Click += (_, _) => Accept();
        FileBox.SelectionChanged += (_, _) => ShowSongs();
        SongList.SelectionChanged += (_, _) => OkButton.IsEnabled = SongList.Items.OfType<ListBoxItem>().Any(item => item.IsSelected);

        var root = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = MacText.T("Archivo de canciones"), Foreground = UiTheme.Text2 });
        root.Children.Add(FileBox);
        root.Children.Add(new TextBlock { Text = MacText.T("Canciones (elige las que quieras añadir)"), Foreground = UiTheme.Text2 });
        root.Children.Add(AreaKit.TablePanel(SongList));
        root.Children.Add(Hint);
        root.Children.Add(Buttons(CancelButton, OkButton));
        Content = root;

        if (files.Count == 0) Hint.Text = MacText.T("No hay archivos de canciones en presets/songs.");
        else FileBox.SelectedIndex = 0;
    }

    void ShowSongs()
    {
        SongList.Items.Clear();
        var files = catalog.Files();
        if (FileBox.SelectedIndex < 0 || FileBox.SelectedIndex >= files.Count) return;
        var file = files[FileBox.SelectedIndex];
        foreach (var song in file.Songs)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            row.Children.Add(new TextBlock { Text = song.Title, Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var name = new TextBlock { Text = song.File, Foreground = UiTheme.Text3, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            SongList.Items.Add(new ListBoxItem { Content = row, Tag = song });
        }
        Hint.Text = file.Songs.Count == 0 ? MacText.T("Este archivo no tiene canciones.") : "";
        OkButton.IsEnabled = false;
    }

    void Accept()
    {
        var files = catalog.Files();
        if (FileBox.SelectedIndex < 0 || FileBox.SelectedIndex >= files.Count) { Close(); return; }
        string path = files[FileBox.SelectedIndex].Path;
        Result = [.. SongList.Items.OfType<ListBoxItem>().Where(item => item.IsSelected && item.Tag is CatalogSong).Select(item => new SongPick(path, ((CatalogSong)item.Tag!).File))];
        Close();
    }
}

/// <summary>
/// Adds presets that already sit in the pedal (odd/tasks/concert-mode.md T8, S7). With the pedal's slot names (connected) it lists the slots that hold a preset,
/// in position order, and any number can be chosen; without them (offline, or the read failed) it takes one typed position ("45-B", "45b" or 0-255) and says
/// what is wrong with it. <see cref="Result"/> is the chosen slots (0-255), empty when cancelled.
/// </summary>
internal sealed class ConcertPedalPicker : ConcertDialogWindow
{
    /// <summary>The list of the pedal's presets; null when no slot names were given (the typed position is used).</summary>
    internal ListBox? PedalList { get; }
    /// <summary>The typed position; null when the pedal's slot names are listed.</summary>
    internal TextBox? PositionBox { get; }
    internal TextBlock ErrorText { get; }
    internal TextBlock Hint { get; }
    internal Button OkButton { get; }
    internal Button CancelButton { get; }

    /// <summary>The slots to add, in list order (empty when cancelled).</summary>
    internal IReadOnlyList<int> Result { get; private set; } = [];

    internal ConcertPedalPicker(IReadOnlyList<PedalSlot>? slots)
        : base(MacText.T("Añadir preset de la GP-200"), 520)
    {
        ErrorText = new TextBlock { Name = "PedalPickerError", FontSize = 11.5, Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap, MinHeight = 16 };
        Hint = new TextBlock { Name = "PedalPickerHint", FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
        CancelButton = Choice(MacText.T("Cancelar"), "PedalPickerCancel");
        OkButton = Choice(MacText.T("Añadir"), "PedalPickerOk", primary: true);
        OkButton.IsEnabled = false;
        CancelButton.Click += (_, _) => Close();
        OkButton.Click += (_, _) => Accept();

        var root = new StackPanel { Spacing = 8, Margin = new Thickness(18) };
        if (slots is not null)
        {
            PedalList = new ListBox { Name = "PedalList", SelectionMode = SelectionMode.Multiple, MinHeight = 220, MaxHeight = 360 };
            Avalonia.Automation.AutomationProperties.SetName(PedalList, MacText.T("Presets de la GP-200"));
            foreach (var slot in slots.Where(s => !s.Empty).OrderBy(s => s.Slot))
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("60,*") };
                row.Children.Add(new TextBlock { Text = ConcertFile.PositionLabel(slot.Slot), Foreground = UiTheme.Text3, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
                var name = new TextBlock { Text = slot.Name.Trim(), Foreground = UiTheme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(name, 1);
                row.Children.Add(name);
                PedalList.Items.Add(new ListBoxItem { Content = row, Tag = slot.Slot });
            }
            PedalList.SelectionChanged += (_, _) => OkButton.IsEnabled = PedalList.Items.OfType<ListBoxItem>().Any(item => item.IsSelected);
            root.Children.Add(new TextBlock { Text = MacText.T("Presets de la GP-200 (elige los que quieras usar)"), Foreground = UiTheme.Text2 });
            root.Children.Add(AreaKit.TablePanel(PedalList));
            if (PedalList.Items.Count == 0) Hint.Text = MacText.T("La GP-200 no tiene presets con contenido.");
        }
        else
        {
            PositionBox = new TextBox { Name = "PedalPosition", Watermark = "45-B" };
            Avalonia.Automation.AutomationProperties.SetName(PositionBox, MacText.T("Posición del preset en la GP-200"));
            PositionBox.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) Check(); };
            PositionBox.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && OkButton.IsEnabled) { e.Handled = true; Accept(); }
                else if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
            root.Children.Add(new TextBlock { Text = MacText.T("Posición del preset en la GP-200 (por ejemplo 45-B o un número 0-255)"), Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
            root.Children.Add(PositionBox);
            Hint.Text = MacText.T("Sin conexión no se puede ver el nombre del preset: se comprueba al cargar el concierto.");
            Opened += (_, _) => PositionBox.Focus();
        }
        root.Children.Add(ErrorText);
        root.Children.Add(Hint);
        root.Children.Add(Buttons(CancelButton, OkButton));
        Content = root;
    }

    void Check()
    {
        string text = PositionBox?.Text ?? "";
        ErrorText.Text = "";
        OkButton.IsEnabled = false;
        if (text.Trim().Length == 0) return; // an empty box only disables OK: nothing to scold yet
        try
        {
            ConcertFile.ParseSlot(TypedPosition(text), "pedalSlot");
            OkButton.IsEnabled = true;
        }
        catch (ConcertException bad) { ErrorText.Text = bad.Message; }
    }

    /// <summary>A typed position as the concert file has it: digits are the number 0-255 form, anything else text.</summary>
    static System.Text.Json.Nodes.JsonNode TypedPosition(string text)
    {
        string typed = text.Trim();
        return typed.Length is > 0 and <= 6 && typed.All(char.IsAsciiDigit) ? System.Text.Json.Nodes.JsonValue.Create(int.Parse(typed))! : System.Text.Json.Nodes.JsonValue.Create(typed)!;
    }

    void Accept()
    {
        if (PedalList is not null)
            Result = [.. PedalList.Items.OfType<ListBoxItem>().Where(item => item.IsSelected).Select(item => (int)item.Tag!)];
        else if (PositionBox is not null && OkButton.IsEnabled)
            Result = [ConcertFile.ParseSlot(TypedPosition(PositionBox.Text ?? ""), "pedalSlot").Slot];
        Close();
    }
}
