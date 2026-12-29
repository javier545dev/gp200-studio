using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>
/// Port of Goaltoday's FxLabWindow: installs a .fxlab effect package into one FX Lab destination of the pedal.
/// Same operations, checks and limits as upstream (FxLabService); the Mac adds the connection and live-edit guards.
/// </summary>
internal sealed class FxLabAreaWindow : AreaWindow
{
    readonly IFxLabHost host;
    readonly ListBox list = new() { Name = "FxLabList" };
    readonly TextBox filter = new() { Name = "FxLabFilter" };
    readonly CheckBox compatible = new() { Name = "FxLabAvailableOnly", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock file = new() { Name = "FxLabFile", FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock details = new() { Name = "FxLabDetails", FontSize = 12, Margin = new Thickness(0, 3, 0, 0), Foreground = UiTheme.Text3 };
    readonly TextBlock status = new() { Name = "FxLabStatus", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock count = new() { Name = "FxLabCount", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Foreground = UiTheme.Text2 };
    readonly TextBlock empty = new()
    {
        Name = "FxLabEmpty", FontSize = 12.5, Foreground = UiTheme.Text3, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24), IsHitTestVisible = false,
    };
    readonly ProgressBar progress = new() { Name = "FxLabProgress", Margin = new Thickness(0, 0, 0, 10), IsVisible = false, Minimum = 0 };
    readonly Button browse = new() { Name = "FxLabBrowse" };
    readonly Button refresh = new() { Name = "FxLabRefresh" };
    readonly Button load = AreaKit.Primary(new Button { Name = "FxLabInstall" });
    IReadOnlyList<FxLabSlot> targets = [];
    FxLabPackage? package;
    bool busy;
    Task pending = Task.CompletedTask;

    static string NotConnected => MacText.T("Conecta la GP-200 para usar FX Lab.");
    static string LiveBusy => MacText.T("Espera a que termine la edición en vivo.");

    /// <summary>Completes when the last started read, file choice or install has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal FxLabAreaWindow(IFxLabHost host, bool readOnOpen = true)
        : base("FX Lab", MacText.T("Instala un paquete .fxlab en uno de los destinos FX Lab de la pedalera."), 780, 646)
    {
        this.host = host;
        Title = MacText.T("Cargar FX Lab"); // window list name; the header shows the short title
        MinWidth = 660; MinHeight = 520;

        refresh.Content = MacText.T("Actualizar");
        browse.Content = MacText.T("Examinar…");
        load.Content = MacText.T("Instalar efecto");
        compatible.Content = MacText.T("Solo disponibles");
        filter.Watermark = MacText.T("Buscar");
        // Selected destination in amber, like the rest of the editor.
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, UiTheme.AccentBg) },
        });
        AddHeaderAction(refresh);

        // What you install: the package card.
        file.Text = MacText.T("Elige un archivo .fxlab");
        details.Text = MacText.T("Instala solo paquetes de fuentes de confianza.");
        var packageRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var labels = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(file);
        labels.Children.Add(details);
        packageRow.Children.Add(labels);
        browse.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(browse, 1);
        packageRow.Children.Add(browse);

        // Where it goes: search, filter, column titles and the destinations.
        var tools = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        tools.Children.Add(filter);
        compatible.Margin = new Thickness(14, 0, 12, 0);
        Grid.SetColumn(compatible, 1);
        tools.Children.Add(compatible);
        var countChip = AreaKit.ChipBorder(count);
        Grid.SetColumn(countChip, 2);
        tools.Children.Add(countChip);
        var header = Row(MacText.T("Destino"), MacText.T("Instalado"), MacText.T("Capacidad"), MacText.T("Estado"), UiTheme.Text3, header: true);
        header.Margin = new Thickness(15, 0, 26, 6); // list border 1 + padding 4 + item padding 10
        var listArea = new Grid();
        listArea.Children.Add(list);
        listArea.Children.Add(empty);
        var targetsCard = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        DockPanel.SetDock(header, Dock.Top);
        targetsCard.Children.Add(tools);
        targetsCard.Children.Add(header);
        targetsCard.Children.Add(listArea);

        // The action, right-aligned at the end of the destinations card.
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        footer.Children.Add(progress);
        footer.Children.Add(AreaKit.Actions(right: true, load));
        DockPanel.SetDock(footer, Dock.Bottom);
        targetsCard.Children.Insert(0, footer);

        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
        void Place(Control child, int row) { Grid.SetRow(child, row); page.Children.Add(child); }
        Place(AreaKit.SectionLabel(MacText.T("Paquete")), 0);
        var packagePanel = AreaKit.Panel(packageRow);
        packagePanel.Margin = new Thickness(0, 8, 0, 16);
        Place(packagePanel, 1);
        Place(AreaKit.SectionLabel(MacText.T("Destinos")), 2);
        var targetsPanel = AreaKit.Panel(targetsCard);
        targetsPanel.Margin = new Thickness(0, 8, 0, 0);
        Place(targetsPanel, 3);
        Body = page;
        UseStatus(status);
        ShowConnection();

        // TextChanged is raised later by the dispatcher; the property change filters at once.
        filter.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Fill(); };
        compatible.IsCheckedChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) => Enable();
        refresh.Click += (_, _) => pending = RefreshAsync();
        browse.Click += (_, _) => pending = ChooseAsync();
        load.Click += (_, _) => pending = InstallAsync();
        // Upstream: the window cannot close while it reads or writes the pedal.
        Closing += (_, e) => { if (busy) e.Cancel = true; };

        Enable();
        Fill();
        if (readOnOpen) pending = RefreshAsync();
    }

    static Grid Row(string destination, string installed, string capacity, string state, IBrush color, bool header = false)
    {
        var grid = new Grid();
        foreach (var width in new[] { new GridLength(1.35, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(94), new GridLength(102) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        foreach (string value in new[] { destination, installed, capacity, state })
        {
            int index = grid.Children.Count;
            var text = new TextBlock
            {
                Text = value, FontSize = header ? 11 : 12, Margin = new Thickness(0, 2, 6, 2), TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal, Foreground = UiTheme.Text,
            };
            ToolTip.SetTip(text, value);
            if (header || index == 2) text.Foreground = UiTheme.Text3;
            else if (index == 3) text.Foreground = color;
            Grid.SetColumn(text, index);
            grid.Children.Add(text);
        }
        return grid;
    }

    void Message(string text, bool error = false)
    {
        status.Foreground = error ? UiTheme.Danger : UiTheme.Accent;
        status.Text = text;
    }

    void Enable()
    {
        browse.IsEnabled = refresh.IsEnabled = filter.IsEnabled = list.IsEnabled = compatible.IsEnabled = !busy;
        load.IsEnabled = !busy && package is not null && list.SelectedItem is ListBoxItem { IsEnabled: true, Tag: FxLabSlot };
    }

    void Fill()
    {
        list.Items.Clear();
        string query = (filter.Text ?? "").Trim();
        foreach (var t in targets)
        {
            if (!(t.Label + " " + t.CurrentName).Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            bool fits = package is null || t.Fits(package);
            bool same = package is not null && t.CurrentId == package.IdFor(t.Key);
            bool available = fits && !t.Disabled && !t.InUse && !same;
            if (compatible.IsChecked == true && !available) continue;
            string state = t.Disabled ? MacText.T("Bloqueado") : t.InUse ? MacText.T("En uso") : same ? MacText.T("Instalado") :
                !fits ? MacText.T("Sin espacio") : t.CurrentId is not null ? MacText.T("Reemplazar") : MacText.T("Disponible");
            list.Items.Add(new ListBoxItem
            {
                Tag = t, IsEnabled = available, Opacity = available ? 1 : 0.68,
                Content = Row(t.Label, t.CurrentName ?? (t.Disabled ? "—" : "Stock"), $"{t.Capacity:N0} B", state,
                    available && t.CurrentId is null ? UiTheme.Live : UiTheme.Accent),
            });
        }
        count.Text = $"{list.Items.Count} / {targets.Count}";
        empty.IsVisible = list.Items.Count == 0;
        empty.Text = targets.Count > 0 ? MacText.T("Ningún destino coincide con la búsqueda. Borra el texto o desmarca Solo disponibles.")
            : busy ? MacText.T("Leyendo la pedalera…")
            : host.Connected ? MacText.T("Pulsa Actualizar para leer los destinos FX Lab.")
            : MacText.T("Conecta la GP-200 y pulsa Actualizar para leer los destinos FX Lab.");
        Enable();
    }

    void ShowConnection() =>
        SetChip(host.Connected ? MacText.T("GP-200 conectada") : MacText.T("GP-200 desconectada"), host.Connected);

    async Task ChooseAsync()
    {
        if (busy) return;
        string? path;
        try { path = await host.PickPackageAsync(this); }
        catch (Exception error) { Message(error.Message, true); return; }
        if (path is null) return;
        package = null;
        try
        {
            package = FxLabPackage.Open(path);
            file.Text = $"{package.Name}   ·   {package.FileName}";
            ToolTip.SetTip(file, package.FileName);
            details.Text = $"{MacText.T("Capacidad necesaria")}   {package.Stored:N0} B";
            Message(targets.Count == 0 ? MacText.T("Actualiza para leer la pedalera.") :
                MacText.T("Elige un destino. El cambio afecta a todos los presets."));
        }
        catch (Exception error)
        {
            file.Text = Path.GetFileName(path);
            ToolTip.SetTip(file, null);
            details.Text = "";
            Message(error.Message, true);
        }
        Fill();
    }

    async Task RefreshAsync(string? success = null)
    {
        ShowConnection();
        if (!host.Connected)
        {
            targets = [];
            Fill();
            Message((success is null ? "" : success + " ") + NotConnected, true);
            return;
        }
        busy = true;
        targets = [];
        Fill();
        Message(MacText.T("Leyendo la pedalera…"));
        try
        {
            targets = await host.ReadAsync();
            Message(success ?? MacText.T("El preset activo reserva sus efectos también en bypass."));
        }
        catch (Exception error) { Message((success is null ? "" : success + " ") + error.Message, true); }
        finally
        {
            busy = false;
            Fill();
        }
    }

    /// <summary>Refuses (with the reason shown) when the pedal is gone or a live edit is being sent.</summary>
    bool Refused()
    {
        if (!host.Connected) Message(NotConnected, true);
        else if (host.Busy) Message(LiveBusy, true);
        else return false;
        return true;
    }

    async Task InstallAsync()
    {
        if (busy || package is null || list.SelectedItem is not ListBoxItem { IsEnabled: true, Tag: FxLabSlot target }) return;
        if (Refused()) return;
        var source = package;
        string effects = $"{target.Label}\n{target.CurrentName ?? "Stock"}   →   {source.Name}\n\n";
        string confirm = MacText.T("El cambio es global. Los presets y escenas que usen el efecto anterior podrían dejar de cargarse correctamente. Un corte de corriente puede perder el efecto. Mantén la pedalera conectada y en reposo. ¿Instalar?");
        busy = true;
        Enable();
        bool accepted;
        try { accepted = await host.ConfirmAsync(this, effects + confirm); }
        catch (Exception error) { Message(error.Message, true); accepted = false; }
        finally { busy = false; Enable(); }
        if (!accepted || Refused()) return;

        busy = true;
        Enable();
        progress.Value = 0;
        progress.Maximum = source.Length;
        progress.IsVisible = true;
        Message(MacText.T("Verificando el destino…"));
        string? done = null;
        try
        {
            await host.InstallAsync(source, target, at => OnUi(() =>
            {
                progress.Value = at;
                Message(at == source.Length ? MacText.T("Validando, guardando y verificando…") :
                    $"{MacText.T("Transfiriendo")} {at * 100L / source.Length}%");
            }));
            done = $"{source.Name} {MacText.T("instalado y verificado en")} {target.Key:000}.";
        }
        catch (Exception error)
        {
            // Upstream: after a failed install the destinations are unknown until the next read.
            targets = [];
            Fill();
            Message(error.Message, true);
        }
        finally { progress.IsVisible = false; }

        string? after = null;
        try { await host.AfterPedalWriteAsync(); }
        catch (Exception error) { after = error.Message; }
        busy = false;
        if (done is not null) await RefreshAsync(after is null ? done : done + " " + after);
        else
        {
            if (after is not null) Message(status.Text + " " + after, true);
            Fill();
        }
    }

    static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }
}
