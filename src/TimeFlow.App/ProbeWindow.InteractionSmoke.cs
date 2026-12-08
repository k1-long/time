using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TimeFlow.App;

public sealed partial class ProbeWindow
{
    // 仅 --ui-smoke：实际移动系统鼠标并点击真实按钮，不用直接调用展开方法冒充悬停验证。
    private async Task<IReadOnlyList<string>> CheckPanelInteraction(string output, TimeFlow.Infrastructure.Persistence.TrackingStore store)
    {
        var checks = new List<string>();
        void Check(bool condition, string name)
        {
            if (!condition)
            {
                GetCursorPos(out var cursor);
                throw new InvalidOperationException($"Panel check failed: {name}; expanded={expanded}, height={reveal.Rect.Height}, hover={surface.IsMouseOver}, cursor={cursor.X},{cursor.Y}, leave={leaveTimer.IsEnabled}");
            }
            checks.Add(name);
        }
        if (Environment.GetEnvironmentVariable("TIMEFLOW_REMINDER_CHECK") == "1")
        {
            var options = new TimeFlow.Infrastructure.Persistence.ReminderPreferences(Sound: false, AtScreenCorner: true);
            await Task.Run(() => reminderStore.Save(options));
            var availableStore = reminderStore;
            // SQLite 无法把目录当作数据库，模拟启动时偏好存储暂不可读。
            reminderStore = new TimeFlow.Infrastructure.Persistence.ReminderPreferencesStore(output);
            await InitializeReminders();
            Check(!reminderReady && reminderRetryAt.HasValue, "unreadable reminder settings schedule a retry");
            reminderStore = availableStore;
            reminderRetryAt = Environment.TickCount64;
            CheckReminder();
            for (int i = 0; !reminderReady && i < 100; i++) await Task.Delay(20);
            Check(reminderReady && reminderPreferences == options, "reminder preferences recover from a transient read failure");
            await Task.Run(() =>
            {
                todoStore.Save("open", "待办示例", false);
                todoStore.Save("done", "已完成示例", true);
            });
            ShowReminder(DateTime.Today.AddHours(15).AddMinutes(30), false);
            for (int i = 0; reminderBusy && i < 100; i++) await Task.Delay(20);
            var popup = reminderWindow ?? throw new InvalidOperationException("No reminder window");
            var border = (System.Windows.Controls.Border)popup.Content;
            var body = (System.Windows.Controls.StackPanel)border.Child;
            var labels = body.Children.OfType<System.Windows.Controls.TextBlock>().Select(x => x.Text).ToArray();
            Check(labels.Contains("15:30 · 半点提醒") && labels.Contains("○  待办示例") &&
                !labels.Any(x => x.Contains("已完成示例")), "reminder shows half-hour and only unfinished tasks");
            Check(!popup.ShowActivated && (GetWindowLong(new WindowInteropHelper(popup).Handle, -20) & 0x08000000) != 0,
                "reminder uses native no-activate style");
            popup.Close();

            OpenReminderSettings();
            var audioSettings = reminderSettings ?? throw new InvalidOperationException("No reminder settings window.");
            var reminderPanel = (System.Windows.Controls.StackPanel)audioSettings.Content;
            var auditions = reminderPanel.Children.OfType<System.Windows.Controls.StackPanel>().Single();
            void VerifyAudition(string caption, System.Media.SoundPlayer expected)
            {
                var button = auditions.Children.OfType<System.Windows.Controls.Button>().Single(x => Equals(x.Content, caption));
                var wave = expected.Stream;
                // 注入非法 WAV，检查指定按钮的路由和错误反馈，不让测试播放声音。
                using var invalidWave = new MemoryStream(new byte[44]);
                expected.Stream = invalidWave;
                try
                {
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    var status = reminderPanel.Children.OfType<System.Windows.Controls.TextBlock>().Single(x => x.Text == "提示音未能播放。");
                    Check(status.IsVisible && reminderWindow is null && reminderPreferences == options,
                        caption + " routes to its sound without showing a popup or changing settings");
                    status.Text = "";
                }
                finally { expected.Stream = wave; }
            }

            VerifyAudition("试听整点", hourlySound);
            VerifyAudition("试听半点", halfHourlySound);
            audioSettings.Close();
            var localStart = new DateTimeOffset(DateTime.Today).AddMinutes(10);
            await Task.Run(() =>
            {
                var slices = new[]
                {
                    new TimeFlow.Core.Tracking.UsageSlice("process:shellhost", "ShellHost", "", localStart, 1000, TimeFlow.Core.Tracking.UsageState.Active),
                    new TimeFlow.Core.Tracking.UsageSlice(@"path:C:\fixture\ShellHost.exe", "ShellHost", "", localStart.AddSeconds(1), 2000, TimeFlow.Core.Tracking.UsageState.Active),
                    new TimeFlow.Core.Tracking.UsageSlice("process:shellexperiencehost", "ShellExperienceHost", "", localStart.AddSeconds(3), 3000, TimeFlow.Core.Tracking.UsageState.Active)
                };
                store.Append(Guid.NewGuid(), 1, new(slices, Array.Empty<TimeFlow.Core.Tracking.TrackingGap>(), null, 0, false), saveTitles: false);
            });
            await session.FlushAsync();
            OpenRanking();
            var ranking = rankingWindow ?? throw new InvalidOperationException("No ranking window");
            var content = (System.Windows.Controls.StackPanel)ranking.Content;
            var basis = (System.Windows.Controls.TextBlock)content.Children[2];
            for (int i = 0; basis.Text == "正在读取记录…" && i < 100; i++) await Task.Delay(20);
            Check(basis.Text.Contains("当日总使用"), "ranking loads saved active durations");
            var rankingRows = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)content.Children[3]).Content;
            var duplicateRows = rankingRows.Children.OfType<System.Windows.Controls.DockPanel>()
                .Where(row => ((System.Windows.Controls.TextBlock)row.Children[1]).Text.Contains("Windows 系统界面")).ToArray();
            var duplicateLabels = duplicateRows.Select(row => (System.Windows.Controls.TextBlock)row.Children[1]).ToArray();
            Check(duplicateLabels.Length == 3 && duplicateLabels.Select(x => x.ToolTip).Distinct().Count() == 3 &&
                duplicateLabels.All(x => !x.Text.Contains(@"C:\fixture") && x.ToolTip is string tip && !tip.Contains(@"C:\fixture")),
                "ranking distinguishes same-name applications without exposing installed paths");
            Check(duplicateRows.Select(row => ((System.Windows.Controls.TextBlock)row.Children[0]).Text.Split(' ')[0])
                .SequenceEqual(new[] { "3秒", "2秒", "1秒" }), "same-name ranking items keep separate durations");
            var controls = (System.Windows.Controls.DockPanel)content.Children[1];
            ((System.Windows.Controls.ComboBox)controls.Children[0]).SelectedIndex = 2;
            for (int i = 0; basis.Text == "正在读取记录…" && i < 100; i++) await Task.Delay(20);
            Check(basis.Text.Contains("当日总前台"), "ranking switches to foreground denominator");
            ranking.Close();

            async Task RefreshStatisticsDay()
            {
                nextDayRead = default;
                RefreshDay();
                for (int i = 0; readingDay && i < 100; i++) await Task.Delay(20);
                if (readingDay) throw new TimeoutException("Statistics day read did not complete.");
            }

            SetExpanded(true);
            await RefreshStatisticsDay();
            ShowStatistics();
            string ActiveStatistics() => ((System.Windows.Controls.TextBlock)statisticsPanel.Children[1]).Text;
            var initialActive = ActiveStatistics();
            await session.SampleNowAsync();
            await Task.Delay(1200);
            await session.SampleNowAsync();
            await session.FlushAsync();
            await RefreshStatisticsDay();
            Check(ActiveStatistics() != initialActive && ActiveStatistics() == "活跃  " + ShortTime(day!.ActiveMs),
                "open statistics reflects newly saved usage");
            displayedDay = DateOnly.FromDateTime(DateTime.Now).AddDays(-1);
            await RefreshStatisticsDay();
            Check(((System.Windows.Controls.TextBlock)statisticsPanel.Children[0]).Text == displayedDay.ToString("MM月dd日统计") &&
                ActiveStatistics() == "活跃  0秒", "open statistics reflects the selected historical date");
            return checks;
        }
        if (Environment.GetEnvironmentVariable("TIMEFLOW_THEME_CHECK") == "1")
        {
            SetExpanded(true); reveal.BeginAnimation(System.Windows.Media.RectangleGeometry.RectProperty,null); reveal.Rect=new Rect(0,0,PanelWidth,PanelHeight);
            sheet.BeginAnimation(OpacityProperty,null); sheet.Opacity=1;
            await Task.Run(()=> { todoStore.Save("theme1","检查新面板",false); todoStore.Save("theme2","已完成的示例",true); });
            SelectLower(true); await todoOperation;
            nextDayRead=default; RefreshDay(); while(readingDay) await Task.Delay(20);
            foreach(bool light in new[] { false,true })
            {
                if(lightTheme!=light) themeButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Check(lightTheme==light && !((SolidColorBrush)Paint("TextBrush")).IsFrozen,"theme changes shared mutable colors");
                UpdateLayout(); Check(todoPanel.TranslatePoint(new Point(0,todoPanel.ActualHeight),surface).Y<PanelHeight,"theme panel contents fit visible bounds");
                Check(timeline.IsVisible && todoPanel.IsVisible,"timeline and tasks are simultaneously visible");
                CapturePanel(output,light?"theme-light.png":"theme-dark.png",PanelHeight);
                OpenFunctionMenu(); await Task.Delay(100); functionMenu.UpdateLayout();
                Check(functionMenu.IsOpen && functionMenu.Items.Count==8,"themed menu preserves all entries");
                var bitmap=new RenderTargetBitmap((int)functionMenu.ActualWidth,(int)functionMenu.ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render(functionMenu); var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using(var file=File.Create(Path.Combine(output,light?"menu-light.png":"menu-dark.png"))) encoder.Save(file);
                functionMenu.IsOpen=false;
            }
            OpenFunctionMenu();
            var preferencesEntry = functionMenu.Items.OfType<System.Windows.Controls.MenuItem>()
                .Single(x => Equals(x.Header, "偏好设置"));
            preferencesEntry.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
            functionMenu.IsOpen = false;
            leaveTimer.Stop();
            var backupButton = settingsPanel.Children.OfType<System.Windows.Controls.Button>()
                .Single(x => Equals(x.Content, "备份本地数据"));
            UpdateLayout();
            Check(backupButton.IsVisible && backupButton.TranslatePoint(new Point(0, backupButton.ActualHeight), surface).Y < PanelHeight,
                "manual backup remains visible within preferences");
            ShowStatistics(); Check(statisticsPanel.IsVisible && statisticsPanel.Children.Count==6,"statistics remains available through menu");
            statisticsPanel.Visibility=Visibility.Collapsed; SelectLower(true); await todoOperation;
            return checks;
        }
        if (Environment.GetEnvironmentVariable("TIMEFLOW_TODO_CHECK") == "1")
        {
            SetExpanded(true); leaveTimer.Stop();
            reveal.BeginAnimation(System.Windows.Media.RectangleGeometry.RectProperty, null); reveal.Rect = new Rect(0,0,PanelWidth,PanelHeight);
            sheet.BeginAnimation(OpacityProperty, null); sheet.Opacity = 1;
            SelectLower(true); await todoOperation;
            EditTodo(null); todoEditor.Text = "完成 TimeFlow 任务面板"; CommitTodo(); await todoOperation;
            Check(todoRows.Children.Count == 1 && todoEditor.Visibility == Visibility.Visible && todoEditor.Text.Length == 0 && todoPlaceholder.Visibility == Visibility.Visible, "todo add clears input and keeps placeholder ready for next task");
            todoEditor.Text = "连续添加第二条"; CommitTodo(); CommitTodo(); await todoOperation;
            Check((await Task.Run(todoStore.Read)).Count == 2, "consecutive add works and repeated enter during save does not duplicate");
            var first = (await Task.Run(todoStore.Read))[0];
            EditTodo(first); todoEditor.Text = "检查任务面板"; CommitTodo(); await todoOperation;
            Check((await Task.Run(todoStore.Read)).Count == 2 && (await Task.Run(todoStore.Read))[0].Title == "检查任务面板", "todo editor rename preserves item count");
            EditTodo((await Task.Run(todoStore.Read)).Single(x => x.Id == first.Id));
            todoEditor.Text = new string('长', 200);
            var row = (System.Windows.Controls.DockPanel)todoRows.Children[0];
            var checkbox = (System.Windows.Controls.CheckBox)row.Children[0];
            checkbox.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await todoOperation;
            Check((await Task.Run(todoStore.Read)).Single(x => x.Id == first.Id).Completed, "todo completion control persists state");
            CommitTodo();
            await todoOperation;
            var renamed = (await Task.Run(todoStore.Read)).Single(x => x.Id == first.Id);
            Check(renamed.Completed && renamed.Title == new string('长', 200), "saving a long title preserves completion changed during editing");
            Check(!completedExpanded && todoRows.Children.OfType<System.Windows.Controls.Button>().Count() == 1 && todoRows.Children.Count == 2, "completed items default to folded group");
            var fold = todoRows.Children.OfType<System.Windows.Controls.Button>().Single();
            fold.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(completedExpanded && todoRows.Children.Count == 3, "completed group can be expanded");
            var completedRow = (System.Windows.Controls.DockPanel)todoRows.Children[2];
            ((System.Windows.Controls.CheckBox)completedRow.Children[0]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await todoOperation;
            Check((await Task.Run(todoStore.Read)).All(x => !x.Completed), "completed group allows restoring task");
            completedExpanded = false;
            await Task.Run(() => { todoStore.Save("sample2", "整理明日计划", false); todoStore.Save("sample3", "阅读设计资料", false); });
            RunTodo(() => {}); await todoOperation;
            EditTodo(null); todoEditor.Text = "未提交草稿";
            UpdateLayout();
            Check(todoPanel.TranslatePoint(new Point(0,todoPanel.ActualHeight), surface).Y < PanelHeight, "todo editor list and summary fit panel bounds");
            CapturePanel(output, "todos.png", PanelHeight);
            CancelTodoEdit(); SelectLower(false);
            Check(todoPanel.Visibility == Visibility.Visible && timeline.IsVisible, "timeline and tasks stay visible together");

            const int additional = 496;
            await Task.Run(() =>
            {
                for (int i = 0; i < additional; i++)
                    todoStore.Save($"bulk-{i}", $"合成任务 {i}", completed: i >= 400);
            });
            RunTodo(() => {});
            await todoOperation;
            var names = todoRows.Children.OfType<System.Windows.Controls.DockPanel>()
                .SelectMany(x => x.Children.OfType<System.Windows.Controls.TextBlock>());
            Check(names.Any(x => x.Text.Length == 200 && x.ToolTip is string tip && tip == x.Text),
                "long todo title stays available in the row tooltip");
            Check(todoSummary.Text.StartsWith("待办 404 项") && todoRows.Children.Count == 405,
                "500 todos retain correct count and completed group stays folded");
            var scroll = todoPanel.Children.OfType<System.Windows.Controls.ScrollViewer>().Single();
            scroll.ScrollToBottom();
            UpdateLayout();
            Check(scroll.VerticalOffset > 0 && todoPanel.TranslatePoint(new Point(0, todoPanel.ActualHeight), surface).Y < PanelHeight,
                "large todo list scrolls without expanding the capsule");
            return checks;
        }
        if (Environment.GetEnvironmentVariable("TIMEFLOW_VISUAL_CHECK") == "1")
        {
            SetExpanded(true);
            reveal.BeginAnimation(System.Windows.Media.RectangleGeometry.RectProperty, null);
            reveal.Rect = new Rect(0,0,PanelWidth,PanelHeight);
            sheet.BeginAnimation(OpacityProperty, null); sheet.Opacity = 1;
            settingsPanel.Visibility = Visibility.Visible; overview.Visibility = Visibility.Collapsed;
            UpdateLayout(); CapturePanel(output, "preferences.png", PanelHeight);
            return new[] { "preferences layout rendered (no mouse automation)" };
        }
        GetCursorPos(out var original);
        var handle = new WindowInteropHelper(this).Handle;
        void Move(double x, double y)
        {
            var screen = PointToScreen(new Point(x, y));
            SetCursorPos((int)screen.X, (int)screen.Y);
        }
        try
        {
            // 置于主屏工作区内；只移动本次合成窗口，不操作真实数据或其他进程。
            Left = SystemParameters.WorkArea.Left + 60; Top = SystemParameters.WorkArea.Top + 60;
            Move(PanelWidth + 30, 20); await Task.Delay(1000);
            Check(!expanded, "starts compact"); CapturePanel(output, "capsule.png", CapsuleHeight);
            var empty = PointToScreen(new Point(PanelWidth / 2, 300));
            Check(WindowFromPoint(new NativePoint((int)empty.X, (int)empty.Y)) != handle, "collapsed transparent area passes through");
            Move(80, 28); await Task.Delay(120);
            Check(expanded, "hover starts expansion without dwell delay");
            await Task.Delay(600);
            Check(expanded && Math.Abs(reveal.Rect.Height - PanelHeight) < 1, "real hover expands smoothly");
            Move(100, 260); await Task.Delay(750);
            Check(expanded, "capsule to details stays open");
            CapturePanel(output, "expanded.png", PanelHeight);
            Move(PanelWidth + 30, 260); await Task.Delay(50);
            Check(!expanded, "leave starts collapse without dwell delay");
            Move(80, 28); await Task.Delay(700);
            Check(expanded, "quick boundary reentry cancels collapse");
            Move(PanelWidth + 30, 260); await Task.Delay(1050);
            Check(!expanded && Math.Abs(reveal.Rect.Height - CapsuleHeight) < 1, "leave collapses after delay");
            Move(80, 28); await Task.Delay(750);
            if (SystemParameters.ClientAreaAnimation)
            {
                Move(PanelWidth + 30, 260); await Task.Delay(50);
                double before = reveal.Rect.Height;
                Check(!expanded && before > CapsuleHeight && before < PanelHeight, "collapse has intermediate animation frames");
                Move(80, 28); await Task.Delay(130);
                Check(expanded && reveal.Rect.Height > before, "reenter reverses current animation without another hover delay");
                await Task.Delay(350);
            }
            // 单击不展开；拖动越过系统阈值后位置变化。
            Move(70, 28); mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0);
            await Task.Delay(100); Check(expanded, "hover expands independently of click");
            double oldLeft = Left, oldTop = Top;
            Move(70, 28); mouse_event(2, 0, 0, 0, 0);
            await Task.Delay(50); Move(100, 40);
            await Task.Delay(150); Move(130, 52);
            await Task.Delay(150); mouse_event(4, 0, 0, 0, 0);
            await Task.Delay(150);
            Check(Math.Abs(Left - oldLeft) > 5 || Math.Abs(Top - oldTop) > 5, "native drag moves capsule");
            Move(PanelWidth + 30, 260); await Task.Delay(1000);
            Move(80, 28); await Task.Delay(750);
            var menuPoint = menuButton.PointToScreen(new Point(menuButton.ActualWidth/2, menuButton.ActualHeight/2));
            SetCursorPos((int)menuPoint.X, (int)menuPoint.Y); await Task.Delay(120);
            mouse_event(2,0,0,0,0); await Task.Delay(80); mouse_event(4,0,0,0,0); await Task.Delay(200);
            Check(functionMenu is { IsOpen: true }, "three dot menu opens by native click");
            var menuBitmap = new RenderTargetBitmap((int)functionMenu!.ActualWidth, (int)functionMenu.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            menuBitmap.Render(functionMenu); var menuEncoder = new PngBitmapEncoder(); menuEncoder.Frames.Add(BitmapFrame.Create(menuBitmap));
            using (var file = File.Create(Path.Combine(output, "menu.png"))) menuEncoder.Save(file);
            Move(PanelWidth+40, 280); await Task.Delay(1000);
            Check(expanded, "menu prevents automatic collapse");
            functionMenu!.IsOpen = false; await Task.Delay(1000);
            Check(!expanded, "menu close restores auto collapse");
            Top = SystemParameters.WorkArea.Bottom - CapsuleHeight - 8;
            Move(80,28); await Task.Delay(800);
            Check(expanded && upward && Top >= SystemParameters.WorkArea.Top && Top + PanelHeight <= SystemParameters.WorkArea.Bottom + 1, "bottom edge expands upward within work area");
            CapturePanel(output, "edge.png", PanelHeight);
            Check(appLabel.Text == session.Snapshot.Current?.DisplayName && durationLabel.Text == Format(session.Snapshot.SessionActiveMilliseconds), "current application and duration match monitoring snapshot");
            settingsPanel.Visibility = Visibility.Visible; overview.Visibility = Visibility.Collapsed;
            CapturePanel(output, "preferences.png", PanelHeight);
            return checks;
        }
        finally { mouse_event(4, 0, 0, 0, 0); SetCursorPos(original.X, original.Y); }
    }
    private void CapturePanel(string directory, string filename, double height)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var bitmap = new RenderTargetBitmap((int)(PanelWidth * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(directory, filename)); encoder.Save(file);
    }
    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(int x, int y) { public readonly int X = x, Y = y; }
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extra);
}
