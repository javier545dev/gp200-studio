// Ported from Editor/Source/UI/EditorWorkspace.cs @ b7c6615
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>The document-facing portion of the Avalonia shell. It deliberately owns no MIDI state;
/// EditorWindow supplies a local document while the Core live-edit seam remains disconnected.</summary>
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

    internal EditorWorkspace(
        PresetDocument document,
        Catalog catalog,
        byte selectedModule,
        Action<byte> select,
        Action<byte, int, float> setParameter,
        Action<byte, int> resetParameter,
        Action<byte, bool> setBypass,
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

    internal void RequestMove(byte module, int target) => moveBlock(module, target);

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
            block.MoveRequested += target => moveBlock(module, target);
            chain.Children.Add(block);
        }

        var effectForInspector = document.GetEffect(selectedModule);
        var selectedAlgorithm = catalog.Find(selectedModule, effectForInspector.Code);
        selection.Text = $"{PresetDocument.Modules[selectedModule]} · {selectedAlgorithm?.Name ?? UiText.T("Algoritmo desconocido")}";
        var content = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        content.Children.Add(new TextBlock { Text = selection.Text, FontSize = 22, FontWeight = FontWeight.SemiBold });
        content.Children.Add(new TextBlock
        {
            Text = UiText.T("Arrastra verticalmente un control o usa la rueda. Doble clic restaura el valor predeterminado."),
            Foreground = Brush.Parse("#91A1B4"),
            TextWrapping = TextWrapping.Wrap
        });

        var parameters = new WrapPanel { ItemWidth = 104, ItemHeight = 142, HorizontalAlignment = HorizontalAlignment.Left };
        FirstKnob = null;
        foreach (var parameter in selectedAlgorithm?.Parameters ?? [])
        {
            var slot = parameter.Slot;
            var (minimum, maximum) = parameter.Bounds(effectForInspector);
            if (!float.IsFinite(effectForInspector.Parameters[slot]) || maximum <= minimum)
                continue;
            var value = effectForInspector.Parameters[slot];
            var knob = new RotaryKnob
            {
                Tag = $"knob-{selectedModule}-{slot}",
                Minimum = minimum,
                Maximum = maximum,
                Value = value,
                TickFrequency = Math.Max(parameter.Number("step", 1), .0001f),
                PeqWord = parameter.IsPeq ? slot : null,
                Width = 76,
                Height = 76,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var valueText = new TextBlock
            {
                Text = parameter.EditText(value),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = Brush.Parse("#EAF0F7")
            };
            knob.ValueChanged += (_, change) =>
            {
                valueText.Text = parameter.EditText((float)change.NewValue);
                setParameter(selectedModule, slot, (float)change.NewValue);
            };
            knob.DoubleTapped += (_, _) => resetParameter(selectedModule, slot);
            FirstKnob ??= knob;
            parameters.Children.Add(new Border
            {
                Padding = new Thickness(6),
                Margin = new Thickness(3),
                Background = Brush.Parse("#19212C"),
                CornerRadius = new CornerRadius(6),
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = parameter.Name, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap },
                        knob,
                        valueText
                    }
                }
            });
        }
        content.Children.Add(parameters);
        inspector.Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
