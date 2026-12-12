using WindowsToolbelt;

internal static class Program
{
    private static int _checks;

    private static int Main()
    {
        try
        {
            Steps();
            Normalize();
            DeskDefaults();
            UntouchedPomodoro();
            Labels();
            Console.WriteLine($"PASS: {_checks} timer duration checks.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static void Steps()
    {
        int[] expected = [5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60];
        Check(TimerDurations.Steps.SequenceEqual(expected), "steps run 5 to 60 in fives");

        Check(TimerDurations.IsStep(5), "5 minutes is a step");
        Check(TimerDurations.IsStep(60), "60 minutes is a step");
        Check(!TimerDurations.IsStep(0), "0 minutes is not a step");
        Check(!TimerDurations.IsStep(-5), "negative minutes are not a step");
        Check(!TimerDurations.IsStep(65), "65 minutes is past the last step");
        Check(!TimerDurations.IsStep(42), "42 minutes is not a multiple of 5");
        Check(!TimerDurations.IsStep(1), "1 minute is not a step");
    }

    private static void Normalize()
    {
        Check(TimerDurations.NormalizeStep(25, TimerDurations.DefaultSittingMinutes) == 25, "a valid step is kept");
        Check(TimerDurations.NormalizeStep(42, TimerDurations.DefaultSittingMinutes) == 40, "an off-step value falls back");
        Check(TimerDurations.NormalizeStep(0, TimerDurations.DefaultStandingMinutes) == 20, "a missing value falls back");
        Check(TimerDurations.NormalizeStep(90, TimerDurations.DefaultStandingMinutes) == 20, "a value past 60 falls back");
    }

    private static void DeskDefaults()
    {
        Check(TimerDurations.DefaultSittingMinutes == 40, "sitting defaults to 40 minutes");
        Check(TimerDurations.DefaultStandingMinutes == 20, "standing defaults to 20 minutes");
        Check(TimerDurations.GetDeskDefault(isSitting: true, sittingMinutes: 45, standingMinutes: 15) == 45, "sitting uses the sitting default");
        Check(TimerDurations.GetDeskDefault(isSitting: false, sittingMinutes: 45, standingMinutes: 15) == 15, "standing uses the standing default");
    }

    private static void UntouchedPomodoro()
    {
        var forty = TimeSpan.FromMinutes(40);
        Check(TimerDurations.IsUntouchedPomodoro(isPomodoro: true, isRunning: false, remaining: forty, duration: forty),
            "a ready pomodoro that has not counted down is untouched");
        Check(!TimerDurations.IsUntouchedPomodoro(isPomodoro: true, isRunning: true, remaining: forty, duration: forty),
            "a running pomodoro is not untouched");
        Check(!TimerDurations.IsUntouchedPomodoro(isPomodoro: true, isRunning: false, remaining: forty - TimeSpan.FromSeconds(1), duration: forty),
            "a paused pomodoro keeps its time");
        Check(!TimerDurations.IsUntouchedPomodoro(isPomodoro: false, isRunning: false, remaining: forty, duration: forty),
            "a break is never replaced by a desk default");
    }

    private static void Labels()
    {
        Check(TimerDurations.FormatStep(5) == "5 min", "label for 5 minutes");
        Check(TimerDurations.FormatStep(60) == "60 min", "label for 60 minutes");
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception("FAIL: " + label);
        _checks++;
        Console.WriteLine("PASS: " + label);
    }
}
