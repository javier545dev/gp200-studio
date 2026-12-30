using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

[Collection("UiLanguage")]
public sealed class SplitterTests
{
    static string Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static (EditorWindow Window, EditorWorkspace Workspace) Open()
    {
        MacText.SetLanguage("es", persist: false);
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1480, Height = 923 };
        window.Show();
        window.UpdateLayout();
        return (window, window.GetVisualDescendants().OfType<EditorWorkspace>().Single());
    }

    [AvaloniaFact]
    public void The_lower_panel_is_resized_by_dragging_the_grip_within_the_artboard_limits()
    {
        var (window, workspace) = Open();
        var splitter = workspace.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FlowSplitter");
        Assert.Equal(9, splitter.Height);
        Assert.True(splitter.Focusable);
        Assert.True(workspace.FlowRowIsAuto); // until the user drags, the flow is as tall as its content

        double start = workspace.FlowHeight;
        workspace.DragSplitter(120);   // drag down: flow taller, inspector shorter
        window.UpdateLayout();
        Assert.Equal(start + 120, workspace.FlowHeight, 1);

        workspace.DragSplitter(-5000); // never under 132 px of flow
        window.UpdateLayout();
        Assert.Equal(132, workspace.FlowHeight, 1);

        workspace.DragSplitter(5000);  // the inspector never gets under 176 px
        window.UpdateLayout();
        Assert.Equal(workspace.Bounds.Height - 9 - 176, workspace.FlowHeight, 1);

        workspace.ResetFlowHeight();   // double-click: back to auto
        window.UpdateLayout();
        Assert.True(workspace.FlowRowIsAuto);
        window.Close();
    }

    [AvaloniaFact]
    public void The_grip_works_with_the_keyboard()
    {
        var (window, workspace) = Open();
        var splitter = workspace.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FlowSplitter");
        double start = workspace.FlowHeight;
        splitter.Focus();
        Assert.True(splitter.IsFocused, "splitter not focused");
        void Press(Key key, KeyModifiers modifiers = KeyModifiers.None) =>
            splitter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        Press(Key.Down);
        window.UpdateLayout();
        Assert.Equal(start + 16, workspace.FlowHeight, 1);
        Press(Key.Up, KeyModifiers.Shift);
        window.UpdateLayout();
        Assert.Equal(start + 16 - 48, workspace.FlowHeight, 1);
        Press(Key.Home);
        window.UpdateLayout();
        Assert.Equal(132, workspace.FlowHeight, 1);
        window.Close();
    }

    [AvaloniaFact]
    public void The_chosen_height_survives_redrawing_the_preset()
    {
        var (window, workspace) = Open();
        workspace.DragSplitter(80);
        window.UpdateLayout();
        double chosen = workspace.FlowHeight;
        window.RenderDocumentForTests();
        window.UpdateLayout();
        var redrawn = window.GetVisualDescendants().OfType<EditorWorkspace>().Single();
        Assert.Equal(chosen, redrawn.FlowHeight, 1);
        window.Close();
    }

    [AvaloniaFact]
    public void A_taller_flow_area_keeps_the_chain_vertically_centred()
    {
        var (window, workspace) = Open();
        workspace.DragSplitter(220);
        window.UpdateLayout();
        var viewport = workspace.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Name == "FlowViewport");
        var stage = workspace.GetVisualDescendants().OfType<Canvas>().First(c => c.Name == "FlowStage");
        var top = Avalonia.VisualExtensions.TranslatePoint(stage, new Avalonia.Point(0, 0), viewport)!.Value.Y;
        double above = top, below = viewport.Bounds.Height - (top + stage.Bounds.Height);
        Assert.True(above > 20, $"the chain sits at the top ({above:0} px above)");
        Assert.True(Math.Abs(above - below) <= 2, $"not centred: {above:0} px above, {below:0} px below");
        window.Close();
    }

    [AvaloniaFact]
    public void A_preset_opens_with_the_whole_chain_fitted()
    {
        SignalFlowView.FitOnFirstView = true;
        try
        {
            var (window, workspace) = Open();
            var flow = workspace.Flow!;
            Assert.True(flow.FitPressed);
            Assert.InRange(flow.ZoomPercent, 50, 100);
            window.Close();
        }
        finally { SignalFlowView.FitOnFirstView = false; }
    }
}
