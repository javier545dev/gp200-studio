namespace Gp200.Replica;

internal static partial class MacText
{
    // EQ view of the inspector and the global EQ page (Studio/UI/Eq).
    static readonly Dictionary<string, string> CatalogEq = new()
    {
        ["Banda {0}"] = "Band {0}",
        ["Curva del ecualizador"] = "EQ curve",
        ["Bandas: arrastra el punto o el fader · flechas, ⇧ para más · doble clic o Inicio: valor inicial"] =
            "Bands: drag the point or the fader · arrows, ⇧ for more · double-click or Home: initial value",
        ["Bandas: arrastra el punto · Tab: siguiente banda · flechas, ⇧ para más · doble clic o Inicio: valor inicial"] =
            "Bands: drag the point · Tab: next band · arrows, ⇧ for more · double-click or Home: initial value",
        ["Low Cut 19 y High Cut 20001 son los extremos que apagan el corte. Cada cambio se confirma y se envía al soltar el nodo o al confirmar el campo."] =
            "Low Cut 19 and High Cut 20001 are the edges that switch the cut off. Every change is confirmed and sent when you release the node or confirm the field.",
        ["Nodos: arrastra para frecuencia y ganancia · rueda o campo: Q · flechas, ⇧ para más · doble clic o Inicio: valor inicial"] =
            "Nodes: drag for frequency and gain · wheel or field: Q · arrows, ⇧ for more · double-click or Home: initial value",
    };
}
