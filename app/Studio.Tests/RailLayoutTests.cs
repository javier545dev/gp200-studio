using System.Text.Json;
using Xunit;

namespace Gp200.Replica;

/// <summary>Pure rail logic (odd/tasks/studio-rail-overflow.md S1-S3): planner, user order/pins and the json store. No UI.</summary>
public sealed class RailLayoutTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("gp200-rail-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    static readonly string[] Keys = ["A", "B", "C", "D", "E"];

    static List<RailItem> Items(string? pinned = null, double height = 50) =>
        [.. Keys.Select(k => new RailItem(k, height, k == pinned))];

    // 5 x 50 + 4 x 2 = 258
    [Fact]
    public void When_everything_fits_every_area_is_visible_and_there_is_no_more_button()
    {
        var plan = RailLayoutPlanner.Plan(Items(), available: 258, moreHeight: 50, spacing: 2, selectedKey: "A");
        Assert.Equal(Keys, plan.Visible);
        Assert.Empty(plan.Overflow);
        Assert.False(plan.ShowMore);
        Assert.False(plan.SelectedHidden);
    }

    [Fact]
    public void One_pixel_short_moves_the_tail_into_overflow_and_keeps_room_for_the_more_button()
    {
        // available 257: budget for items = 257 - 50 = 207, each item costs 52 -> 3 fit (156), a 4th would reach 208.
        var plan = RailLayoutPlanner.Plan(Items(), available: 257, moreHeight: 50, spacing: 2, selectedKey: null);
        Assert.Equal(["A", "B", "C"], plan.Visible);
        Assert.Equal(["D", "E"], plan.Overflow);
        Assert.True(plan.ShowMore);
    }

    [Fact]
    public void The_overflow_keeps_the_user_order()
    {
        var plan = RailLayoutPlanner.Plan(Items(), available: 120, moreHeight: 50, spacing: 2, selectedKey: null);
        Assert.Equal(["A"], plan.Visible);
        Assert.Equal(["B", "C", "D", "E"], plan.Overflow);
    }

    [Fact]
    public void A_pinned_area_never_overflows_even_when_it_is_last()
    {
        var plan = RailLayoutPlanner.Plan(Items(pinned: "E"), available: 160, moreHeight: 50, spacing: 2, selectedKey: null);
        Assert.Equal(["A", "E"], plan.Visible); // E is reserved first, then A fills the rest
        Assert.Equal(["B", "C", "D"], plan.Overflow);
    }

    [Fact]
    public void Pinned_areas_stay_visible_even_when_they_do_not_fit()
    {
        var items = Keys.Select(k => new RailItem(k, 50, k is "B" or "D")).ToList();
        var plan = RailLayoutPlanner.Plan(items, available: 90, moreHeight: 50, spacing: 2, selectedKey: null);
        Assert.Equal(["B", "D"], plan.Visible);
        Assert.Equal(["A", "C", "E"], plan.Overflow);
    }

    [Fact]
    public void Everything_pinned_means_no_more_button_even_if_it_overflows()
    {
        var items = Keys.Select(k => new RailItem(k, 50, true)).ToList();
        var plan = RailLayoutPlanner.Plan(items, available: 100, moreHeight: 50, spacing: 2, selectedKey: null);
        Assert.Equal(Keys, plan.Visible);
        Assert.False(plan.ShowMore);
    }

    [Fact]
    public void A_selected_area_that_overflows_is_reported_hidden_and_stays_in_the_overflow()
    {
        var plan = RailLayoutPlanner.Plan(Items(), available: 120, moreHeight: 50, spacing: 2, selectedKey: "D");
        Assert.True(plan.SelectedHidden);
        Assert.Contains("D", plan.Overflow);
        Assert.DoesNotContain("D", plan.Visible);
        // A visible selection is not hidden.
        Assert.False(RailLayoutPlanner.Plan(Items(), available: 120, moreHeight: 50, spacing: 2, selectedKey: "A").SelectedHidden);
    }

    [Fact]
    public void Rules_make_an_item_taller_and_count_against_the_room()
    {
        var items = new List<RailItem> { new("A", 61, false), new("B", 50, false), new("C", 50, false) };
        // total = 61 + 50 + 50 + 4 = 165 fits exactly; one pixel less overflows.
        Assert.False(RailLayoutPlanner.Plan(items, 165, 50, 2, null).ShowMore);
        var tight = RailLayoutPlanner.Plan(items, 164, 50, 2, null);
        Assert.Equal(["A"], tight.Visible);
        Assert.Equal(["B", "C"], tight.Overflow);
    }

    // ---- user order and pins ----

    [Fact]
    public void Without_a_saved_layout_the_order_is_the_default_and_nothing_is_pinned()
    {
        var state = new RailLayoutState(Keys);
        Assert.Equal(Keys, state.Order);
        Assert.Empty(state.Pinned);
        Assert.True(state.IsDefault);
    }

    [Fact]
    public void A_saved_order_wins_unknown_keys_are_ignored_and_new_areas_go_to_the_end()
    {
        var state = new RailLayoutState(Keys, savedOrder: ["C", "ZZ", "A", "C"], savedPinned: ["A", "ZZ"]);
        Assert.Equal(["C", "A", "B", "D", "E"], state.Order);
        Assert.Equal(["A"], state.Pinned);
        Assert.False(state.IsDefault);
    }

    [Fact]
    public void Move_swaps_with_the_neighbour_and_stops_at_the_ends()
    {
        var state = new RailLayoutState(Keys);
        Assert.False(state.CanMove("A", -1));
        Assert.False(state.Move("A", -1));
        Assert.False(state.CanMove("E", 1));
        Assert.True(state.Move("B", -1));
        Assert.Equal(["B", "A", "C", "D", "E"], state.Order);
        Assert.True(state.Move("A", 1));
        Assert.Equal(["B", "C", "A", "D", "E"], state.Order);
        Assert.False(state.Move("nope", 1));
    }

    [Fact]
    public void Pin_toggles_and_reset_restores_the_default_order_and_clears_the_pins()
    {
        var state = new RailLayoutState(Keys);
        Assert.True(state.TogglePin("C"));
        Assert.True(state.IsPinned("C"));
        Assert.False(state.TogglePin("C"));
        Assert.False(state.TogglePin("nope"));
        state.TogglePin("D");
        state.Move("E", -1);
        state.Reset();
        Assert.Equal(Keys, state.Order);
        Assert.Empty(state.Pinned);
        Assert.True(state.IsDefault);
    }

    // ---- the json store ----

    [Fact]
    public void The_store_round_trips_order_and_pins()
    {
        var store = new RailLayoutStore(Path.Combine(folder, "nested", "rail.json"));
        var state = new RailLayoutState(Keys);
        state.Move("C", -1);
        state.Move("C", -1);
        state.TogglePin("E");
        Assert.True(store.Save(state));
        var loaded = new RailLayoutStore(store.FilePath).Load(Keys);
        Assert.Equal(["C", "A", "B", "D", "E"], loaded.Order);
        Assert.Equal(["E"], loaded.Pinned);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json at all")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"order\": 5, \"pinned\": \"x\"}")]
    [InlineData("{\"order\": [1, null, {}], \"pinned\": [true]}")]
    public void A_corrupt_or_empty_file_gives_the_default_layout(string content)
    {
        var path = Path.Combine(folder, "rail.json");
        File.WriteAllText(path, content);
        var state = new RailLayoutStore(path).Load(Keys);
        Assert.Equal(Keys, state.Order);
        Assert.Empty(state.Pinned);
    }

    [Fact]
    public void A_missing_file_gives_the_default_layout()
    {
        var state = new RailLayoutStore(Path.Combine(folder, "absent.json")).Load(Keys);
        Assert.True(state.IsDefault);
    }

    [Fact]
    public void Unknown_properties_and_keys_in_the_file_are_ignored()
    {
        var path = Path.Combine(folder, "rail.json");
        File.WriteAllText(path, "{\"version\": 9, \"future\": {\"x\": 1}, \"order\": [\"D\", \"old-area\", \"B\"], \"pinned\": [\"B\", \"old-area\"]}");
        var state = new RailLayoutStore(path).Load(Keys);
        Assert.Equal(["D", "B", "A", "C", "E"], state.Order);
        Assert.Equal(["B"], state.Pinned);
    }

    [Fact]
    public void Saving_writes_valid_json_with_the_documented_shape_and_leaves_no_temp_file()
    {
        var path = Path.Combine(folder, "rail.json");
        var state = new RailLayoutState(Keys);
        state.TogglePin("B");
        Assert.True(new RailLayoutStore(path).Save(state));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(1, doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(Keys, doc.RootElement.GetProperty("order").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["B"], doc.RootElement.GetProperty("pinned").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal([path], Directory.GetFiles(folder));
    }

    [Fact]
    public void An_unwritable_location_reports_false_instead_of_throwing()
    {
        var blocker = Path.Combine(folder, "file");
        File.WriteAllText(blocker, "x");
        Assert.False(new RailLayoutStore(Path.Combine(blocker, "sub", "rail.json")).Save(new RailLayoutState(Keys)));
    }

    [Fact]
    public void The_default_path_lives_in_the_app_data_folder()
    {
        string? previous = RailLayoutStore.DefaultPath;
        try
        {
            RailLayoutStore.DefaultPath = "";
            var fallback = new RailLayoutStore().FilePath;
            Assert.Equal("rail-layout.json", Path.GetFileName(fallback));
            Assert.Equal("GP200 Replica", Path.GetFileName(Path.GetDirectoryName(fallback))); // AppPaths.Root keeps its historical name
            RailLayoutStore.DefaultPath = Path.Combine(folder, "custom.json");
            Assert.Equal(Path.Combine(folder, "custom.json"), new RailLayoutStore().FilePath);
        }
        finally { RailLayoutStore.DefaultPath = previous; }
    }
}
