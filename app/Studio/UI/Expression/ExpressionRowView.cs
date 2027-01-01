using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

/// <summary>
/// One EXP assignment in the dialog: block and parameter pickers ("Ninguno" clears it), Min and Max (a number inside the parameter's bounds, or the
/// parameter's own choices: OFF / ON, a note division) and the allowed range. Picking another target offers that parameter's own range first, which is
/// what the model writes for a new target (<see cref="ExpressionAssignments.DefaultEnds"/>).
/// </summary>
internal sealed class ExpressionRowView : Grid
{
    internal const string Columns = "150,160,190,92,92,*";

    readonly PresetDocument document;
    readonly Catalog catalog;
    readonly ExpressionRow row;
    readonly IReadOnlyList<ExpressionModuleOption> modules;
    IReadOnlyList<ExpressionParameterOption> parameters = [];
    ExpressionRange range = ExpressionRange.Free;
    bool building;

    internal ComboBox ModuleBox { get; }
    internal ComboBox ParameterBox { get; }
    internal TextBox MinBox { get; }
    internal TextBox MaxBox { get; }
    internal ComboBox MinChoice { get; }
    internal ComboBox MaxChoice { get; }
    internal TextBlock RangeText { get; }

    internal byte Slot => row.Slot;
    internal ExpressionRow Source => row;
    internal byte Module => ModuleBox.SelectedIndex is >= 0 and var m && m < modules.Count ? modules[m].Module : ExpressionAssignments.None;
    internal ushort Parameter => Module != ExpressionAssignments.None && ParameterBox.SelectedIndex is >= 0 and var p && p < parameters.Count ? parameters[p].Parameter : (ushort)0;

    internal ExpressionRowView(PresetDocument document, Catalog catalog, ExpressionRow row)
    {
        this.document = document;
        this.catalog = catalog;
        this.row = row;
        modules = ExpressionAssignments.Modules(document, catalog, row);
        ColumnDefinitions = new ColumnDefinitions(Columns);
        ColumnSpacing = 8;
        MinHeight = 32;
        Name = $"Exp{row.Slot:X2}";

        Add(0, new TextBlock { Text = string.Format(MacText.T("Destino {0}"), row.Index + 1), Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center });
        ModuleBox = Combo($"Exp{row.Slot:X2}Module", MacText.T("Bloque"));
        ModuleBox.ItemsSource = modules.Select(m => m.Label).ToList();
        Add(1, ModuleBox);
        ParameterBox = Combo($"Exp{row.Slot:X2}Parameter", MacText.T("Parámetro"));
        Add(2, ParameterBox);
        MinBox = Box($"Exp{row.Slot:X2}Min", MacText.T("Mínimo"));
        MinChoice = Combo($"Exp{row.Slot:X2}MinChoice", MacText.T("Mínimo"));
        Add(3, MinBox);
        Add(3, MinChoice);
        MaxBox = Box($"Exp{row.Slot:X2}Max", MacText.T("Máximo"));
        MaxChoice = Combo($"Exp{row.Slot:X2}MaxChoice", MacText.T("Máximo"));
        Add(4, MaxBox);
        Add(4, MaxChoice);
        RangeText = new TextBlock { Name = $"Exp{row.Slot:X2}Range", FontSize = 11.5, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        Add(5, RangeText);

        // Start on the stored target and the stored end points (not on the parameter's defaults).
        building = true;
        ModuleBox.SelectedIndex = Math.Max(0, IndexOf(row.Module));
        FillParameters(row.Parameter);
        building = false;
        ShowRange(row.Module, row.Min, row.Max);

        ModuleBox.SelectionChanged += (_, _) => { if (!building) OnModuleChanged(); };
        ParameterBox.SelectionChanged += (_, _) => { if (!building) OnTargetChanged(); };
        // Editing a refused value takes its flag away (the property change is synchronous, TextChanged is raised later).
        MinBox.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && !building) ClearIssue(MinBox); };
        MaxBox.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty && !building) ClearIssue(MaxBox); };
        MinChoice.SelectionChanged += (_, _) => { if (!building) ClearIssue(MinBox); };
        MaxChoice.SelectionChanged += (_, _) => { if (!building) ClearIssue(MaxBox); };
    }

    void Add(int column, Control control)
    {
        SetColumn(control, column);
        Children.Add(control);
    }

    static ComboBox Combo(string name, string accessibleName)
    {
        var combo = new ComboBox { Name = name, HorizontalAlignment = HorizontalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(combo, accessibleName);
        return combo;
    }

    static TextBox Box(string name, string accessibleName)
    {
        var box = new TextBox { Name = name, HorizontalAlignment = HorizontalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(box, accessibleName);
        return box;
    }

    int IndexOf(byte module)
    {
        for (int i = 0; i < modules.Count; i++) if (modules[i].Module == module) return i;
        return -1;
    }

    /// <summary>Fills the parameter list for the chosen block and selects <paramref name="select"/> (or the first one).</summary>
    void FillParameters(ushort select)
    {
        parameters = ExpressionAssignments.Parameters(document, catalog, Module, row);
        ParameterBox.ItemsSource = parameters.Select(p => p.Name).ToList();
        int at = parameters.ToList().FindIndex(p => p.Parameter == select);
        ParameterBox.SelectedIndex = parameters.Count == 0 ? -1 : Math.Max(0, at);
        ParameterBox.IsEnabled = parameters.Count > 0;
    }

    void OnModuleChanged()
    {
        building = true;
        FillParameters(row.Module == Module ? row.Parameter : (ushort)0);
        building = false;
        OnTargetChanged();
    }

    /// <summary>The target changed: its own range and first values (the stored ones when the user is back on the stored target).</summary>
    void OnTargetChanged()
    {
        if (Module == ExpressionAssignments.None) { ShowRange(Module, 0, 0); return; }
        if (Module == row.Module && Parameter == row.Parameter) { ShowRange(Module, row.Min, row.Max); return; }
        var (min, max) = ExpressionAssignments.DefaultEnds(document, catalog, Module, Parameter);
        ShowRange(Module, min, max);
    }

    void ShowRange(byte module, float min, float max)
    {
        bool none = module == ExpressionAssignments.None;
        range = none ? ExpressionRange.Free : ExpressionAssignments.RangeOf(document, catalog, module, Parameter);
        building = true;
        MinBox.IsVisible = MaxBox.IsVisible = !range.IsChoice;
        MinChoice.IsVisible = MaxChoice.IsVisible = range.IsChoice;
        foreach (var combo in new[] { MinChoice, MaxChoice }) combo.ItemsSource = range.Choices.Select(c => c.Name).ToList();
        MinBox.IsEnabled = MaxBox.IsEnabled = MinChoice.IsEnabled = MaxChoice.IsEnabled = !none;
        MinBox.Text = none ? "" : ExpressionAssignments.Format(min);
        MaxBox.Text = none ? "" : ExpressionAssignments.Format(max);
        MinChoice.SelectedIndex = range.Choices.ToList().FindIndex(c => c.Value == min);
        MaxChoice.SelectedIndex = range.Choices.ToList().FindIndex(c => c.Value == max);
        RangeText.Text = none ? "" : range.IsChoice ? string.Join(" / ", range.Choices.Select(c => c.Name))
            : range.HasBounds ? string.Format(MacText.T("Rango {0}…{1}"), ExpressionAssignments.Format(range.Low!.Value), ExpressionAssignments.Format(range.High!.Value)) : MacText.T("Sin límites conocidos");
        building = false;
    }

    /// <summary>The Min text as the row holds it now (a number as typed, or the value of the chosen entry).</summary>
    internal string MinText
    {
        get => range.IsChoice ? Value(MinChoice) : MinBox.Text ?? "";
        set { if (range.IsChoice) Choose(MinChoice, value); else MinBox.Text = value; }
    }

    internal string MaxText
    {
        get => range.IsChoice ? Value(MaxChoice) : MaxBox.Text ?? "";
        set { if (range.IsChoice) Choose(MaxChoice, value); else MaxBox.Text = value; }
    }

    // A stored value that is not one of the choices stays what it is until the user picks another (an untouched row is never refused).
    string Value(ComboBox box) => box.SelectedIndex is >= 0 and var i && i < range.Choices.Count ? ExpressionAssignments.Format(range.Choices[i].Value)
        : Module == row.Module && Parameter == row.Parameter ? ExpressionAssignments.Format(box == MinChoice ? row.Min : row.Max) : "";

    void Choose(ComboBox box, string value) =>
        box.SelectedIndex = ExpressionAssignments.TryParse(value, out var number) ? range.Choices.ToList().FindIndex(c => c.Value == number) : -1;

    /// <summary>Picks a block/parameter as a click in the lists would (tests and the keyboard): null block = none.</summary>
    internal void SelectTarget(byte module, ushort parameter = 0)
    {
        building = true;
        ModuleBox.SelectedIndex = IndexOf(module);
        FillParameters(parameter);
        building = false;
        OnTargetChanged();
    }

    internal ExpressionDraft Draft() =>
        Module == ExpressionAssignments.None ? new(row.Slot, ExpressionAssignments.None, 0, "", "") : new(row.Slot, Module, Parameter, MinText, MaxText);

    internal void Flag(ExpressionIssue issue)
    {
        var box = issue.IsMax ? MaxBox : MinBox;
        var choice = issue.IsMax ? MaxChoice : MinChoice;
        foreach (Control control in new Control[] { box, choice })
        {
            ToolTip.SetTip(control, issue.Message);
            control.Classes.Add("refused");
        }
        box.BorderBrush = UiTheme.Danger;
        choice.BorderBrush = UiTheme.Danger;
    }

    internal bool IsFlagged(bool max) => (max ? MaxBox : MinBox).Classes.Contains("refused");

    internal void ClearIssues()
    {
        ClearIssue(MinBox);
        ClearIssue(MaxBox);
    }

    void ClearIssue(TextBox box)
    {
        var choice = box == MinBox ? MinChoice : MaxChoice;
        foreach (Control control in new Control[] { box, choice })
        {
            control.Classes.Remove("refused");
            ToolTip.SetTip(control, null);
        }
        box.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty);
        choice.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty);
    }
}
