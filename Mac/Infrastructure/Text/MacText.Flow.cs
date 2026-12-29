namespace Gp200.Replica;

internal static partial class MacText
{
    // Signal flow (Mac/UI/Flow, block tiles in Mac/UI/WorkspaceControls.cs).
    static readonly Dictionary<string, string> CatalogFlow = new()
    {
        ["Niveles E/S: sin audio USB"] = "I/O levels: no USB audio",
        ["Niveles E/S: audio USB"] = "I/O levels: USB audio",
        ["Los niveles llegan por el audio USB de la GP-200, no por MIDI."] = "Levels come from the GP-200's USB audio, not from MIDI.",
        ["Cadena doble: divide la señal en las ramas A y B y las mezcla"] = "Dual chain: splits the signal into branches A and B and mixes them",
        ["De izquierda a derecha: el orden en que suena"] = "Left to right: the order it plays in",
        ["Punteado: apagado, la señal pasa igual"] = "Dotted: off, the signal passes through",
        ["Ámbar: lo cambia la escena (antes→ahora)"] = "Amber: the scene changes it (before→now)",
        ["Las ramas suenan a la vez; BLEND las mezcla"] = "Both branches play at once; BLEND mixes them",
        ["Arrastra para reordenar"] = "Drag to reorder",
        ["Arrastra para reordenar · con teclado, ⌥ y flechas"] = "Drag to reorder · with the keyboard, ⌥ and arrows",
        ["Rama A"] = "Branch A",
        ["Rama B"] = "Branch B",
        ["Encender o apagar el bloque"] = "Turn the block on or off",
        ["Cadena doble"] = "Dual chain",
        ["Cadena en serie"] = "Serial chain",
    };
}
