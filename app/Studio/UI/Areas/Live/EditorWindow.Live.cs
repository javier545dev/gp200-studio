// odd/tasks/roadmap-songs-live.md S3 / T3: opens the "En vivo" stage view from the rail and feeds it from the editor's own
// scene state. Recall uses the scene bar's command path (SceneToolbar.Execute -> ExecuteToolbarSceneAsync -> SceneMailbox,
// CC80 on a Custom GP-200), so the guards, the readback and the status text are the same as the scene bar's.
namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateLiveArea(ref AreaView? view) => view = new LiveStageView(new LiveHost(this));

    /// <summary>What the stage view shows now: the open preset, the song spec's scene labels and the scene bar's status.</summary>
    internal LiveState BuildLiveState()
    {
        var entry = current;
        var scenes = entry is null ? null : ScenesFor(entry);
        // The scene bar's status is only known while a Custom GP-200 drives it (4 = Scenes mode off, 5 = BASE, else A-H).
        var link = sceneToolbar.Status switch
        {
            null => LiveLink.Offline,
            SceneToolbar.ScenesOff => LiveLink.ScenesOff,
            _ => LiveLink.Ready,
        };
        int? active = sceneToolbar.Status is int status && SceneIdForStatus(status) is { } id ? LiveScenes.IndexOf(id) : null;
        // A scene the spec does not name keeps its letter as the label: show it without text.
        var notes = scenes?.Scenes.GroupBy(scene => scene.Id).Select(group => new LiveSceneNote(group.Key, group.First().Label == group.Key ? "" : group.First().Label)).ToList() ?? [];
        string? name = entry is null ? null : string.IsNullOrWhiteSpace(entry.Document.Name) ? Path.GetFileNameWithoutExtension(entry.Path) : entry.Document.Name;
        return new LiveState(name, entry is null ? null : songCaptions.GetValueOrDefault(entry), notes, link, active, Mx42SceneUsb.Universal ? 8 : 4);
    }

    /// <summary>Recalls scene <paramref name="scene"/> (0-7) like a click on the scene bar's letter, then confirms the status it reports.</summary>
    internal async Task RecallLiveSceneAsync(int scene)
    {
        if (sceneToolbar.Status is not int before || before == SceneToolbar.ScenesOff) return;
        try
        {
            int result = await sceneToolbar.Execute(SceneToolbar.RecallCommandFor(scene));
            sceneToolbar.Confirm(result);
            sceneToolbar.ResetPreview(); // a recall leaves the edits of the previous scene, as in the scene bar
        }
        catch (Exception error)
        {
            sceneToolbar.Confirm(null);
            ReportError(error, MacText.T("Escenas"));
        }
    }

    sealed class LiveHost(EditorWindow editor) : ILiveHost
    {
        public LiveState State => editor.BuildLiveState();
        public Task RecallAsync(int scene) => editor.RecallLiveSceneAsync(scene);
    }
}
