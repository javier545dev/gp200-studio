// Our own panel (not a Goaltoday port): AI draft of a song preset, refine, preview and open in the editor.
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Gp200.Ai.Providers;
using Gp200.Ai.Song;

namespace Gp200.Replica;

internal sealed class AiDraftWindow : Window
{
    static readonly IBrush Panel = Brush.Parse("#19212C");
    static readonly IBrush Muted = Brush.Parse("#91A1B4");
    static readonly IBrush ErrorBrush = Brush.Parse("#FF8A80");
    static readonly string[] ProviderIds = ["gemini", "claude", "openai", "prompt"];

    readonly AiDraftService service;
    readonly string songsDirectory;
    readonly Action<byte[], string>? openInEditor;

    internal readonly TextBox RequestBox = new() { Watermark = "Canción - Artista (p. ej. Robbers - The 1975)" };
    internal readonly ComboBox ProviderBox = new() { ItemsSource = ProviderIds, SelectedIndex = 0, MinWidth = 140 };
    internal readonly TextBox ModelBox = new() { Watermark = "modelo (vacío = predeterminado)", MinWidth = 220 };
    internal readonly TextBox KeyBox = new() { Watermark = "clave API (vacío = variable de entorno)", PasswordChar = '•', MinWidth = 260 };
    internal readonly TextBox AudioBox = new() { Watermark = "archivo de audio (opcional)", MinWidth = 260 };
    internal readonly TextBox YoutubeBox = new() { Watermark = "enlace de YouTube (solo Gemini)", MinWidth = 260 };
    internal readonly TextBox SectionBox = new() { Watermark = "sección m:ss-m:ss", MinWidth = 140 };
    internal readonly TextBox ResponseBox = new() { Watermark = "Modo prompt: pega aquí la respuesta del chat", AcceptsReturn = true, Height = 90, TextWrapping = TextWrapping.Wrap };
    internal readonly TextBox FeedbackBox = new() { Watermark = "Refinar: p. ej. más oscuro, menos chorus" };
    internal readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Muted };
    internal readonly StackPanel Preview = new() { Spacing = 2 };
    internal readonly Button GenerateButton = new() { Content = "Generar" };
    internal readonly Button RefineButton = new() { Content = "Refinar", IsEnabled = false };
    internal readonly Button PromptButton = new() { Content = "Copiar prompt" };
    internal readonly Button OpenButton = new() { Content = "Abrir en el editor", IsEnabled = false };

    internal DraftResult? Current { get; private set; }

    internal AiDraftWindow(AiDraftService? service = null, string? songsDirectory = null, Action<byte[], string>? openInEditor = null)
    {
        this.service = service ?? new AiDraftService();
        this.songsDirectory = songsDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 AI drafts");
        this.openInEditor = openInEditor;
        Title = "Preset con IA";
        Width = 860;
        Height = 760;
        Background = Brush.Parse("#10151C");

        var browse = new Button { Content = "Elegir audio…" };
        browse.Click += async (_, _) => await BrowseAudioAsync();
        GenerateButton.Click += async (_, _) => await GenerateAsync(refine: false);
        RefineButton.Click += async (_, _) => await GenerateAsync(refine: true);
        PromptButton.Click += async (_, _) => await CopyPromptAsync();
        OpenButton.Click += (_, _) => OpenInEditor();

        Row Line(params Control[] children) => new(children);
        var form = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Label("Canción"), RequestBox,
                Line(Label("Proveedor"), ProviderBox, ModelBox, KeyBox),
                Line(AudioBox, browse, SectionBox),
                YoutubeBox,
                new TextBlock { Text = "Gemini escucha el audio; con todos los proveedores el audio se mide con código y los números van en el prompt.", Foreground = Muted, TextWrapping = TextWrapping.Wrap },
                ResponseBox,
                Line(GenerateButton, PromptButton),
                Line(FeedbackBox, RefineButton),
                Status,
                new Border { Background = Panel, Padding = new Thickness(10), CornerRadius = new CornerRadius(8), Child = new ScrollViewer { Content = Preview, MaxHeight = 260 } },
                OpenButton,
            },
        };
        FeedbackBox.MinWidth = 420;
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = form } };
    }

    sealed class Row : StackPanel
    {
        internal Row(Control[] children)
        {
            Orientation = Orientation.Horizontal;
            Spacing = 8;
            foreach (var c in children) Children.Add(c);
        }
    }

    static TextBlock Label(string text) => new() { Text = text, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };

    static string? Value(TextBox box) => string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();

    internal DraftRequest BuildRequest(bool refine) => new()
    {
        Request = (refine ? Value(FeedbackBox) : Value(RequestBox)) ?? "",
        Provider = ProviderBox.SelectedItem as string ?? "gemini",
        Model = Value(ModelBox),
        ApiKey = Value(KeyBox),
        AudioPath = refine ? null : Value(AudioBox),
        Youtube = refine ? null : Value(YoutubeBox),
        Section = refine ? null : Value(SectionBox),
        RefineSpecPath = refine ? Current?.OutPath : null,
        ResponseText = Value(ResponseBox),
        SongsDirectory = songsDirectory,
    };

    void Busy(bool busy)
    {
        GenerateButton.IsEnabled = !busy;
        PromptButton.IsEnabled = !busy;
        RefineButton.IsEnabled = !busy && Current is not null;
        OpenButton.IsEnabled = !busy && Current is not null;
    }

    void ShowError(Exception error)
    {
        Status.Foreground = ErrorBrush;
        // SongException messages are part of the shared contract; anything else gets a generic line (no raw exception text).
        Status.Text = error is SongException ? error.Message : $"Error inesperado ({error.GetType().Name}).";
    }

    internal async Task GenerateAsync(bool refine)
    {
        Busy(true);
        Status.Foreground = Muted;
        Status.Text = refine ? "Refinando el borrador…" : "Generando el borrador…";
        try
        {
            Current = await service.RunAsync(BuildRequest(refine));
            Status.Text = $"{(Current.Refined ? "Borrador refinado" : "Borrador IA")} \"{Current.SongName}\" guardado en {Current.OutPath} ({Current.Provider}, {Current.Model}, {Current.Attempts} intento{(Current.Attempts == 1 ? "" : "s")}). Sin investigar: pruébalo de oído.";
            RenderPreview(Current.Spec);
        }
        catch (Exception error)
        {
            ShowError(error);
        }
        finally
        {
            Busy(false);
        }
    }

    internal void RenderPreview(JsonObject spec)
    {
        Preview.Children.Clear();
        var song = spec["songs"]![0]!.AsObject();
        Preview.Children.Add(new TextBlock { Text = $"{song["name"]} · {song["song"]} · {song["bpm"]} BPM", FontWeight = FontWeight.SemiBold });
        foreach (var (module, block) in song["blocks"]!.AsObject())
        {
            var parameters = string.Join(", ", (block!["params"] as JsonObject ?? []).Select(p => $"{p.Key} {p.Value}"));
            Preview.Children.Add(new TextBlock { Text = $"{module}  {block["effect"]}  {(block["on"]!.GetValue<bool>() ? "on" : "off")}  {parameters}", Foreground = block["on"]!.GetValue<bool>() ? Brushes.White : Muted });
        }
        foreach (var (id, scene) in song["scenes"] as JsonObject ?? [])
            Preview.Children.Add(new TextBlock { Text = $"Escena {id}: {scene!["label"]}", Foreground = Muted });
        foreach (var note in spec["notes"] as JsonArray ?? [])
            Preview.Children.Add(new TextBlock { Text = note!.GetValue<string>(), Foreground = Muted, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>Build the .prst of the current draft (same validation as the generator) and hand it to the editor library.</summary>
    internal void OpenInEditor()
    {
        if (Current is null) return;
        try
        {
            var song = Current.Spec["songs"]![0]!.AsObject();
            var (bytes, _) = SongBuilder.BuildSong(song, Draft.Author);
            openInEditor?.Invoke(bytes, $"{song["file"]!.GetValue<string>()}.prst");
            Status.Foreground = Muted;
            Status.Text = $"\"{Current.SongName}\" abierto en el editor. Enviarlo al pedal requiere la conexión con la GP-200.";
        }
        catch (Exception error)
        {
            ShowError(error);
        }
    }

    internal string PromptText() => service.PromptFor(BuildRequest(refine: false) with { Provider = "prompt", ResponseText = null });

    async Task CopyPromptAsync()
    {
        try
        {
            string text = PromptText();
            if (GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
            ProviderBox.SelectedItem = "prompt";
            Status.Foreground = Muted;
            Status.Text = $"Prompt copiado ({text.Length / 1024} KB). Pégalo en cualquier chat y pega la respuesta arriba; luego pulsa Generar.";
        }
        catch (Exception error)
        {
            ShowError(error);
        }
    }

    async Task BrowseAudioAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Audio de referencia",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Audio") { Patterns = ["*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.ogg"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) AudioBox.Text = path;
    }
}
