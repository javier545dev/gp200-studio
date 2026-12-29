// Drum grid rail area (odd/tasks/visual-close.md T3): production host over Core's DrumLive and DeviceSettings.
using Avalonia.Controls;
using Avalonia.Threading;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void OpenDrumArea(ref bool opened)
    {
        // Modal: a second drum window with an older bank copy could overwrite newer patterns when saving.
        _ = new DrumAreaWindow(new DrumHost(this)).ShowDialog(this);
        opened = true;
    }

    sealed class DrumHost(EditorWindow window) : IDrumHost
    {
        readonly DrumLive device = new();

        public bool Connected => window.live is not null;
        public bool Busy => window.liveBusy || window.liveEdits.Running || window.liveEdits.Pending is not null;
        public bool SupportsBank => device.SupportsBank;
        public bool HasBank => device.HasBank;

        static DrumLiveState State(DrumSnapshot s) => new(s.Slot, s.Revision, s.Playing, s.Bytes);
        static DrumSnapshot Snapshot(DrumLiveState s) => new(s.Slot, s.Revision, s.Playing, s.Bytes);

        /// <summary>Progress may arrive from a worker thread; the window only touches controls on the UI thread.</summary>
        static Action<string> OnUi(Action<string> progress) => text =>
        {
            if (Dispatcher.UIThread.CheckAccess()) progress(text);
            else Dispatcher.UIThread.Post(() => progress(text));
        };

        public Task<bool> ConfirmAsync(Window owner, string message) => LibraryDialogs.ConfirmAsync(owner, message);

        public async Task<DrumLiveState> ConnectAsync() => State(await device.Connect());

        public async Task<byte[][]> ReadBankAsync(int[] lengths, Action<string> progress) =>
            [.. (await device.ReadBank(lengths, OnUi(progress))).Select(DrumBank.EncodePattern)];

        public async Task<(DrumLiveState Pattern, int Bpm)> SelectAsync(int slot)
        {
            var (pattern, bpm) = await device.Select(slot);
            return (State(pattern), bpm);
        }

        public async Task<int> ReadTempoAsync() => (await DeviceSettings.ReadAsync()).Drum(2);

        public async Task<int> SetTempoAsync(int bpm) => (await DeviceSettings.ApplyAsync(DeviceSettings.SetDrum(2, bpm))).Drum(2);

        public async Task<DrumLiveState> WriteAsync(DrumLiveState before, byte[] pattern) => State(await device.Write(Snapshot(before), pattern));

        public Task<bool> PlayAsync(DrumLiveState before, bool on) => device.Play(Snapshot(before), on);

        // DrumLive.WriteBank asks for confirmation synchronously in the middle of the upload; it runs on a worker
        // thread so the Avalonia dialog can be awaited on the UI thread while the worker waits for the answer.
        public Task<bool> WriteBankAsync(byte[][] patterns, int[] lengths, Func<int, Task<bool>> confirm, Action<string> progress)
        {
            var decoded = patterns.Select(bytes => DrumBank.DecodePattern(bytes)).ToArray();
            var report = OnUi(progress);
            return Task.Run(() => device.WriteBank(decoded, lengths,
                changed => Dispatcher.UIThread.InvokeAsync(() => confirm(changed)).GetAwaiter().GetResult(), report));
        }

        public bool Differs(int slot, byte[] pattern) => device.Differs(slot, pattern);

        public void RequireLengthSupport(bool changed) => device.RequireLengthSupport(changed);
    }
}
