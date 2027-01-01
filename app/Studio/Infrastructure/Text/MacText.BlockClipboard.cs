namespace Gp200.Replica;

internal static partial class MacText
{
    // Block copy / paste (odd/tasks/live-studio-ideas.md S5): the block's right-click menu, the status line and the refusals.
    static readonly Dictionary<string, string> CatalogBlockClipboard = new()
    {
        ["Copiar bloque"] = "Copy block",
        ["Pegar bloque"] = "Paste block",
        ["Opciones del bloque"] = "Block options",
        ["Abre un preset para copiar o pegar un bloque."] = "Open a preset to copy or paste a block.",
        ["Selecciona un bloque de la cadena para copiar o pegar."] = "Select a block of the chain to copy or paste.",
        ["Bloque {0} copiado: {1}. Pégalo en el mismo bloque de este u otro preset."] = "Block {0} copied: {1}. Paste it on the same block of this or another preset.",
        ["Bloque {0} pegado: {1}. Puedes deshacerlo."] = "Block {0} pasted: {1}. You can undo it.",
        ["No hay ningún bloque copiado: usa «Copiar bloque» primero. No se cambió nada."] = "No block is copied: use “Copy block” first. Nothing was changed.",
        ["Copiaste un bloque {0} y este es un bloque {1}: solo se pega en el mismo tipo de bloque. No se cambió nada."] = "You copied a {0} block and this is a {1} block: a block only pastes onto the same kind of block. Nothing was changed.",
        ["El bloque {0} usa un efecto FX Lab, Drop Tune o NAM propio: no se copia. No se copió nada."] = "Block {0} uses an FX Lab, Drop Tune or custom NAM effect: it is not copied. Nothing was copied.",
        ["El bloque {0} de destino usa un efecto FX Lab, Drop Tune o NAM propio: no se sobrescribe. No se cambió nada."] = "The target {0} block uses an FX Lab, Drop Tune or custom NAM effect: it is not overwritten. Nothing was changed.",
        ["El modelo 0x{0} del bloque {1} no existe en el catálogo de este preset. No se copió nada."] = "Model 0x{0} of block {1} is not in this preset's catalog. Nothing was copied.",
        ["El bloque {0} no tiene 15 parámetros. No se copió nada."] = "Block {0} does not have 15 parameters. Nothing was copied.",
        ["El modelo «{0}» no existe en el catálogo de este preset. No se cambió nada."] = "Model “{0}” is not in this preset's catalog. Nothing was changed.",
        ["No se conocen los parámetros de «{0}» en este firmware. No se cambió nada."] = "The parameters of “{0}” are not known on this firmware. Nothing was changed.",
        ["«{0}» no está verificado en este firmware: no se puede poner en el bloque. No se cambió nada."] = "“{0}” is not verified on this firmware: it cannot be put on the block. Nothing was changed.",
        ["El bloque {0} ya tiene esos valores. No se cambió nada."] = "Block {0} already has those values. Nothing was changed.",
        ["Este preset tiene escenas: los valores de escena del bloque siguen el mismo comportamiento que al cambiar el modelo a mano."] = "This preset has Scenes: the block's Scene values follow the same behaviour as changing the model by hand.",
    };
}
