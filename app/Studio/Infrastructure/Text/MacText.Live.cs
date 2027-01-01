namespace Gp200.Replica;

internal static partial class MacText
{
    // The "En vivo" stage view (odd/tasks/roadmap-songs-live.md S3) and its practice panel (S8b).
    static readonly Dictionary<string, string> CatalogLive = new()
    {
        ["En vivo"] = "Live",
        ["GP-200 · En vivo"] = "GP-200 · Live",
        ["Sin preset"] = "No preset",
        ["Ahora"] = "Now",
        ["Siguiente"] = "Next",
        ["Notas de la canción"] = "Song notes",
        ["Preset guardado"] = "Saved preset",
        ["Pantalla completa"] = "Full screen",
        ["Salir de pantalla completa"] = "Exit full screen",
        ["1-8 o A-H recuperan una escena · ←/→ anterior y siguiente · 0 vuelve a BASE · pulsar la escena activa vuelve a BASE"] =
            "1-8 or A-H recall a scene · ←/→ previous and next · 0 returns to BASE · pressing the active scene returns to BASE",
        ["Las escenas están desactivadas. Actívalas en el editor (Activar escenas)."] = "Scenes are off. Turn them on in the editor (Enable scenes).",
        ["Conecta la GP-200 con firmware Custom para recuperar escenas desde aquí."] = "Connect the GP-200 with Custom firmware to recall scenes from here.",
        ["Abre un preset y conecta la GP-200 con firmware Custom para recuperar escenas."] = "Open a preset and connect the GP-200 with Custom firmware to recall scenes.",
        // Practice panel (S8b / T9)
        ["Práctica"] = "Practice",
        ["Empezar"] = "Start",
        ["Parar"] = "Stop",
        ["Repetir"] = "Loop",
        ["Añadir sección"] = "Add section",
        ["Quitar sección"] = "Remove section",
        ["Sección"] = "Section",
        ["Nombre de la sección"] = "Section name",
        ["Escena de la sección: pulsa para cambiarla (BASE, A, B…)"] = "Section scene: press to change it (BASE, A, B…)",
        ["Un compás menos"] = "One bar less",
        ["Un compás más"] = "One bar more",
        ["compases"] = "bars",
        ["Compás {0} de {1}"] = "Bar {0} of {1}",
        ["Batería: patrón {0} «{1}»"] = "Drums: pattern {0} «{1}»",
        ["Conecta la GP-200 con firmware Custom y activa las escenas para practicar la canción."] = "Connect the GP-200 with Custom firmware and turn scenes on to practise the song.",
        ["La canción no tiene tempo (BPM): no se puede practicar."] = "This song has no tempo (BPM): it cannot be practised.",
        ["Añade al menos una sección para practicar."] = "Add at least one section to practise.",
        ["Práctica en marcha"] = "Practice running",
        ["Práctica parada"] = "Practice stopped",
        ["Práctica terminada"] = "Practice finished",
        ["Práctica parada: se perdió la conexión con la GP-200."] = "Practice stopped: the connection to the GP-200 was lost.",
        ["Se perdió la conexión con la GP-200."] = "The connection to the GP-200 was lost.",
        ["Esta GP-200 no tiene la escena {0}."] = "This GP-200 has no scene {0}.",
        ["Conecta la GP-200 para usar la batería."] = "Connect the GP-200 to use the drums.",
        ["La GP-200 no confirmó el tempo de la batería."] = "The GP-200 did not confirm the drum tempo.",
        // Play View mode (odd/tasks/firmware-0.8.5.md S7a).
        ["Conecta la GP-200 con firmware Custom 0.8.5 para ver Play View."] = "Connect the GP-200 with Custom 0.8.5 firmware to see Play View.",
        ["Modo de footswitch desconocido: no se muestran las asignaciones."] = "Unknown footswitch mode: the assignments are not shown.",
        ["Las asignaciones de escenas no se pudieron leer. Vuelve a leer."] = "The Scene assignments could not be read. Read again.",
    };
}
