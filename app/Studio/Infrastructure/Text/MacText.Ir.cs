namespace Gp200.Replica;

internal static partial class MacText
{
    // User IR bank window (Studio/UI/Areas/Ir).
    static readonly Dictionary<string, string> CatalogIr = new()
    {
        ["Catálogo IR incompleto: no se habilita la selección de slots ausentes."] = "Incomplete IR catalog: missing slots cannot be selected.",
        ["Conecta la GP-200 para usar el banco IR."] = "Connect the GP-200 to use the IR bank.",
        ["El catálogo no confirma que el slot IR esté vacío."] = "The catalog does not confirm that the IR slot is empty.",
        ["El catálogo refleja el IR importado. La comprobación de audio requiere escuchar el equipo; no se dispone de lectura de las muestras IR."] = "The catalog shows the imported IR. Checking the sound requires listening to the unit; IR samples cannot be read back.",
        ["El driver MIDI no se liberó correctamente."] = "The MIDI driver was not released correctly.",
        ["El nombre leído no coincide; vuelve a consultar el banco IR."] = "The name read back does not match; read the IR bank again.",
        ["Eliminar contenido del slot…"] = "Clear slot contents…",
        ["Eliminar «{0}» de USER IR {1}?"] = "Delete “{0}” from USER IR {1}?",
        ["Espera a que termine la edición en vivo antes de escribir en la pedalera."] = "Wait for the live edit to finish before writing to the pedal.",
        ["GP-200 · Banco User IR"] = "GP-200 · User IR bank",
        ["Importar WAV al slot…"] = "Import WAV to slot…",
        ["Importar «{0}» en USER IR {1}?\nSe conservarán {2} muestras y se descartarán {3}.\n{4}Se sobrescribirá el contenido del slot."] = "Import “{0}” to USER IR {1}?\n{2} samples will be kept and {3} discarded.\n{4}The slot contents will be overwritten.",
        ["Impulso WAV"] = "WAV impulse",
        ["Lee el banco y selecciona un slot IR."] = "Read the bank and select an IR slot.",
        ["Nombre de 1 a 16 caracteres ASCII imprimibles."] = "Name of 1 to 16 printable ASCII characters.",
        ["Nombre verificado mediante lectura del banco IR."] = "Name verified by reading the IR bank.",
        ["Recibidos {0}/20 slots. Estado leído del dispositivo."] = "Received {0}/20 slots. State read from the device.",
        ["Se usará el canal izquierdo.\n"] = "The left channel will be used.\n",
        ["Slot IR vacío confirmado mediante lectura del catálogo."] = "Empty IR slot confirmed by reading the catalog.",
        ["WAV mono o estéreo · PCM16/24/32 o float32. En estéreo se usa el canal izquierdo. Remuestreo a 44100 Hz y recorte a 1024 muestras. Las operaciones escriben el banco IR del equipo."] = "Mono or stereo WAV · PCM16/24/32 or float32. Stereo uses the left channel. Resampled to 44100 Hz and cut to 1024 samples. These operations write the unit's IR bank.",
        ["¿Renombrar USER IR {0} a «{1}»?"] = "Rename USER IR {0} to “{1}”?",
        // Area kit layout (header, sections, empty state).
        ["Conectada"] = "Connected",
        ["Sin conexión"] = "Offline",
        ["Slots IR"] = "IR slots",
        ["Importar WAV"] = "Import WAV",
        ["Cada escritura se verifica leyendo el banco."] = "Every write is verified by reading the bank back.",
        // Layout of odd/tasks/fable-review-areas.md 2.2.
        ["20 slots de usuario · 1024 muestras"] = "20 user slots · 1024 samples",
        ["Leer banco"] = "Read bank",
        ["Renombrar"] = "Rename",
        ["Importar WAV…"] = "Import WAV…",
        ["Nombre"] = "Name",
        ["1–16 caracteres: letras, números, espacios, _ o -"] = "1–16 characters: letters, numbers, spaces, _ or -",
        ["Banco no leído"] = "Bank not read",
        ["Lee el banco para ver los 20 slots."] = "Read the bank to see the 20 slots.",
        ["Selecciona un slot."] = "Select a slot.",
        ["{0} de 20"] = "{0} of 20",
    };
}
