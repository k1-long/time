using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TimeFlow.Core;
using TimeFlow.Infrastructure.Persistence;

namespace TimeFlow.App;

public sealed partial class ProbeWindow
{
    private readonly TimeReminderSchedule reminderSchedule = new();
    private ReminderPreferences reminderPreferences = new();
    private ReminderPreferencesStore reminderStore = null!;
    private Window? reminderWindow, reminderSettings;
    private bool reminderReady, reminderBusy;
    private long? reminderRetryAt;
    private Task reminderSave = Task.CompletedTask;
    private volatile bool reminderLocked, reminderSuspended;
    private readonly SoundPlayer hourlySound = CreateChime(2), halfHourlySound = CreateChime(1);

    private async Task InitializeReminders()
    {
        reminderRetryAt = null;
        var previous = reminderPreferences;
        try
        {
            var loaded = await Task.Run(reminderStore.Read);
            // 读取期间可能已有新设置，避免用先前的读取结果覆盖。
            if (ReferenceEquals(reminderPreferences, previous)) reminderPreferences = loaded;
            reminderReady = true;
        }
        catch
        {
            reminderRetryAt = Environment.TickCount64 + 5000;
        }
    }

    private bool CanNotify => !closing && !reminderLocked && !reminderSuspended &&
        !session.Snapshot.Locked && !session.Snapshot.Suspended;

    private void CheckReminder()
    {
        if (!reminderReady)
        {
            if (!closing && reminderRetryAt is { } retryAt && Environment.TickCount64 >= retryAt)
                _ = InitializeReminders();
            return;
        }
        var slot = reminderSchedule.Observe(DateTimeOffset.Now, CanNotify,
            reminderPreferences.Hourly, reminderPreferences.HalfHourly);
        if (slot is { } time) ShowReminder(time, false);
    }

    private async void ShowReminder(DateTime time, bool preview)
    {
        if (reminderBusy || !CanNotify) return;
        reminderBusy = true;
        try
        {
            var preferences = reminderPreferences;
            var tasks = Array.Empty<TodoItem>();
            int count = 0;
            if (preferences.ShowTasks)
            {
                try
                {
                    var items = await Task.Run(() => todoStore.Read().Where(x => !x.Completed).ToArray());
                    count = items.Length;
                    tasks = items.Take(3).ToArray();
                }
                catch { count = -1; }
            }
            if (!CanNotify) return;
            reminderWindow?.Close();
            var window = new Window
            {
                Title = "TimeFlow 时间提醒", Width = 285, SizeToContent = SizeToContent.Height,
                AllowsTransparency = true, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false,
                Topmost = true, FontFamily = FontFamily
            };
            reminderWindow = window;
            var body = new StackPanel();
            var header = new DockPanel();
            var close = ActionButton("×", "关闭提醒", window.Close);
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(Label("TIMEFLOW", Token("Size11"), true));
            body.Children.Add(header);
            var heading = Label($"{time:HH:mm} · {(preview ? "提醒预览" : time.Minute == 0 ? "整点提醒" : "半点提醒")}", Token("AppSize"));
            heading.Foreground = Paint("AccentBrush");
            body.Children.Add(heading);
            body.Children.Add(Label("时间慢慢走，记得休息。", Token("Size12"), true));
            if (preferences.ShowTasks)
            {
                var summary = Label(count < 0 ? "暂时无法读取待办" : count == 0 ? "没有未完成的待办" : $"还有 {count} 项待办", Token("SectionSize"));
                summary.Margin = new Thickness(0, 10, 0, 2);
                body.Children.Add(summary);
                foreach (var task in tasks)
                {
                    var row = Label("○  " + task.Title, Token("Size12"));
                    row.ToolTip = task.Title;
                    body.Children.Add(row);
                }
                if (count != 0) body.Children.Add(ActionButton("查看全部 →", "打开待办", () =>
                {
                    window.Close();
                    if (!IsVisible) Show();
                    SetExpanded(true);
                    SelectLower(true);
                    Activate();
                }));
            }
            window.Content = new Border { Background = Paint("BackgroundBrush"), BorderBrush = Paint("SecondaryBrush"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Padding = new Thickness(14), Child = body };
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            timeout.Tick += (_, _) => window.Close();
            window.MouseEnter += (_, _) => timeout.Stop();
            window.MouseLeave += (_, _) => timeout.Start();
            window.Closed += (_, _) => { timeout.Stop(); if (reminderWindow == window) reminderWindow = null; };
            window.SourceInitialized += (_, _) =>
            {
                var handle = new WindowInteropHelper(window).Handle;
                SetReminderStyle(handle, -20, GetWindowLong(handle, -20) | 0x08000000);
                PositionReminder(window, body, preferences.AtScreenCorner);
            };
            window.Show();
            PositionReminder(window, body, preferences.AtScreenCorner);
            if (!window.IsMouseOver) timeout.Start();
            if (preferences.Sound) TryPlayReminderSound(time.Minute == 0);
        }
        finally { reminderBusy = false; }
    }

    private void PositionReminder(Window window, FrameworkElement body, bool preferCorner)
    {
        var anchor = reveal.Rect;
        bool mainVisible = IsVisible;
        var bottom = mainVisible ? PointToScreen(new Point(0, anchor.Bottom)) : new Point();
        var screen = mainVisible
            ? System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)bottom.X, (int)bottom.Y - 1))
            : System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var area = screen.WorkingArea;
        var handle = new WindowInteropHelper(window).Handle;
        bool crossesScreen = System.Windows.Forms.Screen.FromHandle(handle).DeviceName != screen.DeviceName;
        Place();

        // 跨屏移动会改变提醒窗的 DPI，等 WPF 完成新布局再按实际尺寸夹紧。
        if (crossesScreen)
            _ = window.Dispatcher.InvokeAsync(() =>
            {
                if (window.IsVisible) Place();
            }, DispatcherPriority.ContextIdle);

        void Place()
        {
            var dpi = VisualTreeHelper.GetDpi(window);
            body.Measure(new Size(255, double.PositiveInfinity));
            int width = (int)Math.Ceiling(window.Width * dpi.DpiScaleX);
            int height = (int)Math.Ceiling((window.ActualHeight > 0 ? window.ActualHeight : body.DesiredSize.Height + 30) * dpi.DpiScaleY);
            int y = (int)bottom.Y + 8;
            bool corner = !mainVisible || (expanded && preferCorner) || y + height > area.Bottom;
            int x = corner ? area.Right - width - 12 : (int)bottom.X;
            if (corner) y = area.Bottom - height - 12;
            x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
            y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height));
            MoveReminder(handle, 0, x, y, 0, 0, 0x15);
        }
    }

    private void OpenReminderSettings()
    {
        if (reminderSettings is { } existing) { existing.Activate(); return; }
        var window = ToolWindow("TimeFlow · 时间提醒", 340);
        reminderSettings = window;
        window.Closed += (_, _) => reminderSettings = null;
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(Label("时间提醒", Token("AppSize")));
        var message = Label("", Token("Size12"), true);
        void Change(ReminderPreferences next)
        {
            reminderPreferences = next;
            reminderSave = PersistReminder(next);
        }
        async Task PersistReminder(ReminderPreferences next)
        {
            try
            {
                await reminderSave;
                await session.Ready;
                await Task.Run(() => reminderStore.Save(next));
                reminderReady = true;
                message.Text = "";
            }
            catch { message.Text = "设置未能保存，请重试。"; }
        }
        void Toggle(string title, bool value, Action<bool> apply)
        {
            var check = new CheckBox { Content = title, IsChecked = value, Foreground = Ink,
                Style = (Style)FindResource("PreferenceToggle"), Margin = new Thickness(0, 6, 0, 0) };
            check.Click += (_, _) => apply(check.IsChecked == true);
            panel.Children.Add(check);
        }
        var p = reminderPreferences;
        Toggle("整点提醒", p.Hourly, value => Change(reminderPreferences with { Hourly = value }));
        Toggle("半点提醒", p.HalfHourly, value => Change(reminderPreferences with { HalfHourly = value }));
        Toggle("播放提示音", p.Sound, value => Change(reminderPreferences with { Sound = value }));
        var audition = new StackPanel { Orientation = Orientation.Horizontal };
        var auditionStatus = Label("", Token("Size12"), true);
        auditionStatus.Visibility = Visibility.Collapsed;
        void Audition(bool hourly)
        {
            bool played = TryPlayReminderSound(hourly);
            auditionStatus.Text = played ? "" : "提示音未能播放。";
            auditionStatus.Visibility = played ? Visibility.Collapsed : Visibility.Visible;
        }

        audition.Children.Add(ActionButton("试听整点", "试听整点提示音", () => Audition(true)));
        audition.Children.Add(ActionButton("试听半点", "试听半点提示音", () => Audition(false)));
        panel.Children.Add(audition);
        panel.Children.Add(auditionStatus);
        Toggle("显示未完成待办", p.ShowTasks, value => Change(reminderPreferences with { ShowTasks = value }));
        Toggle("大胶囊展开时提醒放在屏幕右下角", p.AtScreenCorner, value => Change(reminderPreferences with { AtScreenCorner = value }));
        panel.Children.Add(ActionButton("立即预览", "预览提醒浮窗与音效", () => ShowReminder(DateTime.Now, true)));
        panel.Children.Add(message);
        window.Content = panel;
        window.Show();
    }

    private bool TryPlayReminderSound(bool hourly)
    {
        var sound = hourly ? hourlySound : halfHourlySound;
        try
        {
            sound.Play();
            return true;
        }
        catch (InvalidOperationException) { return false; }
        catch (TimeoutException) { return false; }
    }

    private static SoundPlayer CreateChime(int notes)
    {
        const int rate = 22050, samplesPerNote = 4000;
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
        int samples = notes * samplesPerNote;
        writer.Write("RIFF"u8); writer.Write(36 + samples * 2); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate);
        writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(samples * 2);
        for (int i = 0; i < samples; i++)
        {
            int index = i % samplesPerNote;
            double t = (double)index / rate;
            double envelope = Math.Min(1, index / 120.0) * Math.Pow(1 - (double)index / samplesPerNote, 2);
            writer.Write((short)(4200 * envelope * Math.Sin(2 * Math.PI * (i < samplesPerNote ? 660 : 880) * t)));
        }
        stream.Position = 0;
        return new SoundPlayer(stream);
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetReminderStyle(nint window, int index, int value);
    [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
    private static extern bool MoveReminder(nint window, nint after, int x, int y, int width, int height, uint flags);
}
