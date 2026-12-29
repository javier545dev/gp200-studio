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
internal sealed class FxLabAreaWindow : Window
{
    readonly IFxLabHost host;
    readonly ListBox list = new() { Name = "FxLabList", MinHeight = 140, BorderThickness = new Thickness(0), Background = UiTheme.Bg };
    readonly TextBox filter = new() { Name = "FxLabFilter", MinWidth = 180, VerticalContentAlignment = VerticalAlignment.Center };
    readonly CheckBox compatible = new() { Name = "FxLabAvailableOnly", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
    readonly TextBlock file = new() { Name = "FxLabFile", FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock details = new() { Name = "FxLabDetails", FontSize = 12, Margin = new Thickness(0, 4, 0, 0), Foreground = UiTheme.Text3 };
    readonly TextBlock status = new() { Name = "FxLabStatus", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock count = new() { Name = "FxLabCount", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Foreground = UiTheme.Text3 };
    readonly ProgressBar progress = new() { Name = "FxLabProgress", Height = 4, Margin = new Thickness(0, 10), IsVisible = false, Foreground = UiTheme.Accent, Minimum = 0 };
    readonly Button browse = new() { Name = "FxLabBrowse" };
    readonly Button refresh = new() { Name = "FxLabRefresh" };
    readonly Button load = new() { Name = "FxLabInstall" };
    IReadOnlyList<FxLabSlot> targets = [];
    FxLabPackage? package;
    bool busy;
    Task pending = Task.CompletedTask;

    static string NotConnected => MacText.T("Conecta la GP-200 para usar FX Lab.");
    static string LiveBusy => MacText.T("Espera a que termine la edición en vivo.");

    /// <summary>Completes when the last started read, file choice or install has finished (tests await it).</summary>
    internal Task Idle() => pending;

    internal FxLabAreaWindow(IFxLabHost host, bool readOnOpen = true)
    {
        this.host = host;
        Title = MacText.T("Cargar FX Lab");
        Width = 780; MinWidth = 660; Height = 646; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Surface1;
        Foreground = UiTheme.Text;
        FontSize = 13;

        refresh.Content = MacText.T("Actualizar");
        browse.Content = MacText.T("Examinar…");
        load.Content = MacText.T("Instalar efecto");
        compatible.Content = MacText.T("Solo disponibles");
        foreach (var button in new[] { refresh, browse })
        {
            button.Background = UiTheme.Surface3;
            button.Foreground = UiTheme.Text;
            button.BorderBrush = UiTheme.Line2;
            button.BorderThickness = new Thickness(1);
            button.CornerRadius = UiTheme.RadiusSmall;
        }
        load.Background = UiTheme.Accent;
        load.Foreground = UiTheme.AccentInk;
        load.FontWeight = FontWeight.SemiBold;
        load.Padding = new Thickness(18, 8);
        load.Margin = new Thickness(16, 0, 0, 0);
        load.CornerRadius = UiTheme.RadiusSmall;
        // Selected destination in amber, like the rest of the editor.
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, UiTheme.AccentBg) },
        });

        var panel = new DockPanel { Margin = new Thickness(18) };
        Content = panel;
        void Docked(Control child, Dock side) { DockPanel.SetDock(child, side); panel.Children.Add(child); }

        var top = new StackPanel();
        Docked(top, Dock.Top);
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(refresh, Dock.Right);
        title.Children.Add(refresh);
        title.Children.Add(new TextBlock { Text = "FX Lab", FontSize = 20, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(title);

        file.Text = MacText.T("Elige un archivo .fxlab");
        details.Text = MacText.T("Instala solo paquetes de fuentes de confianza.");
        var packageRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        browse.VerticalAlignment = VerticalAlignment.Center;
        packageRow.Children.Add(browse);
        var labels = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        labels.Children.Add(file);
        labels.Children.Add(details);
        packageRow.Children.Add(labels);
        top.Children.Add(new Border
        {
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
            Padding = new Thickness(14), CornerRadius = UiTheme.Radius, Child = packageRow,
        });

        var tools = new DockPanel { Margin = new Thickness(0, 12, 0, 10) };
        DockPanel.SetDock(count, Dock.Right);
        tools.Children.Add(count);
        DockPanel.SetDock(compatible, Dock.Right);
        tools.Children.Add(compatible);
        var search = new TextBlock { Text = MacText.T("Buscar"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = UiTheme.Text2 };
        DockPanel.SetDock(search, Dock.Left);
        tools.Children.Add(search);
        tools.Children.Add(filter);
        top.Children.Add(tools);
        var header = Row(MacText.T("Destino"), MacText.T("Instalado"), MacText.T("Capacidad"), MacText.T("Estado"), UiTheme.Text3, header: true);
        header.Margin = new Thickness(12, 0, 26, 6);
        top.Children.Add(header);

        var actions = new DockPanel();
        DockPanel.SetDock(load, Dock.Right);
        actions.Children.Add(load);
        actions.Children.Add(status);
        Docked(actions, Dock.Bottom);
        Docked(progress, Dock.Bottom);
        panel.Children.Add(new Border { Child = list, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1), CornerRadius = UiTheme.Radius, ClipToBounds = true });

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
                Tag = t, IsEnabled = available, Opacity = available ? 1 : 0.68, Padding = new Thickness(12, 4),
                Content = Row(t.Label, t.CurrentName ?? (t.Disabled ? "—" : "Stock"), $"{t.Capacity:N0} B", state,
                    available && t.CurrentId is null ? UiTheme.Live : UiTheme.Accent),
            });
        }
        count.Text = $"{list.Items.Count} / {targets.Count}";
        Enable();
    }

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
