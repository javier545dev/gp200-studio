// Our own panel (not a Goaltoday port): AI draft of a song preset, refine, preview and open in the editor.
// odd/tasks/studio-ai-area.md S1: an area view of the rail ("IA"), shown in the main window like the other areas.
// roadmap-songs-live.md S7: renamed from AiDraftWindow; its state lives in an AiAreaSession owned by the window, so leaving
// the area and coming back keeps the form, the draft preview and a generation in progress.
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Gp200.Ai.Providers;
using Gp200.Ai.Song;

namespace Gp200.Replica;

internal class AiAreaView : AreaView
{
    /// <summary>Rail key of the area.</summary>
    internal const string WindowKey = "AiDraftWindow";

    static readonly IBrush Panel = UiTheme.Surface2;
    static readonly IBrush Muted = UiTheme.Text2;
    static readonly IBrush ErrorBrush = UiTheme.Danger;
    static readonly string[] ProviderIds = ["gemini", "claude", "openai", "prompt"];

    readonly AiDraftService service;
    readonly AiAreaSession session;
    readonly Func<DraftRequest, Task<DraftResult>>? run;
    readonly string songsDirectory;
    readonly Action<byte[], string>? openInEditor;
    internal Action<byte[], string, System.Text.Json.Nodes.JsonObject>? OpenSongInEditor { get; init; }

    internal readonly TextBox RequestBox = new() { Watermark = MacText.T("Canción - Artista (p. ej. Robbers - The 1975)") };
    internal readonly ComboBox ProviderBox = new() { ItemsSource = ProviderIds, SelectedIndex = 0, MinWidth = 140 };
    internal readonly TextBox ModelBox = new() { Watermark = MacText.T("modelo (vacío = predeterminado)"), MinWidth = 220 };
    internal readonly TextBox KeyBox = new() { Watermark = MacText.T("clave API (vacío = variable de entorno)"), PasswordChar = '•', MinWidth = 260 };
    internal readonly TextBox AudioBox = new() { Watermark = MacText.T("archivo de audio (opcional)"), MinWidth = 260 };
    internal readonly TextBox YoutubeBox = new() { Watermark = MacText.T("enlace de YouTube (solo Gemini)"), MinWidth = 260 };
    internal readonly TextBox SectionBox = new() { Watermark = MacText.T("sección m:ss-m:ss"), MinWidth = 140 };
    internal readonly TextBox ResponseBox = new() { Watermark = MacText.T("Modo prompt: pega aquí la respuesta del chat"), AcceptsReturn = true, Height = 90, TextWrapping = TextWrapping.Wrap };
    internal readonly TextBox FeedbackBox = new() { Watermark = MacText.T("Refinar: p. ej. más oscuro, menos chorus") };
    internal readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Muted };
    internal readonly StackPanel Preview = new() { Spacing = 2 };
    internal readonly Button GenerateButton = new() { Content = MacText.T("Generar") };
    internal readonly Button RefineButton = new() { Content = MacText.T("Refinar"), IsEnabled = false };
    internal readonly Button PromptButton = new() { Content = MacText.T("Copiar prompt") };
    internal readonly Button OpenButton = new() { Content = MacText.T("Abrir en el editor"), IsEnabled = false };

    internal DraftResult? Current => session.Current;

    /// <param name="session">Shared state of the area (the main window passes its own); a standalone view gets a private one.</param>
    /// <param name="run">Replaces the service call (tests: a generation that waits).</param>
    internal AiAreaView(AiDraftService? service = null, string? songsDirectory = null, Action<byte[], string>? openInEditor = null,
        Func<DraftRequest, Task<DraftResult>>? run = null, AiAreaSession? session = null)
        : base(MacText.T("Preset con IA"), MacText.T("Genera un borrador de preset a partir de una canción. Pruébalo de oído."), 860, 760)
    {
        this.service = service ?? new AiDraftService();
        this.session = session ?? new AiAreaSession();
        this.run = run;
        this.songsDirectory = songsDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GP200 AI drafts");
        this.openInEditor = openInEditor;
        Title = MacText.T("Preset con IA");

        var browse = new Button { Content = MacText.T("Elegir audio…") };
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
                Label(MacText.T("Canción")), RequestBox,
                Line(Label(MacText.T("Proveedor")), ProviderBox, ModelBox, KeyBox),
                Line(AudioBox, browse, SectionBox),
                YoutubeBox,
                new TextBlock { Text = MacText.T("Gemini escucha el audio; con todos los proveedores el audio se mide con código y los números van en el prompt."), Foreground = Muted, TextWrapping = TextWrapping.Wrap },
                ResponseBox,
                Line(GenerateButton, PromptButton),
                Line(FeedbackBox, RefineButton),
                Status,
                new Border { Background = Panel, Padding = new Thickness(10), CornerRadius = new CornerRadius(8), Child = new ScrollViewer { Content = Preview, MaxHeight = 260 } },
                OpenButton,
            },
        };
        FeedbackBox.MinWidth = 420;
        AreaKit.Primary(GenerateButton);
        AreaKit.Primary(OpenButton);
        ScrollBody(form);
        SetFooter(null, OpenButton);
        UseStatus(Status);

        // Restore what the session remembers, then keep it up to date (restoring first: the defaults must not overwrite it).
        Restore();
        Track(RequestBox, v => this.session.Request = v);
        Track(ModelBox, v => this.session.Model = v);
        Track(KeyBox, v => this.session.ApiKey = v);
        Track(AudioBox, v => this.session.Audio = v);
        Track(YoutubeBox, v => this.session.Youtube = v);
        Track(SectionBox, v => this.session.Section = v);
        Track(ResponseBox, v => this.session.Response = v);
        Track(FeedbackBox, v => this.session.Feedback = v);
        ProviderBox.SelectionChanged += (_, _) => this.session.Provider = ProviderBox.SelectedItem as string ?? "";
        this.session.Changed += Sync;
        Left += () => this.session.Changed -= Sync; // a view left behind stops listening
        Sync();
    }

    void Restore()
    {
        void Put(TextBox box, string value) { if (value.Length > 0) box.Text = value; }
        Put(RequestBox, session.Request);
        Put(ModelBox, session.Model);
        Put(KeyBox, session.ApiKey);
        Put(AudioBox, session.Audio);
        Put(YoutubeBox, session.Youtube);
        Put(SectionBox, session.Section);
        Put(ResponseBox, session.Response);
        Put(FeedbackBox, session.Feedback);
        if (Array.IndexOf(ProviderIds, session.Provider) is >= 0 and var index) ProviderBox.SelectedIndex = index;
    }

    static void Track(TextBox box, Action<string> store) =>
        box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) store(box.Text ?? ""); };

    DraftResult? previewed;

    /// <summary>Paints the view from the session: status, buttons and the preview of the last draft.</summary>
    void Sync()
    {
        Status.Foreground = session.StatusIsError ? ErrorBrush : Muted;
        Status.Text = session.StatusText;
        GenerateButton.IsEnabled = PromptButton.IsEnabled = !session.Busy;
        RefineButton.IsEnabled = OpenButton.IsEnabled = !session.Busy && Current is not null;
        if (ReferenceEquals(previewed, Current)) return;
        previewed = Current;
        if (Current is not null) RenderPreview(Current.Spec);
        else Preview.Children.Clear();
    }

    void Say(string text, bool error = false) => session.SetStatus(text, error);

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
        RefineSpecPath = refine ? session.Current?.OutPath : null,
        ResponseText = Value(ResponseBox),
        SongsDirectory = songsDirectory,
    };

    void ShowError(Exception error)
    {
        Say(ErrorText(error), error: true);
    }

    // SongException messages are part of the shared contract; anything else gets a generic line (no raw exception text).
    static string ErrorText(Exception error) => error is SongException ? error.Message : $"{MacText.T("Error inesperado")} ({error.GetType().Name}).";

    /// <summary>
    /// Generates (or refines) the draft. The session owns the run: leaving the area does not stop it, and the view shown when
    /// it ends paints the result.
    /// </summary>
    internal Task GenerateAsync(bool refine) => session.GenerateAsync(
        refine ? MacText.T("Refinando el borrador…") : MacText.T("Generando el borrador…"),
        () => run is not null ? run(BuildRequest(refine)) : service.RunAsync(BuildRequest(refine)),
        result => $"{MacText.T(result.Refined ? "Borrador refinado" : "Borrador IA")} \"{result.SongName}\" {MacText.T("guardado en")} {result.OutPath} ({result.Provider}, {result.Model}, {result.Attempts} {MacText.T(result.Attempts == 1 ? "intento" : "intentos")}). {MacText.T("Sin investigar: pruébalo de oído.")}",
        ErrorText);

    internal void RenderPreview(JsonObject spec)
    {
        Preview.Children.Clear();
        var song = spec["songs"]![0]!.AsObject();
        Preview.Children.Add(new TextBlock { Text = $"{song["name"]} · {song["song"]} · {song["bpm"]} BPM", FontWeight = FontWeight.SemiBold });
        foreach (var (module, block) in song["blocks"]!.AsObject())
        {
            var parameters = string.Join(", ", (block!["params"] as JsonObject ?? []).Select(p => $"{p.Key} {p.Value}"));
            Preview.Children.Add(new TextBlock { Text = $"{module}  {block["effect"]}  {(block["on"]!.GetValue<bool>() ? "on" : "off")}  {parameters}", Foreground = block["on"]!.GetValue<bool>() ? UiTheme.Text : Muted });
        }
        foreach (var (id, scene) in song["scenes"] as JsonObject ?? [])
            Preview.Children.Add(new TextBlock { Text = $"{MacText.T("Escena")} {id}: {scene!["label"]}", Foreground = Muted });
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
            string fileName = $"{song["file"]!.GetValue<string>()}.prst";
            if (OpenSongInEditor is not null) OpenSongInEditor(bytes, fileName, song);
            else openInEditor?.Invoke(bytes, fileName);
            Say($"\"{Current.SongName}\" {MacText.T("abierto en el editor. Enviarlo al pedal requiere la conexión con la GP-200.")}");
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
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
            ProviderBox.SelectedItem = "prompt";
            Say($"{MacText.T("Prompt copiado")} ({text.Length / 1024} KB). {MacText.T("Pégalo en cualquier chat y pega la respuesta arriba; luego pulsa Generar.")}");
        }
        catch (Exception error)
        {
            ShowError(error);
        }
    }

    async Task BrowseAudioAsync()
    {
        var files = await OwnerWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = MacText.T("Audio de referencia"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Audio") { Patterns = ["*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.ogg"] }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) AudioBox.Text = path;
    }
}

/// <summary>
/// Old name of <see cref="AiAreaView"/>, kept so code outside the AI surfaces (EditorWindow's rail key, LanguageTests) still
/// compiles; remove once those references say AiAreaView. The rail key value stays "AiDraftWindow".
/// </summary>
internal sealed class AiDraftWindow(AiDraftService? service = null, string? songsDirectory = null, Action<byte[], string>? openInEditor = null)
    : AiAreaView(service, songsDirectory, openInEditor);
