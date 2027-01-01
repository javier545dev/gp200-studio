// Our own (odd/tasks/live-studio-ideas.md T2, S1): the one edit the leveler makes to a preset, and the Scene-bank rebuild around it. Pure: no pedal.
namespace Gp200.Replica;

internal static class LevelEdit
{
    /// <summary>The level (the preset's own volume, 0-100) of a stored preset; throws InvalidDataException when it is not a GP-200 preset.</summary>
    internal static int LevelOf(byte[] preset) => new PresetDocument(preset).Volume;

    /// <summary>
    /// The preset with its own volume set and every other byte as it was (the editor's own setter, <see cref="PresetDocument.SetGeneral"/>, which rewrites the
    /// name and tempo with the values they already have). Throws ArgumentException when the setter refuses (a name outside printable ASCII, a level outside 0-100).
    /// </summary>
    internal static PresetDocument WithLevel(byte[] preset, int level)
    {
        var document = new PresetDocument(preset);
        document.SetGeneral(document.Name, level, document.Tempo);
        return document;
    }

    /// <summary>
    /// The exported preset + Scene bank with only the preset's own volume changed: the header record of LIVE (BASE is derived from LIVE by
    /// <see cref="Mx42PresetBundle.Create"/>), the Scenes' words, their switches and their names stay (the same rebuild the renames of the upstream bank service do).
    /// </summary>
    internal static Mx42PresetBundle WithLevel(Mx42PresetBundle bundle, int level)
    {
        var live = WithLevel(bundle.LivePreset, level);
        return Mx42PresetBundle.Create(live, new Mx42SceneSnapshot(bundle.Snapshot), bundle.NameIds);
    }
}
