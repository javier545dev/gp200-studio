// Our own (odd/tasks/roadmap-songs-live.md T15, S11): the Scene bank of a song, planned with the app's own helpers (Studio/Device/SceneBanks over the
// upstream bundle). It is the same mapping the gateway's load_song uses (PlanScene / SeedSongScenes: a first bank seeded like create_scenes, every
// Scene a copy of BASE, then Scenes A-D set from the spec's structured scenes on the words the pedal's Scenes own), with refusals instead of
// GatewayRefusal. Nothing here talks to the pedal.
using Gp200.Ai.Song;
using Gp200.Replica.Songs;

namespace Gp200.Replica;

/// <summary>A song's bank: the bundle to import, the scenes filled, the scene memory it needs and the limit, and notes for what the pedal will not take.</summary>
internal sealed record SongBankPlan(Mx42PresetBundle Bank, IReadOnlyList<string> Filled, int Bytes, int Limit, IReadOnlyList<string> UnnamedScenes);

internal static class SongScenePlanner
{
    static SongWriteRefusal Refuse(string text) => new(text);
    const string NothingWritten = " No se escribió nada.";

    /// <summary>
    /// The bank BEFORE the preset is written, for the confirmation and the refusals: seeded from what the slot holds now. Its identity keys and
    /// ownership masks are the old preset's, so the pedal would reject it; what is imported is <see cref="Seed"/>, built after the plain write.
    /// </summary>
    internal static SongBankPlan Preview(Mx42PresetBundle old, SongBuild build, PresetDocument document, Catalog catalog, int sceneCount, bool names)
    {
        var (first, _, _) = First(SceneBanks.WithoutScenes(old), document, sceneCount);
        return Fill(first, build, document, catalog, names);
    }

    /// <summary>
    /// Phase 2: <paramref name="fresh"/> is the bank the pedal reports AFTER the preset was stored (the identity of the new models). The first bank is
    /// seeded from it like create_scenes, then scenes A-D are applied. A refusal here happens after the preset was written.
    /// </summary>
    internal static SongBankPlan Seed(Mx42PresetBundle fresh, byte[] stored, SongBuild build, Catalog catalog, int sceneCount, bool names)
    {
        var document = new PresetDocument(stored);
        var (first, _, _) = First(fresh, document, sceneCount);
        var plan = Fill(first, build, document, catalog, names);
        if (plan.Bytes > plan.Limit)
            throw Refuse(string.Format(MacText.T("Las escenas no caben en la memoria de escenas de la pedalera: se estiman {0} bytes y el límite es {1}."), plan.Bytes, plan.Limit));
        return plan;
    }

    /// <summary>
    /// T8 (a pedal preset in a concert): the bank BEFORE the copy is written, for the confirmation and the refusals; <paramref name="old"/> is what the target holds now
    /// (its identity is the old preset's, so what is imported is <see cref="SeedCopy"/>, built after the plain write) and <paramref name="source"/> the source's bank.
    /// </summary>
    internal static SongBankPlan PreviewCopy(Mx42PresetBundle old, Mx42PresetBundle source, PresetDocument document, int sceneCount, bool names)
    {
        var (first, _, _) = First(SceneBanks.WithoutScenes(old), document, sceneCount);
        return Copy(first, source, names);
    }

    /// <summary>
    /// T8 phase 2 of a copy: <paramref name="fresh"/> is the bank the pedal reports AFTER the copy's preset was stored (the identity of the new models); the first
    /// bank is seeded from it like create_scenes and every Scene of <paramref name="source"/> is put on it (its switches and owned words, and its names on 0.8.5).
    /// </summary>
    internal static SongBankPlan SeedCopy(Mx42PresetBundle fresh, byte[] stored, Mx42PresetBundle source, int sceneCount, bool names)
    {
        var (first, _, _) = First(fresh, new PresetDocument(stored), sceneCount);
        var plan = Copy(first, source, names);
        if (plan.Bytes > plan.Limit)
            throw Refuse(string.Format(MacText.T("Las escenas no caben en la memoria de escenas de la pedalera: se estiman {0} bytes y el límite es {1}."), plan.Bytes, plan.Limit));
        return plan;
    }

    /// <summary>Each Scene of <paramref name="source"/> on <paramref name="first"/> (every Scene a copy of BASE): what differs from BASE, on the words the target's Scenes own.</summary>
    static SongBankPlan Copy(Mx42PresetBundle first, Mx42PresetBundle source, bool names)
    {
        var from = SceneBanks.View(source);
        var target = SceneBanks.View(first);
        if (from.Count > target.Count)
            throw Refuse(string.Format(MacText.T("El preset de origen tiene {0} escenas y el destino solo {1}."), from.Count, target.Count) + NothingWritten);
        var current = first;
        var filled = new List<string>();
        for (int scene = 0; scene < from.Count; scene++)
        {
            var values = new List<(int Module, int Slot, float Value)>();
            var switches = new List<(int Module, bool Enabled)>();
            for (int module = 0; module < 11; module++)
            {
                var want = from.Scenes[scene][module];
                var have = target.Scenes[scene][module];
                if (want.Enabled != have.Enabled) switches.Add((module, want.Enabled));
                for (int slot = 0; slot < 15; slot++)
                    if (target.Owns(module, slot) && BitConverter.SingleToInt32Bits(want.Values[slot]) != BitConverter.SingleToInt32Bits(have.Values[slot]))
                        values.Add((module, slot, want.Values[slot]));
            }
            if (values.Count > 0 || switches.Count > 0) current = SceneBanks.WithScene(current, scene, values, switches);
            filled.Add(((char)('A' + scene)).ToString());
        }
        if (names && from.NameIds is { } ids)
            for (int scene = 0; scene < from.Count && scene < ids.Length; scene++)
                if (ids[scene] != 0) current = SceneBanks.WithName(current, scene, ids[scene]);
        var (bytes, limit) = SceneBanks.Size(current);
        return new(current, filled, bytes, limit, []);
    }

    static (Mx42PresetBundle Bundle, int Bytes, int Limit) First(Mx42PresetBundle seed, PresetDocument stored, int sceneCount)
    {
        if (sceneCount != 8)
            throw Refuse(string.Format(MacText.T("Crear escenas necesita el firmware Custom con ocho escenas (Scenes Universal); este ofrece {0}."), sceneCount) + NothingWritten);
        return SceneBanks.FirstBank(seed, stored);
    }

    /// <summary>Each scene of the song on <paramref name="first"/> (every Scene a copy of BASE), then the pedal's own size estimate.</summary>
    static SongBankPlan Fill(Mx42PresetBundle first, SongBuild build, PresetDocument document, Catalog catalog, bool names)
    {
        var current = first;
        var filled = new List<string>();
        var unnamed = new List<string>();
        foreach (var scene in build.Scenes)
        {
            var view = SceneBanks.View(current);
            if (scene.Index >= view.Count)
                throw Refuse(string.Format(MacText.T("Escena {0}: el preset tendrá {1} escenas: A … {2}."), scene.Id, view.Count, (char)('A' + view.Count - 1)) + NothingWritten);
            var values = new List<(int Module, int Slot, float Value)>();
            var switches = new List<(int Module, bool Enabled)>();
            Plan(scene, view, document, catalog, values, switches);
            if (scene.Routing is { } change && build.Routing is { } routing) PlanRouting(scene, change, routing, view, values);
            if (values.Count > 0 || switches.Count > 0) current = SceneBanks.WithScene(current, scene.Index, values, switches);
            if (names) current = NameScene(current, scene, unnamed);
            filled.Add(scene.Id);
        }
        var (bytes, limit) = SceneBanks.Size(current);
        return new(current, filled, bytes, limit, unnamed);
    }

    static string Label(PresetDocument document, Catalog catalog, int module) =>
        catalog.Find(module, document.GetEffect(module).Code)?.Module is { Length: > 0 } name ? name : PresetDocument.Modules[module];

    static string Number(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One scene's block switches and parameter words, checked against the catalog (range, options) and against the words the pedal's Scenes own.</summary>
    static void Plan(SongScene scene, SceneBankView view, PresetDocument document, Catalog catalog,
        List<(int Module, int Slot, float Value)> values, List<(int Module, bool Enabled)> switches)
    {
        var state = view.Scenes[scene.Index].Select(b => new SceneBlockState(b.Enabled, (float[])b.Values.Clone())).ToArray();
        SongWriteRefusal Scene(string text) => Refuse(string.Format(MacText.T("Escena {0}: {1}"), scene.Id, text) + NothingWritten);
        foreach (var change in scene.Changes)
        {
            int module = change.ModuleIndex;
            if (module is < 0 or >= 11) throw Scene(string.Format(MacText.T("bloque desconocido «{0}»."), change.Module));
            string label = Label(document, catalog, module);
            var effect = document.GetEffect(module);
            if (change.On is true && catalog.Find(module, effect.Code) is { IsNone: true })
                throw Scene(string.Format(MacText.T("el bloque {0} está vacío (sin modelo): no se puede encender."), label));
            if (change.On is bool on && on != state[module].Enabled)
            {
                state[module] = state[module] with { Enabled = on };
                switches.Add((module, on));
            }
            foreach (var parameter in change.Params)
            {
                var algorithm = catalog.Find(module, effect.Code) is { ParametersKnown: true, IsNone: false } known ? known
                    : throw Scene(string.Format(MacText.T("no se conocen los parámetros del modelo de {0} en el catálogo de la pedalera."), label));
                var sceneEffect = effect with { Enabled = state[module].Enabled, Parameters = state[module].Values };
                var info = algorithm.Parameters.FirstOrDefault(p => string.Equals(p.Name.Trim(), parameter.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw Scene(string.Format(MacText.T("{0} ({1}) no tiene el parámetro «{2}»."), label, algorithm.Name, parameter.Name));
                float value = (float)parameter.Value;
                if (info.Menus.Count > 0)
                {
                    var menu = info.Menus.FirstOrDefault(m => m.Value == value)
                        ?? throw Scene(string.Format(MacText.T("{0} {1}: valor no válido ({2})."), label, info.Name, Number(value)));
                    value = menu.Value;
                }
                else
                {
                    var (minimum, maximum) = info.Bounds(sceneEffect);
                    if (!float.IsFinite(value) || value < minimum || value > maximum)
                        throw Scene(string.Format(MacText.T("{0} {1} fuera de rango: {2} (de {3} … {4})."), label, info.Name, Number(value), Number(minimum), Number(maximum)));
                }
                if (!view.Owns(module, info.Slot))
                {
                    var owned = algorithm.Parameters.Where(p => view.Owns(module, p.Slot)).Select(p => p.Name).ToList();
                    throw Scene(string.Format(MacText.T("las escenas de la pedalera no guardan «{0}» de {1}; "), info.Name, label) +
                        (owned.Count == 0 ? MacText.T("no guardan ningún parámetro de ese bloque.") : string.Format(MacText.T("guardan: {0}."), string.Join(", ", owned))));
                }
                if (BitConverter.SingleToInt32Bits(state[module].Values[info.Slot]) == BitConverter.SingleToInt32Bits(value)) continue;
                state[module].Values[info.Slot] = value;
                values.Add((module, info.Slot, value));
            }
        }
    }

    /// <summary>
    /// A scene's Dual Chain change (blend, alignment, inverted): the scene owns VOL words 13 (the packed CHAIN word) and 14 (BLEND), so it is up to two
    /// more words for the scene. The topology (Start/Split/End) is the preset's and never changes here.
    /// </summary>
    static void PlanRouting(SongScene scene, SongSceneRouting change, SongRouting routing, SceneBankView view, List<(int Module, int Slot, float Value)> values)
    {
        const int vol = 10, chainWord = 13, blendWord = 14;
        float[] state = view.Scenes[scene.Index][vol].Values;
        Mx42ChainConfig held;
        try { held = Mx42ChainConfig.Decode(BitConverter.SingleToUInt32Bits(state[chainWord]), state[blendWord]); }
        catch (InvalidDataException) { held = new(routing.Start, routing.Split, routing.End, routing.Align, routing.Inverted, (float)routing.Blend); }
        var wanted = held with { Blend = change.Blend is { } blend ? (float)blend : held.Blend, Align = change.Align ?? held.Align, Inverted = change.Inverted ?? held.Inverted };
        if (wanted.Blend == held.Blend && wanted.Align == held.Align && wanted.Inverted == held.Inverted) return;
        if (!view.Owns(vol, chainWord) || !view.Owns(vol, blendWord))
            throw Refuse(string.Format(MacText.T("Escena {0}: las escenas de la pedalera no guardan la mezcla ni la alineación de la cadena doble."), scene.Id) + NothingWritten);
        if (wanted.Blend != held.Blend) values.Add((vol, blendWord, wanted.Blend));
        if (wanted.Align != held.Align || wanted.Inverted != held.Inverted) values.Add((vol, chainWord, BitConverter.UInt32BitsToSingle(wanted.Pack())));
    }

    /// <summary>
    /// Custom 0.8.5: the song scene's label becomes the Scene's name on the pedal only when its short name ("Chorus" of "Chorus: MOD on.") is exactly
    /// one of the 31 names, ignoring case; otherwise the Scene keeps its letter and its id is reported (it is something the write does not do).
    /// </summary>
    static Mx42PresetBundle NameScene(Mx42PresetBundle current, SongScene scene, List<string> unnamed)
    {
        if (string.IsNullOrWhiteSpace(scene.Label) || scene.Label.Trim().Equals(scene.Id, StringComparison.OrdinalIgnoreCase)) return current;
        if (SceneNameCatalog.ForSpecLabel(scene.Label) is not byte id)
        {
            unnamed.Add(scene.Id);
            return current;
        }
        return SceneBanks.WithName(current, scene.Index, id);
    }
}
