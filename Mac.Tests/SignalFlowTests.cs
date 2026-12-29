using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>Redesign T2 (odd/tasks/ui-redesign.md S2, S4, S5): the signal flow from ENTRADA to SALIDA.</summary>
[Collection("UiLanguage")]
public sealed class SignalFlowTests
{
    static (EditorWindow Window, SignalFlowView Flow) Open()
    {
        MacText.SetLanguage("es", persist: false);
        var window = new EditorWindow([], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        window.UpdateLayout();
        return (window, window.GetVisualDescendants().OfType<SignalFlowView>().Single());
    }

    [AvaloniaFact]
    public void The_flow_runs_from_input_through_every_block_to_output_in_chain_order()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        Assert.Equal(doc.Chain.ToArray(), flow.Tiles.Select(t => t.Module).ToArray());
        Assert.Equal(["Entrada", "Salida"], flow.JackLabels);
        // ENTRADA -> 11 blocks -> SALIDA = 12 cables, each from one element's right edge to the next one's left edge.
        Assert.Equal(12, flow.Cables.Count);
        Assert.All(flow.Cables, c => Assert.True(c.To.X > c.From.X, $"{c.From} -> {c.To}"));
        window.Close();
    }

    [AvaloniaFact]
    public void A_bypassed_block_is_drawn_as_off_and_the_cable_through_it_is_dashed()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        for (int i = 0; i < flow.Tiles.Count; i++)
        {
            bool on = doc.GetEffect(flow.Tiles[i].Module).Enabled;
            Assert.Equal(on, flow.Tiles[i].BypassChecked);
            // Cable i enters tile i; it is dashed when that block is bypassed.
            Assert.Equal(!on, flow.Cables[i].Dashed);
        }
        window.Close();
    }

    [AvaloniaFact]
    public void Each_block_shows_a_short_parameter_summary_under_it()
    {
        var (window, flow) = Open();
        var doc = window.CurrentDocument!;
        var amp = flow.Tiles.Single(t => t.Module == 3);
        var catalog = CatalogRuntime.Current;
        var first = catalog.Find(3, doc.GetEffect(3).Code)!.Parameters.First();
        Assert.Contains(first.Name, flow.SummaryFor(3));
        window.Close();
    }

    [AvaloniaFact]
    public void Zoom_steps_between_60_and_150_percent_and_fit_puts_the_whole_chain_in_view()
    {
        var (window, flow) = Open();
        int start = flow.ZoomPercent; // fitted on open when the chain is wider than the view
        flow.ZoomIn();
        Assert.Equal(Math.Min(start + 10, 150), flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomIn();
        Assert.Equal(150, flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        Assert.Equal(60, flow.ZoomPercent);

        flow.ZoomToFit();
        window.UpdateLayout();
        Assert.InRange(flow.ZoomPercent, 60, 150);
        Assert.True(flow.ContentWidth * flow.ZoomPercent / 100 <= flow.ViewportWidth + 1, $"{flow.ContentWidth} x {flow.ZoomPercent}% vs {flow.ViewportWidth}");
        window.Close();
    }

    [AvaloniaFact]
    public void Blocks_changed_by_the_selected_scene_are_marked()
    {
        var (window, flow) = Open();
        flow.MarkSceneChanges(new HashSet<byte> { 2, 8 });
        Assert.Equal(new byte[] { 2, 8 }, flow.Tiles.Where(t => t.SceneChanged).Select(t => t.Module).OrderBy(m => m).ToArray());
        flow.MarkSceneChanges(new HashSet<byte>());
        Assert.DoesNotContain(flow.Tiles, t => t.SceneChanged);
        window.Close();
    }

    [AvaloniaFact]
    public void A_chain_wider_than_the_view_is_fitted_on_open_and_cables_are_straight()
    {
        var (window, flow) = Open();
        Assert.True(flow.ContentWidth * flow.ZoomPercent / 100 <= flow.ViewportWidth + 1, $"{flow.ContentWidth} x {flow.ZoomPercent}% vs {flow.ViewportWidth}");
        Assert.All(flow.Cables, c => Assert.Equal(c.From.Y, c.To.Y, 1));
        window.Close();
    }
}
