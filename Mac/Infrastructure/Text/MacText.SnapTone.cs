namespace Gp200.Replica;

internal static partial class MacText
{
    // SnapTone loader window (Mac/UI/Areas/SnapTone); English follows Goaltoday's SnapToneImportWindow.
    static readonly Dictionary<string, string> CatalogSnapTone = new()
    {
        // Area kit layout (header, sections, empty states).
        ["Convierte un NAM a CLO y cárgalo en un slot SnapTone."] = "Convert a NAM to CLO and load it into a SnapTone slot.",
        ["Conectada"] = "Connected",
        ["Sin conexión"] = "Offline",
        ["Archivo"] = "File",
        ["Conversión NAM"] = "NAM conversion",
        ["Biblioteca"] = "Library",
        ["Destino"] = "Destination",
        ["Slot de destino"] = "Target slot",
        ["Pulsa «Leer slots» para ver los destinos."] = "Press “Read slots” to see the targets.",
        ["Abrir biblioteca"] = "Open library",
        ["Cancela la conversión antes de cerrar."] = "Cancel conversion before closing.",
        ["Cancelar conversión"] = "Cancel conversion",
        ["Cargar SnapTone"] = "Load SnapTone",
        ["Cargar"] = "Load",
        ["Carpeta de la biblioteca"] = "Library folder",
        ["Catálogo SnapTone confirmado. Archivos guardados en:"] = "SnapTone catalog confirmed. Files kept in:",
        ["Conecta la GP-200 para cargar un SnapTone."] = "Connect the GP-200 to load a SnapTone.",
        ["Conversión cancelada. Los archivos originales se conservan."] = "Conversion cancelled. Original files are kept.",
        ["Conversión completada. Archivos guardados en:"] = "Conversion complete. Files kept in:",
        ["El NAM original, el CLO generado, las opciones WAV y los registros se guardan en la biblioteca."] = "Original NAM, generated CLO, WAV options and logs are kept in the library.",
        ["Elegir…"] = "Choose…",
        ["Elige un archivo NAM o CLO."] = "Choose a NAM or CLO file.",
        ["Espera a que termine la carga."] = "Wait for the upload to finish.",
        ["Espera a que termine la edición en vivo antes de escribir en la pedalera."] = "Wait for the live edit to finish before writing to the pedal.",
        ["Examinar…"] = "Browse…",
        ["Falta el conversor NAM nativo (GP200ConversionWorker): solo se pueden cargar archivos CLO."] = "The native NAM converter (GP200ConversionWorker) is missing: only CLO files can be loaded.",
        ["IR correctivo (opcional)"] = "Corrective IR (optional)",
        ["Lee los slots y elige un destino primero."] = "Read slots and select a destination first.",
        ["Leer slots"] = "Read slots",
        ["Nombre (1–16 caracteres ASCII)"] = "Name (1–16 ASCII characters)",
        ["Selecciona un WAV de IR correctivo."] = "Select a Corrective IR WAV.",
        ["Selecciona un WAV de referencia para Tone Match."] = "Select a Tone Match reference WAV.",
        ["Sin conexión: solo está disponible «Solo convertir»."] = "Offline: Convert only is available.",
        ["Solo convertir"] = "Convert only",
        ["Tone Match siempre está activado en la conversión NAM."] = "Tone Match is always enabled for NAM conversion.",
        ["WAV de referencia para Tone Match (opcional)"] = "Tone Match reference WAV (optional)",
        ["¿Cargar «{0}» en el slot SnapTone {1}?"] = "Load “{0}” into SnapTone slot {1}?",
        ["¿Sobrescribir el slot SnapTone?"] = "Overwrite SnapTone slot?",
    };
}
