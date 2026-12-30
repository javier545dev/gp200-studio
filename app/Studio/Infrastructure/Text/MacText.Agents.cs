namespace Gp200.Replica;

internal static partial class MacText
{
    // Agent mode (odd/tasks/agent-gateway.md S16): Ajustes -> Agentes, the editor banner and the agent journal values.
    static readonly Dictionary<string, string> CatalogAgents = new()
    {
        ["Agentes"] = "Agents",
        ["Modo agente"] = "Agent mode",
        ["Mientras está activo, la app suelta la pedalera y un agente puede escribir sin el diálogo de cada escritura, solo con lo que permitas aquí. El permiso termina al apagar el modo o al cerrar la app."] =
            "While it is on, the app releases the pedal and an agent can write without the per-write dialog, only within what you allow here. The permission ends when you turn the mode off or close the app.",
        ["Acciones permitidas"] = "Allowed actions",
        ["Editar parámetros, cadena y escenas"] = "Edit parameters, chain and scenes",
        ["Escribir presets y renombrar"] = "Write presets and rename",
        ["Intercambiar y mover presets, guardar patrones de batería"] = "Swap and move presets, save drum patterns",
        ["Subir IR a ranuras vacías y cambiar ajustes y footswitch"] = "Upload IRs to empty slots and change settings and footswitches",
        ["Posiciones permitidas"] = "Allowed positions",
        ["Posiciones"] = "Positions",
        ["Formato: 01-A..64-D, separadas por comas (por ejemplo 01-A..10-D, 20-B)."] = "Format: 01-A..64-D, separated by commas (for example 01-A..10-D, 20-B).",
        ["Siempre piden confirmación en el diálogo: sobrescribir un IR ocupado, subir un SnapTone, deshacer y todo lo que no se puede deshacer."] =
            "These always ask in the dialog: overwriting an occupied IR, uploading a SnapTone, undo and anything that cannot be undone.",
        ["Modo agente terminado."] = "Agent mode ended.",
        ["Elige al menos un grupo de acciones."] = "Choose at least one group of actions.",
        ["Posiciones no válidas: "] = "Invalid positions: ",
        ["Modo agente activo: la app soltó la pedalera."] = "Agent mode on: the app released the pedal.",
        ["Espera a que termine la operación en curso con la pedalera."] = "Wait for the current pedal operation to finish.",
        ["No se pudo activar el modo agente: "] = "Agent mode could not be turned on: ",
        ["Evita escrituras por error; no protege contra un programa malicioso en tu Mac."] =
            "Prevents writes by mistake; it does not protect against a malicious program on your Mac.",
        // Reasons thrown by the agent-mode channel (Studio/Device/AgentGrantChannel.cs, AgentMode.cs), shown after the prefix above.
        ["otra app GP200 ya tiene el modo agente activo"] = "another GP200 app already has agent mode on",
        ["el modo agente solo existe en macOS"] = "agent mode only exists on macOS",
        ["la carpeta del modo agente es un enlace"] = "the agent mode folder is a link",
        ["la carpeta del modo agente no es una carpeta"] = "the agent mode folder is not a folder",
        ["la carpeta del modo agente no pertenece a este usuario"] = "the agent mode folder does not belong to this user",
        ["la carpeta del modo agente no es privada (0700)"] = "the agent mode folder is not private (0700)",
        ["elige al menos un grupo de acciones"] = "choose at least one group of actions",
        ["posiciones no válidas"] = "invalid positions",
        ["Modo agente terminado; la app puede volver a conectar la pedalera."] = "Agent mode ended; the app can connect the pedal again.",
        ["Agente con permiso"] = "Agent with permission",
        ["Terminar modo agente"] = "End agent mode",
        ["Acciones del agente desde que empezó el modo:"] = "Agent actions since the mode started:",
        ["Todavía no hay acciones del agente."] = "No agent actions yet.",
        // Journal values (gateway WriteJournal and AgentGrants), shown in the banner list.
        ["aprobado por permiso"] = "approved by permission",
        ["aprobado en el diálogo"] = "approved in the dialog",
        ["pendiente"] = "pending",
        ["aplicado"] = "applied",
        ["cancelado"] = "cancelled",
        ["fallo"] = "failed",
        ["verificacion-fallida"] = "verification failed",
        ["sin-verificar"] = "unverified",
        ["posicion-cambiada"] = "position changed",
        ["escribiendo"] = "writing",
        ["escenas-no-restauradas"] = "scenes not restored",
    };
}
