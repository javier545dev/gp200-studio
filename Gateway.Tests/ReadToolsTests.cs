using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>S2: read tools, each one inside the pedal lock (S5) and released afterwards.</summary>
public sealed class ReadToolsTests : IDisposable
{
    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    [Fact]
    public async Task Pedal_status_reports_the_detected_firmware_its_capabilities_and_the_active_slot()
    {
        var status = Json(await h.Call("pedal_status"));
        Assert.True((bool)status["connected"]!);
        Assert.Equal("Custom", (string?)status["firmware"]);
        Assert.Equal("MX42", (string?)status["catalog"]);
        Assert.Contains("SceneSnapshot", status["capabilities"]!.AsArray().Select(c => (string)c!));
        Assert.Equal(8, (int)status["scenes"]!);
        Assert.True((bool)status["fxLab"]!);
        Assert.Equal(1, (int)status["activeSlot"]!["slot"]!);
        Assert.Equal("01-B", (string?)status["activeSlot"]!["position"]);
        Assert.Equal("Preset 1", (string?)status["activeSlot"]!["name"]);
        Assert.Equal(1, h.Link.Closed);
        Assert.False(h.Lock.IsHeld); // released after the call
        Assert.Null(new PedalLock(h.Lock.Path).ForeignHolder());
        Assert.Contains("\"Owner\":\"gateway\"", h.Link.LockDuringSession);
    }

    [Fact]
    public async Task Pedal_status_says_stock_when_custom_does_not_answer()
    {
        h.Link.Detected = DetectedFirmware.NotDetected("La pedalera no respondió a HELLO.", []);
        h.Link.Catalog = Presets.Stock();
        var status = Json(await h.Call("pedal_status"));
        Assert.Equal("Stock (Custom no detectado)", (string?)status["firmware"]);
        Assert.Equal("Stock", (string?)status["catalog"]);
        Assert.Equal("La pedalera no respondió a HELLO.", (string?)status["reason"]);
        Assert.Empty(status["capabilities"]!.AsArray());
    }

    [Fact]
    public async Task Pedal_status_without_a_pedal_is_not_connected_and_opens_nothing()
    {
        h.Link.Available = false;
        var status = Json(await h.Call("pedal_status"));
        Assert.False((bool)status["connected"]!);
        Assert.Equal(0, h.Link.Opened);
        Assert.False(h.Lock.IsHeld);
    }

    [Fact]
    public async Task Other_tools_without_a_pedal_refuse_clearly()
    {
        h.Link.Available = false;
        var result = await h.Call("list_slots");
        Assert.True(result.IsError);
        Assert.Contains("No hay ninguna GP-200 conectada", result.Text);
    }

    [Fact]
    public async Task List_slots_returns_the_256_positions_and_names()
    {
        var slots = Json(await h.Call("list_slots"))["slots"]!.AsArray();
        Assert.Equal(256, slots.Count);
        Assert.Equal("01-A", (string?)slots[0]!["position"]);
        Assert.Equal("Preset 0", (string?)slots[0]!["name"]);
        Assert.Equal("64-D", (string?)slots[255]!["position"]);
        Assert.True((bool)slots[255]!["empty"]!);
    }

    [Fact]
    public async Task Read_slot_writes_the_prst_into_a_folder()
    {
        string folder = Path.Combine(h.Folder, "out");
        var read = Json(await h.Call("read_slot", new { slot = "01-C", folder }));
        string path = (string)read["path"]!;
        Assert.Equal(Path.Combine(folder, "01-C Preset 2.prst"), path);
        Assert.Equal(h.Link.Bank.Slots[2], File.ReadAllBytes(path));
        Assert.Equal("Preset 2", (string?)read["name"]);
    }

    [Fact]
    public async Task Read_slot_never_overwrites_an_existing_file()
    {
        string folder = Path.Combine(h.Folder, "out");
        Directory.CreateDirectory(folder);
        string taken = Path.Combine(folder, "01-C Preset 2.prst");
        File.WriteAllText(taken, "mine");
        File.WriteAllText(Path.Combine(folder, "01-C Preset 2-2.prst"), "mine too");
        var read = Json(await h.Call("read_slot", new { slot = "01-C", folder }));
        Assert.Equal(Path.Combine(folder, "01-C Preset 2-3.prst"), (string)read["path"]!);
        Assert.Equal("mine", File.ReadAllText(taken));
        Assert.Equal(h.Link.Bank.Slots[2], File.ReadAllBytes((string)read["path"]!));
    }

    [Fact]
    public async Task Read_slot_refuses_a_folder_outside_the_users_home()
    {
        string outside = Path.Combine(Path.GetTempPath(), $"gp200-outside-{Guid.NewGuid():N}");
        foreach (string folder in new[] { outside, Path.Combine(h.Folder, "..", Path.GetFileName(outside)) })
        {
            var result = await h.Call("read_slot", new { slot = 2, folder });
            Assert.True(result.IsError);
            Assert.Contains("carpeta personal", result.Text);
        }
        Assert.False(Directory.Exists(outside));
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task Read_slot_without_a_folder_returns_base64()
    {
        var read = Json(await h.Call("read_slot", new { slot = 2 }));
        Assert.Equal(h.Link.Bank.Slots[2], Convert.FromBase64String((string)read["base64"]!));
        Assert.Equal(h.Link.Bank.Slots[2].Length, (int)read["bytes"]!);
    }

    [Theory]
    [InlineData("65-A")]
    [InlineData("01-E")]
    [InlineData("256")]
    [InlineData("")]
    public async Task An_invalid_slot_is_refused_before_touching_the_pedal(string slot)
    {
        var result = await h.Call("read_slot", new { slot });
        Assert.True(result.IsError);
        Assert.Contains("Posición no válida", result.Text);
        Assert.Equal(0, h.Link.Opened);
    }

    [Fact]
    public async Task Inventory_lists_ir_and_snaptone_slots_or_why_they_could_not_be_read()
    {
        h.Link.Parts = new([1], null, "sin estado", null, "Sin catálogo IR", [], null);
        var inventory = Json(await h.Call("inventory"));
        Assert.Equal("Sin catálogo IR", (string?)inventory["ir"]!["error"]);
        Assert.Empty(inventory["snapTone"]!["slots"]!.AsArray());
        Assert.Contains("audio", (string?)inventory["note"]);
    }

    [Fact]
    public async Task Backup_full_writes_the_same_contents_as_the_apps_full_backup_under_agente()
    {
        var backup = Json(await h.Call("backup_full"));
        string folder = (string)backup["folder"]!;
        Assert.Equal(Path.Combine(h.Paths.AgentBackups, "2026-12-29 10-30-01"), folder);
        Assert.Equal(256, Directory.GetFiles(folder, "*.prst").Length);
        Assert.Equal(h.Link.Bank.Slots[0], File.ReadAllBytes(Path.Combine(folder, FullBackup.PresetFile(0))));
        Assert.True(File.Exists(Path.Combine(folder, FullBackup.ManifestFile)));
        Assert.True(File.Exists(Path.Combine(folder, FullBackup.IdentityFile)));
        Assert.Equal(256, (int)backup["presets"]!);
        Assert.False(h.Link.Bank.Wrote);
    }
}
