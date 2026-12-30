// studio-header-polish S6: the header connection control is one button (status dot + plug icon + label) with these states.
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Gp200.Replica;

/// <summary>What the single header connection control shows.</summary>
internal enum HeaderConnectionState
{
    /// <summary>No pedal session: primary "Conectar", gray dot.</summary>
    Disconnected,
    /// <summary>Opening the session: disabled "Conectando…".</summary>
    Connecting,
    /// <summary>Live session: quiet button, green dot, "GP-200 conectada" (hover: "Desconectar").</summary>
    Connected,
}

public sealed partial class EditorWindow
{
    bool connecting;
    bool connectHover;
    HeaderConnectionState? forcedConnectionState;

    HeaderConnectionState CurrentConnectionState => ResolveConnectionState(live is not null);

    HeaderConnectionState ResolveConnectionState(bool connected) =>
        forcedConnectionState ?? (connected ? HeaderConnectionState.Connected : connecting ? HeaderConnectionState.Connecting : HeaderConnectionState.Disconnected);

    /// <summary>Paints the header connection control for the session state (<paramref name="connected"/> = a live session).</summary>
    void PaintConnection(bool connected) => PaintConnection(ResolveConnectionState(connected));

    /// <summary>
    /// Disconnected = primary button, gray dot; connecting = disabled; connected = quiet button, glowing green dot, and
    /// while the pointer is over it the label offers "Desconectar" (the click toggles exactly as before).
    /// </summary>
    void PaintConnection(HeaderConnectionState state)
    {
        if (connectButton is null) return;
        bool connected = state == HeaderConnectionState.Connected;
        bool offerDisconnect = connected && connectHover;
        connectButton.Classes.Set("primary", state == HeaderConnectionState.Disconnected);
        connectButton.IsEnabled = state != HeaderConnectionState.Connecting;
        connectionDot.Fill = connected ? UiTheme.Live : UiTheme.Text3;
        // H6: the live dot glows (box-shadow 0 0 8px live).
        connectionDot.Effect = connected ? new DropShadowEffect { BlurRadius = 8, OffsetX = 0, OffsetY = 0, Color = Color.Parse("#4ADE80"), Opacity = 1 } : null;
        string connectedText = MacText.T("GP-200 conectada"), disconnectText = MacText.T("Desconectar");
        (connectionLabel.Text, string tip, string name) = state switch
        {
            HeaderConnectionState.Connected => (offerDisconnect ? disconnectText : connectedText, MacText.T("Desconectar la GP-200"), disconnectText),
            HeaderConnectionState.Connecting => (MacText.T("Conectando…"), MacText.T("Conectando con la GP-200…"), MacText.T("Conectando…")),
            _ => (MacText.T("Conectar"), MacText.T("GP-200 desconectada. Pulsa para conectar"), MacText.T("Conectar")),
        };
        // Both connected labels get the room of the longer one: the hover swap never moves the neighbours.
        connectionLabel.MinWidth = connected ? Math.Max(TextWidth(connectedText), TextWidth(disconnectText)) : 0;
        if (connected && !offerDisconnect) connectionLabel.Foreground = UiTheme.Live;
        else connectionLabel.ClearValue(TextBlock.ForegroundProperty);
        ToolTip.SetTip(connectButton, tip);
        AutomationProperties.SetName(connectButton, name);
    }

    static double TextWidth(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12.5, FontWeight = FontWeight.SemiBold };
        block.Measure(Size.Infinity);
        return Math.Ceiling(block.DesiredSize.Width);
    }

    /// <summary>Paints the header connection control as <paramref name="state"/> without touching the pedal (tests).</summary>
    internal void PaintConnectionForTest(HeaderConnectionState state)
    {
        forcedConnectionState = state;
        PaintConnection(state);
    }
}
