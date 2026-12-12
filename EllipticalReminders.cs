namespace WindowsToolbelt;

// When the under-desk elliptical reminders fire during a sitting pomodoro.
public static class EllipticalReminders
{
    public static bool ShouldShowStart(bool enabled, bool isPomodoro, bool isSitting, bool alreadyShown) =>
        enabled && isPomodoro && isSitting && !alreadyShown;

    public static bool ShouldShowMidpoint(
        bool enabled,
        bool isPomodoro,
        bool isSitting,
        bool hasStarted,
        bool alreadyShown,
        TimeSpan remaining,
        TimeSpan duration) =>
        enabled && isPomodoro && isSitting && hasStarted && !alreadyShown &&
        remaining <= TimeSpan.FromTicks(duration.Ticks / 2);
}
