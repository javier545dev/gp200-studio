using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

/// <summary>Where an EXP edit ends up: on the pedal (the open preset is the one being edited live), or in a local document only.</summary>
internal enum ExpressionMode
{
    /// <summary>The open preset is the pedal's active one: the edit path queues the change for the GP-200, Guardar keeps it.</summary>
    Live,
    /// <summary>Connected, but the open preset is a library file: only the document changes.</summary>
    Local,
    /// <summary>No GP-200 connected: only the local preset changes.</summary>
    Offline,
}

/// <summary>
/// "Expresión (EXP)…" (odd/tasks/live-studio-ideas.md S6): EXP 1 Mode A, EXP 1 Mode B and EXP 2 of the open preset, three targets each, every one with a
/// target (module + parameter, or none) and its Min / Max inside the parameter's bounds. Nothing is written until "Aplicar": the values are checked
/// (<see cref="ExpressionAssignments"/>, the bounds the upstream patch window checks) and handed to the editor's edit path as ONE change, so a live
/// preset goes to the pedal like any other live edit and a local one gets an undo step and the unsaved mark.
/// </summary>
internal sealed class ExpressionWindow : Window
{
    readonly PresetDocument document;
    readonly Catalog catalog;
    readonly Action<Action<PresetDocument>> edit;
    readonly Action<ExpressionOutcome>? applied;

    internal ExpressionMode Mode { get; }
    internal IReadOnlyList<ExpressionRowView> Rows { get; }
    internal TextBlock HintText { get; }
    internal TextBlock MessageText { get; }
    internal Button ApplyButton { get; }
    internal Button CancelButton { get; }
    /// <summary>The result of the last "Aplicar" (null before the first).</summary>
    internal ExpressionOutcome? LastOutcome { get; private set; }

    internal ExpressionWindow(PresetDocument document, Catalog catalog, Action<Action<PresetDocument>> edit, ExpressionMode mode, string presetTitle, Action<ExpressionOutcome>? applied = null)
    {
        this.document = document;
        this.catalog = catalog;
        this.edit = edit;
        this.applied = applied;
        Mode = mode;
        Title = string.Format(MacText.T("Expresión (EXP) · {0}"), presetTitle);
        Width = 920;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = UiTheme.Surface1;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
        root.Children.Add(new TextBlock { Text = MacText.T("Pedales de expresión"), FontSize = 16, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = UiTheme.Text });
        HintText = new TextBlock { Name = "ExpressionHint", FontSize = 11.5, Foreground = UiTheme.Accent, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = Hint(mode) };
        root.Children.Add(HintText);

        var rows = new List<ExpressionRowView>();
        var banks = new StackPanel { Spacing = 6 };
        foreach (var group in ExpressionAssignments.Read(document, catalog).GroupBy(r => r.Bank))
        {
            banks.Children.Add(new TextBlock { Text = ExpressionAssignments.BankLabel(group.Key), FontSize = 13, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(0, 6, 0, 0) });
            banks.Children.Add(Headings());
            foreach (var row in group)
            {
                var view = new ExpressionRowView(document, catalog, row);
                rows.Add(view);
                banks.Children.Add(view);
            }
        }
        Rows = rows;
        root.Children.Add(new ScrollViewer { MaxHeight = 470, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = banks });

        MessageText = new TextBlock { Name = "ExpressionMessage", FontSize = 11.5, Foreground = UiTheme.Text2, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MinHeight = 16 };
        root.Children.Add(MessageText);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        CancelButton = UiButtons.Text(ButtonKind.Header, MacText.T("Cancelar"));
        CancelButton.Name = "ExpressionCancel";
        ApplyButton = UiButtons.Text(ButtonKind.Header, MacText.T("Aplicar"), true);
        ApplyButton.Name = "ExpressionApply";
        buttons.Children.Add(CancelButton);
        buttons.Children.Add(ApplyButton);
        root.Children.Add(buttons);
        Content = root;

        CancelButton.Click += (_, _) => Close();
        ApplyButton.Click += (_, _) => ApplyNow();
    }

    internal static string Hint(ExpressionMode mode) => mode switch
    {
        ExpressionMode.Live => MacText.T("Preset activo de la GP-200: al aplicar, el cambio se envía al pedal. Pulsa Guardar para conservarlo en su memoria."),
        ExpressionMode.Local => MacText.T("Este preset es una copia local: al aplicar solo cambia el documento (nada se envía al pedal). Guarda o exporta para conservar el cambio."),
        _ => MacText.T("Sin conexión con la GP-200: se edita solo el preset local (nada se envía al pedal). Guarda o exporta para conservar el cambio."),
    };

    static Control Headings()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(ExpressionRowView.Columns), ColumnSpacing = 8 };
        string[] titles = [MacText.T("Destino"), MacText.T("Bloque"), MacText.T("Parámetro"), MacText.T("Mín"), MacText.T("Máx"), MacText.T("Rango")];
        for (int i = 0; i < titles.Length; i++)
        {
            var heading = new TextBlock { Text = titles[i], FontSize = 11, Foreground = UiTheme.Text3 };
            Grid.SetColumn(heading, i);
            grid.Children.Add(heading);
        }
        return grid;
    }

    /// <summary>"Aplicar": checks every changed row and sends ONE change to the edit path. Closes when applied; a refusal stays in the dialog, on the row.</summary>
    internal ExpressionOutcome ApplyNow()
    {
        foreach (var row in Rows) row.ClearIssues();
        var outcome = ExpressionAssignments.Apply(document, catalog, Rows.Select(r => r.Draft()).ToList(), edit);
        LastOutcome = outcome;
        foreach (var issue in outcome.Issues) Rows.FirstOrDefault(r => r.Slot == issue.Slot)?.Flag(issue);
        MessageText.Foreground = outcome.Status is ExpressionStatus.Invalid or ExpressionStatus.Failed ? UiTheme.Danger : UiTheme.Text2;
        MessageText.Text = outcome.Message;
        if (outcome.Done)
        {
            applied?.Invoke(outcome);
            Close();
        }
        return outcome;
    }
}
