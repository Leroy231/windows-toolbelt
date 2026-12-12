using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Toolkit.Uwp.Notifications;
using Microsoft.Win32;

namespace WindowsToolbelt;

public partial class MainWindow : Window
{
    private const int DefaultBreakSeconds = 10;
    private static readonly int[] DefaultFrequentPomodoroMinutes = [20, 45, 60];
    private const int DefaultNudgeGraceMinutes = 5;
    private const int DefaultNudgeRepeatMinutes = 10;
    private static readonly TimeOnly DefaultNudgeActiveFrom = new(5, 0);
    private static readonly TimeOnly DefaultNudgeActiveUntil = new(22, 0);
    private static readonly TimeSpan NudgeCheckInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NudgeAwayAfter = TimeSpan.FromMinutes(5);
    private const int ThumbSnoozeMinutes = 30;
    private const string NudgeToastTag = "idle-nudge";
    private const string ToastActionKey = "action";
    private const string SnoozeInputId = "snoozeFor";
    private const string SnoozeRestOfToday = "today";

    private readonly DispatcherTimer _timer;
    private readonly AppSettings _settings;
    private readonly WindowLayoutService _windowLayout = new(Path.Combine(ToolbeltPaths.DataDirectory, "window-layout.json"));
    private bool _layoutBusy;
    private readonly ImageSource _defaultIcon;
    private readonly ImageSource _sittingIcon;
    private readonly IntPtr _defaultSmallIconHandle;
    private readonly IntPtr _defaultLargeIconHandle;
    private readonly IntPtr _sittingSmallIconHandle;
    private readonly IntPtr _sittingLargeIconHandle;
    private TimeSpan _timeRemaining;
    private TimeSpan _currentPomodoroDuration = TimeSpan.FromMinutes(TimerDurations.DefaultSittingMinutes);
    private bool _isRunning;
    private TimerPhase _phase = TimerPhase.Pomodoro;
    private DeskMode _currentDeskMode = DeskMode.Sitting;
    private int _currentPomodoroMinutes = TimerDurations.DefaultSittingMinutes;
    private bool _hasStartedCurrentPomodoro;
    private bool _sittingStartReminderShown;
    private bool _sittingMidpointReminderShown;
    private bool _isUpdatingDeskModeControls;
    private bool _isUpdatingDurationControls;
    private readonly TimerDropdownPicker _timerDropdownPicker = new();
    private readonly DispatcherTimer _nudgeTimer;
    private DateTime _idleSince = DateTime.Now;
    private DateTime? _lastNudgeAt;
    private bool _isUpdatingNudgeControls;
    private bool? _thumbShowsResume;

    private const string RegistryKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RegistryValueName = "WindowsToolbelt";
    private const string LegacyRegistryValueName = "WindowsPomodoro";
    private const string StartupApprovedKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private static readonly byte[] StartupApprovedEnabledState = [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
    private static readonly string SettingsDirectory = ToolbeltPaths.DataDirectory;
    private static readonly string SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");
    private static readonly JsonSerializerOptions SettingsJsonSerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly Brush PomodoroBackground = Brushes.White;
    private static readonly Brush BreakBackground = new SolidColorBrush(Color.FromRgb(232, 245, 233));

    public MainWindow()
    {
        InitializeComponent();
        _settings = LoadSettings();
        _defaultIcon = Icon;
        _sittingIcon = CreateEmojiIcon("🚲");
        _defaultSmallIconHandle = CreateIconHandle(_defaultIcon, GetSystemMetric(SM_CXSMICON, 16));
        _defaultLargeIconHandle = CreateIconHandle(_defaultIcon, GetSystemMetric(SM_CXICON, 32));
        _sittingSmallIconHandle = CreateIconHandle(_sittingIcon, GetSystemMetric(SM_CXSMICON, 16));
        _sittingLargeIconHandle = CreateIconHandle(_sittingIcon, GetSystemMetric(SM_CXICON, 32));
        SourceInitialized += (_, _) => ApplyWindowAndTaskbarIcon();
        Closed += (_, _) => DestroyIconHandles();
        _currentDeskMode = _settings.NextDeskMode;
        BreakSecondsBox.Text = _settings.BreakSeconds.ToString(CultureInfo.InvariantCulture);
        UpdateDeskModeControls();
        InitializeDurationControls();
        RenderFrequentTimes();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += Timer_Tick;
        ResetTimer();
        AutoStartCheckBox.IsChecked = IsAutoStartEnabled();
        EllipticalRemindersCheckBox.IsChecked = _settings.EllipticalRemindersEnabled;
        EllipticalRemindersCheckBox.Checked += EllipticalRemindersCheckBox_Changed;
        EllipticalRemindersCheckBox.Unchecked += EllipticalRemindersCheckBox_Changed;
        StartPauseThumbButton.ImageSource = CreateGlyphIcon("\uE768");
        ResetThumbButton.ImageSource = CreateGlyphIcon("\uE72C");
        SaveLayoutThumbButton.ImageSource = CreateGlyphIcon("\uE74E");
        RestoreLayoutThumbButton.ImageSource = CreateGlyphIcon("\uE8A7");
        if (_windowLayout.HasSavedLayout)
            LayoutStatus.Text = "Saved layout ready to restore.";
        UpdateLayoutButtons();

        _isUpdatingNudgeControls = true;
        NudgeEnabledCheckBox.IsChecked = _settings.NudgeEnabled;
        _isUpdatingNudgeControls = false;
        ShowNudgeHours();
        ToastNotificationManagerCompat.OnActivated += OnToastActivated;
        _nudgeTimer = new DispatcherTimer { Interval = NudgeCheckInterval };
        _nudgeTimer.Tick += NudgeTimer_Tick;
        _nudgeTimer.Start();
        Closed += (_, _) =>
        {
            _nudgeTimer.Stop();
            ToastNotificationManagerCompat.OnActivated -= OnToastActivated;
        };
        UpdateNudgeControls();
    }

    private async void SaveLayout_Click(object? sender, EventArgs e) => await RunLayoutActionAsync(save: true);
    private async void RestoreLayout_Click(object? sender, EventArgs e) => await RunLayoutActionAsync(save: false);

    private async Task RunLayoutActionAsync(bool save)
    {
        if (_layoutBusy)
            return;
        _layoutBusy = true;
        UpdateLayoutButtons();
        LayoutStatus.Text = save ? "Saving window layout…" : "Restoring window layout…";
        LayoutStatus.Foreground = Brushes.Gray;
        try
        {
            if (save)
            {
                var layout = await Task.Run(_windowLayout.Save);
                LayoutStatus.Text = $"Saved {layout.Windows.Count} windows at {layout.SavedAt:t}.";
            }
            else
            {
                var result = await Task.Run(_windowLayout.Restore);
                LayoutStatus.Text = $"Restored {result.Restored} windows; {result.Missing} no longer open; {result.Failed} could not be moved.";
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception)
        {
            LayoutStatus.Text = ex is FileNotFoundException ? "Save a layout first." : $"Could not {(save ? "save" : "restore")} layout: {ex.Message}";
            LayoutStatus.Foreground = Brushes.Firebrick;
        }
        finally
        {
            _layoutBusy = false;
            UpdateLayoutButtons();
        }
    }

    private void UpdateLayoutButtons()
    {
        SaveLayoutButton.IsEnabled = SaveLayoutThumbButton.IsEnabled = !_layoutBusy;
        RestoreLayoutButton.IsEnabled = RestoreLayoutThumbButton.IsEnabled = !_layoutBusy && _windowLayout.HasSavedLayout;
    }

    private static ImageSource CreateGlyphIcon(string glyph)
    {
        const int size = 16;
        var drawingVisual = new DrawingVisual();
        using (var dc = drawingVisual.RenderOpen())
        {
            var formattedText = new FormattedText(
                glyph,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                12,
                Brushes.White,
                1.0);
            formattedText.TextAlignment = TextAlignment.Center;
            dc.DrawText(formattedText, new Point(size / 2.0, (size - formattedText.Height) / 2.0));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawingVisual);
        bitmap.Freeze();
        return bitmap;
    }

    private static IntPtr CreateIconHandle(ImageSource imageSource, int size)
    {
        var bitmap = RenderIconBitmap(imageSource, size);
        var stride = size * 4;
        var pixels = new byte[stride * size];
        bitmap.CopyPixels(pixels, stride, 0);

        var colorBitmap = CreateBitmap(size, size, 1, 32, pixels);
        var maskStride = ((size + 15) / 16) * 2;
        var maskBitmap = CreateBitmap(size, size, 1, 1, new byte[maskStride * size]);

        try
        {
            var iconInfo = new ICONINFO
            {
                fIcon = true,
                hbmColor = colorBitmap,
                hbmMask = maskBitmap
            };
            return CreateIconIndirect(ref iconInfo);
        }
        finally
        {
            if (colorBitmap != IntPtr.Zero)
                DeleteObject(colorBitmap);

            if (maskBitmap != IntPtr.Zero)
                DeleteObject(maskBitmap);
        }
    }

    private static BitmapSource RenderIconBitmap(ImageSource imageSource, int size)
    {
        var drawingVisual = new DrawingVisual();
        using (var dc = drawingVisual.RenderOpen())
        {
            dc.DrawImage(imageSource, new Rect(0, 0, size, size));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawingVisual);
        bitmap.Freeze();
        return bitmap;
    }

    private static int GetSystemMetric(int index, int fallback)
    {
        var value = GetSystemMetrics(index);
        return value > 0 ? value : fallback;
    }

    private static ImageSource CreateEmojiIcon(string emoji)
    {
        const int size = 64;
        var drawingVisual = new DrawingVisual();
        using (var dc = drawingVisual.RenderOpen())
        {
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(20, 120, 80)), null, new Point(size / 2.0, size / 2.0), 30, 30);
            dc.DrawEllipse(null, new Pen(Brushes.White, 3), new Point(size / 2.0, size / 2.0), 28, 28);

            var formattedText = new FormattedText(
                emoji,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Emoji"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                38,
                Brushes.White,
                1.0);
            formattedText.TextAlignment = TextAlignment.Center;
            dc.DrawText(formattedText, new Point(size / 2.0, (size - formattedText.Height) / 2.0 - 4));
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawingVisual);
        bitmap.Freeze();
        return bitmap;
    }

    private void StartPauseThumbButton_Click(object? sender, EventArgs e) => TogglePlayPause();
    private void ResetThumbButton_Click(object? sender, EventArgs e) => DoReset();

    private void TogglePlayPause()
    {
        StopFlashTaskbar();
        if (_isRunning)
        {
            _timer.Stop();
            MarkStopped();
            SetStartButtonState();
        }
        else
        {
            StartCurrentTimer();
        }
        UpdateTaskbarOverlay();
    }

    private void StartCurrentTimer()
    {
        _timer.Start();
        _isRunning = true;
        SetPauseButtonState();
        OnTimerStartedForNudges();

        if (_phase == TimerPhase.Pomodoro && !_hasStartedCurrentPomodoro)
        {
            _hasStartedCurrentPomodoro = true;
            MaybeShowSittingStartReminder();
        }
    }

    private void MarkStopped()
    {
        if (_isRunning)
            _idleSince = DateTime.Now;
        _isRunning = false;
    }

    private void DoReset()
    {
        StopFlashTaskbar();
        _timer.Stop();
        MarkStopped();
        SetStartButtonState();
        ResetTimer();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        _timeRemaining -= TimeSpan.FromSeconds(1);

        if (_timeRemaining <= TimeSpan.Zero)
        {
            _timeRemaining = TimeSpan.Zero;
            UpdateDisplay();
            _timer.Stop();
            MarkStopped();
            SetStartButtonState();
            OnTimerComplete();
            return;
        }

        MaybeShowSittingMidpointReminder();
        UpdateDisplay();
    }

    private void OnTimerComplete()
    {
        var completedPhase = _phase;
        SystemSounds.Beep.Play();
        FlashTaskbar();
        ShowToastNotification(completedPhase, _currentPomodoroMinutes);

        if (completedPhase == TimerPhase.Pomodoro)
        {
            AdvanceDeskModeAfterPomodoro();
            SetBreakReady();
        }
        else
        {
            SetPomodoroReady();
        }
    }

    private static void ShowToastNotification(TimerPhase completedPhase, int completedPomodoroMinutes)
    {
        var toast = new ToastContentBuilder();
        if (completedPhase == TimerPhase.Pomodoro)
        {
            toast
                .AddText("Pomodoro Complete!")
                .AddText($"Time for a break. Your {completedPomodoroMinutes}-minute session has ended.");
        }
        else
        {
            toast
                .AddText("Break Complete!")
                .AddText("Ready for the next pomodoro.");
        }

        toast.Show();
    }

    private static void ShowEllipticalReminderToast(bool isMidpoint)
    {
        var toast = new ToastContentBuilder();
        if (isMidpoint)
        {
            toast
                .AddText("Elliptical reminder")
                .AddText("You're halfway through this sitting session. Time to pedal a bit.");
        }
        else
        {
            toast
                .AddText("Sitting session started")
                .AddText("Use your under-desk elliptical while you sit.");
        }

        toast.Show();
    }

    private void ResetTimer()
    {
        SetPomodoroReady();
    }

    private void SetPomodoroReady()
    {
        SetPomodoroMinutes(GetDeskDefaultMinutes(), false);
    }

    private int GetDeskDefaultMinutes() =>
        TimerDurations.GetDeskDefault(_currentDeskMode == DeskMode.Sitting, _settings.SittingMinutes, _settings.StandingMinutes);

    private bool IsCurrentPomodoroUntouched() =>
        TimerDurations.IsUntouchedPomodoro(_phase == TimerPhase.Pomodoro, _isRunning, _timeRemaining, _currentPomodoroDuration);

    private void SetPomodoroMinutes(int minutes, bool startImmediately)
    {
        _timer.Stop();
        MarkStopped();
        _currentPomodoroMinutes = minutes;
        _currentPomodoroDuration = TimeSpan.FromMinutes(minutes);
        _timeRemaining = _currentPomodoroDuration;
        _phase = TimerPhase.Pomodoro;
        ResetPomodoroReminderState();
        ShowCurrentMinutes(minutes);
        UpdateDisplay();
        SetStartButtonState();

        if (!startImmediately)
            return;

        StartCurrentTimer();
        UpdateTaskbarOverlay();
    }

    private void SetBreakReady()
    {
        _timeRemaining = TimeSpan.FromSeconds(_settings.BreakSeconds);
        _phase = TimerPhase.Break;
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        var displayTime = FormatTimeRemaining(_timeRemaining);
        TimerDisplay.Text = displayTime;
        Title = $"Windows Toolbelt - {displayTime} - {GetPhaseTitle()}";
        Background = _phase == TimerPhase.Break ? BreakBackground : PomodoroBackground;
        UpdateTaskbarOverlay();
    }

    private string GetPhaseTitle() =>
        _phase == TimerPhase.Break ? "Break" : $"Pomodoro ({_currentDeskMode})";

    private static string FormatTimeRemaining(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"mm\:ss");

    private void SetStartButtonState()
    {
        StartPauseButton.Content = "Start";
        StartPauseThumbButton.Description = "Start";
        StartPauseThumbButton.ImageSource = CreateGlyphIcon("\uE768");
    }

    private void SetPauseButtonState()
    {
        StartPauseButton.Content = "Pause";
        StartPauseThumbButton.Description = "Pause";
        StartPauseThumbButton.ImageSource = CreateGlyphIcon("\uE769");
    }

    private void UpdateTaskbarProgress()
    {
        if (TaskbarItemInfo == null) return;

        var total = _currentPomodoroDuration;
        var elapsed = total - _timeRemaining;

        if (_phase != TimerPhase.Pomodoro || total <= TimeSpan.Zero || elapsed <= TimeSpan.Zero)
        {
            TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
            TaskbarItemInfo.ProgressValue = 0;
            return;
        }

        TaskbarItemInfo.ProgressState = _isRunning
            ? TaskbarItemProgressState.Normal
            : TaskbarItemProgressState.Paused;
        TaskbarItemInfo.ProgressValue = Math.Clamp(elapsed / total, 0.0, 1.0);
    }

    private void UpdateTaskbarOverlay()
    {
        if (TaskbarItemInfo == null) return;

        UpdateTaskbarProgress();

        if (!_isRunning)
        {
            TaskbarItemInfo.Overlay = null;
            return;
        }

        var text = _timeRemaining.TotalMinutes >= 1
            ? Math.Ceiling(_timeRemaining.TotalMinutes).ToString(CultureInfo.InvariantCulture)
            : Math.Ceiling(_timeRemaining.TotalSeconds).ToString(CultureInfo.InvariantCulture);

        const int size = 20;
        var dpi = VisualTreeHelper.GetDpi(this);
        var drawingVisual = new DrawingVisual();
        using (var dc = drawingVisual.RenderOpen())
        {
            var overlayBrush = _phase == TimerPhase.Break ? Brushes.DodgerBlue : Brushes.OrangeRed;
            dc.DrawEllipse(overlayBrush, null, new Point(size / 2.0, size / 2.0), size / 2.0, size / 2.0);

            var formattedText = new FormattedText(
                text,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                text.Length >= 3 ? 9 : text.Length == 2 ? 11 : 14,
                Brushes.White,
                dpi.PixelsPerDip);

            formattedText.TextAlignment = TextAlignment.Center;
            dc.DrawText(formattedText, new Point(size / 2.0, (size - formattedText.Height) / 2.0));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawingVisual);
        bitmap.Freeze();

        TaskbarItemInfo.Overlay = bitmap;
    }

    private void StartPauseButton_Click(object sender, RoutedEventArgs e) => TogglePlayPause();

    private void ResetButton_Click(object sender, RoutedEventArgs e) => DoReset();

    private void SetCustomMinutes_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(CustomMinutesBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) &&
            IsValidPomodoroMinutes(minutes))
        {
            StopFlashTaskbar();
            SetPomodoroMinutes(minutes, false);
            CustomMinutesBox.Clear();
        }
    }

    private void InitializeDurationControls()
    {
        _isUpdatingDurationControls = true;
        foreach (var box in new[] { CurrentMinutesComboBox, SittingDefaultComboBox, StandingDefaultComboBox })
        {
            foreach (var minutes in TimerDurations.Steps)
            {
                var item = new ComboBoxItem { Content = TimerDurations.FormatStep(minutes), Tag = minutes };
                if (box == CurrentMinutesComboBox)
                    item.PreviewMouseLeftButtonUp += CurrentMinutesItem_PreviewMouseLeftButtonUp;
                box.Items.Add(item);
            }
        }

        SelectStep(SittingDefaultComboBox, _settings.SittingMinutes);
        SelectStep(StandingDefaultComboBox, _settings.StandingMinutes);
        _isUpdatingDurationControls = false;
    }

    // Shows the current length in the Timer dropdown, or nothing when it is not a 5-minute step.
    private void ShowCurrentMinutes(int? minutes)
    {
        _isUpdatingDurationControls = true;
        SelectStep(CurrentMinutesComboBox, minutes);
        _isUpdatingDurationControls = false;
    }

    private static void SelectStep(ComboBox box, int? minutes) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag is int value && value == minutes);

    // Picking a length in the Timer dropdown starts a pomodoro of that length straight away.
    private void CurrentMinutesComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingDurationControls || CurrentMinutesComboBox.SelectedItem is not ComboBoxItem { Tag: int minutes })
            return;

        StartPickedMinutes(_timerDropdownPicker.SelectionChanged(minutes, CurrentMinutesComboBox.IsDropDownOpen));
    }

    private void CurrentMinutesItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ComboBoxItem { Tag: int minutes })
            _timerDropdownPicker.ItemClicked(minutes);
    }

    private void CurrentMinutesComboBox_DropDownClosed(object? sender, EventArgs e) =>
        StartPickedMinutes(_timerDropdownPicker.DropDownClosed());

    private void StartPickedMinutes(int? minutes)
    {
        if (minutes is not { } value)
            return;

        StopFlashTaskbar();
        SetPomodoroMinutes(value, true);
    }

    private void DeskDefaultComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isUpdatingDurationControls || sender is not ComboBox { SelectedItem: ComboBoxItem { Tag: int minutes } } box)
            return;

        var isSitting = box == SittingDefaultComboBox;
        if (isSitting)
            _settings.SittingMinutes = minutes;
        else
            _settings.StandingMinutes = minutes;
        TrySaveSettings();

        // A ready pomodoro for this desk mode picks up its new default straight away.
        if (isSitting == (_currentDeskMode == DeskMode.Sitting) && IsCurrentPomodoroUntouched())
            SetPomodoroMinutes(minutes, false);
    }

    private void FrequentMinutesButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int minutes })
        {
            StopFlashTaskbar();
            SetPomodoroMinutes(minutes, true);
        }
    }

    private void DeskModeRadioButton_Checked(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingDeskModeControls)
            return;

        if (sender == SittingModeRadioButton)
            SetDeskMode(DeskMode.Sitting);
        else if (sender == StandingModeRadioButton)
            SetDeskMode(DeskMode.Standing);
    }

    private void SetDeskMode(DeskMode deskMode)
    {
        if (_currentDeskMode == deskMode)
            return;

        var wasUntouched = IsCurrentPomodoroUntouched();
        _currentDeskMode = deskMode;
        _settings.NextDeskMode = deskMode;
        ResetPomodoroReminderState();
        UpdateDeskModeControls();
        if (wasUntouched)
            SetPomodoroMinutes(GetDeskDefaultMinutes(), false);
        else
            UpdateDisplay();
        TrySaveSettings();

        if (_phase == TimerPhase.Pomodoro && _isRunning)
        {
            _hasStartedCurrentPomodoro = true;
            MaybeShowSittingStartReminder();
        }
    }

    private void AdvanceDeskModeAfterPomodoro()
    {
        _settings.LastCompletedDeskMode = _currentDeskMode;
        _currentDeskMode = GetNextDeskMode(_currentDeskMode);
        _settings.NextDeskMode = _currentDeskMode;
        UpdateDeskModeControls();
        TrySaveSettings();
    }

    private static DeskMode GetNextDeskMode(DeskMode deskMode) =>
        deskMode == DeskMode.Sitting ? DeskMode.Standing : DeskMode.Sitting;

    private void UpdateDeskModeControls()
    {
        _isUpdatingDeskModeControls = true;
        SittingModeRadioButton.IsChecked = _currentDeskMode == DeskMode.Sitting;
        StandingModeRadioButton.IsChecked = _currentDeskMode == DeskMode.Standing;
        _isUpdatingDeskModeControls = false;
        ApplyWindowAndTaskbarIcon();
    }

    private void ApplyWindowAndTaskbarIcon()
    {
        Icon = _currentDeskMode == DeskMode.Sitting ? _sittingIcon : _defaultIcon;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        var smallIcon = _currentDeskMode == DeskMode.Sitting ? _sittingSmallIconHandle : _defaultSmallIconHandle;
        var largeIcon = _currentDeskMode == DeskMode.Sitting ? _sittingLargeIconHandle : _defaultLargeIconHandle;

        if (smallIcon != IntPtr.Zero)
        {
            SendMessage(hwnd, WM_SETICON, ICON_SMALL, smallIcon);
            SendMessage(hwnd, WM_SETICON, ICON_SMALL2, smallIcon);
            SetClassLongPtr(hwnd, GCLP_HICONSM, smallIcon);
        }

        if (largeIcon != IntPtr.Zero)
        {
            SendMessage(hwnd, WM_SETICON, ICON_BIG, largeIcon);
            SetClassLongPtr(hwnd, GCLP_HICON, largeIcon);
        }

        RefreshTaskbarOverlay();
    }

    private void RefreshTaskbarOverlay()
    {
        if (TaskbarItemInfo == null)
            return;

        TaskbarItemInfo.Overlay = null;
        UpdateTaskbarOverlay();
    }

    private void DestroyIconHandles()
    {
        DestroyIconHandle(_defaultSmallIconHandle);
        DestroyIconHandle(_defaultLargeIconHandle);
        DestroyIconHandle(_sittingSmallIconHandle);
        DestroyIconHandle(_sittingLargeIconHandle);
    }

    private static void DestroyIconHandle(IntPtr iconHandle)
    {
        if (iconHandle != IntPtr.Zero)
            DestroyIcon(iconHandle);
    }

    private void ResetPomodoroReminderState()
    {
        _hasStartedCurrentPomodoro = false;
        _sittingStartReminderShown = false;
        _sittingMidpointReminderShown = false;
    }

    private void MaybeShowSittingStartReminder()
    {
        if (!EllipticalReminders.ShouldShowStart(
                _settings.EllipticalRemindersEnabled,
                _phase == TimerPhase.Pomodoro,
                _currentDeskMode == DeskMode.Sitting,
                _sittingStartReminderShown))
        {
            return;
        }

        _sittingStartReminderShown = true;
        ShowEllipticalReminderToast(false);
    }

    private void MaybeShowSittingMidpointReminder()
    {
        if (!EllipticalReminders.ShouldShowMidpoint(
                _settings.EllipticalRemindersEnabled,
                _phase == TimerPhase.Pomodoro,
                _currentDeskMode == DeskMode.Sitting,
                _hasStartedCurrentPomodoro,
                _sittingMidpointReminderShown,
                _timeRemaining,
                _currentPomodoroDuration))
        {
            return;
        }

        _sittingMidpointReminderShown = true;
        ShowEllipticalReminderToast(true);
    }

    private void EllipticalRemindersCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.EllipticalRemindersEnabled = EllipticalRemindersCheckBox.IsChecked == true;
        TrySaveSettings();
    }

    private void ManageFrequentTimesButton_Click(object sender, RoutedEventArgs e)
    {
        FrequentTimesError.Text = string.Empty;
        var isOpening = FrequentTimesEditor.Visibility != Visibility.Visible;
        FrequentTimesEditor.Visibility = isOpening ? Visibility.Visible : Visibility.Collapsed;
        ManageFrequentTimesButton.Content = isOpening ? "-" : "+";
    }

    private void AddFrequentMinutes_Click(object sender, RoutedEventArgs e)
    {
        FrequentTimesError.Text = string.Empty;

        if (!int.TryParse(FrequentMinutesBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ||
            !IsValidPomodoroMinutes(minutes))
        {
            FrequentTimesError.Text = "Enter 1-999 minutes.";
            return;
        }

        if (_settings.FrequentPomodoroMinutes.Contains(minutes))
        {
            FrequentTimesError.Text = "That time is already listed.";
            return;
        }

        _settings.FrequentPomodoroMinutes.Add(minutes);
        if (!TrySaveFrequentTimes())
            return;

        FrequentMinutesBox.Clear();
        RenderFrequentTimes();
    }

    private void RemoveFrequentMinutes_Click(object sender, RoutedEventArgs e)
    {
        FrequentTimesError.Text = string.Empty;

        if (sender is not Button { Tag: int minutes })
            return;

        _settings.FrequentPomodoroMinutes.Remove(minutes);
        if (!TrySaveFrequentTimes())
            return;

        RenderFrequentTimes();
    }

    private void RenderFrequentTimes()
    {
        FrequentTimesPanel.Children.Clear();

        foreach (var minutes in _settings.FrequentPomodoroMinutes)
        {
            var button = new Button
            {
                Content = FormatMinutesLabel(minutes),
                Tag = minutes,
                MinWidth = 44,
                Height = 28,
                Margin = new Thickness(4, 5, 0, 5),
                Padding = new Thickness(8, 0, 8, 0),
                FontSize = 12,
                ToolTip = $"Start {FormatMinutesLabel(minutes)} pomodoro"
            };
            button.Click += FrequentMinutesButton_Click;
            FrequentTimesPanel.Children.Add(button);
        }

        RenderFrequentTimesList();
    }

    private void RenderFrequentTimesList()
    {
        FrequentTimesListPanel.Children.Clear();

        if (_settings.FrequentPomodoroMinutes.Count == 0)
        {
            FrequentTimesListPanel.Children.Add(new TextBlock
            {
                Text = "No frequent times",
                FontSize = 11,
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 2, 0, 0)
            });
            return;
        }

        foreach (var minutes in _settings.FrequentPomodoroMinutes)
        {
            var item = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(4, 2, 4, 2)
            };
            item.Children.Add(new TextBlock
            {
                Text = FormatMinutesLabel(minutes),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            });

            var removeButton = new Button
            {
                Content = "x",
                Tag = minutes,
                Width = 20,
                Height = 20,
                FontSize = 10,
                Foreground = Brushes.Gray,
                Padding = new Thickness(0),
                ToolTip = $"Remove {FormatMinutesLabel(minutes)}"
            };
            removeButton.Click += RemoveFrequentMinutes_Click;
            item.Children.Add(removeButton);

            FrequentTimesListPanel.Children.Add(item);
        }
    }

    private bool TrySaveFrequentTimes()
    {
        try
        {
            SaveSettings(_settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FrequentTimesError.Text = "Could not save setting.";
            return false;
        }
    }

    private static bool IsValidPomodoroMinutes(int minutes) => minutes is >= 1 and <= 999;

    private static string FormatMinutesLabel(int minutes)
    {
        if (minutes < 60)
            return $"{minutes}m";

        if (minutes % 60 == 0)
            return $"{minutes / 60}h";

        return $"{minutes / 60}h {minutes % 60}m";
    }

    private void SaveBreakSeconds_Click(object sender, RoutedEventArgs e)
    {
        BreakSecondsError.Text = string.Empty;

        if (!int.TryParse(BreakSecondsBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ||
            seconds <= 0)
        {
            BreakSecondsError.Text = "Enter positive seconds.";
            return;
        }

        _settings.BreakSeconds = seconds;
        BreakSecondsBox.Text = seconds.ToString(CultureInfo.InvariantCulture);

        try
        {
            SaveSettings(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BreakSecondsError.Text = "Could not save setting.";
            return;
        }

        if (_phase == TimerPhase.Break && !_isRunning)
            SetBreakReady();
    }

    private void DebugButton_Click(object sender, RoutedEventArgs e)
    {
        _currentPomodoroDuration = TimeSpan.FromSeconds(5);
        _timeRemaining = TimeSpan.FromSeconds(5);
        ResetPomodoroReminderState();
        ShowCurrentMinutes(null);
        UpdateDisplay();
        if (!_isRunning) TogglePlayPause();
    }

    #region Auto-Start

    private static bool IsAutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false);
        using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, false);
        return IsRunEntryEnabled(key, approvedKey, RegistryValueName)
            || IsRunEntryEnabled(key, approvedKey, LegacyRegistryValueName);
    }

    // Windows skips a Run entry at login when Startup Apps (Task Manager or Settings) marks it
    // disabled in StartupApproved\Run: an odd first byte means disabled; a missing value means enabled.
    private static bool IsRunEntryEnabled(RegistryKey? runKey, RegistryKey? approvedKey, string valueName)
    {
        if (runKey?.GetValue(valueName) == null) return false;
        return approvedKey?.GetValue(valueName) is not byte[] { Length: > 0 } state || (state[0] & 1) == 0;
    }

    private void AutoStartCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        var exePath = Environment.ProcessPath;
        if (exePath == null) return;

        using var key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, true);
        if (key == null) return;
        using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedKeyPath, true);

        if (AutoStartCheckBox.IsChecked == true)
        {
            key.SetValue(RegistryValueName, $"\"{exePath}\"");
            if (approvedKey != null && !IsRunEntryEnabled(key, approvedKey, RegistryValueName))
                approvedKey.SetValue(RegistryValueName, StartupApprovedEnabledState, RegistryValueKind.Binary);
        }
        else
        {
            key.DeleteValue(RegistryValueName, false);
            approvedKey?.DeleteValue(RegistryValueName, false);
        }
        key.DeleteValue(LegacyRegistryValueName, false);
        approvedKey?.DeleteValue(LegacyRegistryValueName, false);
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = e.Uri.AbsoluteUri,
            UseShellExecute = true
        });
        e.Handled = true;
    }

    #endregion

    #region Idle Nudge

    private NudgeOptions CreateNudgeOptions() => new(
        _settings.NudgeEnabled,
        TimeSpan.FromMinutes(_settings.NudgeGraceMinutes),
        TimeSpan.FromMinutes(_settings.NudgeRepeatMinutes),
        _settings.NudgeActiveFrom,
        _settings.NudgeActiveUntil,
        NudgeAwayAfter);

    private DateTime? GetActiveSnooze(DateTime now) =>
        _settings.NudgeSnoozedUntil?.LocalDateTime is { } until && until > now ? until : null;

    private void NudgeTimer_Tick(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        if (_settings.NudgeSnoozedUntil != null && GetActiveSnooze(now) == null)
        {
            _settings.NudgeSnoozedUntil = null;
            TrySaveSettings();
        }

        if (NudgePolicy.ShouldNudge(now, _isRunning, _idleSince, _lastNudgeAt, GetTimeSinceLastInput(), GetActiveSnooze(now), CreateNudgeOptions()))
        {
            _lastNudgeAt = now;
            ShowIdleNudgeToast();
        }

        UpdateNudgeControls();
    }

    private void OnTimerStartedForNudges()
    {
        _lastNudgeAt = null;
        if (_settings.NudgeSnoozedUntil != null)
        {
            _settings.NudgeSnoozedUntil = null;
            TrySaveSettings();
        }

        RemoveIdleNudgeToast();
        UpdateNudgeControls();
    }

    private void ShowIdleNudgeToast()
    {
        var text = NudgePolicy.GetToastText(_phase == TimerPhase.Break, _timeRemaining, _currentPomodoroDuration, _currentPomodoroMinutes);

        new ToastContentBuilder()
            .AddText(text.Title)
            .AddText(text.Body)
            .AddToastInput(new ToastSelectionBox(SnoozeInputId)
            {
                DefaultSelectionBoxItemId = "30",
                Items =
                {
                    new ToastSelectionBoxItem("15", "15 minutes"),
                    new ToastSelectionBoxItem("30", "30 minutes"),
                    new ToastSelectionBoxItem("60", "1 hour"),
                    new ToastSelectionBoxItem(SnoozeRestOfToday, "Rest of today")
                }
            })
            .AddButton(new ToastButton().SetContent(text.StartLabel).AddArgument(ToastActionKey, "start"))
            .AddButton(new ToastButton().SetContent("Snooze").AddArgument(ToastActionKey, "snooze"))
            .Show(toast =>
            {
                toast.Tag = NudgeToastTag;
                toast.Group = NudgeToastTag;
                toast.ExpirationTime = DateTimeOffset.Now.AddMinutes(_settings.NudgeRepeatMinutes);
            });

        // Flashes the taskbar button until the window comes to the foreground or the nudge is dealt with.
        FlashTaskbar();
    }

    private static void RemoveIdleNudgeToast()
    {
        try
        {
            ToastNotificationManagerCompat.History.Remove(NudgeToastTag, NudgeToastTag);
        }
        catch
        {
            // Clearing a stale nudge is best effort; it expires on its own.
        }
    }

    // Toast activations arrive on a background thread, including clicks on the other toasts' bodies.
    private void OnToastActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        var args = ToastArguments.Parse(e.Argument);
        args.TryGetValue(ToastActionKey, out var action);
        var snoozeChoice = e.UserInput.TryGetValue(SnoozeInputId, out var value) ? value as string : null;

        if (Dispatcher.HasShutdownStarted)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            switch (action)
            {
                case "start":
                    if (!_isRunning)
                        TogglePlayPause();
                    break;
                case "snooze":
                    SnoozeNudges(snoozeChoice);
                    break;
                default:
                    BringToFront();
                    break;
            }
        });
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private void SnoozeNudges(string? choice)
    {
        var now = DateTime.Now;
        var until = choice == SnoozeRestOfToday
            ? now.Date.AddDays(1)
            : now.AddMinutes(int.TryParse(choice, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes > 0
                ? minutes
                : ThumbSnoozeMinutes);

        _settings.NudgeSnoozedUntil = until;
        TrySaveSettings();
        RemoveIdleNudgeToast();
        StopFlashTaskbar();
        UpdateNudgeControls();
    }

    private void ResumeNudges()
    {
        _settings.NudgeSnoozedUntil = null;
        TrySaveSettings();
        RestartNudgeGrace();
        UpdateNudgeControls();
    }

    // A deliberate change to nudges should not fire one straight away.
    private void RestartNudgeGrace()
    {
        _lastNudgeAt = null;
        if (!_isRunning)
            _idleSince = DateTime.Now;
    }

    // Debug: shows the nudge now, ignoring grace, snooze, active hours and away time, without moving the schedule.
    private void TestNudgeButton_Click(object sender, RoutedEventArgs e) => ShowIdleNudgeToast();

    private void SnoozeNudgeButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = SnoozeNudgeButton.ContextMenu;
        menu.PlacementTarget = SnoozeNudgeButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void SnoozeNudgeMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string choice })
            SnoozeNudges(choice);
    }

    private void ResumeNudge_Click(object sender, RoutedEventArgs e) => ResumeNudges();

    private void SnoozeNudgeThumbButton_Click(object? sender, EventArgs e)
    {
        if (GetActiveSnooze(DateTime.Now) != null)
            ResumeNudges();
        else
            SnoozeNudges(ThumbSnoozeMinutes.ToString(CultureInfo.InvariantCulture));
    }

    private void NudgeEnabledCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingNudgeControls)
            return;

        _settings.NudgeEnabled = NudgeEnabledCheckBox.IsChecked == true;
        if (!_settings.NudgeEnabled)
        {
            RemoveIdleNudgeToast();
            StopFlashTaskbar();
        }
        RestartNudgeGrace();
        TrySaveSettings();
        UpdateNudgeControls();
    }

    private void SaveNudgeHours_Click(object sender, RoutedEventArgs e)
    {
        NudgeHoursError.Text = string.Empty;

        if (!TryParseClock(NudgeActiveFromBox.Text, out var from) ||
            !TryParseClock(NudgeActiveUntilBox.Text, out var until))
        {
            NudgeHoursError.Text = "Enter times like 05:00.";
            return;
        }

        _settings.NudgeActiveFrom = from;
        _settings.NudgeActiveUntil = until;
        if (!TrySaveSettings())
        {
            NudgeHoursError.Text = "Could not save setting.";
            return;
        }

        ShowNudgeHours();
        UpdateNudgeControls();
    }

    private void ShowNudgeHours()
    {
        NudgeActiveFromBox.Text = FormatClock(_settings.NudgeActiveFrom);
        NudgeActiveUntilBox.Text = FormatClock(_settings.NudgeActiveUntil);
    }

    private static bool TryParseClock(string text, out TimeOnly time) =>
        TimeOnly.TryParse(text.Trim(), CultureInfo.CurrentCulture, DateTimeStyles.None, out time) ||
        TimeOnly.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    private static string FormatClock(TimeOnly time) => time.ToString("t", CultureInfo.CurrentCulture);

    private void UpdateNudgeControls()
    {
        var now = DateTime.Now;
        var snoozedUntil = GetActiveSnooze(now);
        var enabled = _settings.NudgeEnabled;

        SnoozeNudgeButton.IsEnabled = enabled;
        ResumeNudgeButton.Visibility = enabled && snoozedUntil != null ? Visibility.Visible : Visibility.Collapsed;
        SnoozeNudgeThumbButton.IsEnabled = enabled;

        var showResume = snoozedUntil != null;
        if (_thumbShowsResume != showResume)
        {
            _thumbShowsResume = showResume;
            SnoozeNudgeThumbButton.Description = showResume
                ? "Resume idle nudges"
                : $"Snooze idle nudges for {ThumbSnoozeMinutes} minutes";
            SnoozeNudgeThumbButton.ImageSource = CreateGlyphIcon(showResume ? "" : "");
        }

        NudgeStatus.Text = GetNudgeStatusText(now, snoozedUntil);
    }

    private string GetNudgeStatusText(DateTime now, DateTime? snoozedUntil)
    {
        if (!_settings.NudgeEnabled)
            return "Nudges are off.";

        if (snoozedUntil is { } until)
        {
            if (until == now.Date.AddDays(1))
                return "Snoozed for the rest of today.";
            return until.Date == now.Date
                ? $"Snoozed until {until.ToString("t", CultureInfo.CurrentCulture)}."
                : $"Snoozed until {until.ToString("g", CultureInfo.CurrentCulture)}.";
        }

        if (!NudgePolicy.IsWithinActiveHours(TimeOnly.FromDateTime(now), _settings.NudgeActiveFrom, _settings.NudgeActiveUntil))
            return $"Outside active hours. Nudges resume at {FormatClock(_settings.NudgeActiveFrom)}.";

        if (_isRunning)
            return "Timer is running.";

        return $"Nudges after {_settings.NudgeGraceMinutes} min stopped, then every {_settings.NudgeRepeatMinutes} min.";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    private static TimeSpan GetTimeSinceLastInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info))
            return TimeSpan.Zero;

        // Both counters are milliseconds since boot and wrap together after ~49 days.
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
    }

    #endregion

    #region Settings

    private sealed class AppSettings
    {
        public int BreakSeconds { get; set; } = DefaultBreakSeconds;
        public List<int> FrequentPomodoroMinutes { get; set; } = [..DefaultFrequentPomodoroMinutes];
        public DeskMode? LastCompletedDeskMode { get; set; }
        public DeskMode NextDeskMode { get; set; } = DeskMode.Sitting;
        public int SittingMinutes { get; set; } = TimerDurations.DefaultSittingMinutes;
        public int StandingMinutes { get; set; } = TimerDurations.DefaultStandingMinutes;
        public bool NudgeEnabled { get; set; } = true;
        public bool EllipticalRemindersEnabled { get; set; } = true;
        public int NudgeGraceMinutes { get; set; } = DefaultNudgeGraceMinutes;
        public int NudgeRepeatMinutes { get; set; } = DefaultNudgeRepeatMinutes;
        public TimeOnly NudgeActiveFrom { get; set; } = DefaultNudgeActiveFrom;
        public TimeOnly NudgeActiveUntil { get; set; } = DefaultNudgeActiveUntil;
        public DateTimeOffset? NudgeSnoozedUntil { get; set; }
    }

    private enum TimerPhase
    {
        Pomodoro,
        Break
    }

    private enum DeskMode
    {
        Sitting,
        Standing
    }

    private static AppSettings LoadSettings()
    {
        try
        {
            var sourcePath = File.Exists(SettingsFilePath) ? SettingsFilePath : ToolbeltPaths.LegacySettingsFile;
            if (!File.Exists(sourcePath))
                return new AppSettings();

            var settings = JsonSerializer.Deserialize<AppSettings>(
                File.ReadAllText(sourcePath),
                SettingsJsonSerializerOptions);
            return NormalizeSettings(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    private static AppSettings NormalizeSettings(AppSettings? settings)
    {
        if (settings == null)
            return new AppSettings();

        if (settings.BreakSeconds <= 0)
            settings.BreakSeconds = DefaultBreakSeconds;

        var frequentPomodoroMinutes = settings.FrequentPomodoroMinutes ?? [..DefaultFrequentPomodoroMinutes];
        settings.FrequentPomodoroMinutes = frequentPomodoroMinutes
            .Where(IsValidPomodoroMinutes)
            .Distinct()
            .ToList();

        if (settings.LastCompletedDeskMode.HasValue &&
            !Enum.IsDefined(settings.LastCompletedDeskMode.Value))
        {
            settings.LastCompletedDeskMode = null;
        }

        if (!Enum.IsDefined(settings.NextDeskMode))
            settings.NextDeskMode = DeskMode.Sitting;

        settings.SittingMinutes = TimerDurations.NormalizeStep(settings.SittingMinutes, TimerDurations.DefaultSittingMinutes);
        settings.StandingMinutes = TimerDurations.NormalizeStep(settings.StandingMinutes, TimerDurations.DefaultStandingMinutes);

        if (settings.NudgeGraceMinutes is < 1 or > 1440)
            settings.NudgeGraceMinutes = DefaultNudgeGraceMinutes;

        if (settings.NudgeRepeatMinutes is < 1 or > 1440)
            settings.NudgeRepeatMinutes = DefaultNudgeRepeatMinutes;

        return settings;
    }

    private bool TrySaveSettings()
    {
        try
        {
            SaveSettings(_settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(settings, SettingsJsonSerializerOptions));
    }

    #endregion

    #region Taskbar Flash

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    private const uint FLASHW_STOP = 0;
    private const uint FLASHW_ALL = 3;
    private const uint FLASHW_TIMERNOFG = 12;
    private const int WM_SETICON = 0x0080;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const int ICON_SMALL2 = 2;
    private const int SM_CXICON = 11;
    private const int SM_CXSMICON = 49;
    private const int GCLP_HICON = -14;
    private const int GCLP_HICONSM = -34;

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr CreateIconIndirect(ref ICONINFO piconinfo);

    [DllImport("user32.dll", EntryPoint = "SetClassLongPtrW")]
    private static extern IntPtr SetClassLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, byte[] lpBits);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    private void FlashTaskbar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = hwnd,
            dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,
            uCount = uint.MaxValue,
            dwTimeout = 0
        };
        FlashWindowEx(ref info);
    }

    private void StopFlashTaskbar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        var info = new FLASHWINFO
        {
            cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
            hwnd = hwnd,
            dwFlags = FLASHW_STOP,
            uCount = 0,
            dwTimeout = 0
        };
        FlashWindowEx(ref info);
    }

    #endregion
}
