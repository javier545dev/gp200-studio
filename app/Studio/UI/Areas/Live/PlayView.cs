// odd/tasks/firmware-0.8.5.md T5 (S7a): what the pedal's Play View shows, read through the Footswitch area's own host seam (IFootswitchHost):
// the eight footswitches with the assignment each has now, their ON/OFF LED colors where the firmware has them (Custom 0.8.5), and which
// footswitch recalls the active Scene. Read-only; nothing here writes to the pedal.
namespace Gp200.Replica;

/// <summary>One LED color of a footswitch: the firmware color number, its text and its swatch (0 = no fill: "Default").</summary>
internal sealed record PlayViewLed(int Id, string Name, uint Rgb);

/// <summary>
/// One footswitch of Play View. <paramref name="Tap"/> and <paramref name="Hold"/> are its current assignments; <paramref name="Scene"/> is
/// the Scene (0 = A … 7 = H) its TAP recalls in the Scenes template, <paramref name="IsBase"/> when it returns to BASE. <paramref name="On"/>
/// and <paramref name="Off"/> are null where the firmware has no LED colors.
/// </summary>
internal sealed record PlayViewTile(int Number, string Tap, string Hold, int? Scene, bool IsBase, PlayViewLed? On, PlayViewLed? Off);

/// <summary>What one read of the pedal gives Play View. <paramref name="Notice"/> explains anything that could not be shown (or null).</summary>
internal sealed record PlayViewData(string Template, IReadOnlyList<PlayViewTile> Tiles, bool HasColors, string? Notice);

internal static class PlayViewReader
{
    /// <summary>Unknown or unreadable assignment.</summary>
    const string Unknown = "—";

    /// <summary>The actions after the stock ones on the Scene FS table (ids 27-31), named as upstream does.</summary>
    static readonly string[] StoredActions = ["Scene A", "Scene B", "Scene C", "Scene D", "Capture"];

    /// <summary>
    /// The same reads the Footswitch area makes, in the same order and with the same rules (<c>FootswitchAreaWindow.ReadAll</c>): the settings, the Scene FS
    /// table on a Custom pedal, the LED colors only after a ready 22-action table, the scene status to tell the Scenes template from the stock ones. A
    /// table or color read that fails only leaves those parts out (with a notice); a failed settings read throws.
    /// </summary>
    internal static async Task<PlayViewData> ReadAsync(IFootswitchHost host)
    {
        var state = await host.ReadSettingsAsync();
        SceneTable? table = null;
        string? notice = null;
        try
        {
            if (host.IsMx42)
            {
                table = await host.ReadSceneTableAsync();
                if (table.Status != 0) notice = MacText.T("La configuración Scene FS no está lista. Vuelve a leer.");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { notice = ex.Message; }

        PedalFootswitchColors? colors = null;
        if (host.IsMx42 && table is { Status: 0, Actions.Count: 22 })
        {
            try
            {
                var read = await host.ReadColorsAsync();
                if (read is { Ready: true }) colors = read;
                else if (read is not null) notice ??= MacText.T("Colores no disponibles. Cierra LED Colors en la pedalera y vuelve a leerla.");
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or InvalidDataException) { notice ??= MacText.T("No se pudieron leer los colores LED. ") + ex.Message; }
        }

        bool sceneControl = host.IsMx42 || table?.Status is 0 or 1;
        int? sceneStatus = sceneControl ? await host.ReadSceneStatusAsync() : null;
        int template = FootswitchAreaWindow.TemplateFor(state.Global(24), sceneStatus);
        if (template < 0) notice ??= MacText.T("Modo de footswitch desconocido: no se muestran las asignaciones.");
        if (template == 3 && table is not { Status: 0 }) notice ??= MacText.T("Las asignaciones de escenas no se pudieron leer. Vuelve a leer.");

        var tiles = new List<PlayViewTile>();
        for (int i = 0; i < 8; i++)
        {
            string tap = Unknown, hold = Unknown;
            int? scene = null;
            bool isBase = false;
            if (template == 3 && table is { Status: 0 } ready)
            {
                bool wide = ready.Actions.Count == 22;
                (tap, scene, isBase) = SceneAction(state, ready.Actions[i * 2], i * 2, wide);
                (hold, _, _) = SceneAction(state, ready.Actions[i * 2 + 1], i * 2 + 1, wide);
            }
            else if (template is >= 0 and <= 2)
            {
                tap = Stock(state.Footswitch(template, i * 2));
                hold = Stock(state.Footswitch(template, i * 2 + 1));
            }
            tiles.Add(new PlayViewTile(i + 1, tap, hold, scene, isBase, colors is null ? null : Led(colors.On(i)), colors is null ? null : Led(colors.Off(i))));
        }
        return new PlayViewData(TemplateName(template), tiles, colors is not null, notice);
    }

    internal static string TemplateName(int template) => template switch
    {
        0 => MacText.T("Modo Patch"),
        1 => MacText.T("Modo Stomp"),
        2 => MacText.T("Modo User"),
        3 => MacText.T("Escenas"),
        _ => Unknown,
    };

    static string Stock(int action) => action >= 0 && action < DeviceSettings.Actions.Length ? UiText.T(DeviceSettings.Actions[action]) : Unknown;

    static PlayViewLed Led(int id) => id is >= 0 and < 9
        ? new PlayViewLed(id, MacText.T(FootswitchColorCatalog.SpanishNames[id]), FootswitchColorCatalog.Rgb(id))
        : new PlayViewLed(id, id == FootswitchColorCatalog.Auto ? "Auto" : id.ToString(System.Globalization.CultureInfo.InvariantCulture), 0);

    /// <summary>
    /// The text of one Scene FS action, as the Footswitch area's picker shows it (<c>FootswitchAreaWindow.ScenePicker</c>): the stock actions, Scene A-D (27-30),
    /// Capture (31) and, on the 22-action table of universal Custom, BASE (35), the block switches (36-46) and Scene E-H (47-50). A stored 63 (upstream 0.8.5 no
    /// longer writes "Inherit") shows the assignment it inherits. The Scene it recalls is returned too (0-7), or BASE.
    /// </summary>
    static (string Text, int? Scene, bool IsBase) SceneAction(DeviceSettings state, int id, int slot, bool wide)
    {
        if (id >= 0 && id < DeviceSettings.Actions.Length) return (UiText.T(DeviceSettings.Actions[id]), null, false);
        int extra = id - DeviceSettings.Actions.Length;
        if (extra is >= 0 and < 4) return (UiText.T(StoredActions[extra]), extra, false);
        if (extra == 4) return (UiText.T(StoredActions[4]), null, false);
        if (!wide) return (Unknown, null, false);
        if (id == 35) return ("BASE", null, true);
        if (id is >= 36 and <= 46) return ($"{id - 35:00} " + MacText.T("Bloque"), null, false);
        if (id is >= 47 and <= 50) return ($"Scene {(char)('E' + (id - 47))}", id - 47 + 4, false);
        if (id == 63) return (Inherited(state, slot), null, false);
        return (Unknown, null, false);
    }

    /// <summary>"Usuario · action" (User template, slots 0-19) or "EXT · action" (the global EXT FS1/FS2 taps, slots 20 and 21), as the area shows it.</summary>
    static string Inherited(DeviceSettings state, int slot)
    {
        int id = slot < 20 ? state.Footswitch(2, slot) : state.Global(slot == 20 ? 31 : 33);
        string source = slot < 20 ? MacText.T("Usuario") : "EXT";
        string action = id >= 0 && id < DeviceSettings.Actions.Length ? UiText.T(DeviceSettings.Actions[id]) : Unknown;
        return $"{source} · {action}";
    }
}
