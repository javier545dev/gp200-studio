namespace Gp200.Replica;

internal static partial class MacText
{
    // Firmware assistant (Studio/Updates/FirmwareWindow.cs): texts of the area-window layout (fable-review-areas.md 2.7).
    static readonly Dictionary<string, string> CatalogFirmware = new()
    {
        ["Guía para instalar el firmware Custom"] = "Guide to install the Custom firmware",
        ["Esta app nunca escribe firmware. Lo instala el software oficial de Valeton, así que un error aquí no puede inutilizar la pedalera."] =
            "This app never writes firmware. Valeton's official software installs it, so a bug here cannot brick the pedal.",
        ["Versiones"] = "Versions",
        ["Pasos"] = "Steps",
        ["Pedalera"] = "Pedal",
        ["Última versión Custom"] = "Latest Custom",
        ["Sin marcar"] = "Not marked",
        ["Esta app está hecha para"] = "This app targets",
        ["Buscar versiones nuevas automáticamente"] = "Check for new versions automatically",
        ["Respaldar"] = "Back up",
        ["Respaldar 256 presets"] = "Back up 256 presets",
        ["Conseguir el firmware de Valeton"] = "Get Valeton's firmware",
        ["Abrir página de descargas"] = "Open download page",
        ["Generar el .bin Custom"] = "Generate the Custom .bin",
        ["Abrir generador"] = "Open generator",
        ["Abrir software de Valeton"] = "Open Valeton software",
        ["Descargar software de Valeton"] = "Download Valeton software",
        ["Marcar como instalado"] = "Mark as installed",
        ["Guía de Goaltoday"] = "Goaltoday's guide",
        ["Sigue los pasos en orden."] = "Follow the steps in order.",
        ["No se pudo buscar actualizaciones (límite de consultas). Inténtalo más tarde."] = "Could not check for updates (rate limit). Try again later.",
        ["No se pudo buscar actualizaciones. Inténtalo más tarde."] = "Could not check for updates. Try again later.",
        ["No se pudo descargar el generador. Inténtalo más tarde."] = "Could not download the generator. Try again later.",
        // Custom 0.8.5 path (odd/tasks/firmware-0.8.5.md S7e).
        ["Ruta con Custom 0.8.5"] = "Custom 0.8.5 path",
        ["El instalador web de Goaltoday (Chrome o Edge) actualiza por USB, pero solo si la pedalera tiene la interfaz de actualización V1.0.6. Si dice «Unsupported update interface», no envió ningún dato: usa el camino alternativo."] =
            "Goaltoday's web installer (Chrome or Edge) updates over USB, but only when the pedal has the V1.0.6 update interface. If it says \"Unsupported update interface\", it sent no data: use the alternative path.",
        ["Si vienes de un Custom anterior, el instalador ofrece los archivos .fxlab de «First migration»: guárdalos y cárgalos en FX Lab después de actualizar. Conserva también tus .nam y .fxlab originales."] =
            "If you come from an older Custom, the installer offers the \"First migration\" .fxlab files: keep them and load them in FX Lab after updating. Also keep your original .nam and .fxlab files.",
        ["Alternativa: «Download BIN» en el instalador y después el software oficial de Valeton en modo actualización (pasos 3 y 4)."] =
            "Alternative: \"Download BIN\" in the installer, then Valeton's official software in update mode (steps 3 and 4).",
        ["Haz antes el respaldo de los 256 presets y de los patrones de batería. Esta app nunca escribe firmware: solo te guía."] =
            "Back up the 256 presets and the drum patterns first. This app never writes firmware: it only guides you.",
    };
}
