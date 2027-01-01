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
        return new LiveState(name, entry is null ? null : songCaptions.GetValueOrDefault(entry), notes, link, active, Mx42SceneUsb.Universal ? 8 : 4,
            entry is null ? null : PracticeSongFor(entry), sceneToolbar.PedalNames, live is not null ? entry?.DeviceSlot : null);
    }

    // Practice mode (S8b): the song spec of each open preset, looked up once off the UI thread like ScenesFor does. The view
    // shows no practice panel until it is found (the next 400 ms refresh picks it up).
    readonly Dictionary<LibraryEntry, PracticeSong?> practiceSongs = [];
    Task practiceLookup = Task.CompletedTask;

    /// <summary>Completes when the practice song lookup started for the shown preset has finished (tests await it).</summary>
    internal Task PracticeLookupIdle() => practiceLookup;

    PracticeSong? PracticeSongFor(LibraryEntry entry)
    {
        if (practiceSongs.TryGetValue(entry, out var song)) return song;
        practiceSongs[entry] = null; // looked up once
        string path = entry.Path;
        practiceLookup = Task.Run(() => File.Exists(path) ? PracticeSongLookup.ForPresetFile(path) : null).ContinueWith(found =>
        {
            if (found.IsCompletedSuccessfully && found.Result is { } result) practiceSongs[entry] = result;
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return null;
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

    /// <summary>Replaces the Footswitch host Play View reads through (tests: no MIDI is opened).</summary>
    internal Func<IFootswitchHost>? PlayViewSourceForTest { get; set; }

    /// <summary>
    /// S7a: one read of what the pedal's Play View shows, through the Footswitch area's own host (upstream DeviceSettings, Scene FS table and LED colors over the
    /// live session). Null, reading nothing, when no pedal is connected or a live edit/bank write owns it; read errors reach the caller as they are.
    /// </summary>
    internal async Task<PlayViewData?> ReadPlayViewAsync()
    {
        IFootswitchHost source = PlayViewSourceForTest?.Invoke() ?? new FootswitchAreaHost(this);
        if (!source.Connected || source.Busy) return null;
        return await PlayViewReader.ReadAsync(source);
    }

    // ---------- Concert show (odd/tasks/concert-mode.md S5): read-only towards the pedal ----------

    /// <summary>The repository folder the concert files are looked up in (tests point it at a temp checkout); null = found from the app's own folder or the working directory.</summary>
    internal string? ConcertRootForTest { get; set; }

    string? ConcertRoot() => ConcertRootForTest ?? ConcertShowLocator.RepoRoot(AppContext.BaseDirectory, Directory.GetCurrentDirectory());

    internal IReadOnlyList<LiveConcertChoice> LiveConcertChoices() => ConcertRoot() is { } root ? ConcertShowLocator.Choices(root) : [];

    internal ConcertShow OpenLiveConcert(LiveConcertChoice choice) =>
        ConcertShowLoader.Load(choice.Path, ConcertRoot() ?? throw new IOException(MacText.T("No se encontró la carpeta del proyecto con presets/concerts/.")));

    /// <summary>
    /// The show changes song: the pedal selects the slot through the very path a click on a preset of the list takes (<see cref="SelectPedalSlotAsync"/>:
    /// BankService.SelectAsync, then the window follows the pedal). It never writes. True only when the open preset is now that slot; a refusal
    /// (no pedal, operation in progress, selection not confirmed) is reported in the status bar by that path and gives false.
    /// </summary>
    internal async Task<bool> SelectConcertSlotAsync(int slot)
    {
        await SelectPedalSlotAsync(slot);
        return live is not null && liveEntry?.DeviceSlot == slot;
    }

    /// <summary>
    /// The pedal's slot names through the library's own read (<see cref="IPedalBank.ReadAllAsync"/>, a read of the 256 slots) while this window owns the pedal.
    /// Null, reading nothing, when no pedal is connected or a live edit or another operation owns it; read errors reach the caller as they are.
    /// </summary>
    internal async Task<IReadOnlyList<PedalSlot>?> ReadConcertSlotsAsync()
    {
        if (((ILibraryHost)this).Pedal is not { } pedal || ((ILibraryHost)this).Busy || polling || sceneStatusPolling) return null;
        liveBusy = true; // polls and edits wait until the read ends
        try { return await pedal.ReadAllAsync(); }
        finally
        {
            liveBusy = false;
            PumpQueuedLive();
        }
    }

    // S6: while the Live concert show is open the scene status is polled about every 0.5 s (else every 2 s), so the show follows the footswitches.
    bool concertFollowing;

    /// <summary>The scene status polling period: half a second while the Live concert show is open, two seconds otherwise.</summary>
    internal static TimeSpan SceneStatusInterval(bool concertFollowing) => concertFollowing ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromSeconds(2);

    internal TimeSpan SceneStatusPollInterval => SceneStatusInterval(concertFollowing);

    sealed class LiveHost(EditorWindow editor) : ILiveHost
    {
        public LiveState State => editor.BuildLiveState();
        public Task RecallAsync(int scene) => editor.RecallLiveSceneAsync(scene);
        public IReadOnlyList<LiveConcertChoice> Concerts => editor.LiveConcertChoices();
        public ConcertShow OpenConcert(LiveConcertChoice choice) => editor.OpenLiveConcert(choice);
        public Task<bool> SelectSlotAsync(int slot) => editor.SelectConcertSlotAsync(slot);
        public Task<IReadOnlyList<PedalSlot>?> ReadPedalSlotsAsync() => editor.ReadConcertSlotsAsync();
        public void SetConcertFollowing(bool on) => editor.concertFollowing = on;
        public Task<PlayViewData?> ReadPlayViewAsync() => editor.ReadPlayViewAsync();
        public IPracticeDrums? PracticeDrums => drums ??= new LiveDrums(editor);
        IPracticeDrums? drums;
    }

    /// <summary>
    /// The pedal drums for practice mode, over Core's DrumLive and DeviceSettings (the same calls as the Batería area): select the
    /// stock pattern, set the tempo, play; stop. Live only: nothing is stored in the bank. The pattern and tempo stay selected
    /// afterwards, as after <c>load_song</c> with drums. Needs a Custom GP-200 with the Drum Live firmware (DrumLive.Connect refuses otherwise).
    /// </summary>
    sealed class LiveDrums(EditorWindow editor) : IPracticeDrums
    {
        readonly DrumLive device = new();

        public async Task StartAsync(int pattern, int bpm)
        {
            if (editor.live is null) throw new IOException(MacText.T("Conecta la GP-200 para usar la batería."));
            if (editor.liveBusy || editor.liveEdits.Running || editor.liveEdits.Pending is not null)
                throw new IOException(MacText.T("Espera a que termine la operación en curso con la GP-200."));
            await device.Connect(); // refuses without Custom + Drum Live
            var (selected, _) = await device.Select(pattern - 1);
            var settings = await DeviceSettings.ApplyAsync(DeviceSettings.SetDrum(2, bpm));
            if (settings.Drum(2) != bpm) throw new IOException(MacText.T("La GP-200 no confirmó el tempo de la batería."));
            await device.Play(selected, true);
        }

        public async Task StopAsync()
        {
            var current = await device.Connect();
            if (current.Playing) await device.Play(current, false);
        }
    }
}
