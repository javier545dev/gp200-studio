namespace Gp200.Replica;

internal static partial class MacText
{
    // NAM area (Studio/UI/Areas/Nam): Spanish -> English, wording from upstream Mx42NamWindow.
    static readonly Dictionary<string, string> CatalogNam = new()
    {
        ["Este firmware no tiene el cargador NAM con protección de recuperación: no se escribió nada."] = "This firmware has no NAM loader with the recovery guard: nothing was written.",
        ["Cargar NAM"] = "Load NAM",
        ["Examinar…"] = "Browse…",
        ["Cargar"] = "Load",
        ["Renombrar NAM instalado"] = "Rename installed NAM",
        ["Conecta la GP-200 para leer y cargar modelos NAM."] = "Connect the GP-200 to read and load NAM models.",
        ["Este firmware no tiene cargador NAM32 directo. Los nombres se leen del equipo. No se usa NH04; instala la ampliación de firmware correspondiente para cargar modelos."] =
            "This firmware has no direct NAM32 loader. Installed names are read from the device. NH04 is not used; install the matching firmware extension to load models.",
        ["Nombres actualizados. La carga directa no está disponible en este firmware."] = "Names refreshed. Direct loading is unavailable on this firmware.",
        ["Elige un archivo .nam."] = "Choose a .nam file.",
        ["Nombre NAM: 1–16 letras o números ASCII, espacios, _ o -."] = "NAM name: 1–16 ASCII letters, numbers, spaces, _ or -.",
        ["Sin conexión con la GP-200: no se escribió nada."] = "No connection to the GP-200: nothing was written.",
        ["Espera a que termine la edición en vivo: no se escribió nada."] = "Wait for the live edit to finish: nothing was written.",
        ["Lee y elige un destino."] = "Read and choose a destination.",
        ["El destino está en uso u ocupado."] = "The destination is in use or busy.",
        ["El archivo no es un modelo NAM A2 Lite válido: "] = "The file is not a valid A2 Lite NAM model: ",
        ["¿Sustituir"] = "Replace",
        ["Los presets que usen esta posición global usarán el nuevo modelo. Se conservará una copia de recuperación del registro anterior. No se seleccionará ni guardará ningún preset."] =
            "Every preset using this global slot will use the new model. A recovery backup of the previous slot will be retained. No preset will be selected or saved.",
        ["NAM cargado y lectura física íntegra verificada. No se seleccionó ni guardó ningún preset."] =
            "NAM loaded and full physical readback verified. No preset was selected or saved.",
        ["Selecciona un NAM instalado que no esté en uso."] = "Select an installed NAM slot that is not in use.",
        ["¿Renombrar"] = "Rename",
        ["de"] = "from",
        ["a"] = "to",
        ["El editor respaldará y reescribirá el modelo completo y después lo verificará byte a byte."] =
            "The editor will back up and rewrite the full model, then verify it byte for byte.",
        ["NAM renombrado y lectura física íntegra verificada."] = "NAM renamed and full physical readback verified.",
        ["El firmware instalado no tiene cargador NAM USB nativo."] = "Installed firmware has no native NAM USB loader.",
        ["Instala el firmware R2 correspondiente con protección de recuperación al arrancar para habilitar Cargar. Puedes consultar el estado de las posiciones."] =
            "Install the matching R2 firmware with boot-recovery protection to enable Load. Slot status can still be read.",
        ["Destino disponible. Elige archivo NAM y nombre para cargar."] = "Destination available. Choose a NAM file and name to load.",
        ["No se puede cargar este destino: "] = "Cannot load this destination: ",
        ["estado no leído"] = "status not read",
        ["seleccionado en un preset"] = "selected in preset",
        ["todavía cargado"] = "still loaded",
        ["GP-200 ocupada"] = "GP-200 busy",
        ["disponible"] = "available",
        ["vacío"] = "empty",
        ["Modelo NAM"] = "NAM model",
        ["Elegir modelo NAM"] = "Choose NAM model",
        // Area window layout (header, sections, empty states).
        ["Ningún archivo elegido. Pulsa Examinar… para elegir un .nam."] = "No file chosen. Press Browse… to choose a .nam.",
        ["Modelo"] = "Model",
        ["Archivo"] = "File",
        ["Destino"] = "Destination",
        ["GP-200 conectada"] = "GP-200 connected",
        ["GP-200 desconectada"] = "GP-200 disconnected",
        // Layout of odd/tasks/fable-review-areas.md 2.1.
        ["32 posiciones de modelo en la pedalera"] = "32 model slots on the pedal",
        // Slot list (studio-ir-snaptone-lists.md S5).
        ["Posiciones NAM"] = "NAM slots",
        ["Posiciones no leídas"] = "Slots not read",
        ["Lee las 32 posiciones para ver los modelos NAM."] = "Read the 32 slots to see the NAM models.",
        ["Leer posiciones"] = "Read slots",
        ["Selecciona una posición de la lista."] = "Select a slot from the list.",
        ["Elige la posición en la lista de la izquierda."] = "Choose the slot in the list on the left.",
        ["{0} de 32"] = "{0} of 32",
        ["Posición"] = "Slot",
        ["Nombre"] = "Name",
        ["1–16 caracteres: letras, números, espacios, _ o -"] = "1–16 characters: letters, numbers, spaces, _ or -",
        ["A2 Lite nativo · 48 kHz · sin conversión CLO."] = "Native A2 Lite · 48 kHz · no CLO conversion.",
        ["Un bloque NAM por preset. No se puede reemplazar un modelo en uso."] = "One NAM block per preset. A model in use cannot be replaced.",
    };
}
