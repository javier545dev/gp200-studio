// Our own (odd/tasks/roadmap-songs-live.md T15, S11): the dialog of "Cargar canción…" and "Cargar setlist…". It gathers the choice and nothing else:
// the songs file (default presets/songs/the-1975.json), the song (or the songs of the setlist, in order), the slot of the first one and the two
// switches (scenes A-D, the first song's drums). It reads the songs file (read only) to list its songs; the write, its ONE confirmation and the
// backup belong to SongWriter. Nothing here touches the pedal.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica;

/// <summary>What the dialog returns: the loaded songs file, the songs to write in order (their <c>file</c> names), the first slot and the switches.</summary>
internal sealed record SongLoadChoice(SongsFile File, IReadOnlyList<string> Songs, int FirstSlot, bool Scenes, bool Drums);

internal sealed class SongLoadDialog : Window
{
    const long MaxSongsBytes = 1024 * 1024;

    readonly bool setlist;
    readonly Func<Window, Task<string?>> pick;
    SongsFile? file;
    string? loaded;
    readonly List<SongEntry> queue = [];

    internal TextBox PathBox { get; }
    internal Button PickButton { get; }
    internal TextBlock FileStatus { get; }
    internal ListBox Available { get; }
    internal ListBox? Picked { get; }
    internal Button? AddButton { get; }
    internal Button? RemoveButton { get; }
    internal Button? UpButton { get; }
    internal Button? DownButton { get; }
    internal ComboBox SlotBox { get; }
    internal CheckBox ScenesBox { get; }
    internal CheckBox DrumsBox { get; }
    internal TextBlock Hint { get; }
    internal Button OkButton { get; }
    internal Button CancelButton { get; }
    /// <summary>The choice the user confirmed, or null (cancelled, or the window was closed).</summary>
    internal SongLoadChoice? Result { get; private set; }

    internal SongLoadDialog(bool setlist, string? defaultPath, Func<Window, Task<string?>>? pick = null)
    {
        this.setlist = setlist;
        this.pick = pick ?? PickFileAsync;
        Title = MacText.T(setlist ? "Cargar setlist en la GP-200" : "Cargar canción en la GP-200");
        Width = setlist ? 720 : 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = UiTheme.Surface1;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
        root.Children.Add(Caption(MacText.T("Archivo de canciones")));
        PathBox = new TextBox { Name = "SongsFilePath", Text = defaultPath ?? "", Watermark = MacText.T("Elige un archivo de canciones (.json)") };
        Avalonia.Automation.AutomationProperties.SetName(PathBox, MacText.T("Archivo de canciones"));
        PickButton = UiButtons.Text(ButtonKind.Header, MacText.T("Elegir…"));
        PickButton.Name = "SongsFilePick";
        var fileRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        fileRow.Children.Add(PathBox);
        Grid.SetColumn(PickButton, 1);
        fileRow.Children.Add(PickButton);
        root.Children.Add(fileRow);
        FileStatus = new TextBlock { Name = "SongsFileStatus", FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
        root.Children.Add(FileStatus);

        root.Children.Add(Caption(MacText.T(setlist ? "Canciones del archivo y setlist (en orden)" : "Canción")));
        Available = new ListBox { Name = "SongsAvailable", MinHeight = 150, MaxHeight = 220, SelectionMode = SelectionMode.Single };
        Avalonia.Automation.AutomationProperties.SetName(Available, MacText.T("Canciones del archivo"));
        if (setlist)
        {
            AddButton = Side("SongsAdd", MacText.T("Añadir →"));
            RemoveButton = Side("SongsRemove", MacText.T("Quitar"));
            UpButton = Side("SongsUp", MacText.T("Subir"));
            DownButton = Side("SongsDown", MacText.T("Bajar"));
            Picked = new ListBox { Name = "SongsPicked", MinHeight = 150, MaxHeight = 220, SelectionMode = SelectionMode.Single };
            Avalonia.Automation.AutomationProperties.SetName(Picked, MacText.T("Setlist (en orden)"));
            var middle = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            foreach (var button in new[] { AddButton, RemoveButton, UpButton, DownButton }) middle.Children.Add(button);
            var lists = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), ColumnSpacing = 10 };
            lists.Children.Add(Available);
            Grid.SetColumn(middle, 1);
            lists.Children.Add(middle);
            Grid.SetColumn(Picked, 2);
            lists.Children.Add(Picked);
            root.Children.Add(lists);
        }
        else root.Children.Add(Available);

        root.Children.Add(Caption(MacText.T(setlist ? "Primera posición del setlist" : "Posición en la GP-200")));
        SlotBox = new ComboBox
        {
            Name = "SongsSlot", ItemsSource = Enumerable.Range(0, 256).Select(BankService.Position).ToList(), SelectedIndex = -1,
            PlaceholderText = MacText.T("Elige una posición"), MinWidth = 160,
        };
        Avalonia.Automation.AutomationProperties.SetName(SlotBox, MacText.T("Posición en la GP-200"));
        root.Children.Add(SlotBox);

        ScenesBox = new CheckBox { Name = "SongsScenes", Content = MacText.T("Escenas: crear las escenas de cada canción y rellenar A-D"), IsChecked = true };
        DrumsBox = new CheckBox { Name = "SongsDrums", Content = MacText.T(setlist ? "Batería: dejar la pedalera en la de la primera canción" : "Batería: dejar la pedalera en la de la canción"), IsChecked = true };
        root.Children.Add(ScenesBox);
        root.Children.Add(DrumsBox);

        Hint = new TextBlock { Name = "SongsHint", FontSize = 11.5, Foreground = UiTheme.Accent, TextWrapping = TextWrapping.Wrap, MinHeight = 16 };
        root.Children.Add(Hint);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        CancelButton = UiButtons.Text(ButtonKind.Header, MacText.T("Cancelar"));
        CancelButton.Name = "SongsCancel";
        OkButton = UiButtons.Text(ButtonKind.Header, MacText.T("Continuar"), true);
        OkButton.Name = "SongsOk";
        buttons.Children.Add(CancelButton);
        buttons.Children.Add(OkButton);
        root.Children.Add(buttons);
        Content = root;

        // The list is read again only when the path changed: leaving the box to press "Añadir" must not clear the setlist.
        PathBox.LostFocus += (_, _) => { if (PathBox.Text != loaded) Load(PathBox.Text); };
        PathBox.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && PathBox.Text != loaded) Load(PathBox.Text); };
        PickButton.Click += async (_, _) =>
        {
            if (await this.pick(this) is { Length: > 0 } path)
            {
                PathBox.Text = path;
                Load(path);
            }
        };
        Available.SelectionChanged += (_, _) => Update();
        SlotBox.SelectionChanged += (_, _) => Update();
        if (setlist)
        {
            AddButton!.Click += (_, _) => Add();
            RemoveButton!.Click += (_, _) => Remove();
            UpButton!.Click += (_, _) => Move(-1);
            DownButton!.Click += (_, _) => Move(1);
            Picked!.SelectionChanged += (_, _) => Update();
            Available.DoubleTapped += (_, _) => Add();
        }
        CancelButton.Click += (_, _) => Close();
        OkButton.Click += (_, _) => Accept();

        Load(PathBox.Text);
    }

    static TextBlock Caption(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text2 };

    static Button Side(string name, string text)
    {
        var button = UiButtons.Text(ButtonKind.Small, text);
        button.Name = name;
        button.MinWidth = 86;
        return button;
    }

    string Label(SongEntry entry) => $"{entry.File} · {SongText.Clean(string.IsNullOrEmpty(entry.Title) ? entry.Name : entry.Title)}";

    /// <summary>The songs file the box names, read only: its songs fill the list; a failure is text under the box and leaves the list empty.</summary>
    internal void Load(string? path)
    {
        file = null;
        loaded = path;
        queue.Clear();
        string? problem = null;
        try
        {
            string text = (path ?? "").Trim();
            if (text.Length == 0) problem = MacText.T("Elige un archivo de canciones (.json)");
            else if (!string.Equals(Path.GetExtension(text), ".json", StringComparison.OrdinalIgnoreCase)) problem = MacText.T("Solo se aceptan archivos .json.");
            else if (!System.IO.File.Exists(text)) problem = MacText.T("No existe ese archivo.");
            else if (new FileInfo(text).Length is < 1 or > MaxSongsBytes) problem = MacText.T("El archivo no tiene un tamaño válido para un archivo de canciones.");
            else file = SongsFile.Load(text);
        }
        catch (Exception error) when (error is SongException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            problem = string.Format(MacText.T("No se pudo leer el archivo de canciones: {0}"), SongText.Clean(error.Message, 160));
        }
        FileStatus.Foreground = problem is null ? UiTheme.Text2 : UiTheme.Accent;
        FileStatus.Text = problem ?? string.Format(MacText.T("{0} canciones de {1}"), file!.Songs.Count, SongText.Clean(file.Artist));
        Available.ItemsSource = file?.Songs.Select(Label).ToList() ?? [];
        if (!setlist && file is { Songs.Count: > 0 }) Available.SelectedIndex = 0;
        RefreshPicked();
        Update();
    }

    SongEntry? Selected => file is not null && Available.SelectedIndex is int at and >= 0 && at < file.Songs.Count ? file.Songs[at] : null;

    void Add()
    {
        if (Selected is not { } entry || queue.Any(e => e.File == entry.File)) return;
        queue.Add(entry);
        RefreshPicked(queue.Count - 1);
        Update();
    }

    void Remove()
    {
        if (Picked?.SelectedIndex is not (int at and >= 0) || at >= queue.Count) return;
        queue.RemoveAt(at);
        RefreshPicked(Math.Min(at, queue.Count - 1));
        Update();
    }

    void Move(int step)
    {
        if (Picked?.SelectedIndex is not (int at and >= 0) || at >= queue.Count) return;
        int to = at + step;
        if (to < 0 || to >= queue.Count) return;
        (queue[at], queue[to]) = (queue[to], queue[at]);
        RefreshPicked(to);
        Update();
    }

    void RefreshPicked(int? select = null)
    {
        if (Picked is null) return;
        Picked.ItemsSource = queue.Select((entry, i) => $"{i + 1}. {Label(entry)}").ToList();
        if (select is int at && at >= 0) Picked.SelectedIndex = at;
    }

    /// <summary>The songs the choice would write, in order: the one selected, or the setlist.</summary>
    internal IReadOnlyList<SongEntry> Chosen => setlist ? queue : Selected is { } one ? [one] : [];

    internal void Update()
    {
        if (AddButton is not null) AddButton.IsEnabled = Selected is { } s && queue.All(e => e.File != s.File);
        if (RemoveButton is not null) RemoveButton.IsEnabled = Picked?.SelectedIndex is >= 0 && Picked.SelectedIndex < queue.Count;
        if (UpButton is not null) UpButton.IsEnabled = Picked?.SelectedIndex is > 0 && Picked.SelectedIndex < queue.Count;
        if (DownButton is not null) DownButton.IsEnabled = Picked?.SelectedIndex is >= 0 && Picked.SelectedIndex < queue.Count - 1;
        int first = SlotBox.SelectedIndex;
        int count = Chosen.Count;
        bool fits = first < 0 || first + count <= 256;
        Hint.Text = !fits
            ? string.Format(MacText.T("No caben {0} canciones desde {1}: llegarían más allá de 64-D."), count, BankService.Position(first))
            : file is not null && count == 0 ? MacText.T(setlist ? "Añade al menos una canción al setlist." : "Elige una canción.")
            : file is not null && first < 0 ? MacText.T("Elige la posición de la GP-200 donde empieza la carga.") : "";
        OkButton.IsEnabled = file is not null && count > 0 && first >= 0 && fits;
    }

    void Accept()
    {
        Update();
        if (!OkButton.IsEnabled || file is null) return;
        Result = new SongLoadChoice(file, [.. Chosen.Select(e => e.File)], SlotBox.SelectedIndex, ScenesBox.IsChecked == true, DrumsBox.IsChecked == true);
        Close();
    }

    /// <summary>Shows the dialog over <paramref name="owner"/> and returns the choice (null when cancelled).</summary>
    internal async Task<SongLoadChoice?> ShowAsync(Window owner)
    {
        await ShowDialog(owner);
        return Result;
    }

    static async Task<string?> PickFileAsync(Window owner)
    {
        var options = new FilePickerOpenOptions
        {
            Title = MacText.T("Elige un archivo de canciones (.json)"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(MacText.T("Canciones")) { Patterns = ["*.json"] }],
        };
        if (SongsFileLocator.Default() is { } known && Path.GetDirectoryName(known) is { } folder)
            options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(folder);
        var files = await owner.StorageProvider.OpenFilePickerAsync(options);
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }
}
