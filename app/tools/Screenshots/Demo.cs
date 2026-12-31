// Demo data and the privacy guard of the documentation screenshots (odd/tasks/docs-screenshots-mcp.md S1).
//
// Every folder the app reads is redirected into the tool's sandbox before the window exists (Program.Main); this file fills those
// folders with a fixed, fake set (backups, journal, sync queue, AI draft) built from the repository's own presets/the-1975, so each
// capture shows meaningful data and none of it comes from the person who runs the tool. `Privacy` then checks the text of every
// captured view for the real home path or user name and refuses to write the image when it finds one.
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Gp200.Ai.Providers;
using Gp200.Replica;

namespace Gp200.Replica.Tools.Screenshots;

/// <summary>Who must never appear in an image: the real home folder and the real user name (taken before HOME is redirected).</summary>
static class Privacy
{
    static string[] homes = [];
    static Regex? user;

    /// <summary>The real home folder (the capture process runs with HOME redirected, so the launcher hands it over) and the user name.</summary>
    internal static void Capture(string? realHome)
    {
        homes = new[] { realHome }
            .Where(h => !string.IsNullOrWhiteSpace(h) && h!.TrimEnd('/').Length > 1)
            .Select(h => h!.TrimEnd('/')).Distinct(StringComparer.Ordinal).ToArray();
        string name = Environment.UserName;
        // A very short name ("me") would match ordinary words; the home path check still covers it.
        user = name.Length >= 3 ? new Regex($"(?<![A-Za-z0-9]){Regex.Escape(name)}(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) : null;
    }

    /// <summary>The first piece of visible text of the window that names the real home or user, or null. Text only, never the value itself in a log.</summary>
    internal static string? Find(Window window)
    {
        foreach (var visual in window.GetVisualDescendants().Prepend(window))
        {
            foreach (string? text in TextsOf(visual))
            {
                if (string.IsNullOrEmpty(text)) continue;
                if (homes.Any(home => text.Contains(home, StringComparison.OrdinalIgnoreCase)))
                    return $"a {visual.GetType().Name} shows the real home folder";
                if (user is not null && user.IsMatch(text))
                    return $"a {visual.GetType().Name} shows the real user name";
            }
        }
        return null;
    }

    static IEnumerable<string?> TextsOf(Visual visual)
    {
        switch (visual)
        {
            case TextBlock block: yield return block.Text; break;
            case TextBox box: yield return box.Text; yield return box.Watermark; break;
        }
        if (visual is ContentControl { Content: string content }) yield return content;
        if (visual is Control control && ToolTip.GetTip(control) is string tip) yield return tip;
        if (visual is Control named) yield return Avalonia.Automation.AutomationProperties.GetName(named);
    }

    /// <summary>True when <paramref name="path"/> is the sandbox or inside it.</summary>
    internal static bool Inside(string sandbox, string path)
    {
        string full = Path.GetFullPath(path);
        string root = Path.GetFullPath(sandbox).TrimEnd('/');
        return full == root || full.StartsWith(root + "/", StringComparison.Ordinal);
    }
}

static class Demo
{
    /// <summary>The three slots the demo uses on the pedal: 01-A (Chocolate), 02-A (The Sound), 03-A (Robbers).</summary>
    const int Chocolate = 0, TheSound = 4, Robbers = 8;

    static byte[] Preset(string folder, string file) => File.ReadAllBytes(Path.Combine(folder, file));

    static string[] Presets(string folder) =>
        Directory.GetFiles(folder, "*.prst").Select(Path.GetFileName).Select(f => f!).Where(f => char.IsAsciiDigit(f[0]) && f[2] == '-' && string.CompareOrdinal(f[..2], "13") < 0).Order(StringComparer.Ordinal).ToArray();

    // ---------- History ----------

    /// <summary>
    /// Four full backups (app, agent, before-firmware, older app) of different sizes, newest first by folder date, and three journal
    /// entries with their before/after presets, all under <paramref name="root"/> (the History area's root).
    /// </summary>
    internal static void SeedHistory(string root, string presetsDir)
    {
        var files = Presets(presetsDir);
        void Backup(string relative, int count)
        {
            string folder = Path.Combine(root, relative);
            Directory.CreateDirectory(folder);
            for (int slot = 0; slot < Math.Min(count, files.Length); slot++)
                File.WriteAllBytes(Path.Combine(folder, FullBackup.PresetFile(slot)), Preset(presetsDir, files[slot]));
        }
        Backup("2026-12-30 18-42-10", 12);
        Backup("agente/2026-12-30 14-07-55", 4);
        Backup("antes de actualizar/2026-12-29 22-29-23", 9);
        Backup("2026-12-28 20-15-02", 8);

        // The journal as the gateway writes it (HistoryStore reads entrada.json with PascalCase fields). The "after" preset is the
        // same bytes as the "before" one: the screenshots only show the list and the change lines.
        Entry(root, 1, "write", Slot: TheSound, "edit_preset", "2026-12-30T17:20:41+00:00", "aplicado", "aprobado en el diálogo",
            ["AMP Gain 40 → 55", "DLY Mix 8 → 25"], Preset(presetsDir, "02-The-Sound.prst"));
        Entry(root, 2, "write", Slot: Chocolate, "load_song", "2026-12-30T17:48:09+00:00", "aplicado", "aprobado en el diálogo",
            ["AMP Gain 45 → 50", "MOD Depth 45 → 65", "RVB Mix 20 → 30"], Preset(presetsDir, "01-Chocolate.prst"));
        Entry(root, 3, "write", Slot: Robbers, "write_scene", "2026-12-30T18:05:33+00:00", "cancelado", null,
            ["B · DST on", "B · DLY Mix 25"], Preset(presetsDir, "03-Robbers.prst"));
    }

    static void Entry(string root, int sequence, string kind, int Slot, string tool, string created, string status, string? approval, string[] changes, byte[] preset)
    {
        string position = BankService.Position(Slot);
        string name = new PresetDocument(preset).Name;
        string folder = Path.Combine(root, "agente", "diario", $"{sequence:D6}-{DateTime.Parse(created).ToUniversalTime():yyyyMMdd-HHmmss}-{kind}-{position}");
        Directory.CreateDirectory(folder);
        var json = new Dictionary<string, object?>
        {
            ["Id"] = Path.GetFileName(folder), ["Kind"] = kind, ["Slot"] = Slot, ["Position"] = position, ["BeforeName"] = name, ["NewName"] = name,
            ["Source"] = tool, ["Status"] = status, ["Created"] = created, ["Finished"] = created, ["Error"] = null, ["UndoOf"] = null, ["Undone"] = false,
            ["Tool"] = tool, ["Changes"] = changes, ["Target"] = null, ["NoUndo"] = null, ["Slots"] = null, ["Approval"] = approval,
        };
        File.WriteAllText(Path.Combine(folder, "entrada.json"), JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        File.WriteAllBytes(Path.Combine(folder, "antes.prst"), preset);
        File.WriteAllBytes(Path.Combine(folder, "despues.prst"), preset);
    }

    // ---------- Sync ----------

    /// <summary>A preset for 02-A, an IR and a setting (Global EQ on) waiting for the pedal; returns their ids so the tool can take them out again.</summary>
    internal static IReadOnlyList<string> SeedSync(SyncQueue queue, string presetsDir)
    {
        byte[] sound = Preset(presetsDir, "02-The-Sound.prst");
        // Fixed times (shown in local time), so a regenerated image only changes when the app does.
        var day = new DateTime(2026, 12, 30, 22, 0, 0, DateTimeKind.Utc);
        return
        [
            queue.Add(new SyncDraft(SyncKind.Preset, SyncSource.App, TheSound, new PresetDocument(sound).Name, Payload: sound), day.AddMinutes(12)).Id,
            queue.Add(new SyncDraft(SyncKind.Ir, SyncSource.Agent, 3, "Twin 2x12 Cap", Payload: Wav()), day.AddMinutes(29)).Id,
            queue.Add(new SyncDraft(SyncKind.Setting, SyncSource.App, 30, "Global EQ", Value: 1), day.AddMinutes(48)).Id,
        ];
    }

    /// <summary>One second of silence as a mono 16-bit 48 kHz WAV: the queue only needs bytes, the screenshots never send it.</summary>
    static byte[] Wav()
    {
        const int samples = 48000, bytes = samples * 2;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8); writer.Write(36 + bytes); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(48000); writer.Write(96000); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(bytes); writer.Write(new byte[bytes]);
        return stream.ToArray();
    }

    // ---------- AI ----------

    /// <summary>The draft the AI area previews: the real "Chocolate" song of the repository's spec, as a model would return it.</summary>
    internal static DraftResult Draft(string songsFile)
    {
        var root = JsonNode.Parse(File.ReadAllText(songsFile))!;
        var song = (root is JsonObject o ? o["songs"]![0]! : root[0]!).DeepClone().AsObject();
        var spec = new JsonObject { ["songs"] = new JsonArray(song) };
        // A path shown with "~", never the real folder of whoever runs the tool (the file does not exist; the demo never refines).
        return new DraftResult("~/Documents/GP200 AI drafts/" + song["file"] + ".json", spec, song["name"]!.GetValue<string>(), "gemini", "gemini-helium", 1, false);
    }
}
