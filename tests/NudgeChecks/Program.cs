using WindowsToolbelt;

internal static class Program
{
    private static int _checks;

    private static readonly NudgeOptions Defaults = new(
        Enabled: true,
        Grace: TimeSpan.FromMinutes(5),
        Repeat: TimeSpan.FromMinutes(10),
        ActiveFrom: new TimeOnly(5, 0),
        ActiveUntil: new TimeOnly(22, 0),
        AwayAfter: TimeSpan.FromMinutes(5));

    private static readonly TimeSpan Present = TimeSpan.FromSeconds(10);

    private static int Main()
    {
        try
        {
            ActiveHours();
            ShouldNudge();
            NextActiveStart();
            ToastText();
            Console.WriteLine($"PASS: {_checks} nudge checks.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void ActiveHours()
    {
        var from = new TimeOnly(5, 0);
        var until = new TimeOnly(22, 0);
        Check(NudgePolicy.IsWithinActiveHours(new TimeOnly(5, 0), from, until), "start of active hours is inside");
        Check(NudgePolicy.IsWithinActiveHours(new TimeOnly(21, 59), from, until), "just before end is inside");
        Check(!NudgePolicy.IsWithinActiveHours(new TimeOnly(22, 0), from, until), "end of active hours is outside");
        Check(!NudgePolicy.IsWithinActiveHours(new TimeOnly(4, 59), from, until), "before start is outside");

        Check(NudgePolicy.IsWithinActiveHours(new TimeOnly(23, 0), until, from), "overnight window includes late evening");
        Check(NudgePolicy.IsWithinActiveHours(new TimeOnly(3, 0), until, from), "overnight window includes early morning");
        Check(!NudgePolicy.IsWithinActiveHours(new TimeOnly(12, 0), until, from), "overnight window excludes midday");

        Check(NudgePolicy.IsWithinActiveHours(new TimeOnly(3, 0), from, from), "equal ends mean all day");
    }

    private static void ShouldNudge()
    {
        var idle = new DateTime(2026, 12, 14, 10, 0, 0);

        Check(!Nudge(idle.AddMinutes(4)), "quiet during grace period");
        Check(Nudge(idle.AddMinutes(5)), "nudges once grace period ends");
        Check(!Nudge(idle.AddMinutes(20), isRunning: true), "quiet while running");
        Check(!Nudge(idle.AddMinutes(20), options: Defaults with { Enabled = false }), "quiet when disabled");

        Check(!Nudge(idle.AddMinutes(12), lastNudge: idle.AddMinutes(5)), "quiet before repeat interval");
        Check(Nudge(idle.AddMinutes(15), lastNudge: idle.AddMinutes(5)), "repeats after interval");

        Check(!Nudge(idle.AddMinutes(20), snoozedUntil: idle.AddMinutes(30)), "quiet while snoozed");
        Check(Nudge(idle.AddMinutes(30), snoozedUntil: idle.AddMinutes(30)), "nudges once snooze ends");

        Check(!Nudge(idle.AddMinutes(20), sinceInput: TimeSpan.FromMinutes(6)), "quiet while user is away");
        Check(Nudge(idle.AddMinutes(60), sinceInput: TimeSpan.FromSeconds(5)), "nudges soon after user returns");

        var night = new DateTime(2026, 12, 14, 22, 30, 0);
        Check(!Nudge(night, idleSince: night.AddHours(-1)), "quiet after active hours");
        var early = new DateTime(2026, 12, 15, 4, 30, 0);
        Check(!Nudge(early, idleSince: early.AddHours(-6)), "quiet before active hours");
        var morning = new DateTime(2026, 12, 15, 5, 0, 0);
        Check(Nudge(morning, idleSince: morning.AddHours(-7)), "nudges when active hours open");
    }

    private static void NextActiveStart()
    {
        var from = new TimeOnly(5, 0);
        var until = new TimeOnly(22, 0);
        var noon = new DateTime(2026, 12, 14, 12, 0, 0);
        Check(NudgePolicy.NextActiveStart(noon, from, until) == noon, "inside active hours resumes now");
        Check(NudgePolicy.NextActiveStart(new DateTime(2026, 12, 14, 23, 0, 0), from, until) == new DateTime(2026, 12, 15, 5, 0, 0),
            "late evening resumes next morning");
        Check(NudgePolicy.NextActiveStart(new DateTime(2026, 12, 14, 2, 0, 0), from, until) == new DateTime(2026, 12, 14, 5, 0, 0),
            "early morning resumes the same morning");
    }

    private static void ToastText()
    {
        var thirty = TimeSpan.FromMinutes(30);

        var ready = NudgePolicy.GetToastText(isBreak: false, remaining: thirty, duration: thirty, pomodoroMinutes: 30);
        Check(ready == new NudgeToastText("Timer isn't running", "Start a 30-minute pomodoro?", "Start"), "fresh pomodoro offers start");

        var paused = NudgePolicy.GetToastText(isBreak: false, remaining: TimeSpan.FromSeconds(754), duration: thirty, pomodoroMinutes: 30);
        Check(paused == new NudgeToastText("Pomodoro paused", "12:34 left. Resume when you're back on it.", "Resume"), "paused pomodoro offers resume with time left");

        var hourLeft = NudgePolicy.GetToastText(isBreak: false, remaining: TimeSpan.FromMinutes(61), duration: TimeSpan.FromMinutes(90), pomodoroMinutes: 90);
        Check(hourLeft.Body == "1:01:00 left. Resume when you're back on it.", "paused time over an hour shows hours");

        var breakReady = NudgePolicy.GetToastText(isBreak: true, remaining: TimeSpan.FromSeconds(10), duration: thirty, pomodoroMinutes: 30);
        Check(breakReady == new NudgeToastText("Your break is ready", "Start it when you step away from the desk.", "Start break"), "ready break offers start break");
    }

    private static bool Nudge(
        DateTime now,
        bool isRunning = false,
        DateTime? idleSince = null,
        DateTime? lastNudge = null,
        TimeSpan? sinceInput = null,
        DateTime? snoozedUntil = null,
        NudgeOptions? options = null) =>
        NudgePolicy.ShouldNudge(
            now,
            isRunning,
            idleSince ?? new DateTime(2026, 12, 14, 10, 0, 0),
            lastNudge,
            sinceInput ?? Present,
            snoozedUntil,
            options ?? Defaults);

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        _checks++;
        Console.WriteLine("PASS: " + label);
    }
}
