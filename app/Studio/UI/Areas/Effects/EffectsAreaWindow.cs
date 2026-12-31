// "Efectos" rail area (odd/tasks/effects-area.md S1-S5): the whole effect catalog grouped by type, a search box across
// types, the source mark of each model (as the effect picker shows it) and a card with the selected model's parameters.
// "Usar en el bloque" applies the model to the block of its type through the picker's model change path.
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>What the "Efectos" view needs from the editor (and tests replace).</summary>
internal interface IEffectsHost
{
    /// <summary>The models of one block type, the same list the effect picker shows.</summary>
    IReadOnlyList<AlgorithmInfo> Models(byte module);
    /// <summary>Source of a model from the firmware detection (the picker's mark).</summary>
    PickerMark Mark(AlgorithmInfo model);
    /// <summary>Why the list is catalog-only (Custom not detected), or null.</summary>
    string? Note { get; }
    /// <summary>Model code the open preset holds in <paramref name="module"/>, or null when no preset is open.</summary>
    uint? CurrentCode(byte module);
    /// <summary>Applies <paramref name="model"/> to the block of <paramref name="module"/> and shows the editor with it selected.</summary>
    Task ApplyAsync(byte module, AlgorithmInfo model);
}

/// <summary>One entry of the type list: "Todos" (null module) or one block type, with its model count.</summary>
internal sealed record EffectsType(byte? Module, string Label, int Count);

internal sealed class EffectsAreaWindow : AreaView
{
    internal const string WindowKey = "EffectsWindow";
    const string SearchPath = "M7 12.5a5.5 5.5 0 1 1 0-11 5.5 5.5 0 0 1 0 11zM11 11l3.5 3.5";

    readonly IEffectsHost host;
    readonly IReadOnlyList<AlgorithmInfo>[] models = new IReadOnlyList<AlgorithmInfo>[PresetDocument.Modules.Length];
    readonly ListBox types;
    readonly TextBox search;
    const double RowStride = 32; // row height 30 + list spacing 2
    readonly StackPanel list = new() { Spacing = 2, Margin = new Thickness(6) };
    readonly ScrollViewer listScroll;
    readonly TextBlock empty;
    readonly StackPanel card = new() { Name = "EffectsCardBody", Spacing = 10 };
    readonly Control cardEmpty;
    readonly Button use;
    readonly TextBlock useReason;
    readonly List<Border> rows = [];
    // studio-effect-artwork S1: a row gets its model's picture (under a dark shade) when it is near the visible part of the list.
    readonly EffectArtwork artwork = EffectArtwork.Shared;
    readonly Dictionary<Border, TextBlock> rowNames = [];
    readonly HashSet<Border> artTried = [];
    readonly Dictionary<Border, Border> artLayers = [];
    const int ArtFirstRows = 24;
    const double ArtMargin = 120;
    byte? typeFilter;
    (byte Module, AlgorithmInfo Model)? selected;

    internal EffectsAreaWindow(IEffectsHost host)
        : base(MacText.T("Efectos"), "", 1100, 680)
    {
        this.host = host;
        Title = MacText.T("GP-200 · Catálogo de efectos");
        MinWidth = 860;
        MinHeight = 480;
        for (byte m = 0; m < models.Length; m++) models[m] = host.Models(m);
        int total = models.Sum(m => m.Count);
        var entries = new List<EffectsType> { new(null, MacText.T("Todos"), total) };
        for (byte m = 0; m < models.Length; m++) entries.Add(new(m, PresetDocument.Modules[m], models[m].Count));
        Types = entries;
        SetSubtitle(string.Format(MacText.T("{0} modelos · {1} tipos"), total, models.Length));

        // Left: the type filter with counts.
        types = new ListBox
        {
            Name = "EffectsTypes", ItemsSource = entries, SelectedIndex = 0, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            Padding = new Thickness(4), ItemTemplate = new FuncDataTemplate<EffectsType>((type, _) => TypeRow(type)),
        };
        Avalonia.Automation.AutomationProperties.SetName(types, MacText.T("Tipo de efecto"));
        types.SelectionChanged += (_, _) =>
        {
            typeFilter = (types.SelectedItem as EffectsType)?.Module;
            Filter();
        };
        var typesPanel = AreaKit.TablePanel(new ScrollViewer { Content = types, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        // Top: search across every type.
        search = new TextBox
        {
            Name = "EffectsSearch", Watermark = MacText.T("Buscar en todos los tipos"), Height = 30, MinHeight = 30, VerticalContentAlignment = VerticalAlignment.Center,
            InnerLeftContent = new Border { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = Icons.Make(SearchPath, 13, 16, 1.6, UiTheme.Text3) },
        };
        Avalonia.Automation.AutomationProperties.SetName(search, MacText.T("Buscar en todos los tipos"));
        search.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Filter(); };

        // Centre: the models grouped by type.
        empty = new TextBlock { Name = "EffectsEmpty", Text = MacText.T("Sin resultados"), FontSize = 12, Foreground = UiTheme.Text3, Margin = new Thickness(14, 10), IsVisible = false };
        var centre = new DockPanel();
        DockPanel.SetDock(empty, Dock.Top);
        centre.Children.Add(empty);
        // Focusable so the arrows and Enter reach it (a row press focuses it), like the pedal preset list.
        listScroll = new ScrollViewer { Name = "EffectsList", Content = list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Focusable = true };
        // Tunnel: the ScrollViewer's own PageUp/PageDown/Home/End scrolling would otherwise mark the key handled first.
        listScroll.AddHandler(InputElement.KeyDownEvent, OnListKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        centre.Children.Add(listScroll);
        listScroll.ScrollChanged += (_, _) => EnsureArtwork();
        var listPanel = AreaKit.TablePanel(centre);

        // Right: the selected model's card.
        use = AreaKit.Primary(new Button { Name = "EffectsUse", Content = MacText.T("Usar en el bloque"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center });
        use.Click += async (_, _) => await UseSelectedAsync();
        useReason = new TextBlock { Name = "EffectsUseReason", FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        cardEmpty = new TextBlock
        {
            Name = "EffectsCardEmpty", Text = MacText.T("Elige un modelo para ver sus parámetros."), FontSize = 11.5, Foreground = UiTheme.Text2,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var actions = new StackPanel { Spacing = 6, Children = { use, useReason } };
        var cardDock = new DockPanel { Name = "EffectsCard" };
        DockPanel.SetDock(actions, Dock.Bottom);
        actions.Margin = new Thickness(0, 10, 0, 0);
        cardDock.Children.Add(actions);
        var cardGrid = new Grid();
        cardGrid.Children.Add(cardEmpty);
        cardGrid.Children.Add(new ScrollViewer { Content = card, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        cardDock.Children.Add(cardGrid);
        var cardPanel = AreaKit.Panel(cardDock);

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("180,12,*,12,320") };
        columns.Children.Add(typesPanel);
        Grid.SetColumn(listPanel, 2);
        columns.Children.Add(listPanel);
        Grid.SetColumn(cardPanel, 4);
        columns.Children.Add(cardPanel);

        var root = new DockPanel();
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        top.Children.Add(search);
        if (host.Note is { } note)
        {
            // S2: without Custom detected the whole list is the app catalog (the picker's note, "Solo catálogo · …").
            var notice = AreaKit.Notice(note);
            notice.Name = "EffectsNotice";
            if (notice.Child is TextBlock text) text.Name = "EffectsSourceNote";
            else notice.Child = new TextBlock { Name = "EffectsSourceNote", Text = note, FontSize = 11, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap };
            ToolTip.SetTip(notice, MacText.T("La lista es el catálogo de la app, no lo que tiene la pedalera."));
            top.Children.Add(notice);
        }
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(columns);
        Body = root;
        SetStatusHint(MacText.T("Clic: ver parámetros · doble clic: usar en el bloque"));
        Filter();
        ShowCard();
    }

    /// <summary>The type list: "Todos" first, then PRE..VOL with their model counts.</summary>
    internal IReadOnlyList<EffectsType> Types { get; }
    /// <summary>The models the list shows now, in order (type filter and search applied).</summary>
    internal IReadOnlyList<(byte Module, AlgorithmInfo Model)> Visible { get; private set; } = [];
    internal (byte Module, AlgorithmInfo Model)? Selected => selected;
    /// <summary>Rows a PageUp/PageDown moves: what the list shows at once (at least 1; 10 before the first layout).</summary>
    internal int PageSize => listScroll.Viewport.Height > 0 ? Math.Max(1, (int)(listScroll.Viewport.Height / RowStride)) : 10;

    /// <summary>Shows one type (index of <see cref="PresetDocument.Modules"/>) or every type (null).</summary>
    internal void SelectType(byte? module) => types.SelectedIndex = module is { } m ? m + 1 : 0;

    /// <summary>Selects a model and shows its card.</summary>
    internal void Select(byte module, AlgorithmInfo model)
    {
        selected = (module, model);
        foreach (var row in rows) Paint(row);
        ShowCard();
    }

    /// <summary>
    /// Up/Down/Home/End/PageUp/PageDown move the selected model over the visible rows (what a click does: show its card), Enter uses it
    /// (what a double click does). With nothing selected Down/PageDown start at the first model and Up/PageUp at the last.
    /// </summary>
    void OnListKey(object? sender, KeyEventArgs args)
    {
        if (args.Handled || args.Source is TextBox || (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta | KeyModifiers.Alt)) != 0) return;
        int count = Visible.Count;
        int at = IndexOfSelected();
        int target;
        switch (args.Key)
        {
            case Key.Down: target = at < 0 ? 0 : at + 1; break;
            case Key.Up: target = at < 0 ? count - 1 : at - 1; break;
            case Key.PageDown: target = at < 0 ? PageSize - 1 : at + PageSize; break;
            case Key.PageUp: target = at < 0 ? count - 1 : at - PageSize; break;
            case Key.Home: target = 0; break;
            case Key.End: target = count - 1; break;
            case Key.Enter:
                args.Handled = true;
                if (at >= 0) _ = UseSelectedAsync();
                return;
            default: return;
        }
        args.Handled = true;
        if (count == 0) return;
        target = Math.Clamp(target, 0, count - 1);
        var (module, model) = Visible[target];
        Select(module, model);
        if (target < rows.Count) rows[target].BringIntoView();
    }

    /// <summary>Position of the selected model in <see cref="Visible"/>, or -1 (nothing selected or filtered out).</summary>
    int IndexOfSelected()
    {
        if (selected is not { } s) return -1;
        for (int i = 0; i < Visible.Count; i++)
            if (Visible[i].Module == s.Module && ReferenceEquals(Visible[i].Model, s.Model)) return i;
        return -1;
    }

    /// <summary>"Usar en el bloque": applies the selected model through the host (no-op while disabled).</summary>
    internal async Task UseSelectedAsync()
    {
        if (selected is not { } choice || Refusal(choice.Module, choice.Model) is not null) return;
        await host.ApplyAsync(choice.Module, choice.Model);
    }

    /// <summary>Why the model cannot be used now, or null. Unverified models are read-only unless the block holds them (picker rule).</summary>
    string? Refusal(byte module, AlgorithmInfo model)
    {
        if (host.CurrentCode(module) is not { } current) return MacText.T("Abre un preset para usar este modelo.");
        if (model.Code == current) return MacText.T("El bloque ya usa este modelo.");
        if (host.Mark(model) == PickerMark.Unverified) return MacText.T("No verificado: solo lectura hasta conocer cuántos modelos de EQ tiene la pedalera.");
        return null;
    }

    static Control TypeRow(EffectsType type)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("14,*,Auto"), Height = 26 };
        if (type.Module is { } m)
            grid.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Category(m), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left });
        var label = new TextBlock { Text = type.Label, FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        var count = new TextBlock { Name = "EffectsTypeCount", Text = type.Count.ToString(CultureInfo.InvariantCulture), FontSize = 11.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(count, 2);
        grid.Children.Add(count);
        return grid;
    }

    static IBrush Category(byte module) => UiTheme.Category[Math.Min(module, (byte)(UiTheme.Category.Length - 1))];

    void Filter()
    {
        var term = search?.Text?.Trim() ?? "";
        var shown = new List<(byte, AlgorithmInfo)>();
        list.Children.Clear();
        rows.Clear();
        rowNames.Clear();
        artTried.Clear();
        artLayers.Clear();
        for (byte m = 0; m < models.Length; m++)
        {
            if (typeFilter is { } only && only != m) continue;
            var hits = models[m].Where(a => term.Length == 0 || a.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (hits.Count == 0) continue;
            list.Children.Add(GroupHeader(m, hits.Count));
            foreach (var model in hits)
            {
                shown.Add((m, model));
                var row = Row(m, model);
                rows.Add(row);
                list.Children.Add(row);
            }
        }
        Visible = shown;
        if (empty is not null) empty.IsVisible = shown.Count == 0;
        EnsureArtwork();
    }

    /// <summary>The picture layer behind a model's row, or null: no picture, or the row is not near the visible part of the list yet.</summary>
    internal Border? ArtworkOf(AlgorithmInfo model) => rows.FirstOrDefault(r => r.Tag is AlgorithmInfo a && a.Code == model.Code && a.Module == model.Module) is { } row && artLayers.TryGetValue(row, out var layer) ? layer : null;

    /// <summary>Gives the rows in (and around) the visible part of the list their picture, once each; before the first layout the first rows get it.</summary>
    void EnsureArtwork()
    {
        if (listScroll is null || rows.Count == 0) return;
        double top = listScroll.Offset.Y, height = listScroll.Viewport.Height;
        bool laidOut = height > 0 && rows.Any(r => r.Bounds.Height > 0);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            bool near = laidOut ? row.Bounds.Bottom >= top - ArtMargin && row.Bounds.Top <= top + height + ArtMargin : i < ArtFirstRows;
            if (!near || !artTried.Add(row) || row.Tag is not AlgorithmInfo model || row.Child is not Control content) continue;
            if (ArtworkBackdrop.AttachToRow(artwork, row, content, model, "EffectsArt") is { } layer)
            {
                artLayers[row] = layer;
                foreach (var mark in content.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.Name == "EffectsMark" && ReferenceEquals(t.Foreground, UiTheme.Text3)))
                    mark.Foreground = UiTheme.Text2;
                Paint(row);
            }
        }
    }

    static Control GroupHeader(byte module, int count)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8, 10, 8, 4) };
        header.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Category(module), VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock
        {
            Name = "EffectsGroupHeader", Text = string.Format(MacText.T(count == 1 ? "{0} · {1} modelo" : "{0} · {1} modelos"), PresetDocument.Modules[module], count),
            FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 0.4, Foreground = Category(module), VerticalAlignment = VerticalAlignment.Center,
        });
        return header;
    }

    Border Row(byte module, AlgorithmInfo model)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = new TextBlock { Text = model.Name, FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        grid.Children.Add(title);
        var source = host.Mark(model);
        var chip = new TextBlock
        {
            Name = "EffectsMark", Text = MarkText(source), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            Foreground = source == PickerMark.Device ? UiTheme.Accent : UiTheme.Text3,
        };
        Grid.SetColumn(chip, 1);
        grid.Children.Add(chip);
        var row = new Border
        {
            Name = "EffectsRow", Child = grid, Height = 30, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand), Tag = model, Opacity = source == PickerMark.Unverified ? 0.6 : 1,
        };
        rowNames[row] = title;
        Avalonia.Automation.AutomationProperties.SetName(row, $"{PresetDocument.Modules[module]} · {model.Name}");
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) listScroll.Focus();
        };
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Left) return;
            e.Handled = true;
            Select(module, model);
        };
        row.DoubleTapped += async (_, _) => { Select(module, model); await UseSelectedAsync(); };
        Paint(row);
        return row;
    }

    void Paint(Border row)
    {
        bool on = selected is { } s && ReferenceEquals(s.Model, row.Tag) && rows.Contains(row) && row.Tag is AlgorithmInfo;
        row.Background = on ? UiTheme.Surface3 : Brushes.Transparent;
        // The picture sits over the row's background: dim it on the selected row so the selection still reads.
        if (artLayers.TryGetValue(row, out var layer)) layer.Opacity = on ? 0.5 : 1;
        if (rowNames.TryGetValue(row, out var name)) name.Foreground = on ? UiTheme.Accent : UiTheme.Text;
    }

    /// <summary>Same texts as the effect picker's source marks.</summary>
    static string MarkText(PickerMark value) => value switch
    {
        PickerMark.Device => MacText.T("dispositivo"),
        PickerMark.Unverified => MacText.T("no verificado"),
        _ => MacText.T("catálogo"),
    };

    void ShowCard()
    {
        card.Children.Clear();
        cardEmpty.IsVisible = selected is null;
        use.IsEnabled = false;
        useReason.IsVisible = false;
        if (selected is not { } choice)
        {
            use.IsVisible = false;
            return;
        }
        var (module, model) = choice;
        use.IsVisible = true;
        var typeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        typeRow.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Category(module), VerticalAlignment = VerticalAlignment.Center });
        typeRow.Children.Add(new TextBlock { Name = "EffectsCardType", Text = PresetDocument.Modules[module], FontSize = 11, FontWeight = FontWeight.Bold, LetterSpacing = 0.4, Foreground = Category(module) });
        typeRow.Children.Add(new TextBlock { Text = MarkText(host.Mark(model)), FontSize = 10, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
        card.Children.Add(typeRow);
        card.Children.Add(new TextBlock { Name = "EffectsCardName", Text = model.Name, FontSize = 16, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap });
        card.Children.Add(AreaKit.SectionLabel(MacText.T("Parámetros")));
        if (model.Parameters.Count == 0)
            card.Children.Add(AreaKit.Hint(MacText.T(model.ParametersKnown ? "Este modelo no tiene parámetros." : "Parámetros desconocidos para este modelo.")));
        else
        {
            card.Children.Add(ParamRow(MacText.T("Nombre"), MacText.T("Rango"), MacText.T("Paso"), MacText.T("Inicial"), header: true));
            foreach (var parameter in model.Parameters.OrderBy(p => p.Slot))
            {
                var row = ParamRow(parameter.Name, RangeText(parameter), StepText(parameter), DefaultText(parameter), header: false);
                row.Name = "EffectsParam";
                card.Children.Add(row);
            }
        }
        var refusal = Refusal(module, model);
        use.IsEnabled = refusal is null;
        useReason.Text = refusal;
        useReason.IsVisible = refusal is not null;
        ToolTip.SetTip(use, refusal);
        ToolTip.SetShowOnDisabled(use, true);
    }

    static Grid ParamRow(string name, string range, string step, string initial, bool header)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        string[] cells = [name, range, step, initial];
        for (int i = 0; i < cells.Length; i++)
        {
            var cell = new TextBlock
            {
                Text = cells[i], FontSize = header ? 10.5 : 11.5, Foreground = header ? UiTheme.Text3 : i == 0 ? UiTheme.Text : UiTheme.Text2,
                FontWeight = header ? FontWeight.Bold : FontWeight.Normal, Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }
        return grid;
    }

    static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Shown range: the menu's first … last option, or Dmin … Dmax (Min/Max when absent) with the unit.</summary>
    internal static string RangeText(ParameterInfo parameter)
    {
        if (parameter.Menus.Count > 0) return $"{parameter.Menus[0].Name} … {parameter.Menus[^1].Name}";
        float low = parameter.Number("Dmin", parameter.Number("Min", 0)), high = parameter.Number("Dmax", parameter.Number("Max", 100));
        return $"{Number(low)} … {Number(high)}" + (parameter.Unit.Length == 0 ? "" : " " + parameter.Unit);
    }

    /// <summary>The step the editor's controls use ("step", or "Step" in the MX42 catalog; 1 when absent).</summary>
    internal static string StepText(ParameterInfo parameter) =>
        parameter.Menus.Count > 0 ? "1" : Number(parameter.Number("step", parameter.Number("Step", 1)));

    /// <summary>The default as the catalog gives it (the menu option's name for a list), or "—" when unknown.</summary>
    internal static string DefaultText(ParameterInfo parameter)
    {
        if (parameter.Default.Trim().Length == 0) return "—";
        float value = Catalog.DefaultValue(parameter.Default);
        if (parameter.Menus.FirstOrDefault(m => m.Value == value) is { } menu) return menu.Name;
        return Number(value);
    }
}
