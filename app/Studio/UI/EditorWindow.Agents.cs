// Our own (odd/tasks/agent-gateway.md S16): agent mode in the editor. Turning it on (Ajustes -> Agentes) releases the
// pedal, stops connecting (same path and text as when the gateway holds it), serves the grant over the private socket
// (Studio/Device/AgentGrantChannel.cs) and shows a banner with "Terminar modo agente" and the agent's actions read from the
// gateway journal. Off or closing the window stops serving; startup removes a dead app's socket and the legacy file.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Gp200.Replica;

/// <summary>What the Ajustes -> Agentes page needs from the app (tests replace it).</summary>
internal interface IAgentModeHost
{
    bool IsOn { get; }
    /// <summary>Starts agent mode; null when it started, else why not (shown to the user).</summary>
    string? Start(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots);
    void Stop();
}

public sealed partial class EditorWindow
{
    AgentMode? agentMode;
    Border? agentBanner;
    StackPanel? agentActions;
    DispatcherTimer? agentTimer;

    /// <summary>The agent mode of this window, its socket next to <see cref="PedalLock"/>.</summary>
    internal AgentMode Agents => agentMode ??= new AgentMode(PedalLock.Path);

    sealed class AgentModeHost(EditorWindow editor) : IAgentModeHost
    {
        public bool IsOn => editor.Agents.IsOn;
        public string? Start(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots) => editor.StartAgentMode(actions, slots);
        public void Stop() => editor.StopAgentMode();
    }

    /// <summary>
    /// Serves the grant, then releases the pedal; null when the mode is on, else why not (in the UI language). When the
    /// grant cannot be served the app keeps its connection and the pedal lock (T4 re-verification R6).
    /// </summary>
    internal string? StartAgentMode(IReadOnlyList<string> actions, IReadOnlyList<SlotRange> slots)
    {
        if (liveBusy || liveEdits.Running || liveEdits.Pending is not null)
            return MacText.T("Espera a que termine la operación en curso con la pedalera.");
        try { Agents.Start(actions, slots); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
        {
            ConnectionLog.Write($"agent mode not started ({Agents.ChannelDirectory})", error);
            // Known channel messages are Spanish and translated by the catalog (R5); OS messages are shown as they come.
            return MacText.T("No se pudo activar el modo agente: ") + MacText.T(error.Message);
        }
        if (live is not null)
        {
            DeviceSession.Current.Reset();
            live = null;
            liveEntry = null;
            liveEdits.Clear();
            SetDisconnected();
            RenderDocument();
        }
        PedalLock.Release();
        ConnectionLog.Write($"agent mode on: {string.Join(",", actions)} {AgentGrants.FormatRanges(slots)}", null);
        status.Text = MacText.T(PedalLock.BusyByAgent);
        agentTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, (_, _) => RefreshAgentActions());
        agentTimer.Start();
        RefreshAgentActions();
        return null;
    }

    /// <summary>Stops serving the grant and lets the app connect again.</summary>
    internal void StopAgentMode()
    {
        bool wasOn = agentMode?.IsOn == true;
        agentMode?.Stop();
        agentTimer?.Stop();
        RefreshAgentActions();
        if (!wasOn) return;
        ConnectionLog.Write("agent mode off", null);
        status.Text = MacText.T("Modo agente terminado; la app puede volver a conectar la pedalera.");
    }

    void EndAgentModeOnClose()
    {
        agentTimer?.Stop();
        agentMode?.Stop();
    }

    void ClearStaleAgentGrant()
    {
        if (Agents.ClearStale()) ConnectionLog.Write("stale agent grant socket or legacy file deleted", null);
    }

    Control BuildAgentBanner()
    {
        var title = new TextBlock { Name = "AgentBannerTitle", Text = MacText.T("Agente con permiso"), FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = UiTheme.Accent, VerticalAlignment = VerticalAlignment.Center };
        var end = new Button { Name = "EndAgentMode", Content = MacText.T("Terminar modo agente"), HorizontalAlignment = HorizontalAlignment.Right };
        end.Click += (_, _) => StopAgentMode();
        var top = new DockPanel();
        DockPanel.SetDock(end, Dock.Right);
        top.Children.Add(end);
        top.Children.Add(title);
        agentActions = new StackPanel { Name = "AgentActions", Spacing = 4 };
        var content = new StackPanel { Spacing = 8 };
        content.Children.Add(top);
        content.Children.Add(new TextBlock { Text = MacText.T("Acciones del agente desde que empezó el modo:"), FontSize = 11.5, Foreground = UiTheme.Text2 });
        content.Children.Add(new ScrollViewer { Content = agentActions, MaxHeight = 180 });
        agentBanner = new Border
        {
            Name = "AgentBanner", Child = content, Width = 420, Margin = new Thickness(16), Padding = new Thickness(12),
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Accent, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, ZIndex = 100,
        };
        Grid.SetRow(agentBanner, 1);
        RefreshAgentActions();
        return agentBanner;
    }

    /// <summary>Shows or hides the banner and re-reads the agent's journal entries.</summary>
    internal void RefreshAgentActions()
    {
        if (agentBanner is null || agentActions is null) return;
        bool on = agentMode?.IsOn == true;
        agentBanner.IsVisible = on;
        agentActions.Children.Clear();
        if (!on) return;
        var entries = Agents.Actions();
        if (entries.Count == 0)
        {
            agentActions.Children.Add(new TextBlock { Text = MacText.T("Todavía no hay acciones del agente."), FontSize = 11.5, Foreground = UiTheme.Text3 });
            return;
        }
        foreach (var entry in entries)
        {
            string approval = entry.Approval is { } by ? " · " + MacText.T(by) : "";
            string names = entry.BeforeName.Length > 0 || entry.NewName.Length > 0 ? $" «{entry.BeforeName}» -> «{entry.NewName}»" : "";
            agentActions.Children.Add(new TextBlock
            {
                Text = $"{entry.Created:HH:mm:ss} {entry.Position} {entry.Tool}{names} · {MacText.T(entry.Status)}{approval}",
                FontSize = 11.5, Foreground = UiTheme.Text, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            });
        }
    }
}
