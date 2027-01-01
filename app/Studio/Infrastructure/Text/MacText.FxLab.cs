namespace Gp200.Replica;

internal static partial class MacText
{
    // FX Lab area (Studio/UI/Areas/FxLab): English for its Spanish strings, as in Goaltoday's FxLabWindow.
    static readonly Dictionary<string, string> CatalogFxLab = new()
    {
        ["Cargar FX Lab"] = "Load FX Lab",
        ["Actualizar"] = "Refresh",
        ["Examinar…"] = "Browse…",
        ["Elige un archivo .fxlab"] = "Choose a .fxlab file",
        ["Instala solo paquetes de fuentes de confianza."] = "Only install packages from sources you trust.",
        ["Solo disponibles"] = "Available only",
        ["Buscar"] = "Search",
        ["Destino"] = "Destination",
        ["Instalado"] = "Installed",
        ["Capacidad"] = "Capacity",
        ["Estado"] = "Status",
        ["Bloqueado"] = "Unavailable",
        ["En uso"] = "In use",
        ["Sin espacio"] = "Too small",
        ["Reemplazar"] = "Replace",
        ["Disponible"] = "Available",
        ["Capacidad necesaria"] = "Required capacity",
        ["Actualiza para leer la pedalera."] = "Refresh to read the pedal.",
        ["Elige un destino. El cambio afecta a todos los presets."] = "Select a destination. Replacements affect all presets.",
        ["Leyendo la pedalera…"] = "Reading the pedal…",
        ["El preset activo reserva sus efectos también en bypass."] = "The active preset reserves its effects even in bypass.",
        ["El cambio es global. Los presets y escenas que usen el efecto anterior podrían dejar de cargarse correctamente. Un corte de corriente puede perder el efecto. Mantén la pedalera conectada y en reposo. ¿Instalar?"] =
            "This replaces the effect globally. Presets and scenes using the old effect may stop loading correctly. A power loss can destroy the replacement. Keep the pedal connected and idle. Install?",
        ["Verificando el destino…"] = "Rechecking the destination…",
        ["Validando, guardando y verificando…"] = "Validating, saving and verifying…",
        ["Transfiriendo"] = "Transferring",
        ["instalado y verificado en"] = "installed and verified at",
        ["Conecta la GP-200 para usar FX Lab."] = "Connect the GP-200 to use FX Lab.",
        ["Espera a que termine la edición en vivo."] = "Wait for the live edit to finish.",
        // Area window layout (header, sections, empty states).
        ["Paquete"] = "Package",
        ["Destinos"] = "Destinations",
        ["Pulsa Actualizar para leer los destinos FX Lab."] = "Press Refresh to read the FX Lab destinations.",
        ["GP-200 conectada"] = "GP-200 connected",
        ["GP-200 desconectada"] = "GP-200 disconnected",
        // Layout of odd/tasks/fable-review-areas.md 2.4.
        ["Instala un paquete .fxlab en un destino de la pedalera"] = "Install a .fxlab package into a destination on the pedal",
        ["Ningún destino leído"] = "No destinations read",
        ["Conecta la GP-200 y actualiza."] = "Connect the GP-200 and refresh.",
        ["Ningún destino coincide"] = "No destination matches",
        ["Borra la búsqueda o desactiva Solo disponibles."] = "Clear the search or turn off Available only.",
        ["Los destinos FX Lab aparecen al terminar."] = "The FX Lab destinations appear when it finishes.",
        // Peak DSP estimate of a local package (odd/tasks/firmware-0.8.5.md S7d).
        ["DSP estimado: pico {0} %"] = "Estimated DSP: peak {0} %",
        ["DSP estimado: no indicado"] = "DSP estimate: not stated",
    };
}
