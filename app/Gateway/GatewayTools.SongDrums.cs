// Our own (odd/tasks/roadmap-songs-live.md T8, S8a): the drums of a song. A song spec may carry `drums` ({ pattern, bpm }, validated by
// app/Ai SongBuilder.ResolveDrums, the same rules as tools/lib/song.mjs). load_song / load_setlist leave the pedal on that stock pattern and tempo
// by the same two global drum settings the app's Settings area edits (DeviceSettings.SetDrum 0 = pattern, 2 = tempo; read back by the settings
// service itself) AFTER the preset write was verified, inside the same guarded flow: the change is a line of the one dialog and of the journal,
// the state before goes into antes-bateria.json before anything is sent, and undo_last_write restores it. The pedal's drum state is global, not
// per preset, so a change always asks the human: a slot grant (agent mode) does not cover it.
// Not done on purpose: the song's tempo is not written to the preset's own tempo or to a DLY Sync; nothing in the app or gateway ties the
// drum tempo to a delay's Sync, and the song specs use fixed delay times in milliseconds (Sync OFF).
using System.Text.Json;
using System.Text.Json.Nodes;
using Gp200.Replica.Songs;

namespace Gp200.Replica.Gateway;

internal sealed partial class GatewayTools
{
    /// <summary>The state of the drums the pedal keeps in its global drum record: the selected pattern (1-100) and the tempo in BPM.</summary>
    internal sealed record DrumsState(int Pattern, int Bpm);

    /// <summary>
    /// What a song's drums do to the pedal: the state read before, the state the song wants and the line shown in the dialog. <see cref="Applied"/>
    /// is what the pedal reported after the change (null until it was made).
    /// </summary>
    internal sealed class DrumsStage(DrumsState before, DrumsState after, string label)
    {
        public DrumsState Before { get; } = before;
        public DrumsState After { get; } = after;
        public string Label { get; } = label;
        public DrumsState? Applied { get; set; }
        public bool Changes => Before != After;
    }

    /// <summary>The journal copies of the drum state: before the write (only when it changes) and as read back after it.</summary>
    internal const string BeforeDrumsFile = "antes-bateria.json", AfterDrumsFile = "despues-bateria.json";

    static string PatternText(int pattern) =>
        pattern is >= 1 and <= DrumPatterns.Count ? $"patrón {pattern} «{DrumPatterns.Style(pattern - 1)}»" : $"patrón {pattern}";

    static string DrumsLine(DrumsStage stage) => stage.Changes
        ? $"{stage.Label}: {PatternText(stage.After.Pattern)} a {stage.After.Bpm} BPM (ahora: {PatternText(stage.Before.Pattern)}, {stage.Before.Bpm} BPM)"
        : $"{stage.Label}: la pedalera ya está en el {PatternText(stage.After.Pattern)} a {stage.After.Bpm} BPM; sin cambios";

    static DrumsState DrumsOf(IReadOnlyList<WireRecord> records)
    {
        var settings = new DeviceSettings(records);
        return new(settings.Drum(0) + 1, settings.Drum(2));
    }

    static byte[] DrumsFile(DrumsState state) => JsonBytes(new { pattern = state.Pattern, name = state.Pattern is >= 1 and <= DrumPatterns.Count ? DrumPatterns.Style(state.Pattern - 1) : null, bpm = state.Bpm });

    static DrumsState? ReadDrumsFile(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path));
            if (node?["pattern"]?.GetValue<int>() is not { } pattern || node["bpm"]?.GetValue<int>() is not { } bpm) return null;
            return pattern is >= 1 and <= DrumPatterns.Count && bpm is >= 40 and <= 250 ? new DrumsState(pattern, bpm) : null;
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>Reads what the pedal holds now and plans the change to <paramref name="wanted"/>; an unreadable state refuses before anything is sent.</summary>
    static async Task<DrumsStage> PlanDrumsAsync(IPedalSession session, DrumsState wanted, string label)
    {
        try { return new DrumsStage(DrumsOf(await session.Settings.ReadAsync()), wanted, label); }
        catch (Exception error) when (error is not (GatewayRefusal or OutOfMemoryException))
        {
            throw new GatewayRefusal($"No se pudo leer la batería de la pedalera: {SongText.Clean(error.Message, 200).TrimEnd('.')}." + NothingSent);
        }
    }

    /// <summary>
    /// Sends the pattern, then the tempo, each through the settings service (it skips what is already set and throws unless the pedal's own read
    /// confirms the change). Returns null when the pedal reports the wanted state, else why not; never throws except for a lost process.
    /// </summary>
    static async Task<string?> ApplyDrumsAsync(IPedalSession session, DrumsStage stage)
    {
        try
        {
            await session.Settings.ApplyAsync(DeviceSettings.SetDrum(0, stage.After.Pattern - 1));
            var records = await session.Settings.ApplyAsync(DeviceSettings.SetDrum(2, stage.After.Bpm));
            stage.Applied = DrumsOf(records);
            return stage.Applied == stage.After ? null : $"la pedalera quedó en el {PatternText(stage.Applied.Pattern)} a {stage.Applied.Bpm} BPM";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return SongText.Clean(error.Message, 200).TrimEnd('.');
        }
    }

    /// <summary>The tool result of a drum stage: what the song asked for, what the pedal had, and whether the pedal confirmed it.</summary>
    static JsonObject DrumsNode(DrumsStage stage)
    {
        var shown = stage.Applied ?? stage.After;
        return new JsonObject
        {
            ["pattern"] = shown.Pattern,
            ["name"] = shown.Pattern is >= 1 and <= DrumPatterns.Count ? DrumPatterns.Style(shown.Pattern - 1) : null,
            ["bpm"] = shown.Bpm,
            ["previousPattern"] = stage.Before.Pattern,
            ["previousBpm"] = stage.Before.Bpm,
            ["changed"] = stage.Changes,
            ["verified"] = !stage.Changes || stage.Applied == stage.After,
        };
    }

    /// <summary>
    /// After the preset write was verified: applies the stage's change, keeps the readback in the journal and returns the problem (null = confirmed).
    /// The caller reports a problem as a verification failure; the entry stays undoable (antes-bateria.json is already in the folder).
    /// </summary>
    static async Task<(string? Problem, byte[]? File)> ApplyDrumsStageAsync(IPedalSession session, DrumsStage stage)
    {
        if (!stage.Changes) return (null, null);
        string? problem = await ApplyDrumsAsync(session, stage);
        return (problem, stage.Applied is { } read ? DrumsFile(read) : null);
    }

    static string DrumsMismatchText(string position, string problem, string folder, bool undoable) =>
        $"Se escribió y verificó el preset en {position}, pero la batería no quedó como pide la canción: {problem}. Revisa la pedalera; el estado previo está en {folder}" +
        (undoable ? "; undo_last_write restaura el preset y la batería." : ".");

    /// <summary>The drum stage of an undo: put the journaled state back, and warn when the pedal's drums moved since the agent's write.</summary>
    sealed record UndoDrums(DrumsState Previous, DrumsState? Written, string Label = "Batería (se restaura)")
    {
        internal static UndoDrums? Read(string folder) =>
            ReadDrumsFile(Path.Combine(folder, BeforeDrumsFile)) is { } previous ? new UndoDrums(previous, ReadDrumsFile(Path.Combine(folder, AfterDrumsFile))) : null;
    }

    /// <summary>The undo's own warning when the drums are not what the agent's write left (null when they are, or unknown).</summary>
    static string? UndoDrumsWarning(UndoDrums? undo, DrumsStage? stage) =>
        undo?.Written is { } written && stage is { } s && s.Before != written
            ? "Atención: la batería cambió después de la escritura del agente; se perderá lo que tiene ahora (queda copiado en el diario)."
            : null;
}
