using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>
/// Port of Goaltoday's FxLabWindow: installs a .fxlab effect package into one FX Lab destination of the pedal.
/// Same operations, checks and limits as upstream (FxLabService); the Mac adds the connection and live-edit guards.
/// </summary>
internal sealed class FxLabAreaWindow : AreaView
{
    internal override bool IsBusy => busy;

    readonly IFxLabHost host;
    readonly ListBox list = new() { Name = "FxLabList", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0) };
    readonly TextBox filter = new() { Name = "FxLabFilter" };
    readonly ToggleButton compatible = AreaKit.Toggle(MacText.T("Solo disponibles"));
    readonly TextBlock file = new() { Name = "FxLabFile", FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock details = new() { Name = "FxLabDetails", FontSize = 11.5, Margin = new Thickness(0, 3, 0, 0), Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock dsp = new() { Name = "FxLabDsp", FontSize = 11.5, Margin = new Thickness(0, 2, 0, 0), Foreground = UiTheme.Text2, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
    readonly TextBlock status = new() { Name = "FxLabStatus" };
    readonly TextBlock count = new() { Name = "FxLabCount", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Foreground = UiTheme.Text2 };
    readonly Border countChip;
    readonly Border empty = new() { Name = "FxLabEmpty", Padding = new Thickness(24) };
    readonly Button emptyRefresh = AreaKit.Primary(AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Actualizar"), "FxLabEmptyRefresh"));
    readonly ProgressBar progress = new() { Name = "FxLabProgress", IsVisible = false, Minimum = 0 };
    readonly Button browse = new() { Name = "FxLabBrowse" };
    readonly Button refresh = AreaKit.IconButton(AreaKit.ReadIcon, MacText.T("Actualizar"), "FxLabRefresh");
    readonly Button load = AreaKit.Primary(new Button { Name = "FxLabInstall" });
    IReadOnlyList<FxLabSlot> targets = [];
    FxLabPackage? package;
    bool busy;
    Task pending = Task.CompletedTask;

    /// <summary>Column widths shared by the table header and every row.</summary>
    const string Columns = "1.35*,*,94,102";

    static string NotConnected => MacText.T("Conecta la GP-200 para usar FX Lab.");
    static string LiveBusy => MacText.T("Espera a que termine la edición en vivo.");

    /// <summary>Completes when the last started read, file choice or install has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal FxLabAreaWindow(IFxLabHost host, bool readOnOpen = true)
        : base("FX Lab", MacText.T("Instala un paquete .fxlab en un destino de la pedalera"), 780, 640)
    {
        this.host = host;
        Title = MacText.T("Cargar FX Lab"); // window list name; the header shows the short title
        MinWidth = 660; MinHeight = 520;

        browse.Content = MacText.T("Examinar…");
        load.Content = MacText.T("Instalar");
        compatible.Name = "FxLabAvailableOnly";
        compatible.IsChecked = true;
        compatible.VerticalAlignment = VerticalAlignment.Center;
        filter.Watermark = MacText.T("Buscar");
        AddHeaderAction(refresh);

        // PACKAGE: file name and details on the left, Browse on the right.
        file.Text = MacText.T("Elige un archivo .fxlab");
        details.IsVisible = false;
        var packageRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var labels = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(file);
        labels.Children.Add(details);
        labels.Children.Add(dsp);
        packageRow.Children.Add(labels);
        browse.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(browse, 1);
        packageRow.Children.Add(browse);
        var notice = AreaKit.Notice(MacText.T("Instala solo paquetes de fuentes de confianza."), onBackground: true);
        notice.Margin = new Thickness(0, 16, 0, 0);

        // DESTINATIONS: the label row with the filter switch and the count, the search, then the table (the table is the card).
        var labelRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 16, 0, 6) };
        var destinationsLabel = AreaKit.SectionLabel(MacText.T("Destinos"));
        destinationsLabel.VerticalAlignment = VerticalAlignment.Center;
        labelRow.Children.Add(destinationsLabel);
        Grid.SetColumn(compatible, 1);
        labelRow.Children.Add(compatible);
        countChip = AreaKit.ChipBorder(count);
        countChip.Margin = new Thickness(10, 0, 0, 0);
        countChip.IsVisible = false;
        Grid.SetColumn(countChip, 2);
        labelRow.Children.Add(countChip);
        filter.Margin = new Thickness(0, 0, 0, 10);

        var rows = new Grid();
        rows.Children.Add(list);
        rows.Children.Add(empty);
        var tableContent = new DockPanel();
        var header = AreaKit.TableHeader(Columns, MacText.T("Destino"), MacText.T("Instalado"), MacText.T("Capacidad"), MacText.T("Estado"));
        DockPanel.SetDock(header, Dock.Top);
        tableContent.Children.Add(header);
        tableContent.Children.Add(rows);
        var table = AreaKit.TablePanel(tableContent);

        var page = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*") };
        void Place(Control child, int row) { Grid.SetRow(child, row); page.Children.Add(child); }
        Place(AreaKit.Section(MacText.T("Paquete"), packageRow), 0);
        Place(notice, 1);
        Place(labelRow, 2);
        Place(filter, 3);
        Place(table, 4);
        Body = page;
        SetFooter(progress, load);
        UseStatus(status);

        // TextChanged is raised later by the dispatcher; the property change filters at once.
        filter.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Fill(); };
        compatible.IsCheckedChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) => Enable();
        refresh.Click += (_, _) => pending = RefreshAsync();
        emptyRefresh.Click += (_, _) => pending = RefreshAsync();
        browse.Click += (_, _) => pending = ChooseAsync();
        load.Click += (_, _) => pending = InstallAsync();
        // Upstream: the window cannot close while it reads or writes the pedal.

        Enable();
        Fill();
        if (readOnOpen) pending = RefreshAsync();
    }

    /// <summary>One destination row: same columns as the table header; the state colour tells free, occupied or unavailable.</summary>
    static Grid Row(string destination, string installed, string capacity, string state, IBrush stateColor, bool available)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns) };
        foreach (string value in new[] { destination, installed, capacity, state })
        {
            int index = grid.Children.Count;
            var text = new TextBlock
            {
                Text = value, FontSize = 12, Margin = new Thickness(0, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = !available ? UiTheme.Text3 : index == 2 ? UiTheme.Text2 : index == 3 ? stateColor : UiTheme.Text,
            };
            ToolTip.SetTip(text, value);
            Grid.SetColumn(text, index);
            grid.Children.Add(text);
        }
        return grid;
    }

    /// <summary>Status bar text: tx2, danger only for a real error (being offline or busy is not one).</summary>
    void Message(string text, bool error = false) => SetStatus(text, error);

    void Enable()
    {
        browse.IsEnabled = refresh.IsEnabled = filter.IsEnabled = list.IsEnabled = compatible.IsEnabled = !busy;
        emptyRefresh.IsEnabled = !busy && host.Connected;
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
                Tag = t, IsEnabled = available,
                Content = Row(t.Label, t.CurrentName ?? (t.Disabled ? "—" : "Stock"), $"{t.Capacity:N0} B", state,
                    t.CurrentId is null ? UiTheme.Live : UiTheme.Text2, available),
            });
        }
        count.Text = $"{list.Items.Count} / {targets.Count}";
        countChip.IsVisible = targets.Count > 0;
        empty.IsVisible = list.Items.Count == 0;
        empty.Child = targets.Count > 0
            ? AreaKit.Empty(Icons.FxLab, MacText.T("Ningún destino coincide"), MacText.T("Borra la búsqueda o desactiva Solo disponibles."))
            : busy ? AreaKit.Empty(Icons.FxLab, MacText.T("Leyendo la pedalera…"), MacText.T("Los destinos FX Lab aparecen al terminar."))
            : AreaKit.Empty(Icons.FxLab, MacText.T("Ningún destino leído"),
                host.Connected ? MacText.T("Pulsa Actualizar para leer los destinos FX Lab.") : MacText.T("Conecta la GP-200 y actualiza."), emptyRefresh);
        Enable();
    }

    async Task ChooseAsync()
    {
        if (busy) return;
        string? path;
        try { path = await host.PickPackageAsync(OwnerWindow); }
        catch (Exception error) { Message(error.Message, true); return; }
        if (path is null) return;
        package = null;
        try
        {
            package = FxLabPackage.Open(path);
            file.Text = $"{package.Name}   ·   {package.FileName}";
            ToolTip.SetTip(file, package.FileName);
            details.Text = $"{MacText.T("Capacidad necesaria")}   {package.Stored:N0} B";
            details.IsVisible = true;
            dsp.Text = FxLabReport.Text(package.PeakDspPercent);
            dsp.IsVisible = true;
            Message(targets.Count == 0 ? MacText.T("Actualiza para leer la pedalera.") :
                MacText.T("Elige un destino. El cambio afecta a todos los presets."));
        }
        catch (Exception error)
        {
            file.Text = Path.GetFileName(path);
            ToolTip.SetTip(file, null);
            details.Text = "";
            details.IsVisible = false;
            dsp.IsVisible = false;
            Message(error.Message, true);
        }
        Fill();
    }

    async Task RefreshAsync(string? success = null)
    {
        if (!host.Connected)
        {
            targets = [];
            Fill();
            Message((success is null ? "" : success + " ") + NotConnected);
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
        if (!host.Connected) Message(NotConnected);
        else if (host.Busy) Message(LiveBusy);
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
        try { accepted = await host.ConfirmAsync(OwnerWindow, effects + confirm); }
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
