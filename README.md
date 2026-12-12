# Windows Toolbelt

A collection of Windows desktop utilities: a Pomodoro timer with idle nudges and saved window layouts.

## Features

- **Pomodoro:** configurable sessions, breaks, frequent durations, sitting/standing reminders, taskbar progress, sound and notifications.
- **Timer lengths:** picking a length in the **Timer** dropdown beside the desk mode starts a pomodoro of that length straight away, in 5-minute steps from 5 to 60 minutes (picking the length already shown starts it too). The **Defaults** row picks the length, in the same steps, that each new pomodoro starts with: 40 minutes when sitting and 20 when standing unless you change them. Switching desk mode or changing that mode's default updates a pomodoro that hasn't started counting down yet; a running or paused one keeps its time.
- **Elliptical reminders:** while sitting, a notification reminds you to use your under-desk elliptical when a pomodoro starts and again at its halfway point. Turn them off with the **Remind me to use the elliptical while sitting** checkbox under the **Defaults** row; the choice is saved as `EllipticalRemindersEnabled` in `settings.json` and kept across app runs.
- **Idle nudge:** when the timer has been stopped for 5 minutes, a notification reminds you to start (or resume) it, repeating every 10 minutes, and the app's taskbar button flashes until you switch to the app, start the timer, snooze or turn nudges off. Its **Start** button starts the timer; **Snooze** pauses nudges for 15 minutes, 30 minutes, 1 hour or the rest of the day. Snooze and Resume are also in the app and the taskbar hover preview (30 minutes). Nudges only fire during active hours (default 5:00 AM to 10:00 PM, editable in the app), never while you've been away from the keyboard for 5 minutes, and starting the timer ends any snooze. The 5 and 10 minute timings can be changed with `NudgeGraceMinutes` and `NudgeRepeatMinutes` in `settings.json`. To see the notification without waiting, click **Test nudge** (beside **Set 5s**); it shows straight away and doesn't change when the next real nudge is due.
- **Window layout:** click **Save layout** to replace the saved snapshot with the positions, sizes, monitors and minimized/maximized states of your currently open desktop windows. Click **Restore layout** to apply it. Both actions also appear beside Start/Pause and Reset in the taskbar hover preview, and work independently of the timer.

Layouts persist at `%APPDATA%\WindowsToolbelt\window-layout.json`. Restore matches existing windows, skips closed or ambiguous windows, and reports any windows Windows would not allow it to move (for example, an elevated app). It does not launch applications or switch virtual desktops. Hidden windows, tool windows and windows on other virtual desktops are excluded. If a monitor is disconnected or its work area changes, restored windows are fitted onto an available display. Each save replaces the previous layout.

Existing Pomodoro settings are read from `%APPDATA%\WindowsPomodoro\settings.json` until settings are saved in the new `%APPDATA%\WindowsToolbelt` folder. The previous Start with Windows entry is migrated to the new executable when the app starts.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), or install via Visual Studio:

When installing or modifying Visual Studio:

1. Open the **Visual Studio Installer**
2. Click **Modify** on your installation
3. Under the **Workloads** tab, check **.NET desktop development**
4. In the **Installation details** panel on the right, ensure **.NET 10.0 Runtime** is checked
5. Click **Modify** to apply

## Build

```
dotnet build
```

## Run

```
dotnet run
```

## Publish

To produce a single standalone `.exe` with no dependencies:

```
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true
```

The output will be in `bin/Release/net10.0-windows10.0.17763.0/win-x64/publish/WindowsToolbelt.exe`.

To stop the published app, rebuild and launch it:

```powershell
& .\.codex\skills\run-release\scripts\run-release.ps1
```

## Validate window layouts

```powershell
dotnet run --project tests/WindowLayoutChecks/WindowLayoutChecks.csproj -c Release
```

The checks exercise persistence, matching, normal/minimized/maximized placement and changed monitor work areas using disposable test windows. They never restore your other desktop windows.

## Validate idle nudges

```powershell
dotnet run --project tests/NudgeChecks/NudgeChecks.csproj -c Release
```

The checks cover the grace period, repeat interval, snooze, away detection and active hours, including overnight windows.

## Validate elliptical reminders

```powershell
dotnet run --project tests/EllipticalReminderChecks/EllipticalReminderChecks.csproj -c Release
```

The checks cover when the sitting start and halfway reminders fire, including that neither fires while the checkbox is off.

## Validate timer lengths

```powershell
dotnet run --project tests/TimerDurationChecks/TimerDurationChecks.csproj -c Release
```

The checks cover the 5-to-60-minute steps, the sitting and standing defaults, falling back from invalid saved lengths, and when a ready pomodoro takes a new default.
