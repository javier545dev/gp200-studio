// The rail (Fable review R1-R8, studio-header-polish S8) with its overflow menu and the user's order and pins
// (odd/tasks/studio-rail-overflow.md S1-S4). The top group is laid out by RailLayoutPlanner from the room the window gives it;
// what does not fit goes into a "…" button that opens the themed HeaderMenu. Right-click on an item pins or moves it, and
// "Personalizar barra…" opens RailCustomizePanel. Perfil and Ajustes stay docked at the bottom, and Cmd+number stays bound to
// areas (OnNavigationKey reads the default `Areas` order), never to a rail position.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    internal const double RailItemHeight = 50, RailSpacing = 2, RailRuleExtra = 11, RailVerticalMargin = 12;
    const string EditorRailId = "Editor";

    /// <summary>The persisted ids of the top group in default order ("Editor" for the editor, the window key for the rest).</summary>
    static readonly Lazy<string[]> TopRailIds = new(() => [.. Areas.Where(area => !BottomAreas.Contains(area.Label)).Select(area => RailId(area.Window))]);

    static string RailId(string? window) => window ?? EditorRailId;

    static (string Label, string Icon, string? Window) AreaOf(string id) => Areas.First(area => RailId(area.Window) == id);

    RailLayoutStore railStore = new();
    RailLayoutState? railState;
    StackPanel? railTop;
    Border? railHost;
    readonly Dictionary<string, Grid> railItems = [];
    string? railSignature;
    RailCustomizePanel? railCustomizer;

    /// <summary>The user's order and pins (loaded once per window; the language rebuild of the shell keeps it).</summary>
    internal RailLayoutState RailState => railState ??= railStore.Load(TopRailIds.Value);

    /// <summary>The "…" dropdown, or null while every area fits.</summary>
    internal HeaderMenu? RailMoreMenu { get; private set; }

    /// <summary>The menu of the last right-click on a rail item.</summary>
    internal HeaderMenu? RailContextMenu { get; private set; }

    internal RailCustomizePanel? RailCustomizer => railCustomizer;

    Control BuildRail()
    {
        _ = RailState;
        // Fable review section 1: .rail is one column, padding 6 0, gap 2, nothing docked at the bottom.
        var rail = new StackPanel { Name = "RailTop", Spacing = RailSpacing, Margin = new Thickness(0, 6), VerticalAlignment = VerticalAlignment.Top };
        var bottom = new StackPanel { Spacing = RailSpacing, Margin = new Thickness(0, 6), VerticalAlignment = VerticalAlignment.Bottom };
        railEntries.Clear();
        railItems.Clear();
        railSignature = null;
        RailMoreMenu = null;
        // studio-header-polish S8: the cable logo opens the rail, centred in its width, above "Editor".
        var logo = Icons.Logo(22);
        appLogo = logo;
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        Avalonia.Automation.AutomationProperties.SetName(logo, "GP-200 Editor");
        ToolTip.SetTip(logo, "GP-200 Editor");
        rail.Children.Add(new Border { Name = "RailLogo", Height = RailLogoHeight, Child = logo });
        ApplyNarrowHeader(EffectiveWidth);
        foreach (var (label, icon, window) in Areas)
        {
            bool selected = window == activeAreaKey; // null: the Editor
            var button = RailButton(label, icon, selected);
            button.Click += async (_, _) => await NavigateAsync(window);
            var bar = SelectionBar(selected);
            railEntries.Add((window, button, bar));
            if (RailGate(window) is { } gate)
            {
                // firmware-detection S3: an area the detected firmware lacks is disabled and says why.
                button.IsEnabled = gate.Enabled;
                ToolTip.SetTip(button, gate.Reason is { } reason ? MacText.T(reason) : MacText.T(label));
                ToolTip.SetShowOnDisabled(button, true);
            }
            var item = new Grid { Children = { button, bar } };
            if (BottomAreas.Contains(label))
            {
                bottom.Children.Add(item);
                continue;
            }
            string id = RailId(window);
            railItems[id] = item;
            button.ContextRequested += (_, e) =>
            {
                e.Handled = true;
                ShowRailContextMenu(id, button, item);
            };
        }
        railTop = rail;
        var column = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        column.Children.Add(rail);
        Grid.SetRow(bottom, 1);
        column.Children.Add(bottom);
        var host = new Border { Name = "AreaRail", Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(0, 0, 1, 0), Child = column, ClipToBounds = true };
        railHost = host;
        railCustomizer = new RailCustomizePanel(host, RailPanelRows, ToggleRailPin, MoveRailArea, ResetRail);
        column.Children.Add(railCustomizer.Popup); // a logical child next to its anchor; it takes no layout space
        host.SizeChanged += (_, _) => ApplyRailLayout();
        ApplyRailLayout();
        return host;
    }

    /// <summary>R2: the selected item is marked by a 3 px amber bar on the rail's very left edge, 8 px inset.</summary>
    static Border SelectionBar(bool selected)
    {
        var bar = new Border
        {
            Width = 3, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8), CornerRadius = new CornerRadius(0, 3, 3, 0),
            Background = UiTheme.Accent, IsVisible = selected, IsHitTestVisible = false,
        };
        bar.Classes.Add("rail-bar");
        return bar;
    }

    /// <summary>
    /// Rail item (Fable review R1-R4, R8): full rail width, 50 high (Height = MinHeight), padding 7 2, a 20 px line icon,
    /// gap 3 and a 10 px SemiBold label; transparent at rest and on hover, text tx2 (tx when selected or hovered).
    /// <paramref name="glyph"/> replaces the line icon (the "…" button draws three filled dots).
    /// </summary>
    static Button RailButton(string label, string icon, bool selected, Control? glyph = null)
    {
        string shown = MacText.T(label);
        var content = new StackPanel { Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(glyph ?? Icons.Rail(icon));
        content.Children.Add(new TextBlock
        {
            Text = shown, FontSize = 10, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var foreground = selected ? UiTheme.Text : UiTheme.Text2;
        var button = new Button
        {
            Content = content, Height = RailItemHeight, MinHeight = RailItemHeight, MinWidth = 0, Padding = new Thickness(2, 7), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, Foreground = foreground, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
        };
        button.Resources["ButtonBackgroundPointerOver"] = Brushes.Transparent;
        button.Resources["ButtonBackgroundPressed"] = Brushes.Transparent;
        button.Resources["ButtonForegroundPointerOver"] = UiTheme.Text;
        button.Resources["ButtonForegroundPressed"] = UiTheme.Text;
        button.Resources["ButtonBorderBrushPointerOver"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushPressed"] = Brushes.Transparent;
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, shown);
        return button;
    }

    // ---------- Overflow (S1) ----------

    /// <summary>A rule follows an area only while the area after it is still its default successor (the artboard's groups).</summary>
    static bool RuleBetween(string id, string? next)
    {
        if (next is null || !RuleAfter.Contains(AreaOf(id).Label)) return false;
        var top = TopRailIds.Value;
        int index = Array.IndexOf(top, id);
        return index >= 0 && index + 1 < top.Length && top[index + 1] == next;
    }

    RailPlan PlanRail(string selectedId)
    {
        var state = RailState;
        var order = state.Order;
        double hostHeight = railHost?.Bounds.Height ?? 0;
        if (hostHeight <= 0) return new RailPlan(order, [], false); // not laid out yet: show everything, the first resize decides
        double docked = BottomAreas.Count * RailItemHeight + (BottomAreas.Count - 1) * RailSpacing + RailVerticalMargin;
        double available = hostHeight - docked - RailVerticalMargin - RailLogoHeight - RailSpacing;
        var items = new List<RailItem>(order.Count);
        for (int i = 0; i < order.Count; i++)
        {
            string? next = i + 1 < order.Count ? order[i + 1] : null;
            items.Add(new RailItem(order[i], RailItemHeight + (RuleBetween(order[i], next) ? RailRuleExtra : 0), state.IsPinned(order[i])));
        }
        return RailLayoutPlanner.Plan(items, available, RailItemHeight, RailSpacing, selectedId);
    }

    /// <summary>
    /// Fills the rail's top group for the room it has: visible areas in the user's order (with their rules), then "…" when
    /// something overflows. Rebuilds only when the result changes, so a resize inside the same plan costs nothing.
    /// </summary>
    void ApplyRailLayout(bool force = false)
    {
        if (railTop is null || railHost is null) return;
        string selectedId = RailId(activeAreaKey);
        var plan = PlanRail(selectedId);
        string signature = $"{string.Join(',', plan.Visible)}|{string.Join(',', plan.Overflow)}|{plan.SelectedHidden}|{UiText.Language}";
        if (!force && signature == railSignature) return;
        railSignature = signature;

        while (railTop.Children.Count > 1) railTop.Children.RemoveAt(railTop.Children.Count - 1); // the logo block stays
        for (int i = 0; i < plan.Visible.Count; i++)
        {
            string id = plan.Visible[i];
            railTop.Children.Add(railItems[id]);
            string? next = i + 1 < plan.Visible.Count ? plan.Visible[i + 1] : null;
            if (RuleBetween(id, next))
            {
                // R5: hr, 36 x 1 px line, centred, margin 4 auto.
                var rule = new Border { Width = 36, Height = 1, Background = UiTheme.Line, Margin = new Thickness(0, 4), HorizontalAlignment = HorizontalAlignment.Center };
                rule.Classes.Add("rail-rule");
                railTop.Children.Add(rule);
            }
        }
        RailMoreMenu = null;
        if (plan.ShowMore) railTop.Children.Add(BuildRailMore(plan, selectedId));
    }

    /// <summary>The "…" button at the end of the top group and the themed dropdown with the hidden areas (S1).</summary>
    Grid BuildRailMore(RailPlan plan, string selectedId)
    {
        var button = RailButton("Más", "", plan.SelectedHidden, Icons.Make(Icons.More, 20, 16, filled: true));
        button.Name = "RailMore";
        ToolTip.SetTip(button, MacText.T("Más áreas"));
        var host = new Grid { Children = { button, SelectionBar(plan.SelectedHidden) } };
        var items = new List<HeaderMenuItem>();
        foreach (var id in plan.Overflow)
        {
            var (label, icon, window) = AreaOf(id);
            var gate = RailGate(window);
            items.Add(new HeaderMenuItem(MacText.T(label), icon, () => _ = NavigateAsync(window), IconViewBox: 24, Selected: id == selectedId,
                Enabled: gate?.Enabled ?? true, Tooltip: gate?.Reason is { } reason ? MacText.T(reason) : null));
        }
        items.Add(HeaderMenuItem.Separator);
        items.Add(new HeaderMenuItem(MacText.T("Personalizar barra…"), Icons.Customize, OpenRailCustomizer));
        var menu = new HeaderMenu(button, items, MacText.T("Más áreas"), PlacementMode.RightEdgeAlignedBottom, verticalOffset: 0, horizontalOffset: 6);
        button.Click += (_, _) => menu.Toggle();
        host.Children.Add(menu.Popup);
        RailMoreMenu = menu;
        return host;
    }

    // ---------- Pin, order and the context menu (S2) ----------

    void ShowRailContextMenu(string id, Button button, Grid host)
    {
        RailContextMenu?.Close();
        var state = RailState;
        var items = new List<HeaderMenuItem>
        {
            new(MacText.T(state.IsPinned(id) ? "Quitar fijación" : "Fijar"), Icons.Pin, () => ToggleRailPin(id)),
        };
        if (state.CanMove(id, -1)) items.Add(new(MacText.T("Subir"), Icons.ArrowUp, () => MoveRailArea(id, -1)));
        if (state.CanMove(id, 1)) items.Add(new(MacText.T("Bajar"), Icons.ArrowDown, () => MoveRailArea(id, 1)));
        items.Add(HeaderMenuItem.Separator);
        items.Add(new(MacText.T("Personalizar barra…"), Icons.Customize, OpenRailCustomizer));
        var menu = new HeaderMenu(button, items, MacText.T("Opciones de la barra"), PlacementMode.Right, verticalOffset: 0, horizontalOffset: 6);
        host.Children.Add(menu.Popup);
        menu.Popup.Closed += (_, _) => Dispatcher.UIThread.Post(() => host.Children.Remove(menu.Popup));
        RailContextMenu = menu;
        menu.Open();
    }

    /// <summary>Applies a changed layout everywhere: persists it, re-plans the rail and redraws the open panel.</summary>
    void RailLayoutChanged()
    {
        railStore.Save(RailState); // a failed write keeps the layout in memory; the next change tries again
        ApplyRailLayout(force: true);
        railCustomizer?.Refresh();
    }

    void ToggleRailPin(string id)
    {
        RailState.TogglePin(id);
        RailLayoutChanged();
    }

    void MoveRailArea(string id, int delta)
    {
        if (RailState.Move(id, delta)) RailLayoutChanged();
    }

    void ResetRail()
    {
        RailState.Reset();
        RailLayoutChanged();
    }

    IReadOnlyList<RailPanelRow> RailPanelRows()
    {
        var state = RailState;
        return [.. state.Order.Select(id =>
        {
            var (label, icon, _) = AreaOf(id);
            return new RailPanelRow(id, MacText.T(label), icon, state.IsPinned(id), state.CanMove(id, -1), state.CanMove(id, 1));
        })];
    }

    internal void OpenRailCustomizer() => railCustomizer?.Open();

    // ---------- Test hooks (never reached by the app itself) ----------

    internal void PinForTest(string id)
    {
        if (!RailState.IsPinned(id)) ToggleRailPin(id);
    }

    internal void MoveRailAreaForTest(string id, int delta) => MoveRailArea(id, delta);

    /// <summary>Reads the layout from <paramref name="store"/> and uses it (and its file) from now on.</summary>
    internal void UseRailStoreForTest(RailLayoutStore store)
    {
        railStore = store;
        railState = store.Load(TopRailIds.Value);
        ApplyRailLayout(force: true);
        railCustomizer?.Refresh();
    }

    internal void ClearRailContextMenuForTest() => RailContextMenu = null;
}
