// odd/tasks/effects-area.md: opens the "Efectos" catalog area from the rail.
namespace Gp200.Replica;

public sealed partial class EditorWindow
{
    partial void CreateEffectsArea(ref AreaView? view) => view = new EffectsAreaWindow(new EffectsHost(this));

    /// <summary>
    /// S4: "Usar en el bloque" goes back to the editor with the block selected and applies the model through
    /// <see cref="SetModel"/>, the effect picker's path (live edit or local copy with undo, unsaved chip).
    /// </summary>
    internal async Task UseModelFromEffectsAsync(byte module, AlgorithmInfo model)
    {
        if (current is null || !await NavigateAsync(null) || current is null) return;
        selectedModule = module;
        // The picker skips a pick of the model the block already holds; the selection still shows the block.
        if (model.Code != current.Document.GetEffect(module).Code) SetModel(module, model);
        else RenderDocument();
    }

    /// <summary>Production host: the picker's model list and marks, the open preset and the window's apply path.</summary>
    sealed class EffectsHost(EditorWindow editor) : IEffectsHost
    {
        public IReadOnlyList<AlgorithmInfo> Models(byte module) => editor.Catalog.ForModule(module);
        public PickerMark Mark(AlgorithmInfo model) => editor.Firmware.Mark(model);
        public string? Note => editor.Firmware.PickerNote;
        public uint? CurrentCode(byte module) => editor.current?.Document.GetEffect(module).Code;
        public Task ApplyAsync(byte module, AlgorithmInfo model) => editor.UseModelFromEffectsAsync(module, model);
    }
}
