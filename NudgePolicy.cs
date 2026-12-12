namespace WindowsToolbelt;

/// <summary>Timings that decide when a stopped timer earns a nudge.</summary>
public sealed record NudgeOptions(
    bool Enabled,
    TimeSpan Grace,
    TimeSpan Repeat,
    TimeOnly ActiveFrom,
    TimeOnly ActiveUntil,
    TimeSpan AwayAfter);

/// <summary>What an idle nudge toast says, and the label of its start button.</summary>
public sealed record NudgeToastText(string Title, string Body, string StartLabel);

/// <summary>Pure rules for the idle-timer nudge, kept free of UI and Windows calls so they can be checked directly.</summary>
public static class NudgePolicy
{
    /// <summary>
    /// True when <paramref name="time"/> falls in [from, until). A window that ends before it starts runs
    /// overnight (22:00 to 05:00); equal ends mean all day.
    /// </summary>
    public static bool IsWithinActiveHours(TimeOnly time, TimeOnly from, TimeOnly until)
    {
        if (from == until)
            return true;

        return from < until
            ? time >= from && time < until
            : time >= from || time < until;
    }

    /// <param name="now">Current local time.</param>
    /// <param name="isRunning">Whether the timer is counting down.</param>
    /// <param name="idleSince">When the timer last stopped.</param>
    /// <param name="lastNudgeAt">When this idle stretch last nudged, or null if it has not.</param>
    /// <param name="sinceLastInput">Time since the last keyboard or mouse input.</param>
    /// <param name="snoozedUntil">Nudges stay quiet until this time.</param>
    public static bool ShouldNudge(
        DateTime now,
        bool isRunning,
        DateTime idleSince,
        DateTime? lastNudgeAt,
        TimeSpan sinceLastInput,
        DateTime? snoozedUntil,
        NudgeOptions options)
    {
        if (!options.Enabled || isRunning)
            return false;

        if (snoozedUntil is { } until && now < until)
            return false;

        if (!IsWithinActiveHours(TimeOnly.FromDateTime(now), options.ActiveFrom, options.ActiveUntil))
            return false;

        // Nobody is at the keyboard to see it; nudge soon after they return instead.
        if (sinceLastInput >= options.AwayAfter)
            return false;

        if (now - idleSince < options.Grace)
            return false;

        return lastNudgeAt is not { } last || now - last >= options.Repeat;
    }

    /// <summary>Words the nudge to the stopped timer's state: a ready break, a paused pomodoro or a fresh one.</summary>
    public static NudgeToastText GetToastText(bool isBreak, TimeSpan remaining, TimeSpan duration, int pomodoroMinutes)
    {
        if (isBreak)
            return new("Your break is ready", "Start it when you step away from the desk.", "Start break");

        if (remaining < duration)
        {
            var left = remaining.TotalHours >= 1 ? remaining.ToString(@"h\:mm\:ss") : remaining.ToString(@"mm\:ss");
            return new("Pomodoro paused", $"{left} left. Resume when you're back on it.", "Resume");
        }

        return new("Timer isn't running", $"Start a {pomodoroMinutes}-minute pomodoro?", "Start");
    }

    /// <summary>When the next active-hours window opens at or after <paramref name="now"/>.</summary>
    public static DateTime NextActiveStart(DateTime now, TimeOnly from, TimeOnly until)
    {
        if (IsWithinActiveHours(TimeOnly.FromDateTime(now), from, until))
            return now;

        var today = now.Date + from.ToTimeSpan();
        return today > now ? today : today.AddDays(1);
    }
}
