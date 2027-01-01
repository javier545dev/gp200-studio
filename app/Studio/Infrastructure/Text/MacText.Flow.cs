namespace Gp200.Replica;

internal static partial class MacText
{
    // Signal flow (Studio/UI/Flow, block tiles in Studio/UI/WorkspaceControls.cs).
    static readonly Dictionary<string, string> CatalogFlow = new()
    {
        ["Esta pedalera no permite cambiar la cadena doble en vivo. Desconéctate para editar el archivo del preset."] = "This pedal cannot switch Dual Chain live. Disconnect to edit the preset file.",
        ["Niveles E/S: sin audio USB"] = "I/O levels: no USB audio",
        ["Niveles E/S: audio USB de la GP-200"] = "I/O levels: GP-200 USB audio",
        ["Los niveles llegan por el audio USB de la GP-200, no por MIDI."] = "Levels come from the GP-200's USB audio, not from MIDI.",
        ["Cadena doble: divide la señal en las ramas A y B y las mezcla"] = "Dual chain: splits the signal into branches A and B and mixes them",
        ["De izquierda a derecha: el orden en que suena"] = "Left to right: the order it plays in",
        ["Punteado: apagado, la señal pasa igual"] = "Dotted: off, the signal passes through",
        ["Ámbar: lo cambia la escena (antes→ahora)"] = "Amber: the scene changes it (before→now)",
        ["Las ramas suenan a la vez; BLEND las mezcla"] = "Both branches play at once; BLEND mixes them",
        ["Arrastra para reordenar"] = "Drag to reorder",
        ["Arrastra para reordenar · con teclado, ⌥ y flechas"] = "Drag to reorder · with the keyboard, ⌥ and arrows",
        ["Leyenda"] = "Legend",
        ["Rama A"] = "Branch A",
        ["Rama B"] = "Branch B",
        ["Encender o apagar el bloque"] = "Turn the block on or off",
        ["Cadena doble"] = "Dual chain",
        ["Cadena en serie"] = "Serial chain",
        ["Rama vacía · arrastra un bloque aquí"] = "Empty branch · drag a block here",
        ["Pedales externos"] = "External pedals",
        ["loop de efectos"] = "effects loop",
        ["en serie"] = "in series",
        ["en paralelo"] = "in parallel",
        ["EN VIVO"] = "LIVE",
        ["La GP-200 envía un solo par estéreo por USB: se mide en Salida."] = "The GP-200 sends a single stereo pair over USB: it is metered at Output.",
        ["Común"] = "Common",
        ["antes de dividir"] = "before the split",
        ["salida"] = "output",
        ["muestras"] = "samples",
        ["Zoom de la ruta"] = "Route zoom",
        [", ajustada al ancho"] = ", fitted to the width",
    };
}
