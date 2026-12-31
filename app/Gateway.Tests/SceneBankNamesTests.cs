namespace Gp200.Replica.Gateway;

/// <summary>
/// odd/tasks/firmware-0.8.5.md T2 (S3): the Scene bank helpers carry the Scene name IDs of a Custom 0.8.5 bundle (.gpscene v2, upstream
/// Mx42PresetBundle.NameIds) through every transformation, so a write_scene or a plain-write restore never silently drops them.
/// </summary>
public class SceneBankNamesTests
{
    static Mx42PresetBundle Named(params byte[] ids)
    {
        var bundle = SceneBankTestsBank();
        for (int scene = 0; scene < ids.Length; scene++)
            if (ids[scene] != 0) bundle = SceneBanks.WithName(bundle, scene, ids[scene]);
        return bundle;
    }

    static Mx42PresetBundle SceneBankTestsBank() => SceneBanksTests.Bank().Bundle;

    [Fact]
    public void ABundleWithoutNamesIsTheV1FileAndItsViewHasNoNameIds()
    {
        var bundle = SceneBankTestsBank();
        Assert.Null(bundle.NameIds);
        Assert.Null(SceneBanks.View(bundle).NameIds);
        Assert.Contains("scene-preset/v1", System.Text.Encoding.UTF8.GetString(SceneBanks.File(bundle)));
    }

    [Fact]
    public void WithNameSetsOneSceneAndTheFileRoundTripsAsV2()
    {
        var named = SceneBanks.WithName(SceneBankTestsBank(), 1, 4);

        Assert.Equal([0, 4, 0, 0, 0, 0, 0, 0], named.NameIds);
        Assert.Equal("gp200-mx42-scene-preset/v2", named.Schema);
        var view = SceneBanks.View(SceneBanks.Parse(SceneBanks.File(named)));
        Assert.Equal([0, 4, 0, 0, 0, 0, 0, 0], view.NameIds);
        Assert.Equal(4, view.Count);
        // Everything else of the bank is as it was.
        Assert.True(SceneBanks.View(SceneBankTestsBank()).Scenes.Length == view.Scenes.Length);
        Assert.Equal(SceneBankTestsBank().Snapshot, named.Snapshot);
    }

    [Fact]
    public void WithNameAddsToTheNamesAlreadyThereAndTheLetterRemovesOne()
    {
        var named = SceneBanks.WithName(Named(0, 4, 0, 15), 2, 31);
        Assert.Equal([0, 4, 31, 15, 0, 0, 0, 0], named.NameIds);
        var cleared = SceneBanks.WithName(named, 1, 0);
        Assert.Equal([0, 0, 31, 15, 0, 0, 0, 0], cleared.NameIds);
        // Every name gone is the plain v1 bundle again (what upstream Create writes for all-zero IDs).
        var none = SceneBanks.WithName(SceneBanks.WithName(SceneBanks.WithName(cleared, 2, 0), 3, 0), 0, 0);
        Assert.Null(none.NameIds);
        Assert.Equal("gp200-mx42-scene-preset/v1", none.Schema);
    }

    [Fact]
    public void WithNameRefusesASceneOutsideTheBankAndAnIdTheFirmwareLacks()
    {
        var bundle = SceneBankTestsBank(); // four Scenes
        Assert.Throws<ArgumentOutOfRangeException>(() => SceneBanks.WithName(bundle, 4, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SceneBanks.WithName(bundle, -1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SceneBanks.WithName(bundle, 0, 32));
    }

    [Fact]
    public void WithSceneKeepsTheNames()
    {
        var edited = SceneBanks.WithScene(Named(0, 4), 1, [(8, 0, 55f)], []);
        Assert.Equal([0, 4, 0, 0, 0, 0, 0, 0], edited.NameIds);
        Assert.Equal([0, 4, 0, 0, 0, 0, 0, 0], SceneBanks.View(edited).NameIds);
    }

    [Fact]
    public void RebaseKeepsTheNames()
    {
        var (bundle, preset) = SceneBanksTests.Bank();
        var named = SceneBanks.WithName(bundle, 2, 9);
        var rebased = SceneBanks.Rebase(named, new PresetDocument(preset));
        Assert.Equal([0, 0, 9, 0, 0, 0, 0, 0], rebased.NameIds);
    }

    [Fact]
    public void ABankWithoutItsScenesHasNoNames()
    {
        var withoutScenes = SceneBanks.WithoutScenes(Named(0, 4));
        Assert.Null(withoutScenes.NameIds);
    }

    [Fact]
    public void TwoBanksThatDifferOnlyInTheirNamesAreNotTheSameBank()
    {
        var plain = SceneBankTestsBank();
        var named = SceneBanks.WithName(plain, 1, 4);
        Assert.False(SceneBanks.SameBank(plain, named));
        Assert.True(SceneBanks.SameBank(named, SceneBanks.Parse(SceneBanks.File(named))));
        Assert.False(SceneBanks.SameBank(named, SceneBanks.WithName(plain, 1, 5)));
        Assert.True(SceneBanks.SameBank(plain, SceneBanks.WithName(SceneBanks.WithName(plain, 1, 4), 1, 0))); // back to no names
    }
}
