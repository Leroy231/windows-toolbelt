namespace WindowsToolbelt;

// Pomodoro lengths offered in the dropdowns, and the default length for each desk mode.
public static class TimerDurations
{
    public const int StepMinutes = 5;
    public const int MinStepMinutes = 5;
    public const int MaxStepMinutes = 60;
    public const int DefaultSittingMinutes = 40;
    public const int DefaultStandingMinutes = 20;

    public static IReadOnlyList<int> Steps { get; } =
        Enumerable.Range(0, (MaxStepMinutes - MinStepMinutes) / StepMinutes + 1)
            .Select(i => MinStepMinutes + i * StepMinutes)
            .ToArray();

    public static bool IsStep(int minutes) =>
        minutes is >= MinStepMinutes and <= MaxStepMinutes && minutes % StepMinutes == 0;

    public static int NormalizeStep(int minutes, int fallback) => IsStep(minutes) ? minutes : fallback;

    public static int GetDeskDefault(bool isSitting, int sittingMinutes, int standingMinutes) =>
        isSitting ? sittingMinutes : standingMinutes;

    // A ready pomodoro that has not counted down yet can switch to a new default length
    // without losing any progress.
    public static bool IsUntouchedPomodoro(bool isPomodoro, bool isRunning, TimeSpan remaining, TimeSpan duration) =>
        isPomodoro && !isRunning && remaining == duration;

    public static string FormatStep(int minutes) => $"{minutes} min";
}
