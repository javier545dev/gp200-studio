// Stage lock of the Live concert show (odd/tasks/live-studio-ideas.md T1 / S2): "Bloquear" makes the show ignore its buttons, song list, concert picker and
// keys until a deliberate action unlocks it: holding the lock control for LockHoldMs (with a progress bar) or Cmd+L. A tap on the locked control, or a hold
// that is let go early, keeps the lock. Following the pedal (concert-mode S6) is not an input: it keeps repainting the show while locked, and it never sends
// anything. The lock lives only while the show is open: leaving the show or the area resets it.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Gp200.Replica;

internal sealed partial class LiveStageView
{
    /// <summary>How long the locked control must be held to unlock, in milliseconds.</summary>
    internal const int LockHoldMs = 1500;

    /// <summary>A padlock: shackle over a body.</summary>
    internal const string LockIcon = "M3.5,7.5h9v6h-9zM5.5,7.5v-2a2.5,2.5 0 0 1 5,0v2";

    bool stageLocked, suppressLockClick;
    DateTime? lockHoldStart;
    readonly DispatcherTimer lockTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    Button lockButton = null!;
    TextBlock lockLabel = null!;
    Border lockBanner = null!;
    readonly TextBlock lockText = new() { Name = "LiveConcertLockText", FontSize = 22, FontWeight = FontWeight.Bold, Foreground = UiTheme.Danger, TextWrapping = TextWrapping.Wrap };
    readonly ProgressBar lockProgress = new() { Name = "LiveConcertLockProgress", Minimum = 0, Maximum = 100, Height = 8, Margin = new Thickness(0, 8, 0, 0), IsVisible = false };

    /// <summary>True while the show ignores its buttons, list and keys.</summary>
    internal bool StageLocked => stageLocked;

    /// <summary>True while the locked control is being held (progress running).</summary>
    internal bool LockHoldActive => lockHoldStart is not null;

    /// <summary>The "Bloquear" toggle, big enough for a held press; a tap locks, and only a hold (or Cmd+L) unlocks.</summary>
    Button BuildLockButton()
    {
        lockLabel = new TextBlock { Name = "LiveConcertLockLabel", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
        lockButton = new Button
        {
            Name = "LiveConcertLock", MinWidth = 150, Height = 44, Padding = new Thickness(14, 4), CornerRadius = new CornerRadius(12), HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { AreaKit.Icon(LockIcon, 16), lockLabel } },
        };
        lockButton.Click += (_, _) =>
        {
            if (suppressLockClick) { suppressLockClick = false; return; } // the release that ended a hold that already unlocked
            if (!stageLocked) SetStageLock(true);
        };
        // Button marks a press as handled, so listen to the handled events too; the release and a lost capture end the hold.
        lockButton.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(lockButton).Properties.IsLeftButtonPressed) return;
            suppressLockClick = false;
            BeginLockHold(DateTime.UtcNow);
        }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        lockButton.AddHandler(InputElement.PointerReleasedEvent, (_, _) => EndLockHold(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        lockButton.PointerCaptureLost += (_, _) => EndLockHold();
        lockTimer.Tick += (_, _) => AdvanceLockHold(DateTime.UtcNow);

        lockBanner = new Border
        {
            Name = "LiveConcertLockBanner", IsVisible = false, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(16, 10), CornerRadius = new CornerRadius(12),
            Background = UiTheme.Surface2, BorderBrush = UiTheme.Danger, BorderThickness = new Thickness(2),
            Child = new StackPanel { Children = { lockText, lockProgress } },
        };
        PaintStageLock();
        return lockButton;
    }

    /// <summary>Locks or unlocks the show. Locking needs an open show; unlocking always works (it is what the deliberate actions call).</summary>
    internal void SetStageLock(bool on)
    {
        if (on && !concertOn) return;
        if (stageLocked == on) return;
        stageLocked = on;
        if (!on) EndLockHold();
        PaintStageLock();
        RefreshConcert();
    }

    /// <summary>Starts counting a hold of the locked control from <paramref name="now"/>; nothing when the show is not locked.</summary>
    internal void BeginLockHold(DateTime now)
    {
        if (!stageLocked) return;
        lockHoldStart = now;
        lockProgress.Value = 0;
        lockProgress.IsVisible = true;
        lockTimer.Start();
    }

    /// <summary>Updates the hold progress at <paramref name="now"/>; the full time unlocks the show.</summary>
    internal void AdvanceLockHold(DateTime now)
    {
        if (lockHoldStart is not { } start) return;
        double held = Math.Clamp((now - start).TotalMilliseconds / LockHoldMs, 0, 1);
        lockProgress.Value = held * 100;
        if (held < 1) return;
        suppressLockClick = true; // the release of this very press must not lock it again
        SetStageLock(false);
    }

    /// <summary>Ends a hold (release, lost pointer, unlock): the progress goes back to zero and the lock stays as it was.</summary>
    internal void EndLockHold()
    {
        lockHoldStart = null;
        lockTimer.Stop();
        lockProgress.Value = 0;
        lockProgress.IsVisible = false;
    }

    /// <summary>Cmd+L toggles the lock; true when the key was that shortcut.</summary>
    bool HandleLockKey(Key key, KeyModifiers modifiers)
    {
        if (!concertOn || key != Key.L || modifiers != KeyModifiers.Meta) return false;
        SetStageLock(!stageLocked);
        return true;
    }

    void PaintStageLock()
    {
        if (lockButton is null) return;
        string label = stageLocked ? MacText.T("Mantén pulsado para desbloquear") : MacText.T("Bloquear");
        lockLabel.Text = label;
        Avalonia.Automation.AutomationProperties.SetName(lockButton, label);
        lockButton.Classes.Set("primary", stageLocked);
        ToolTip.SetTip(lockButton, stageLocked ? MacText.T("Mantén pulsado 1,5 s para desbloquear, o pulsa Cmd+L.") : MacText.T("Ignora toques y teclas del concierto hasta desbloquear."));
        lockText.Text = MacText.T("BLOQUEADO · mantén pulsado el candado 1,5 s o pulsa Cmd+L para desbloquear");
        lockBanner.IsVisible = stageLocked;
    }
}
