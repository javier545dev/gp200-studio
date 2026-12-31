namespace Gp200.Replica;

internal static partial class MacText
{
    // Audio monitor (odd/tasks/roadmap-songs-live.md T14 / S10): Ajustes -> App -> Audio and the monitor's status messages.
    static readonly Dictionary<string, string> CatalogAudio = new()
    {
        ["Escuchar en el Mac"] = "Listen on the Mac",
        ["Latencia"] = "Latency",
        ["Baja"] = "Low",
        ["Segura"] = "Safe",
        ["Reproduce la entrada USB de la GP-200 (canales 1-2) por la salida predeterminada del Mac. No cambia ningún ajuste de la pedalera y siempre empieza apagado."] =
            "Plays the GP-200's USB input (channels 1-2) on the Mac's default output. It changes no pedal setting and always starts off.",
        ["Retraso estimado (no medido de punta a punta): Baja ≈ 60 ms, Normal ≈ 100 ms, Segura ≈ 180 ms. Para tocar sin retraso usa la salida de la pedalera."] =
            "Estimated delay (not measured end to end): Low ≈ 60 ms, Normal ≈ 100 ms, Safe ≈ 180 ms. To play with no delay use the pedal's own output.",
        ["Necesita USB Audio → Normal en la pedalera. Lo que lleva cada canal depende de «USB Rec Mode». Cambiar la latencia reinicia el audio un instante."] =
            "Needs USB Audio → Normal on the pedal. What each channel carries depends on «USB Rec Mode». Changing the latency restarts the audio for a moment.",
        ["Apagado. Actívalo para oír la GP-200 por la salida del Mac."] = "Off. Turn it on to hear the GP-200 on the Mac's output.",
        ["Iniciando…"] = "Starting…",
        ["Escuchando la GP-200 en la salida del Mac."] = "Listening to the GP-200 on the Mac's output.",
        ["Conecta la GP-200 y activa USB Audio → Normal en la pedalera"] = "Connect the GP-200 and set USB Audio → Normal on the pedal",
        ["La salida del Mac es la GP-200: elige otra salida en Ajustes del Sistema → Sonido."] =
            "The Mac's output is the GP-200 itself: choose another output in System Settings → Sound.",
        ["Falta ffmpeg: instálalo (brew install ffmpeg) para escuchar la GP-200 en el Mac."] =
            "ffmpeg is missing: install it (brew install ffmpeg) to listen to the GP-200 on the Mac.",
        ["No se pudo escuchar: "] = "Could not listen: ",
        ["error desconocido"] = "unknown error",
        ["Detenido: la GP-200 se desconectó."] = "Stopped: the GP-200 was disconnected.",
        ["Detenido: la GP-200 dejó de enviar audio."] = "Stopped: the GP-200 stopped sending audio.",
    };
}
