// Our own (odd/tasks/firmware-0.8.5.md T2, S3): the window side of the Scene names Custom 0.8.5 stores on the pedal. The scene bar polls them
// next to the scene status, and its right-click menu sets one through SceneRename (fresh read, confirmation, upstream SceneLabels.Set).
using Avalonia.Controls;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    /// <summary>The device behind the names (tests replace it: nothing opens MIDI).</summary>
    internal Func<ISceneNamesDevice> SceneNamesFactory { get; set; } = () => new UsbSceneNamesDevice();

    /// <summary>Answers the rename confirmation without a dialog (tests); null shows the app's confirmation.</summary>
    internal Func<string, Task<bool>>? ConfirmSceneNameForTest { get; set; }

    // The names are read with the status poll, but only when something may have changed: another preset or Scene, a first read, or
    // every ten seconds (the pedal's own screen can rename too). One extra read per 2 s poll would only add traffic.
    DateTime nextNamesRead;
    int? namesReadSlot, namesReadStatus;

    /// <summary>Follows the detection (names only on Custom 0.8.5) and reads the names after a confirmed scene status.</summary>
    async Task RefreshSceneNamesAsync(LiveEditing session, LibraryEntry entry, int slot, int status)
    {
        bool supported = Firmware.SceneNames.Enabled;
        sceneToolbar.NamesSupported = supported;
        if (!supported) { namesReadSlot = namesReadStatus = null; return; }
        if (sceneToolbar.PedalNames is not null && namesReadSlot == slot && namesReadStatus == status && DateTime.UtcNow < nextNamesRead) return;
        sceneStatusPolling = true; // a scene command waits for this read like it waits for the status poll
        try
        {
            var names = await SceneNamesFactory().ReadAsync();
            if (live != session || liveEntry != entry || liveBusy || liveEdits.Running) return;
            sceneToolbar.SetPedalNames(names);
            (namesReadSlot, namesReadStatus, nextNamesRead) = (slot, status, DateTime.UtcNow.AddSeconds(10));
        }
        catch (Exception error) when (error is IOException or TimeoutException or InvalidDataException or NotSupportedException)
        {
            // A refused or failed read only hides the names: the letters and the song's labels stay (the next poll tries again).
            sceneToolbar.SetPedalNames(null);
            namesReadSlot = null;
        }
        finally { sceneStatusPolling = false; }
    }

    internal Task RenameSceneForTestAsync(int scene, byte id) => RenameSceneAsync(scene, id);

    /// <summary>
    /// "Nombre de escena…": the confirmed write of scene <paramref name="scene"/>'s name (<paramref name="id"/> 0 = the letter alone) through
    /// upstream SceneLabels, under the same guards as a scene command. 7/9 is volatile (L11/L12): the name is stored with the preset right after the write (SceneRename), unless the preset has unsaved edits; then it lives in the pedal's RAM until the preset is saved.
    /// </summary>
    async Task RenameSceneAsync(int scene, byte id)
    {
        if (!Firmware.SceneNames.Enabled)
            throw new NotSupportedException(MacText.T(Firmware.SceneNames.Reason ?? FirmwareSession.ReasonNoSceneNames));
        if (live is null || liveEntry is null || current != liveEntry || liveEntry.DeviceSlot is not int slot || liveBusy || liveEdits.Running || liveEdits.Pending is not null)
            throw new InvalidOperationException(UiText.T("Espera a que termine la edición pendiente."));
        if (LiveEditRefusal() is { } refused)
            throw new InvalidOperationException(refused);
        liveBusy = true;
        var session = live;
        var entry = liveEntry;
        try
        {
            var pollDeadline = DateTime.UtcNow.AddSeconds(5);
            while (polling || sceneStatusPolling)
            {
                if (DateTime.UtcNow > pollDeadline)
                    throw new TimeoutException(MacText.T("La GP-200 no respondió a tiempo. No se envió ningún nombre."));
                await Task.Delay(15);
            }
            var result = await SceneRename.RunAsync(SceneNamesFactory(), slot, scene, id, ConfirmSceneName);
            if (live != session || liveEntry != entry) return;
            ApplySceneRenameResult(entry, result);
        }
        finally
        {
            namesReadSlot = null; // read again at the next poll
            nextSceneStatus = DateTime.MinValue;
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    internal void ApplySceneRenameResultForTest(LibraryEntry entry, SceneRenameResult result) => ApplySceneRenameResult(entry, result);

    /// <summary>The status line the last rename left (tests).</summary>
    internal string? SceneRenameStatusForTest => status.Text;

    void ApplySceneRenameResult(LibraryEntry entry, SceneRenameResult result)
    {
        switch (result.Outcome)
        {
            case SceneRenameOutcome.Written:
                sceneToolbar.SetPedalNames(result.Names);
                // Stored with the preset: nothing is left to save. Otherwise (unsaved edits) the name is RAM only, like the edits.
                if (!result.Persisted) entry.MarkSceneCaptured();
                sceneBadges.MarkDirty();
                status.Text = result.Persisted
                    ? MacText.T("Nombre guardado en el preset de la GP-200 y verificado.")
                    : result.PersistFailure is { } failure
                        // R4-002: 7/9 was verified, the step that keeps it failed: the name is shown, only in the pedal's RAM.
                        ? string.Format(MacText.T("El nombre se escribió y se verificó, pero solo está en la memoria de la GP-200: no se guardó en el preset. {0} Guarda el preset en la pedalera o repite el cambio."), failure.Message.TrimEnd())
                        : MacText.T("Nombre verificado en la memoria de la GP-200. Guarda el preset para conservarlo.");
                break;
            case SceneRenameOutcome.Unchanged:
                sceneToolbar.SetPedalNames(result.Names);
                status.Text = MacText.T("La escena ya tiene ese nombre. No se envió nada.");
                break;
            default:
                status.Text = MacText.T("Nombre cancelado. No se envió nada.");
                break;
        }
    }

    Task<bool> ConfirmSceneName(string question) =>
        ConfirmSceneNameForTest is { } answer ? answer(question) : LibraryDialogs.ConfirmAsync(this, question);
}
