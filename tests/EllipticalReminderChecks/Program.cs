using WindowsToolbelt;

internal static class Program
{
    private static int _checks;
    private static readonly TimeSpan Forty = TimeSpan.FromMinutes(40);
    private static readonly TimeSpan Twenty = TimeSpan.FromMinutes(20);

    private static int Main()
    {
        try
        {
            Start();
            Midpoint();
            Console.WriteLine($"PASS: {_checks} elliptical reminder checks.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void Start()
    {
        Check(EllipticalReminders.ShouldShowStart(enabled: true, isPomodoro: true, isSitting: true, alreadyShown: false),
            "start reminder shows for a new sitting pomodoro");
        Check(!EllipticalReminders.ShouldShowStart(enabled: false, isPomodoro: true, isSitting: true, alreadyShown: false),
            "start reminder stays quiet when reminders are off");
        Check(!EllipticalReminders.ShouldShowStart(enabled: true, isPomodoro: true, isSitting: false, alreadyShown: false),
            "start reminder stays quiet when standing");
        Check(!EllipticalReminders.ShouldShowStart(enabled: true, isPomodoro: false, isSitting: true, alreadyShown: false),
            "start reminder stays quiet during a break");
        Check(!EllipticalReminders.ShouldShowStart(enabled: true, isPomodoro: true, isSitting: true, alreadyShown: true),
            "start reminder shows once per pomodoro");
    }

    private static void Midpoint()
    {
        Check(Mid(enabled: true, remaining: Twenty), "midpoint reminder shows at exactly half way");
        Check(Mid(enabled: true, remaining: Twenty - TimeSpan.FromSeconds(1)), "midpoint reminder shows past half way");
        Check(!Mid(enabled: true, remaining: Twenty + TimeSpan.FromSeconds(1)), "midpoint reminder waits until half way");
        Check(!Mid(enabled: false, remaining: Twenty), "midpoint reminder stays quiet when reminders are off");
        Check(!Mid(enabled: false, remaining: TimeSpan.FromSeconds(1)), "midpoint reminder stays quiet when off, even near the end");
        Check(!Mid(enabled: true, remaining: Twenty, isSitting: false), "midpoint reminder stays quiet when standing");
        Check(!Mid(enabled: true, remaining: Twenty, isPomodoro: false), "midpoint reminder stays quiet during a break");
        Check(!Mid(enabled: true, remaining: Twenty, hasStarted: false), "midpoint reminder waits for the pomodoro to start");
        Check(!Mid(enabled: true, remaining: Twenty, alreadyShown: true), "midpoint reminder shows once per pomodoro");
    }

    private static bool Mid(
        bool enabled,
        TimeSpan remaining,
        bool isPomodoro = true,
        bool isSitting = true,
        bool hasStarted = true,
        bool alreadyShown = false) =>
        EllipticalReminders.ShouldShowMidpoint(enabled, isPomodoro, isSitting, hasStarted, alreadyShown, remaining, Forty);

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        _checks++;
        Console.WriteLine("PASS: " + label);
    }
}
