// odd/tasks/roadmap-songs-live.md S5/S6: the "Historial" rail area hosted by the main window, the previews it opens as local
// documents ("En este Mac"), the A/B switch in the editor header, and the restore, which is the library's own guarded write.
using Avalonia.Controls;
using Avalonia.Layout;

namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateHistoryArea(ref AreaView? view) => view = new HistoryAreaView(new HistoryHost(this));

    /// <summary>Tests read this folder instead of ~/Documents/GP200 Respaldos.</summary>
    internal string? HistoryRootForTest { get; set; }

    readonly HistorySlotAnswer historySlotAnswer = new();
    internal HistorySlotAnswer HistorySlotAnswerForTest => historySlotAnswer;
    internal int EntryCountForTest => entries.Count;
    internal bool CurrentDocumentDirtyForTest => current?.Dirty == true;

    // ---------- previews ----------

    /// <summary>A backup or journal preset as a local document, shown in the editor. Nothing is written anywhere.</summary>
    internal void OpenHistoryPreview(byte[] bytes, string name)
    {
        AddImportedBytes(bytes, name);
        historyComparison = null;
        _ = GuardAsync(() => ShowHistoryEntryAsync(MacText.T("Vista previa abierta como documento local: no se escribió nada en la GP-200.")), MacText.T("Historial"));
    }

    async Task ShowHistoryEntryAsync(string message)
    {
        // The history view covers the editor: go back to it to show the document.
        await NavigateAsync(null);
        RenderDocument();
        status.Text = message;
    }

    // ---------- A/B ----------

    (LibraryEntry Before, LibraryEntry After)? historyComparison;
    readonly StackPanel abSwitch = new() { Name = "AbSwitch", Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };

    /// <summary>
    /// The before (A) and after (B) presets of a journal entry as two local documents; A is shown and the header's A/B switch
    /// flips between them. Both are read-only previews in the sense that nothing is sent to the pedal or saved.
    /// </summary>
    internal void OpenHistoryComparison(byte[] before, byte[] after, string name)
    {
        AddImportedBytes(before, $"A {name}.prst");
        var a = current!;
        AddImportedBytes(after, $"B {name}.prst");
        var b = current!;
        current = a;
        historyComparison = (a, b);
        _ = GuardAsync(() => ShowHistoryEntryAsync(MacText.T("Comparando A (antes) y B (después): documentos locales, no se escribió nada en la GP-200.")), MacText.T("Historial"));
    }

    /// <summary>The switch shows only while one of the two compared documents is the open one.</summary>
    void PaintAbSwitch()
    {
        bool show = historyComparison is { } pair && entries.Contains(pair.Before) && entries.Contains(pair.After) && (current == pair.Before || current == pair.After);
        abSwitch.IsVisible = show;
        abSwitch.Children.Clear();
        if (!show || historyComparison is not { } both) return;
        abSwitch.Children.Add(AbButton("A", MacText.T("A · antes"), MacText.T("Ver el preset de antes de la escritura"), both.Before));
        abSwitch.Children.Add(AbButton("B", MacText.T("B · después"), MacText.T("Ver el preset como quedó después de la escritura"), both.After));
    }

    Button AbButton(string side, string label, string tip, LibraryEntry entry)
    {
        bool on = current == entry;
        var button = UiButtons.Text(ButtonKind.Small, label, primary: on);
        button.Name = "AbSwitch" + side;
        if (on) button.Classes.Add("ab-on");
        button.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => Guard(() => OpenLocal(entry));
        return button;
    }

    // ---------- restore ----------

    /// <summary>
    /// "Restaurar en la GP-200": the library's own "send to the pedal" for one preset (connection and busy checks, confirmation
    /// with the automatic-backup note, bank write, reread), answering its slot question with <paramref name="slot"/>.
    /// </summary>
    internal async Task RestoreHistorySlotAsync(int slot, byte[] bytes)
    {
        if (libraryPanel is not { } panel) return;
        await GuardAsync(() => HistoryRestore.RunAsync(panel, historySlotAnswer, slot, bytes), MacText.T("Restaurar en la GP-200"));
    }

    sealed class HistoryHost(EditorWindow editor) : IHistoryHost
    {
        public string Root => editor.HistoryRootForTest ?? HistoryStore.DefaultRoot;
        public void OpenPreset(byte[] bytes, string name) => editor.OpenHistoryPreview(bytes, name);
        public void OpenComparison(byte[] before, byte[] after, string name) => editor.OpenHistoryComparison(before, after, name);
        public Task RestoreAsync(int slot, byte[] bytes) => editor.RestoreHistorySlotAsync(slot, bytes);
    }
}
