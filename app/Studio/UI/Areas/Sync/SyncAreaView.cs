// "Sincronizar" rail area (odd/tasks/roadmap-songs-live.md S9 / T12): the changes prepared for the GP-200 while it was not connected
// (Studio/Sync/SyncQueue), each with its target, a before/after summary and a status computed against the pedal now:
// listo / conflicto (the pedal content changed since it was queued) / no válido (it cannot be sent as it is).
// The user ticks what to send and presses "Sincronizar seleccionados": the runner (Studio/Sync/SyncRunner) needs the connection, asks
// ONE confirmation listing everything, makes a full backup and sends each item through the app's existing guarded write paths.
// A conflict needs its own "Sobrescribir igual". Nothing is sent by this view on its own, and it never opens MIDI itself: reads and
// writes go through the host (tests use a fake).
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gp200.Replica;

internal sealed class SyncAreaView : AreaView
{
    internal const string WindowKey = "SyncWindow";

    readonly ISyncHost host;
    readonly SyncQueue queue;
    readonly SyncRunner runner;
    readonly StackPanel list = new() { Name = "SyncList", Spacing = 8 };
    readonly Control empty;
    readonly ScrollViewer scroller;
    readonly TextBlock selection = new() { Name = "SyncSelection", FontSize = 11.5, Foreground = UiTheme.Text2, VerticalAlignment = VerticalAlignment.Center };
    readonly Button run, reload;
    readonly HashSet<string> touched = [], picked = [], overwrite = [];
    readonly Dictionary<string, string> failures = [];
    IReadOnlyList<SyncEvaluation> evaluations = [];
    PedalSnapshot? lastSnapshot;
    Task? refreshing;
    bool running, painting;

    internal SyncAreaView(ISyncHost host, SyncQueue queue)
        : base(MacText.T("Sincronizar"), "", 1040, 680)
    {
        this.host = host;
        this.queue = queue;
        runner = new SyncRunner(queue, host);
        Title = MacText.T("GP-200 · Sincronizar");
        MinWidth = 760;
        MinHeight = 420;
        SetSubtitle(MacText.T("Cambios preparados en este Mac para enviar a la GP-200."));

        reload = AreaKit.ReloadButton("SyncReload");
        reload.Click += async (_, _) => await RefreshAsync();
        AddHeaderAction(reload);

        empty = AreaKit.Empty(Icons.Sync, MacText.T("No hay cambios pendientes."),
            MacText.T("Usa «Enviar a la GP-200 al conectar…» en un preset de «En este Mac», o pídeselo a un agente."));
        empty.Name = "SyncEmpty";
        scroller = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = list };
        var body = new Grid { Children = { scroller, empty } };
        Body = body;

        run = AreaKit.Primary(AreaKit.IconButton(Icons.Sync, MacText.T("Sincronizar seleccionados"), "SyncRun"));
        run.Click += async (_, _) => await RunSelectedAsync();
        SetFooter(selection, run);
        SetStatusHint(MacText.T("Nada se envía solo: elige y confirma."));

        Repaint();
        Opened += (_, _) => _ = RefreshAsync();
    }

    internal override bool IsBusy => running;

    // ---------- reading the pedal ----------

    /// <summary>
    /// Reloads the queue (an agent may have added items) and, when the pedal is connected and free, compares every item with what it
    /// holds now. Concurrent calls share one read. Never throws: a failed read leaves the statuses unchecked and says why.
    /// </summary>
    internal Task RefreshAsync() => refreshing is { IsCompleted: false } inflight ? inflight : refreshing = RefreshCoreAsync();

    async Task RefreshCoreAsync()
    {
        var items = queue.Items();
        if (!host.Connected) lastSnapshot = null;
        else if (!host.Busy && items.Count > 0)
        {
            try
            {
                lastSnapshot = await host.ReadSnapshotAsync(SyncPlanner.KindsOf(items));
                SetStatus("");
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                lastSnapshot = null;
                SetStatus(string.Format(MacText.T("No se pudo leer la GP-200: {0}"), error.Message), error: true);
            }
        }
        Repaint();
    }

    // ---------- sending ----------

    /// <summary>"Sincronizar seleccionados": hands the ticked rows to the runner and shows what happened. Tests await it.</summary>
    internal async Task RunSelectedAsync()
    {
        if (running) return;
        running = true;
        run.IsEnabled = false;
        try
        {
            var choices = evaluations.Where(e => IsPicked(e)).Select(e => new SyncChoice(e.Item.Id, overwrite.Contains(e.Item.Id))).ToList();
            SetStatus(MacText.T("Sincronizando…"));
            var result = await runner.RunAsync(choices);
            foreach (var item in result.Sent) { failures.Remove(item.Id); picked.Remove(item.Id); overwrite.Remove(item.Id); touched.Remove(item.Id); }
            foreach (var failure in result.Failed) failures[failure.Item.Id] = failure.Reason;
            foreach (var skip in result.Skipped) failures.Remove(skip.Item.Id);
            SetStatus(Describe(result), error: result.Refusal is not null || result.Failed.Count > 0);
            // The pedal changed (or may have): compare the rest again against what it holds now.
            lastSnapshot = null;
            running = false;
            await RefreshAsync();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            SetStatus(string.Format(MacText.T("No se pudo sincronizar: {0}"), error.Message), error: true);
        }
        finally
        {
            running = false;
            run.IsEnabled = true;
            Repaint();
        }
    }

    static string Describe(SyncRunResult result)
    {
        if (result.Refusal is { } refusal) return refusal;
        if (result.Cancelled) return MacText.T("Cancelado: no se envió nada.");
        string text = string.Format(MacText.T("Enviados: {0}."), result.Sent.Count);
        if (result.Failed.Count > 0) text += " " + string.Format(MacText.T("Con error: {0} (siguen en la cola)."), result.Failed.Count);
        if (result.BackupFolder is { } folder) text += " " + string.Format(MacText.T("Respaldo en {0}"), folder);
        return text;
    }

    // ---------- the rows ----------

    bool IsPicked(SyncEvaluation evaluation)
    {
        var id = evaluation.Item.Id;
        if (evaluation.Status == SyncStatus.Invalid) return false;
        if (touched.Contains(id)) return picked.Contains(id);
        return evaluation.Status is SyncStatus.Ready or SyncStatus.Unchecked;
    }

    void Repaint()
    {
        painting = true;
        try
        {
            var items = queue.Items();
            evaluations = SyncPlanner.Evaluate(items, lastSnapshot);
            var ids = items.Select(i => i.Id).ToHashSet();
            failures.Keys.Where(k => !ids.Contains(k)).ToList().ForEach(k => failures.Remove(k));
            picked.RemoveWhere(id => !ids.Contains(id));
            overwrite.RemoveWhere(id => !ids.Contains(id));
            touched.RemoveWhere(id => !ids.Contains(id));

            list.Children.Clear();
            foreach (var evaluation in evaluations) list.Children.Add(Row(evaluation));
            empty.IsVisible = items.Count == 0;
            scroller.IsVisible = items.Count > 0;
            UpdateSelection();
        }
        finally { painting = false; }
    }

    void UpdateSelection()
    {
        int count = evaluations.Count(IsPicked);
        selection.Text = evaluations.Count == 0 ? "" : string.Format(MacText.T("{0} de {1} seleccionados"), count, evaluations.Count);
    }

    Border Row(SyncEvaluation evaluation)
    {
        var item = evaluation.Item;
        bool invalid = evaluation.Status == SyncStatus.Invalid, conflict = evaluation.Status == SyncStatus.Conflict;

        var check = new CheckBox { Name = "SyncCheck", IsChecked = IsPicked(evaluation), IsEnabled = !invalid, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 8, 0) };
        Avalonia.Automation.AutomationProperties.SetName(check, string.Format(MacText.T("Enviar {0}"), evaluation.Target));
        check.IsCheckedChanged += (_, _) =>
        {
            if (painting) return;
            touched.Add(item.Id);
            if (check.IsChecked == true) picked.Add(item.Id); else picked.Remove(item.Id);
            UpdateSelection();
        };

        var (statusText, brush) = evaluation.Status switch
        {
            SyncStatus.Ready => (MacText.T("Listo para enviar"), UiTheme.Text),
            SyncStatus.Conflict => (MacText.T("Conflicto"), UiTheme.Accent),
            SyncStatus.Invalid => (MacText.T("No válido"), UiTheme.Danger),
            _ => (MacText.T("Sin revisar"), UiTheme.Text2),
        };
        var chip = AreaKit.Chip(statusText, brush);
        chip.Name = "SyncStatus";
        chip.VerticalAlignment = VerticalAlignment.Top;

        var text = new StackPanel { Spacing = 2 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(new TextBlock { Name = "SyncTarget", Text = evaluation.Target, FontWeight = FontWeight.Bold, Foreground = UiTheme.Text });
        head.Children.Add(new TextBlock { Name = "SyncMeta", Text = Meta(item), FontSize = 11, Foreground = UiTheme.Text3, VerticalAlignment = VerticalAlignment.Center });
        text.Children.Add(head);
        text.Children.Add(new TextBlock { Name = "SyncSummary", Text = evaluation.Summary, Foreground = UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
        if (evaluation.Reason.Length > 0)
            text.Children.Add(new TextBlock { Name = "SyncReason", Text = evaluation.Reason, FontSize = 11.5, Foreground = invalid ? UiTheme.Danger : conflict ? UiTheme.Accent : UiTheme.Text2, TextWrapping = TextWrapping.Wrap });
        if (failures.TryGetValue(item.Id, out var failure))
            text.Children.Add(new TextBlock { Name = "SyncFailure", Text = string.Format(MacText.T("No se envió: {0}"), failure), FontSize = 11.5, Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Top };
        if (conflict)
        {
            var force = new CheckBox { Name = "SyncOverwrite", Content = MacText.T("Sobrescribir igual"), IsChecked = overwrite.Contains(item.Id), VerticalAlignment = VerticalAlignment.Center };
            force.IsCheckedChanged += (_, _) =>
            {
                if (painting) return;
                touched.Add(item.Id);
                if (force.IsChecked == true) { overwrite.Add(item.Id); picked.Add(item.Id); check.IsChecked = true; }
                else { overwrite.Remove(item.Id); picked.Remove(item.Id); check.IsChecked = false; }
                UpdateSelection();
            };
            actions.Children.Add(force);
        }
        var remove = AreaKit.Small(new Button { Name = "SyncRemove", Content = MacText.T("Quitar") });
        Avalonia.Automation.AutomationProperties.SetName(remove, string.Format(MacText.T("Quitar {0} de la cola"), evaluation.Target));
        remove.Click += (_, _) => { queue.Remove(item.Id); failures.Remove(item.Id); Repaint(); };
        actions.Children.Add(remove);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,12,*,Auto") };
        Grid.SetColumn(chip, 1);
        Grid.SetColumn(text, 3);
        Grid.SetColumn(actions, 4);
        grid.Children.Add(check);
        grid.Children.Add(chip);
        grid.Children.Add(text);
        grid.Children.Add(actions);
        return new Border
        {
            Name = "SyncRow", Tag = item.Id, Child = grid, Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(8),
            Background = UiTheme.Surface1, BorderBrush = UiTheme.Line, BorderThickness = new Thickness(1),
        };
    }

    /// <summary>"Del agente · 30 dic 18:30": who queued it and when, in the user's local time.</summary>
    static string Meta(SyncItem item) =>
        $"{(item.Source == SyncSource.Agent ? MacText.T("Del agente") : MacText.T("Desde la app"))} · {item.CreatedUtc.ToLocalTime():dd/MM HH:mm}";
}
