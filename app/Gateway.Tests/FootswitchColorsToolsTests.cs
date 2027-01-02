using System.Text.Json.Nodes;

namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T3 (S4, S5): footswitch ON/OFF colors in read_footswitch and set_footswitch. Custom 0.8.5 has them (upstream
/// FootswitchColors), 0.8.4 refuses before anything is journaled, asked or sent. Every write keeps the guarded flow: journal, approval listing the
/// change, re-read before writing, readback, undo. Fakes only: no MIDI, no dialog.
/// </summary>
public class FootswitchColorsToolsTests : IDisposable
{
    const string Nothing = " No se escribió nada.";

    readonly Harness h = new();
    public void Dispose() => h.Dispose();

    FakeSettings Pedal => h.Link.Settings;

    /// <summary>Custom 0.8.5: the pedal answers the color read. Without this call the harness is a 0.8.4 pedal (no colors).</summary>
    void Firmware085(params byte[] pairs) => Pedal.Leds = pairs.Length == 8 ? pairs : [.. pairs, .. new byte[8 - pairs.Length]];

    static JsonNode Json(ToolResult result)
    {
        Assert.False(result.IsError, result.Text);
        return JsonNode.Parse(result.Text)!;
    }

    static string Journal(JsonNode json) => json["journal"]!.GetValue<string>();

    // ---------- read_footswitch ----------

    [Fact]
    public async Task ReadFootswitchListsEachSwitchOnAndOffColorOn085()
    {
        Firmware085(0x12, 0x93, 0x08, 0, 0, 0, 0, 0x87);
        var json = Json(await h.Call("read_footswitch"));

        var colors = json["colors"]!;
        Assert.True(colors["supported"]!.GetValue<bool>());
        var list = colors["footswitches"]!.AsArray();
        Assert.Equal(8, list.Count);
        Assert.Equal(("FS1", "Red", "Off"), (list[0]!["footswitch"]!.GetValue<string>(), list[0]!["on"]!.GetValue<string>(), list[0]!["off"]!.GetValue<string>()));
        Assert.Equal("Auto", list[1]!["off"]!.GetValue<string>()); // the pedal's automatic OFF is reported, even though it cannot be chosen
        Assert.Equal(("Green", "Auto"), (list[1]!["on"]!.GetValue<string>(), list[1]!["off"]!.GetValue<string>()));
        Assert.Equal(("White", "Default"), (list[2]!["on"]!.GetValue<string>(), list[2]!["off"]!.GetValue<string>()));
        Assert.Equal(("Cyan", "White"), (list[7]!["on"]!.GetValue<string>(), list[7]!["off"]!.GetValue<string>()));
        Assert.Equal(["Default", "Off", "Red", "Green", "Yellow", "Blue", "Magenta", "Cyan", "White"], colors["palette"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Equal("Preset", json["activeTemplate"]!.GetValue<string>()); // the rest of the tool is unchanged
        Assert.Equal(3, json["templates"]!.AsArray().Count);
        Assert.Equal(1, Pedal.LedReads);
        Assert.Empty(h.Approver.Requests);
    }

    [Fact]
    public async Task ReadFootswitchOn084SaysThereAreNoColorsAndNeedsNothingElse()
    {
        var json = Json(await h.Call("read_footswitch")); // the harness default: a pedal that answers like 0.8.4 (no colors)

        var colors = json["colors"]!;
        Assert.False(colors["supported"]!.GetValue<bool>());
        Assert.False(colors["available"]!.GetValue<bool>());
        Assert.Contains("0.8.5", colors["reason"]!.GetValue<string>());
        Assert.DoesNotContain("No se pudieron leer", colors["reason"]!.GetValue<string>()); // a firmware without colors is an answer, not an error
        Assert.Null(colors["footswitches"]);
        Assert.Equal(3, json["templates"]!.AsArray().Count);
        Assert.Equal("Wait", json["mode"]!.GetValue<string>());
        Assert.Equal(1, Pedal.LedReads); // one asking, no retry
    }

    // R3-001/R4-004: the color query is an extra round trip; whatever it does, the assignments are returned as before.
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(InvalidDataException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(NotSupportedException))]
    public async Task ReadFootswitchKeepsTheAssignmentsWhenTheColorQueryFails(Type failure)
    {
        Firmware085(0x12);
        Pedal.FailLedRead = (Exception)Activator.CreateInstance(failure, "la lectura de colores murió")!;
        var result = await h.Call("read_footswitch");

        var json = Json(result);
        Assert.Equal("Preset", json["activeTemplate"]!.GetValue<string>());
        Assert.Equal("Wait", json["mode"]!.GetValue<string>());
        var templates = json["templates"]!.AsArray();
        Assert.Equal(3, templates.Count);
        Assert.All(templates, t => Assert.Equal(20, t!["assignments"]!.AsArray().Count));
        Assert.Equal("CTRL 1", templates[0]!["assignments"]![0]!["action"]!.GetValue<string>());
        var colors = json["colors"]!;
        Assert.Null(colors["supported"]); // unknown, not "no"
        Assert.False(colors["available"]!.GetValue<bool>());
        Assert.Contains("No se pudieron leer los colores", colors["reason"]!.GetValue<string>());
        Assert.Contains("la lectura de colores murió", colors["reason"]!.GetValue<string>());
        Assert.Null(colors["footswitches"]);
        Assert.Equal(1, Pedal.LedReads);
    }

    [Fact]
    public async Task ReadFootswitchSaysWhenLedColorsIsOpenOnThePedal()
    {
        Firmware085();
        Pedal.LedStatus = 3;
        var colors = Json(await h.Call("read_footswitch"))["colors"]!;
        Assert.True(colors["supported"]!.GetValue<bool>());
        Assert.False(colors["available"]!.GetValue<bool>());
        Assert.Contains("LED Colors", colors["reason"]!.GetValue<string>());
        Assert.Null(colors["footswitches"]);
    }

    // ---------- set_footswitch: refusals, all before anything is journaled, asked or sent ----------

    async Task AssertRefusedWithNothingSent(object changes, string expected)
    {
        byte[]? before = Pedal.Leds?.ToArray();
        var result = await h.Call("set_footswitch", new { changes });
        Assert.True(result.IsError);
        Assert.Contains(expected, result.Text);
        Assert.EndsWith(Nothing, result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.Empty(Pedal.AppliedLeds);
        Assert.Empty(Pedal.Applied);
        Assert.Equal(before, Pedal.Leds);
        Assert.False(Directory.Exists(h.Paths.Journal));
    }

    [Fact]
    public Task SetFootswitchColorsOn084RefusesAndSendsNothing() =>
        AssertRefusedWithNothingSent(new object[] { new { footswitch = 1, onColor = "Red" } },
            "Los colores de footswitch necesitan el firmware Custom 0.8.5");

    [Fact]
    public async Task SetFootswitchColorsRefusesWhileLedColorsIsOpenOnThePedal()
    {
        Firmware085();
        Pedal.LedStatus = 3;
        await AssertRefusedWithNothingSent(new object[] { new { footswitch = 1, onColor = "Red" } }, "LED Colors");
    }

    [Theory]
    [InlineData("Auto", "«Auto»")]
    [InlineData("Orange", "«Orange»")]
    [InlineData("", "«»")]
    public async Task AnUnknownOrNonChoosableColorIsRefusedListingThePalette(string color, string hint)
    {
        Firmware085();
        await AssertRefusedWithNothingSent(new object[] { new { footswitch = 1, offColor = color } }, hint);
        var result = await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, offColor = color } } });
        Assert.Contains("Default, Off, Red, Green, Yellow, Blue, Magenta, Cyan, White", result.Text);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData("FS9")]
    [InlineData("FS1 + FS5")] // a combination has no LED of its own
    public async Task ColorsOnlyExistForFootswitches1To8(object footswitch)
    {
        Firmware085();
        await AssertRefusedWithNothingSent(new object[] { new { footswitch, onColor = "Red" } }, "«footswitch»");
    }

    [Fact]
    public async Task AColorChangeNeedsAColorAndAFootswitch()
    {
        Firmware085();
        await AssertRefusedWithNothingSent(new object[] { new { footswitch = 1 } }, "«changes»");
        await AssertRefusedWithNothingSent(new object[] { new { onColor = "Red" } }, "«changes»");
        await AssertRefusedWithNothingSent(new object[] { new { template = "User", footswitch = 1, action = "Tuner", onColor = "Red" } }, "«changes»");
    }

    [Fact]
    public async Task ChangesThatChangeNothingAreRefused()
    {
        Firmware085(0x12);
        await AssertRefusedWithNothingSent(new object[] { new { footswitch = 1, onColor = "Red", offColor = "Off" } }, "no cambian nada");
    }

    [Fact]
    public async Task AColorTwiceForTheSameLedIsRefused()
    {
        Firmware085();
        await AssertRefusedWithNothingSent(new object[] { new { footswitch = 1, onColor = "Red" }, new { footswitch = "FS1", onColor = "Blue" } }, "más de una vez");
    }

    // ---------- set_footswitch: the guarded write ----------

    [Fact]
    public async Task SetFootswitchColorsIsGuardedWritesOnceAndSaysWhatChanges()
    {
        Firmware085(0x12, 0x93);
        var json = Json(await h.Call("set_footswitch", new
        {
            changes = new object[]
            {
                new { footswitch = 3, onColor = "Blue", offColor = "yellow" },
                new { footswitch = "FS1", offColor = "Cian" }, // Spanish names and any case are fine
            },
        }));

        Assert.Equal([0x72, 0x93, 0x45, 0, 0, 0, 0, 0], Pedal.Leds);
        Assert.Single(Pedal.AppliedLeds); // every color of the call is one upstream write, never retried
        string message = Assert.Single(h.Approver.Requests).Message;
        Assert.Contains("Color FS3 ON: Default -> Blue", message);
        Assert.Contains("Color FS3 OFF: Default -> Yellow", message);
        Assert.Contains("Color FS1 OFF: Off -> Cyan", message);
        Assert.DoesNotContain("FS2", message);
        Assert.Empty(Pedal.Applied); // no assignment or setting was touched
        Assert.True(File.Exists(Path.Combine(Journal(json), "ajustes-antes.json")));
        Assert.True(File.Exists(Path.Combine(Journal(json), "leds-antes.json")));
        Assert.True(File.Exists(Path.Combine(Journal(json), "leds-despues.json")));
        Assert.Equal([0x12, 0x93, 0, 0, 0, 0, 0, 0], Convert.FromHexString(JsonNode.Parse(File.ReadAllText(Path.Combine(Journal(json), "leds-antes.json")))!["pairs"]!.GetValue<string>()));
    }

    [Fact]
    public async Task AColorKeepsTheOtherNibbleAndAnExistingAutoOff()
    {
        Firmware085(0x92);
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "White" } } }));
        Assert.Equal(0x98, Pedal.Leds![0]); // OFF stays Auto
    }

    [Fact]
    public async Task ADeclinedApprovalSendsNothing()
    {
        Firmware085();
        h.Approver.Answer = false;
        var result = await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 2, onColor = "Red" } } });
        Assert.True(result.IsError);
        Assert.Single(h.Approver.Requests);
        Assert.Empty(Pedal.AppliedLeds);
        Assert.Equal(new byte[8], Pedal.Leds);
    }

    [Fact]
    public async Task ColorsThatMovedWhileTheDialogWasOpenAreNotOverwritten()
    {
        Firmware085();
        h.Approver.During = _ => { Pedal.Leds![0] = 0x05; return Task.CompletedTask; };
        var result = await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "Red" } } });
        Assert.True(result.IsError);
        Assert.Empty(Pedal.AppliedLeds);
        Assert.Equal(0x05, Pedal.Leds![0]);
    }

    [Fact]
    public async Task AReadbackThatDoesNotConfirmTheColorsIsAnErrorAndNothingIsRetried()
    {
        Firmware085();
        Pedal.IgnoreLeds = true;
        var result = await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "Red" } } });
        Assert.True(result.IsError);
        Assert.Single(Pedal.AppliedLeds);
        Assert.Equal(new byte[8], Pedal.Leds);
    }

    [Fact]
    public async Task AUsbFailureDuringTheColorWriteIsReportedAndNotRetried()
    {
        Firmware085();
        Pedal.FailLeds = new IOException("USB cortado");
        var result = await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "Red" } } });
        Assert.True(result.IsError);
        Assert.Contains("USB cortado", result.Text);
        Assert.Empty(Pedal.AppliedLeds);
    }

    // ---------- undo ----------

    [Fact]
    public async Task UndoRestoresThePreviousColorsThroughTheSameGuardedFlow()
    {
        Firmware085(0x12, 0x34);
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "White", offColor = "Magenta" }, new { footswitch = 2, onColor = "Red" } } }));
        Assert.Equal([0x68, 0x32, 0, 0, 0, 0, 0, 0], Pedal.Leds);

        var undo = Json(await h.Call("undo_last_write"));
        Assert.Equal([0x12, 0x34, 0, 0, 0, 0, 0, 0], Pedal.Leds);
        Assert.Equal(2, Pedal.AppliedLeds.Count);
        Assert.Equal(2, h.Approver.Requests.Count); // the undo asks too
        Assert.Contains("deshacer", h.Approver.Requests[1].Message);
        Assert.True(File.Exists(Path.Combine(Journal(undo), "leds-antes.json")));
    }

    [Fact]
    public async Task UndoWarnsWhenAColorChangedAfterTheAgentWroteIt()
    {
        Firmware085(0x12);
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "White" } } }));
        Pedal.Leds![0] = 0x15; // someone changed it on the pedal afterwards
        Json(await h.Call("undo_last_write"));
        Assert.Contains("Atención", h.Approver.Requests[1].Message);
        Assert.Equal(0x12, Pedal.Leds![0]);
    }

    // R4-001 tail: nothing moved after the agent's write, so the undo dialog carries no "something changed" warning.
    [Theory]
    [InlineData(0x12, "White", null)]
    [InlineData(0x12, null, "Magenta")]
    [InlineData(0x00, "Red", "Blue")]
    public async Task UndoOfAColorOnlyEntryDoesNotWarnWhenNothingChangedAfterTheWrite(int start, string? on, string? off)
    {
        Firmware085((byte)start, 0x34);
        var item = new Dictionary<string, object> { ["footswitch"] = 1 };
        if (on is not null) item["onColor"] = on;
        if (off is not null) item["offColor"] = off;
        Json(await h.Call("set_footswitch", new { changes = new object[] { item } }));
        Json(await h.Call("undo_last_write"));

        string undoDialog = h.Approver.Requests[1].Message;
        Assert.DoesNotContain("Atención", undoDialog);
        Assert.DoesNotContain("cambió después", undoDialog);
        Assert.Contains("deshacer", undoDialog);
        Assert.Equal(new byte[] { (byte)start, 0x34, 0, 0, 0, 0, 0, 0 }, Pedal.Leds);
    }

    // The pedal's automatic OFF color can be replaced but never chosen again (upstream Model/FootswitchColors.cs:27-28), so that write cannot be undone:
    // say so in the dialog and in undo_last_write instead of promising a restore that upstream's own range check would refuse.
    [Fact]
    public async Task ReplacingAnAutoOffColorIsDeclaredNotUndoableBeforeAskingAndUndoExplainsWhy()
    {
        Firmware085(0x92);
        var json = Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, offColor = "Red" } } }));
        Assert.Equal(0x22, Pedal.Leds![0]);
        Assert.Contains("no se puede deshacer", json.ToJsonString());
        Assert.DoesNotContain("undo_last_write lo deshace", json.ToJsonString());

        var undo = await h.Call("undo_last_write");
        Assert.True(undo.IsError);
        Assert.Contains("Auto", undo.Text);
        Assert.Equal(0x22, Pedal.Leds![0]);
        Assert.Single(h.Approver.Requests);
    }

    [Fact]
    public async Task ChangingAnAutoOnTheOnNibbleOrAnOffThatWasNotAutoStaysUndoable()
    {
        Firmware085(0x92);
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "Blue" } } })); // OFF stays Auto, untouched
        Json(await h.Call("undo_last_write"));
        Assert.Equal(0x92, Pedal.Leds![0]);
    }

    [Fact]
    public async Task UndoOfColorsOn084FirmwareRefusesAndSendsNothing()
    {
        Firmware085(0x12);
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "White" } } }));
        Pedal.Leds = null; // the pedal now answers like a firmware without colors
        var result = await h.Call("undo_last_write");
        Assert.True(result.IsError);
        Assert.Contains("0.8.5", result.Text);
        Assert.Single(h.Approver.Requests);
        Assert.Single(Pedal.AppliedLeds);
    }

    // ---------- assignments and colors in one call, and the old behavior intact ----------

    // R1-001/R4-001: assignments and colors are two writes (settings records, then the color service); one call mixing them could stop half way,
    // so it is refused whole, before the pedal is touched, journaled or asked.
    const string Separate = "Cambia asignaciones y colores en llamadas separadas";

    [Theory]
    [InlineData("assignment")]
    [InlineData("activeTemplate")]
    [InlineData("mode")]
    public async Task ACallMixingColorsWithOtherSettingsIsRefusedBeforeAnythingHappens(string other)
    {
        Firmware085(0x12);
        object edit = other switch
        {
            "assignment" => new { template = "User", footswitch = "FS1", press = "TAP", action = "Tuner" },
            "activeTemplate" => new { activeTemplate = "User" },
            _ => new { mode = "Initial" },
        };
        await AssertRefusedWithNothingSent(new object[] { edit, new { footswitch = 1, onColor = "Green" } }, Separate);
        await AssertRefusedWithNothingSent(new object[] { new { footswitch = 1, onColor = "Green" }, edit }, Separate); // either order
        Assert.Equal(0, Pedal.LedReads); // refused on the arguments alone
    }

    // ---------- the Custom firmware's Scenes template (index 3) ----------

    /// <summary>FS Template is the 16-bit value at offset 48 of the 0x1007 globals record (DeviceSettings.Globals selector 24).</summary>
    void ActiveTemplate(int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(Pedal.Records.Single(r => r.Type == 0x1007).Value.AsSpan(48), (short)value);

    [Fact]
    public async Task ReadFootswitchNamesTemplateIndex3Escenas()
    {
        ActiveTemplate(3);
        var json = Json(await h.Call("read_footswitch"));
        Assert.Equal("Escenas", json["activeTemplate"]!.GetValue<string>());
        Assert.Equal(["Preset", "Stomp", "User"], json["templates"]!.AsArray().Select(t => t!["template"]!.GetValue<string>())); // the three stored tables, unchanged
    }

    [Fact]
    public async Task ReadFootswitchStillReportsAnIndexNoOneKnowsAsDesconocida()
    {
        ActiveTemplate(7);
        Assert.Equal("desconocida (7)", Json(await h.Call("read_footswitch"))["activeTemplate"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("Escenas")]
    [InlineData(3)]
    public async Task SetFootswitchCannotSelectTheScenesTemplateAndSaysSo(object template)
    {
        var result = await h.Call("set_footswitch", new { changes = new object[] { new { activeTemplate = template } } });
        Assert.True(result.IsError);
        Assert.Contains("Escenas", result.Text);
        Assert.Contains("solo lectura", result.Text);
        Assert.EndsWith(Nothing, result.Text);
        Assert.Empty(h.Approver.Requests);
        Assert.Empty(Pedal.Applied);
        Assert.False(Directory.Exists(h.Paths.Journal));
    }

    [Fact]
    public void TheToolDescriptionsNameTheScenesTemplateAndItsReadOnlyLimit()
    {
        var read = GatewayTools.Definitions.Single(t => t.Name == "read_footswitch");
        Assert.Contains("Escenas", read.Description);
        var set = GatewayTools.Definitions.Single(t => t.Name == "set_footswitch");
        Assert.Contains("Escenas", set.Description);
        Assert.Contains("solo lectura", set.Description);
        var active = set.InputSchema["properties"]!["changes"]!["items"]!["properties"]!["activeTemplate"]!["description"]!.GetValue<string>();
        Assert.Contains("Preset, Stomp o User", active);
        Assert.Contains("Escenas", active);
        Assert.Contains("solo lectura", active);
    }

    [Fact]
    public async Task AMixedCallIsRefusedOn084TooWithTheSameAdvice()
    {
        await AssertRefusedWithNothingSent(new object[] { new { template = "User", footswitch = "FS1", action = "Tuner" }, new { footswitch = 1, onColor = "Green" } }, Separate);
    }

    [Fact]
    public async Task AssignmentsAndColorsInSeparateCallsWorkAndEachUndoesOnItsOwn()
    {
        Firmware085(0x12);
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { template = "User", footswitch = "FS1", press = "TAP", action = "Tuner" } } }));
        Json(await h.Call("set_footswitch", new { changes = new object[] { new { footswitch = 1, onColor = "Green" } } }));
        Assert.Equal(7, new DeviceSettings(Pedal.Records).Footswitch(2, 0));
        Assert.Equal(0x13, Pedal.Leds![0]);

        Json(await h.Call("undo_last_write")); // newest first: the color
        Assert.Equal(0x12, Pedal.Leds![0]);
        Assert.Equal(7, new DeviceSettings(Pedal.Records).Footswitch(2, 0));
        Json(await h.Call("undo_last_write"));
        Assert.Equal(1, new DeviceSettings(Pedal.Records).Footswitch(2, 0));
        Assert.DoesNotContain("Atención", string.Join("\n", h.Approver.Requests.Select(r => r.Message)));
    }

    [Fact]
    public async Task AssignmentsOn084KeepWorkingWithoutAnyColorTraffic()
    {
        var json = Json(await h.Call("set_footswitch", new { changes = new object[] { new { template = "User", footswitch = "FS1", press = "TAP", action = "Tuner" } } }));
        Assert.Equal(7, new DeviceSettings(Pedal.Records).Footswitch(2, 0));
        Assert.False(File.Exists(Path.Combine(Journal(json), "leds-antes.json")));
        Assert.Empty(Pedal.AppliedLeds);
        Assert.Equal(0, Pedal.LedReads); // not even asked: a plain assignment never touches the color service
    }

    [Fact]
    public void TheToolDefinitionsTellAgentsAboutColors()
    {
        var set = GatewayTools.Definitions.Single(t => t.Name == "set_footswitch");
        Assert.Contains("0.8.5", set.Description);
        Assert.Contains("aparte", set.Description); // colors and assignments never share a call
        var properties = set.InputSchema["properties"]!["changes"]!["items"]!["properties"]!.AsObject();
        Assert.Contains("Default, Off, Red, Green, Yellow, Blue, Magenta, Cyan, White", properties["onColor"]!["description"]!.GetValue<string>());
        Assert.Contains("Auto", properties["offColor"]!["description"]!.GetValue<string>());
        Assert.Contains("colors", GatewayTools.Definitions.Single(t => t.Name == "read_footswitch").Description);
    }
}
