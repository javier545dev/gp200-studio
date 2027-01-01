using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Xunit;

namespace Gp200.Replica;

/// <summary>odd/tasks/main-fidelity.md L9: the signal flow is a canvas. One layout at 100 %, the zoom scales it, the view pans.</summary>
[Collection("UiLanguage")]
public sealed class FlowCanvasTests
{
    static readonly byte[] All = Enumerable.Range(0, 11).Select(i => (byte)i).ToArray();
    static FlowRouting Serial => new(All, [], [], [], false, 50, 0, false, null);
    static FlowRouting DualWithBlocks => new(All[..7], [7], [8, 9], [10], true, 50, 0, false, null);
    static FlowRouting DualEmptyLanes => new(All[..4], [], [], All[4..], true, 50, 0, false, null);
    static FlowRouting SerialWithLoop => Serial with { Loop = new FxLoop(false, 0, 3, 0, 6) };

    sealed class Recorder : IFlowActions
    {
        internal readonly List<string> Calls = [];
        public void Move(byte module, int destination) => Calls.Add($"move {module} {destination}");
        public void MoveToGroup(byte module, int group, int rank) => Calls.Add($"group {module} {group} {rank}");
        public void MoveEndpoint(bool send, int group, int position) => Calls.Add($"loop {send} {group} {position}");
        public void Announce(string message) { }
    }

    static (Window Host, SignalFlowView Flow) Show(FlowRouting routing, double width = 1800, double height = 900, IFlowActions? actions = null)
    {
        MacText.SetLanguage("es", persist: false);
        var tiles = Enumerable.Range(0, 11).Select(m => (new ChainBlock((byte)m, PresetDocument.Modules[m], false, m != 2), $"Gain {m}\nLevel {m}"));
        var flow = new SignalFlowView(tiles, routing, actions);
        var host = new Window { Width = width, Height = height, Content = flow };
        host.Show();
        Settle(host);
        return (host, flow);
    }

    static void ZoomTo(Window host, SignalFlowView flow, int zoom)
    {
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        while (flow.ZoomPercent < zoom) flow.ZoomIn();
        Assert.Equal(zoom, flow.ZoomPercent);
        Settle(host);
    }

    /// <summary>Layout, posted work and one rendered frame: pointer hit tests use the rendered (scaled) scene.</summary>
    static void Settle(Window host)
    {
        host.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        host.UpdateLayout();
    }

    static IEnumerable<(string What, FlowRouting Routing)> Layouts() =>
        [("serial", Serial), ("serial with loop", SerialWithLoop), ("dual", DualWithBlocks), ("dual empty lanes", DualEmptyLanes)];

    static Rect InStage(SignalFlowView flow, Visual visual) => new(flow.StagePoint(visual, default), visual.Bounds.Size);

    static Rect OnScreen(Visual visual, Visual root)
    {
        var a = visual.TranslatePoint(default, root)!.Value;
        var b = visual.TranslatePoint(new Point(visual.Bounds.Width, visual.Bounds.Height), root)!.Value;
        return new Rect(a, b);
    }

    static ScrollViewer Viewport(SignalFlowView flow) => flow.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "FlowViewport");

    /// <summary>Every element of the stage and every cable, in stage coordinates.</summary>
    static List<string> StageLayout(Window host, SignalFlowView flow)
    {
        var layout = new List<string> { $"stage {flow.StageSize}", $"metrics {flow.Metrics}" };
        foreach (var tile in flow.Tiles.Where(t => flow.LeftPortOrDefault(t.Module) is not null))
            layout.Add($"tile {tile.Module} {InStage(flow, tile)} name {tile.NameBlock.FontSize} summary {InStage(flow, flow.SummaryBlockFor(tile.Module))}");
        foreach (var named in host.GetVisualDescendants().OfType<Control>().Where(c => c.Name is "MixBox" or "Lane" or "EmptyLane" or "LoopBox" or "LoopSEND" or "LoopRETURN" or "JackPlug"))
            layout.Add($"{named.Name} {InStage(flow, named)}");
        foreach (var run in flow.CableRuns)
            layout.Add(string.Join(" ", run.Select(c => $"{c.From}->{c.To}{(c.Dashed ? "d" : "")}")));
        layout.Add(string.Join(" ", flow.LoopWires.Select(w => $"{w.From}->{w.To}")));
        return layout;
    }

    [AvaloniaFact]
    public void The_stage_layout_is_the_same_at_60_100_and_150_percent()
    {
        foreach (var (what, routing) in Layouts())
        {
            var (host, flow) = Show(routing);
            ZoomTo(host, flow, 100);
            var reference = StageLayout(host, flow);
            foreach (int zoom in new[] { 60, 150, 50 })
            {
                ZoomTo(host, flow, zoom);
                Assert.True(reference.SequenceEqual(StageLayout(host, flow)), $"{what} {zoom} %: the stage was laid out again");
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void The_stage_does_not_depend_on_the_width_of_the_window()
    {
        foreach (var (what, routing) in Layouts())
        {
            var (wide, a) = Show(routing, 2400);
            var (narrow, b) = Show(routing, 900);
            Assert.True(StageLayout(wide, a).SequenceEqual(StageLayout(narrow, b)), $"{what}: the stage changes with the window");
            // The roomy 100 % measures of the approved look.
            Assert.Equal(routing.Dual ? (100d, 104d, 72d) : (112d, 128d, 87d), (a.Metrics.TileWidth, a.Metrics.TileHeight, a.Metrics.Thru));
            wide.Close();
            narrow.Close();
        }
    }

    [AvaloniaFact]
    public void On_screen_everything_scales_by_exactly_the_zoom()
    {
        foreach (var (what, routing) in Layouts())
        {
            var (host, flow) = Show(routing);
            ZoomTo(host, flow, 100);
            var tile = flow.Tiles.First(t => flow.LeftPortOrDefault(t.Module) is not null);
            var plug = host.GetVisualDescendants().OfType<Control>().First(c => c.Name == "JackPlug");
            var tile100 = OnScreen(tile, host);
            var plug100 = OnScreen(plug, host);
            var name100 = OnScreen(tile.NameBlock, host);
            foreach (int zoom in new[] { 50, 60, 130, 150 })
            {
                ZoomTo(host, flow, zoom);
                double k = zoom / 100.0;
                var t = OnScreen(tile, host);
                Assert.Equal(tile100.Width * k, t.Width, 3);
                Assert.Equal(tile100.Height * k, t.Height, 3);
                Assert.Equal(plug100.Width * k, OnScreen(plug, host).Width, 3);
                Assert.Equal(name100.Height * k, OnScreen(tile.NameBlock, host).Height, 3);
                // The distance between two elements scales too: the stage is one picture.
                Assert.Equal((plug100.X - tile100.X) * k, OnScreen(plug, host).X - t.X, 3);
                Assert.Equal(flow.StageSize.Width * k, flow.ContentWidth, 3);
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Cables_are_continuous_at_every_zoom()
    {
        foreach (var (what, routing) in Layouts())
        {
            var (host, flow) = Show(routing);
            for (int zoom = SignalFlowView.MinZoom; zoom <= SignalFlowView.MaxZoom; zoom += 10)
            {
                ZoomTo(host, flow, zoom);
                SignalFlowTests.AssertRunsAreContinuous(flow, $"{what} {zoom} %");
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Zoom_goes_from_50_to_150_percent_in_steps_of_10_and_cmd_0_is_100()
    {
        var (host, flow) = Show(Serial);
        Assert.Equal(100, flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomOut();
        Assert.Equal(50, flow.ZoomPercent);
        flow.ZoomIn();
        Assert.Equal(60, flow.ZoomPercent);
        for (int i = 0; i < 20; i++) flow.ZoomIn();
        Assert.Equal(150, flow.ZoomPercent);
        Assert.True(flow.HandleZoomKey(Key.OemMinus, KeyModifiers.Meta));
        Assert.Equal(140, flow.ZoomPercent);
        Assert.True(flow.HandleZoomKey(Key.D0, KeyModifiers.Meta));
        Assert.Equal(100, flow.ZoomPercent);
        Assert.Equal(1.0, flow.Scale);
        host.Close();
    }

    static void AssertCentred(SignalFlowView flow, string what)
    {
        var viewport = Viewport(flow);
        var stage = flow.GetVisualDescendants().OfType<Canvas>().Single(c => c.Name == "FlowStage");
        var box = OnScreen(stage, viewport);
        if (box.Width <= viewport.Viewport.Width + 0.5)
            Assert.True(Math.Abs(box.Left - (viewport.Viewport.Width - box.Right)) <= 2, $"{what}: not centred sideways ({box} in {viewport.Viewport})");
        if (box.Height <= viewport.Viewport.Height + 0.5)
            Assert.True(Math.Abs(box.Top - (viewport.Viewport.Height - box.Bottom)) <= 2, $"{what}: not centred vertically ({box} in {viewport.Viewport})");
    }

    [AvaloniaFact]
    public void Ajustar_shows_the_whole_stage_at_the_largest_zoom_and_centres_it()
    {
        foreach (var (what, routing) in Layouts())
            foreach (var (width, height) in new[] { (1100d, 700d), (1500d, 500d), (2600d, 1400d) })
            {
                var (host, flow) = Show(routing, width, height);
                flow.ZoomToFit();
                Settle(host);
                Assert.True(flow.FitPressed);
                var area = flow.ViewportSize;
                double k = flow.Scale;
                string at = $"{what} in {width}x{height} at {flow.ZoomPercent} %";
                Assert.InRange(flow.ZoomPercent, 50, 150);
                Assert.True(flow.StageSize.Width * k <= area.Width + 0.5 && flow.StageSize.Height * k <= area.Height + 0.5, $"{at}: the stage does not fit {area}");
                // 1 % more would not fit (or the zoom is already at its top).
                double next = (flow.ZoomPercent + 1) / 100.0;
                Assert.True(flow.ZoomPercent == 150 || flow.StageSize.Width * next > area.Width || flow.StageSize.Height * next > area.Height, $"{at}: not the largest zoom");
                Assert.Equal(new Vector(0, 0), flow.ViewOffset);
                AssertCentred(flow, at);
                host.Close();
            }
    }

    [AvaloniaFact]
    public void A_stage_smaller_than_the_view_stays_centred_at_any_zoom()
    {
        foreach (var (what, routing) in Layouts())
        {
            var (host, flow) = Show(routing, 2600, 1200);
            foreach (int zoom in new[] { 50, 100, 150 })
            {
                ZoomTo(host, flow, zoom);
                AssertCentred(flow, $"{what} {zoom} %");
            }
            host.Close();
        }
    }

    [AvaloniaFact]
    public void Dragging_empty_canvas_space_pans_the_view()
    {
        // 270 px: the legend row no longer takes ~30 px under the canvas (S7), so the same overflow needs a shorter host
        var (host, flow) = Show(Serial, 1000, 270);
        ZoomTo(host, flow, 150);
        var viewport = Viewport(flow);
        Assert.True(viewport.Extent.Width > viewport.Viewport.Width && viewport.Extent.Height > viewport.Viewport.Height, "the stage must overflow both ways");
        var start = flow.ViewOffset;
        // An empty point of the stage: above the jacks, left of the first tile.
        var empty = viewport.TranslatePoint(new Point(10, 10), host)!.Value;
        Assert.IsNotType<ChainBlock>(host.InputHitTest(empty));
        host.MouseDown(empty, MouseButton.Left);
        host.MouseMove(empty - new Point(120, 40), RawInputModifiers.LeftMouseButton);
        host.MouseUp(empty - new Point(120, 40), MouseButton.Left);
        Settle(host);
        Assert.Equal(start + new Vector(120, 40), flow.ViewOffset);
        Assert.Equal(150, flow.ZoomPercent);
        host.Close();
    }

    [AvaloniaFact]
    public void A_plain_wheel_scrolls_and_cmd_wheel_zooms_around_the_pointer()
    {
        var (host, flow) = Show(Serial, 1000, 420);
        ZoomTo(host, flow, 120);
        var viewport = Viewport(flow);
        var stage = flow.GetVisualDescendants().OfType<Canvas>().Single(c => c.Name == "FlowStage");
        var point = viewport.TranslatePoint(new Point(600, 150), host)!.Value;

        host.MouseWheel(point, new Vector(-1, 0));
        Settle(host);
        Assert.True(flow.ViewOffset.X > 0, "a sideways swipe scrolls the canvas");
        Assert.Equal(120, flow.ZoomPercent);

        var under = host.TranslatePoint(point, stage)!.Value;
        host.MouseWheel(point, new Vector(0, 1), RawInputModifiers.Meta);
        Settle(host);
        Assert.True(flow.ZoomPercent > 120, $"Cmd + wheel up zooms in ({flow.ZoomPercent} %)");
        var after = host.TranslatePoint(point, stage)!.Value;
        // The stage is wider than the view: the point under the pointer stays; it is lower than the view, so it stays centred vertically.
        Assert.True(Math.Abs(after.X - under.X) <= 1, $"the stage point under the pointer moved from {under} to {after}");
        AssertCentred(flow, "after Cmd + wheel");
        host.Close();
    }

    [AvaloniaFact]
    public void A_pinch_zooms_around_the_pointer_within_50_and_150_percent()
    {
        var (host, flow) = Show(Serial, 1000, 420);
        var viewport = Viewport(flow);
        var stage = flow.GetVisualDescendants().OfType<Canvas>().Single(c => c.Name == "FlowStage");
        var at = new Point(500, 150);
        var under = viewport.TranslatePoint(at, stage)!.Value;
        flow.Magnify(0.25, at);
        host.UpdateLayout();
        Assert.Equal(125, flow.ZoomPercent);
        var after = viewport.TranslatePoint(at, stage)!.Value;
        Assert.True(Math.Abs(after.X - under.X) <= 1, $"pinch moved {under} to {after}");
        AssertCentred(flow, "after a pinch");
        flow.Magnify(5, at);
        Assert.Equal(150, flow.ZoomPercent);
        flow.Magnify(-0.9, at);
        Assert.Equal(50, flow.ZoomPercent);
        host.Close();
    }

    [AvaloniaFact]
    public void Pressing_a_tile_and_moving_drags_the_block_instead_of_panning()
    {
        var (host, flow) = Show(Serial, 1000, 420);
        ZoomTo(host, flow, 150);
        var tile = flow.Tiles[1];
        var start = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, 30), host)!.Value;
        var before = flow.ViewOffset;
        host.MouseDown(start, MouseButton.Left);
        host.MouseMove(start + new Point(40, 0), RawInputModifiers.LeftMouseButton);
        host.MouseUp(start + new Point(40, 0), MouseButton.Left);
        Settle(host);
        Assert.Equal(before, flow.ViewOffset);
        host.Close();
    }

    [AvaloniaFact]
    public void Drop_targets_are_found_under_the_pointer_at_60_and_150_percent()
    {
        foreach (int zoom in new[] { 60, 150 })
        {
            var recorder = new Recorder();
            var (host, flow) = Show(Serial, 1800, 900, recorder);
            ZoomTo(host, flow, zoom);
            var target = flow.Tiles.Single(t => t.Module == 3);
            var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), host)!.Value;
            var hit = host.InputHitTest(point) as Visual;
            var under = hit as ChainBlock ?? hit?.FindAncestorOfType<ChainBlock>();
            Assert.Same(target, under);
            Assert.True(under!.Drop("8"));
            Assert.Equal(["move 8 3"], recorder.Calls);
            // The point next to the tile, in the gap, is not the tile any more: the hit test follows the scaled stage.
            var gap = target.TranslatePoint(new Point(target.Bounds.Width + flow.Metrics.Gap / 2, target.Bounds.Height / 2), host)!.Value;
            var other = host.InputHitTest(gap) as Visual;
            Assert.NotSame(target, other as ChainBlock ?? other?.FindAncestorOfType<ChainBlock>());
            host.Close();
        }
    }

    static string Chocolate()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "presets", "the-1975", "01-Chocolate.prst");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("presets/the-1975/01-Chocolate.prst");
    }

    static EditorWindow OpenEditor()
    {
        MacText.SetLanguage("es", persist: false);
        EditorWorkspace.ResetRememberedFlowHeights();
        var window = new EditorWindow([Chocolate()], autoConnect: false) { Width = 1440, Height = 900 };
        window.Show();
        Settle(window);
        return window;
    }

    static EditorWorkspace Workspace(Window window) => window.GetVisualDescendants().OfType<EditorWorkspace>().Single();

    [AvaloniaFact]
    public void Clicking_a_tile_opens_the_effect_picker_at_60_and_150_percent()
    {
        foreach (int zoom in new[] { 100, 60, 150 })
        {
            var window = OpenEditor();
            var workspace = Workspace(window);
            var flow = workspace.Flow!;
            if (zoom != 100) ZoomTo(window, flow, zoom);
            var viewport = OnScreen(Viewport(flow), window);
            var tile = flow.Tiles.First(t => t.Module != workspace.SelectedModule && CatalogRuntime.Current.ForModule(t.Module).Length > 3
                && viewport.Contains(t.TranslatePoint(new Point(t.Bounds.Width / 2, 30), window)!.Value));
            var point = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, 30), window)!.Value;
            int clicks = 0;
            tile.Click += (_, _) => clicks++;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Settle(window);
            Assert.Equal(1, clicks);
            // The editor redraws its workspace on a selection: read the new one.
            var redrawn = Workspace(window);
            Assert.Equal(tile.Module, redrawn.SelectedModule);
            Assert.True(redrawn.Picker is { IsOpen: true }, $"{zoom} %: no picker");
            Assert.Equal(tile.Module, redrawn.Picker!.Module);
            Assert.Equal(zoom, redrawn.Flow!.ZoomPercent);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void The_zoom_and_the_pan_survive_a_redraw_of_the_preset()
    {
        var window = OpenEditor();
        var workspace = Workspace(window);
        var flow = workspace.Flow!;
        ZoomTo(window, flow, 150);
        var viewport = Viewport(flow);
        var pan = new Vector(Math.Min(130, viewport.Extent.Width - viewport.Viewport.Width), 0);
        Assert.True(pan.X > 0, "the stage must scroll at 150 %");
        viewport.Offset = pan;
        window.UpdateLayout();

        workspace.Refresh(workspace.SelectedModule);
        window.UpdateLayout();
        var redrawn = workspace.Flow!;
        Assert.NotSame(flow, redrawn);
        Assert.Equal(150, redrawn.ZoomPercent);
        Assert.Equal(pan, redrawn.ViewOffset);

        // A fitted zoom (not a multiple of 10) comes back exactly, still fitted.
        redrawn.ZoomToFit();
        window.UpdateLayout();
        int fittedZoom = redrawn.ZoomPercent;
        workspace.Refresh(workspace.SelectedModule);
        window.UpdateLayout();
        Assert.Equal(fittedZoom, workspace.Flow!.ZoomPercent);
        Assert.True(workspace.Flow!.FitPressed);
        window.Close();
    }

    [AvaloniaFact]
    public void Ajustar_in_the_editor_fits_the_width_even_from_50_percent()
    {
        // The flow row of the editor is Auto: its height follows the scaled stage, so only the width can limit the fit.
        var window = OpenEditor();
        ZoomTo(window, Workspace(window).Flow!, 50);
        Workspace(window).Refresh(Workspace(window).SelectedModule);
        Settle(window);
        var flow = Workspace(window).Flow!;
        Assert.Equal(50, flow.ZoomPercent);
        flow.ZoomToFit();
        Settle(window);
        double k = flow.Scale, next = (flow.ZoomPercent + 1) / 100.0;
        Assert.True(flow.ZoomPercent > 50, $"Ajustar stays at {flow.ZoomPercent} %");
        Assert.True(flow.StageSize.Width * k <= flow.ViewportSize.Width + 0.5, $"{flow.StageSize.Width * k} > {flow.ViewportSize.Width}");
        Assert.True(flow.ZoomPercent == 150 || flow.StageSize.Width * next > flow.ViewportSize.Width, $"not the largest zoom: {flow.ZoomPercent} %");
        window.Close();
    }

    [AvaloniaFact]
    public void The_stage_is_scaled_as_vectors_without_a_bitmap_cache()
    {
        var (host, flow) = Show(Serial);
        ZoomTo(host, flow, 60);
        var zoom = flow.GetVisualDescendants().OfType<LayoutTransformControl>().Single(c => c.Name == "FlowZoom");
        Assert.Equal(new Avalonia.Media.ScaleTransform(0.6, 0.6).Value, zoom.LayoutTransform!.Value);
        Assert.False(zoom.UseRenderTransform);
        Assert.DoesNotContain(flow.GetVisualDescendants(), v => v is Image);
        host.Close();
    }
}
