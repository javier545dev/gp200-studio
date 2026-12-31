// Our own code (odd/tasks/roadmap-songs-live.md S7): what the AI area ("IA") remembers while the app runs.
// The main window creates a fresh area view on each visit, so the form, the last draft and a generation in progress live here,
// owned by the window, and every view of the area reads and writes them.
using Gp200.Ai.Providers;

namespace Gp200.Replica;

internal sealed class AiAreaSession
{
    // Form fields. In memory only for the session: nothing here is written to disk (the API key included).
    internal string Request { get; set; } = "";
    internal string Provider { get; set; } = "";
    internal string Model { get; set; } = "";
    internal string ApiKey { get; set; } = "";
    internal string Audio { get; set; } = "";
    internal string Youtube { get; set; } = "";
    internal string Section { get; set; } = "";
    internal string Response { get; set; } = "";
    internal string Feedback { get; set; } = "";

    /// <summary>The last draft that was generated (kept when a later attempt fails, like before).</summary>
    internal DraftResult? Current { get; private set; }

    internal string StatusText { get; private set; } = "";
    internal bool StatusIsError { get; private set; }

    /// <summary>True while a generation runs; it keeps running when the view that started it is left.</summary>
    internal bool Busy { get; private set; }

    Task running = Task.CompletedTask;

    /// <summary>Raised on the UI thread after any change; the shown view repaints from the session.</summary>
    internal event Action? Changed;

    internal void SetStatus(string text, bool error = false)
    {
        (StatusText, StatusIsError) = (text, error);
        Changed?.Invoke();
    }

    /// <summary>
    /// Runs one generation owned by the session: status "busy" while it runs, then <paramref name="done"/> or
    /// <paramref name="failed"/>. A second call while one runs returns the running task.
    /// </summary>
    internal Task GenerateAsync(string busyText, Func<Task<DraftResult>> run, Func<DraftResult, string> done, Func<Exception, string> failed)
    {
        if (Busy) return running;
        Busy = true;
        SetStatus(busyText);
        return running = Run(run, done, failed);
    }

    async Task Run(Func<Task<DraftResult>> run, Func<DraftResult, string> done, Func<Exception, string> failed)
    {
        try
        {
            var result = await run();
            Current = result;
            Busy = false;
            SetStatus(done(result));
        }
        catch (Exception error)
        {
            Busy = false;
            SetStatus(failed(error), error: true);
        }
    }
}
