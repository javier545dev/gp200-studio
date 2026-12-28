// Ported from Editor/Source/UI/EditorWorkspace.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class EditorWorkspace : Grid
{
    readonly StackPanel chain = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    readonly ContentControl inspector = new();
    readonly TextBlock selection = new() { Foreground = Brush.Parse("#91A1B4"), TextWrapping = TextWrapping.Wrap };
    readonly PresetDocument document;
    readonly Catalog catalog;
    readonly Action<byte> select;
    readonly Action<byte, int, float> setParameter;
    readonly Action<byte, int> resetParameter;
    readonly Action<byte, bool> setBypass;
    readonly Action<byte, int> moveBlock;
    readonly Dictionary<int, Control> parameterControls = [];

    internal EditorWorkspace(PresetDocument document, Catalog catalog, byte selectedModule, Action<byte> select,
        Action<byte, int, float> setParameter, Action<byte, int> resetParameter, Action<byte, bool> setBypass,
        Action<byte, int> moveBlock)
    {
        this.document = document;
        this.catalog = catalog;
        this.select = select;
        this.setParameter = setParameter;
        this.resetParameter = resetParameter;
        this.setBypass = setBypass;
        this.moveBlock = moveBlock;
        RowDefinitions = new RowDefinitions("Auto,*");
        var chainScroll = new ScrollViewer
        {
            Content = chain,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Children.Add(chainScroll);
        Grid.SetRow(inspector, 1);
        Children.Add(inspector);
        Refresh(selectedModule);
    }

    internal int ChainBlockCount => chain.Children.OfType<ChainBlock>().Count();
    internal RotaryKnob? FirstKnob { get; private set; }
    internal Control? ParameterControlForTest(int slot) => parameterControls.GetValueOrDefault(slot);
    internal void RequestMove(byte module, int target) => moveBlock(module, target);

    static Control? FindByTag(Control root, string tag)
    {
        if (Equals(root.Tag, tag))
            return root;
        return root switch
        {
            ContentControl { Content: Control child } => FindByTag(child, tag),
            Panel panel => panel.Children.OfType<Control>().Select(child => FindByTag(child, tag)).FirstOrDefault(child => child is not null),
            _ => null
        };
    }

    internal void Refresh(byte selectedModule)
    {
        chain.Children.Clear();
        foreach (var module in document.Chain)
        {
            var effect = document.GetEffect(module);
            var algorithm = catalog.Find(module, effect.Code);
            var block = new ChainBlock(module, algorithm?.Name ?? PresetDocument.Modules[module], module == selectedModule, effect.Enabled);
            block.Click += (_, _) => select(module);
            block.BypassChanged += enabled => setBypass(module, enabled);
            block.MoveRequested += (source, target) => moveBlock(source, target);
            chain.Children.Add(block);
        }

        var effectForInspector = document.GetEffect(selectedModule);
        var selectedAlgorithm = catalog.Find(selectedModule, effectForInspector.Code);
        selection.Text = $"{PresetDocument.Modules[selectedModule]} · {selectedAlgorithm?.Name ?? UiText.T("Algoritmo desconocido")}";
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        content.Children.Add(new TextBlock { Text = selection.Text, FontSize = 22, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = MacText.T("Arrastra verticalmente un control o usa la rueda. Doble clic restaura el valor predeterminado."),
            Foreground = Brush.Parse("#91A1B4"), TextWrapping = TextWrapping.Wrap
        });

        var parameters = new WrapPanel { ItemWidth = 104, ItemHeight = 142, HorizontalAlignment = HorizontalAlignment.Left };
        parameterControls.Clear();
        FirstKnob = null;
        foreach (var parameter in selectedAlgorithm?.Parameters ?? [])
        {
            var slot = parameter.Slot;
            var value = effectForInspector.Parameters[slot];
            var card = new Border
            {
                Padding = new Thickness(6), Margin = new Thickness(3), Background = Brush.Parse("#19212C"),
                CornerRadius = new CornerRadius(6)
            };
            var stack = new StackPanel { Spacing = 4 };
            stack.Children.Add(new TextBlock { Text = parameter.Name, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            if (parameter.Kind == "Switch")
            {
                var toggle = new CheckBox { Tag = $"parameter-{slot}", Content = parameter.Name, IsChecked = value > 0, HorizontalAlignment = HorizontalAlignment.Center };
                toggle.IsCheckedChanged += (_, _) => setParameter(selectedModule, slot, toggle.IsChecked == true ? 1 : 0);
                parameterControls[slot] = toggle;
                stack.Children.Add(toggle);
                card.Child = stack;
                parameters.Children.Add(card);
                continue;
            }
            if (parameter.Kind == "Combox" && parameter.Menus.Count > 0)
            {
                var menu = new ComboBox
                {
                    Tag = $"parameter-{slot}", ItemsSource = parameter.Menus, SelectedItem = parameter.Menus.FirstOrDefault(item => item.Value == value),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                menu.SelectionChanged += (_, _) =>
                {
                    if (menu.SelectedItem is ParameterMenu choice)
                        setParameter(selectedModule, slot, choice.Value);
                };
                parameterControls[slot] = menu;
                stack.Children.Add(menu);
                card.Child = stack;
                parameters.Children.Add(card);
                continue;
            }

            var (minimum, maximum) = parameter.Bounds(effectForInspector);
            // Unknown/non-finite inputs stay preserved in the document; invalid knobs are not rendered.
            if (!float.IsFinite(value) || !float.IsFinite(minimum) || !float.IsFinite(maximum) || maximum <= minimum)
                continue;
            var knob = new RotaryKnob
            {
                Tag = $"parameter-{slot}", Minimum = minimum, Maximum = maximum, Value = Math.Clamp(value, minimum, maximum),
                TickFrequency = Math.Max(parameter.Number("step", 1), .0001f), PeqWord = parameter.IsPeq ? slot : null,
                Width = 76, Height = 76, HorizontalAlignment = HorizontalAlignment.Center
            };
            var valueText = new TextBlock { Text = parameter.EditText((float)knob.Value), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush.Parse("#EAF0F7") };
            knob.ValueChanged += (_, change) =>
            {
                valueText.Text = parameter.EditText((float)change.NewValue);
                setParameter(selectedModule, slot, (float)change.NewValue);
            };
            knob.DoubleTapped += (_, _) => resetParameter(selectedModule, slot);
            FirstKnob ??= knob;
            parameterControls[slot] = knob;
            stack.Children.Add(knob);
            stack.Children.Add(valueText);
            card.Child = stack;
            parameters.Children.Add(card);
        }
        content.Children.Add(parameters);
        inspector.Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
