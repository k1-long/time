using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using TimeFlow.Core;
using TimeFlow.Infrastructure.Persistence;

namespace TimeFlow.App;

public sealed partial class ProbeWindow
{
    private static double Token(string key) => (double)System.Windows.Application.Current.FindResource(key);
    private static Thickness Inset(string key) => (Thickness)System.Windows.Application.Current.FindResource(key);
    private static Brush Paint(string key) => (Brush)System.Windows.Application.Current.FindResource(key);
    private static readonly double CapsuleHeight = Token("CapsuleHeight"), PanelHeight = Token("PanelHeight"), PanelWidth = Token("CapsuleWidth");
    private static readonly Brush Ink = Paint("TextBrush"), Muted = Paint("MutedBrush"), Teal = Paint("AccentBrush");
    private Grid capsuleHeader = null!;
    private TextBlock expandedStatus = null!;
    private System.Windows.Controls.Button menuButton = null!;
    private ContextMenu functionMenu = null!;
    private bool upward;
    private bool lightTheme;
    private System.Windows.Controls.Button themeButton = null!;
    private readonly TextBlock statusLabel = Label("准备中", Token("Size11"));
    private readonly TextBlock appLabel = Label("识别当前软件…", Token("Size13"));
    private readonly TextBlock durationLabel = Label("00:00:00", Token("Size13"));
    private readonly TextBlock heroClock = Label("", Token("ClockSize"));
    private readonly TextBlock dateLabel = Label("", Token("Size12"), true);
    private readonly TextBlock activeTotal = Label("活跃  —", Token("Size13"));
    private readonly TextBlock idleTotal = Label("空闲  —", Token("Size13"));
    private readonly TextBlock foregroundTotal = Label("前台  —", Token("Size13"));
    private readonly TextBlock statisticsTitle = Label("时间统计", Token("SectionSize"));
    private readonly TextBlock dayCaption = Label("今日 · 已保存记录", Token("Size11"), true);
    private readonly Canvas timeline = new() { Height = 14, ClipToBounds = true };
    private readonly ProgressBar activeProgress = new() { Minimum = 0, Maximum = 1800000, Height = 4,
        Foreground = Teal, Background = Paint("SecondaryBrush"), BorderThickness = Inset("Spacing0") };
    private readonly StackPanel sheet = new() { Margin = new Thickness(Token("Space"), 14, Token("Space"), 0) };
    private readonly StackPanel settingsPanel = new() { Visibility = Visibility.Collapsed };
    private readonly StackPanel overview = new();
    private readonly RectangleGeometry reveal = new(new Rect(0, 0, PanelWidth, CapsuleHeight), Token("Radius"), Token("Radius"));
    private readonly DispatcherTimer enterTimer = new() { Interval = TimeSpan.Zero };
    private readonly DispatcherTimer leaveTimer = new() { Interval = TimeSpan.Zero };
    private Border surface = null!;
    private bool expanded, dragging, readingDay;
    private DateTime nextDayRead;
    private DateOnly displayedDay;
    private PanelDay? day;
    private PanelReader panelReader = null!;
    private System.Windows.Controls.Button retryButton = null!;
    private bool historyOpen;

    private static TextBlock Label(string text, double size, bool muted = false) => new()
    {
        Text = text, FontSize = size, Foreground = muted ? Muted : Ink,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private System.Windows.Controls.Button ActionButton(string text, string hint, Action action)
    {
        var button = new System.Windows.Controls.Button { Content = text, ToolTip = hint,
            Foreground = Muted, Background = Brushes.Transparent, BorderThickness = Inset("Spacing0"),
            Padding = Inset("Spacing1"), Cursor = Cursors.Hand, FontSize = Token("Size12") };
        // 自定义模板避免系统浅色按钮底板破坏悬浮组件的连续表面。
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, (CornerRadius)FindResource("ButtonRadius"));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(System.Windows.Controls.Button)) { VisualTree = border };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(28, 255, 255, 255))));
        hover.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
        template.Triggers.Add(hover); button.Template = template;
        button.Click += (_, _) => action();
        System.Windows.Automation.AutomationProperties.SetName(button, hint);
        return button;
    }

    private void BuildSurface(string databasePath, TrackingStore store)
    {
        panelReader = new PanelReader(databasePath);
        Title = "TimeFlow"; Width = PanelWidth; Height = PanelHeight;
        MinWidth = PanelWidth; MinHeight = 0; ResizeMode = ResizeMode.NoResize;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        FontFamily = (FontFamily)FindResource("BodyFont"); Foreground = Ink;
        // 固定布局，仅裁切可见区域；不缩放文字、不逐帧重新布局。透明区域不绘制背景。
        surface = new Border { Width = PanelWidth, Height = PanelHeight, CornerRadius = (CornerRadius)FindResource("SurfaceRadius"),
            Background = Paint("BackgroundBrush"),
            BorderBrush = Brushes.Transparent, BorderThickness = Inset("Spacing0"),
            Clip = reveal, VerticalAlignment = VerticalAlignment.Top };
        var root = new Grid(); surface.Child = root; Content = surface;
        var header = new Grid { Height = CapsuleHeight, VerticalAlignment = VerticalAlignment.Top, Margin = Inset("Spacing2") };
        capsuleHeader = header;
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });
        clock.FontSize = Token("CompactClockSize"); clock.Foreground = Ink; clock.VerticalAlignment = VerticalAlignment.Center;
        clock.Style = (Style)FindResource("Numbers"); header.Children.Add(clock);
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = Inset("Spacing3") };
        statusLabel.Foreground = Teal; identity.Children.Add(statusLabel); identity.Children.Add(appLabel);
        Grid.SetColumn(identity, 1); header.Children.Add(identity);
        durationLabel.HorizontalAlignment = HorizontalAlignment.Right; durationLabel.Style = (Style)FindResource("Numbers"); durationLabel.FontSize = Token("CompactDurationSize");
        Grid.SetColumn(durationLabel, 2); header.Children.Add(durationLabel); root.Children.Add(header);
        root.Children.Add(sheet); sheet.Opacity = 0; sheet.IsHitTestVisible = false;
        var top = new DockPanel { Margin = Inset("Spacing4") };
        menuButton = ActionButton("···", "功能菜单", OpenFunctionMenu); menuButton.FontSize = Token("Size22");
        DockPanel.SetDock(menuButton, Dock.Right); top.Children.Add(menuButton);
        themeButton = ActionButton("", "切换明暗主题", ToggleTheme); themeButton.Content = ThemeIcon(false);
        DockPanel.SetDock(themeButton, Dock.Right); top.Children.Add(themeButton);
        var brand = new StackPanel { Orientation = Orientation.Horizontal }; brand.Children.Add(Label("TIMEFLOW", Token("SectionSize")));
        expandedStatus = Label("记录中", Token("CaptionSize")); expandedStatus.Margin = new Thickness(12,0,0,0); brand.Children.Add(expandedStatus); top.Children.Add(brand);
        sheet.Children.Add(top);
        heroClock.HorizontalAlignment = HorizontalAlignment.Center; dateLabel.HorizontalAlignment = HorizontalAlignment.Center; heroClock.Style = (Style)FindResource("Numbers"); sheet.Children.Add(heroClock); sheet.Children.Add(dateLabel);
        var appRow = new DockPanel { Margin = Inset("SettingGap") };
        var appGlyph = Label("\uE737", 24); appGlyph.FontFamily = new FontFamily("Segoe MDL2 Assets");
        appGlyph.Margin = new Thickness(0,0,12,0); DockPanel.SetDock(appGlyph,Dock.Left); appRow.Children.Add(appGlyph);
        var appText = new StackPanel(); details.Foreground = Ink; details.FontSize = Token("AppSize"); details.Margin = new Thickness(0);
        details.TextWrapping = TextWrapping.NoWrap; details.TextTrimming = TextTrimming.CharacterEllipsis;
        compact.Foreground = Muted; compact.FontSize = Token("Size11"); compact.Margin = new Thickness(0,3,0,0);
        compact.TextWrapping = TextWrapping.NoWrap; compact.TextTrimming = TextTrimming.CharacterEllipsis;
        appText.Children.Add(details); appText.Children.Add(compact); appRow.Children.Add(appText); sheet.Children.Add(appRow);
        dayCaption.FontSize = Token("SectionSize"); dayCaption.Foreground = Ink; dayCaption.Text = "今日使用时间"; sheet.Children.Add(dayCaption);
        var timelineHeader = new DockPanel { Margin = Inset("Spacing9") };
        var range = Label("00:00—24:00",Token("Size10"),true); DockPanel.SetDock(range,Dock.Right); timelineHeader.Children.Add(range);
        timelineHeader.Children.Add(Label("时间慢慢走，记得休息。",Token("Size10"),true)); sheet.Children.Add(timelineHeader);
        timeline.Height = 56; timeline.Margin = Inset("Spacing10"); sheet.Children.Add(timeline);
        var legend = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var pair in new[] { ("活跃", "DataBrush"), ("空闲", "IdleBrush"), ("未记录", "SecondaryBrush") })
        {
            var swatch = new Rectangle { Width=12, Height=7, Fill=Paint(pair.Item2), Margin=new Thickness(0,0,5,0) };
            legend.Children.Add(swatch); var text=Label(pair.Item1,Token("Size10"),true); text.Margin=new Thickness(0,0,14,0); legend.Children.Add(text);
        }
        sheet.Children.Add(legend); BuildTodos(databasePath);
        var settingsHeading = new DockPanel { Margin = Inset("SettingGap") };
        var back = ActionButton("返回", "返回今日概览", () => { settingsPanel.Visibility = Visibility.Collapsed; lowerPanel.Visibility = Visibility.Visible; });
        DockPanel.SetDock(back, Dock.Right); settingsHeading.Children.Add(back);
        settingsHeading.Children.Add(Label("偏好设置", Token("SectionSize"))); settingsPanel.Children.Add(settingsHeading);
        var privacy = new StackPanel();
        titles.Content = "保存窗口标题"; titles.Style = (Style)FindResource("PreferenceToggle"); titles.FontSize = Token("SectionSize"); titles.Margin = new Thickness(0);
        privacy.Children.Add(titles);
        var hint = Label("用于回顾具体窗口，标题可能包含敏感信息。", Token("Size11"), true);
        hint.TextWrapping = TextWrapping.Wrap; hint.Margin = Inset("Spacing9"); privacy.Children.Add(hint);
        settingsPanel.Children.Add(new Border { Background = Paint("PanelBrush"), CornerRadius = (CornerRadius)FindResource("SettingRadius"), Padding = Inset("SettingPadding"), Child = privacy });
        AddBackupControl(store);
        sheet.Children.Add(settingsPanel); sheet.Children.Add(statisticsPanel);
        retryButton = ActionButton("重试记录", "修复数据目录后重试保存并恢复记录", async () =>
        {
            try { await session.RetryAsync(); await session.SetPausedAsync(false); }
            catch (Exception ex) { AddEvent(ex.Message); }
        });
        retryButton.Visibility = Visibility.Collapsed;
        settingsPanel.Children.Add(retryButton);
        events.Visibility = Visibility.Collapsed;
        enterTimer.Tick += (_, _) => { enterTimer.Stop(); if (surface.IsMouseOver && !dragging) SetExpanded(true); };
        leaveTimer.Tick += (_, _) => { leaveTimer.Stop(); if (!PointerWithinSurface() && !dragging && !historyOpen && !todoDialogOpen && !backupDialogOpen && !todoEditor.IsKeyboardFocusWithin) SetExpanded(false); };
        surface.MouseEnter += (_, _) =>
        {
            leaveTimer.Stop();
            if (expanded || dragging) return;
            // 零等待：移入直接开始展开；保留动画而非额外悬停定时。
            SetExpanded(true);
        };
        surface.MouseLeave += (_, _) => { enterTimer.Stop(); leaveTimer.Start(); };
        surface.MouseLeftButtonDown += (_, e) =>
        {
            // 单击没有展开行为；超过系统拖动阈值才启动拖动。
            // 展开后的内容区也可拖动，交互控件保留点击行为。
            for (var node = e.OriginalSource as DependencyObject; node is not null && node != surface; node = VisualTreeHelper.GetParent(node))
                if (node is ButtonBase || node == settingsPanel || node == todoPanel) return;
            enterTimer.Stop();
            dragOrigin = e.GetPosition(this);
        };
        surface.MouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || dragOrigin is not { } origin) return;
            var p = e.GetPosition(this);
            if (Math.Abs(p.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            enterTimer.Stop(); leaveTimer.Stop(); dragging = true; dragOrigin = null;
            try { DragMove(); } finally { dragging = false; if (!surface.IsMouseOver) leaveTimer.Start(); }
        };
        surface.MouseLeftButtonUp += (_, _) => dragOrigin = null;
        IsVisibleChanged += (_, _) => { if (!IsVisible) { enterTimer.Stop(); leaveTimer.Stop(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !todoEditor.IsKeyboardFocusWithin) { settingsPanel.Visibility = Visibility.Collapsed; lowerPanel.Visibility = Visibility.Visible; SetExpanded(false); } };
    }
    private Point? dragOrigin;

    private bool PointerWithinSurface()
    {
        // 向上展开会调整原生窗口位置，WPF 的 IsMouseOver 可能滞后一帧；以实际鼠标与可见轮廓判断。
        if (!IsVisible || !GetCursorPos(out var cursor)) return false;
        return reveal.FillContains(PointFromScreen(new Point(cursor.X, cursor.Y)));
    }

    private void SetExpanded(bool value)
    {
        if (expanded == value) return;
        if (value && reveal.Rect.Height <= CapsuleHeight + 1) PrepareDirection();
        expanded = value; sheet.IsHitTestVisible = value;
        capsuleHeader.Visibility = value ? Visibility.Hidden : Visibility.Visible;
        if (!value) { statisticsPanel.Visibility = Visibility.Collapsed; settingsPanel.Visibility = Visibility.Collapsed; lowerPanel.Visibility = Visibility.Visible; }
        if (value) { nextDayRead = default; RefreshDay(); }
        double target = value ? PanelHeight : CapsuleHeight;
        // 从当前呈现帧反向；快速重入不会先跳到动画终点。
        Rect current = reveal.Rect;
        var duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? (value ? 200 : 180) : 0);
        reveal.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(current, new Rect(0, value || !upward ? 0 : PanelHeight - CapsuleHeight, PanelWidth, target), duration)
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        sheet.BeginAnimation(OpacityProperty, new DoubleAnimation(value ? 1 : 0, duration));
    }

    private async void RefreshDay()
    {
        if (!expanded || readingDay || !session.Snapshot.Initialized || DateTime.UtcNow < nextDayRead) return;
        readingDay = true; nextDayRead = DateTime.UtcNow.AddSeconds(5);
        var date = displayedDay == default ? DateOnly.FromDateTime(DateTime.Now) : displayedDay;
        bool today = date == DateOnly.FromDateTime(DateTime.Now);
        try
        {
            var read = await Task.Run(() =>
            {
                var selected = panelReader.Read(date, TimeZoneInfo.Local);
                var current = today ? selected : panelReader.Read(DateOnly.FromDateTime(DateTime.Now), TimeZoneInfo.Local);
                return (Selected:selected, Today:current.ActiveMs);
            });
            var result = read.Selected;
            if (closing || !IsLoaded) return;
            // 日期选择在后台读取期间可能变化，丢弃旧请求，避免覆盖新日期。
            if ((displayedDay == default ? DateOnly.FromDateTime(DateTime.Now) : displayedDay) != date) { nextDayRead = default; return; }
            statisticsTitle.Text = today ? "今日统计" : $"{date:MM月dd日}统计";
            day = result; todayActive = read.Today;
            activeTotal.Text = "活跃  " + ShortTime(result.ActiveMs);
            idleTotal.Text = "空闲  " + ShortTime(result.IdleMs);
            foregroundTotal.Text = "前台  " + ShortTime(result.ActiveMs + result.IdleMs);
            dayCaption.Text = today ? "今日使用时间" : $"{date:MM月dd日}使用时间"; dayCaption.ToolTip = "已保存记录，约五秒更新"; DrawTimeline();
        }
        catch { dayCaption.Text = "今日记录暂不可读 · 稍后重试"; }
        finally { readingDay = false; }
    }
    private static string ShortTime(long ms)
    {
        var time = TimeSpan.FromMilliseconds(ms);
        return time.TotalHours >= 1 ? $"{(long)time.TotalHours}小时{time.Minutes}分" : time.TotalMinutes >= 1 ? $"{(int)time.TotalMinutes}分" : $"{time.Seconds}秒";
    }
    private void DrawTimeline()
    {
        timeline.Children.Clear(); if (day is null) return;
        double width = PanelWidth - 40;
        double span = day.EndUtcMs - day.StartUtcMs;
        double X(long utc) => Math.Clamp((utc-day.StartUtcMs)*width/span,0,width);
        var bins = new int[(int)width];
        foreach (var item in day.Intervals)
        {
            int from=Math.Clamp((int)X(item.StartUtcMs),0,bins.Length-1), to=Math.Clamp((int)Math.Ceiling(X(item.StartUtcMs+item.DurationMs)),from+1,bins.Length);
            for(int i=from;i<to;i++) bins[i] |= item.State == TimeFlow.Core.Tracking.UsageState.Active ? 1 : 2;
        }
        timeline.Children.Add(new Rectangle { Width=width, Height=8, Fill=Paint("SecondaryBrush"), Opacity=0.45, Margin=new Thickness(0,14,0,0) });
        for(int i=0;i<bins.Length;i++)
        {
            if(bins[i]==0) continue;
            var mark=new Rectangle { Width=1,Height=8,Fill=Paint((bins[i]&1)!=0?"DataBrush":"IdleBrush") };
            Canvas.SetLeft(mark,i); Canvas.SetTop(mark,14); timeline.Children.Add(mark);
            if(bins[i]==2 && i%3==0)
            {
                var hatch=new Line { X1=i,Y1=22,X2=i+3,Y2=14,Stroke=Paint("TextBrush"),StrokeThickness=0.5,Opacity=0.45 }; timeline.Children.Add(hatch);
            }
        }
        var localDate=DateTimeOffset.FromUnixTimeMilliseconds(day.StartUtcMs).LocalDateTime.Date;
        // DST日以真实UTC边界定位本地小时；缺失的小时不伪造刻度。
        for(int hour=0;hour<=24;hour++)
        {
            var local=DateTime.SpecifyKind(localDate.AddHours(hour),DateTimeKind.Unspecified);
            if(TimeZoneInfo.Local.IsInvalidTime(local)) continue;
            long utc=new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local,TimeZoneInfo.Local)).ToUnixTimeMilliseconds(); double x=X(utc);
            timeline.Children.Add(new Line { X1=x,X2=x,Y1=24,Y2=hour%4==0?30:27,Stroke=Muted,StrokeThickness=0.5 });
            if(hour%4==0)
            {
                var label=Label(hour.ToString("00"),Token("Size10"),true); label.Measure(new Size(double.PositiveInfinity,30));
                Canvas.SetLeft(label,Math.Clamp(x-label.DesiredSize.Width/2,0,width-label.DesiredSize.Width)); Canvas.SetTop(label,31); timeline.Children.Add(label);
            }
        }
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if(now>=day.StartUtcMs && now<day.EndUtcMs)
        {
            double x=X(now); timeline.Children.Add(new Line { X1=x,X2=x,Y1=10,Y2=28,Stroke=Paint("AccentBrush"),StrokeThickness=1 });
            var label=Label(DateTime.Now.ToString("HH:mm"),Token("Size10"),true); label.Foreground=Paint("AccentBrush");
            label.Measure(new Size(100,20)); Canvas.SetLeft(label,Math.Clamp(x-label.DesiredSize.Width/2,0,width-label.DesiredSize.Width)); Canvas.SetTop(label,-3); timeline.Children.Add(label);
        }
        timeline.MouseMove -= TimelineHover; timeline.MouseMove += TimelineHover;
    }
    private void TimelineHover(object sender, MouseEventArgs e)
    {
        if(day is null) return;
        long time=day.StartUtcMs+(long)(Math.Clamp(e.GetPosition(timeline).X/(PanelWidth-40),0,1)*(day.EndUtcMs-day.StartUtcMs));
        var found=System.Linq.Enumerable.FirstOrDefault(day.Intervals, x=>time>=x.StartUtcMs && time<x.StartUtcMs+x.DurationMs);
        timeline.ToolTip=found is null?"未记录":$"{DateTimeOffset.FromUnixTimeMilliseconds(found.StartUtcMs).ToLocalTime():HH:mm}—{DateTimeOffset.FromUnixTimeMilliseconds(found.StartUtcMs+found.DurationMs).ToLocalTime():HH:mm} · {found.ApplicationName} · {(found.State==TimeFlow.Core.Tracking.UsageState.Active?"活跃":"空闲")}";
    }
    private FrameworkElement ThemeIcon(bool light)
    {
        var icon=new Grid { Width=16,Height=16 };
        if(light)
            icon.Children.Add(new System.Windows.Shapes.Path { Data=Geometry.Parse("M10,1 A7,7 0 1 0 15,11 A7,7 0 0 1 10,1"),Stroke=Ink,StrokeThickness=1 });
        else
        {
            icon.Children.Add(new Ellipse { Width=6,Height=6,Stroke=Ink,StrokeThickness=1 });
            icon.Children.Add(new System.Windows.Shapes.Path { Data=Geometry.Parse("M8,0 L8,3 M8,13 L8,16 M0,8 L3,8 M13,8 L16,8 M2,2 L4,4 M12,12 L14,14 M2,14 L4,12 M12,4 L14,2"),Stroke=Ink,StrokeThickness=1 });
        }
        return icon;
    }
    private void ToggleTheme()
    {
        lightTheme=!lightTheme; ThemePalette.Apply(lightTheme);
        themeButton.Content=ThemeIcon(lightTheme); DrawTimeline();
    }
    private void PrepareDirection()
    {
        double anchor = Top + (upward ? PanelHeight - CapsuleHeight : 0);
        var pixel = PointToScreen(new Point(PanelWidth / 2, upward ? PanelHeight - CapsuleHeight / 2 : CapsuleHeight / 2));
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)pixel.X, (int)pixel.Y));
        var scale = VisualTreeHelper.GetDpi(this);
        double bottom = screen.WorkingArea.Bottom / scale.DpiScaleY;
        upward = anchor + PanelHeight > bottom;
        Top = upward ? Math.Max(screen.WorkingArea.Top / scale.DpiScaleY, anchor - (PanelHeight - CapsuleHeight)) : anchor;
        Left = Math.Clamp(Left, screen.WorkingArea.Left / scale.DpiScaleX, Math.Max(screen.WorkingArea.Left / scale.DpiScaleX, screen.WorkingArea.Right / scale.DpiScaleX - PanelWidth));
        capsuleHeader.Margin = new Thickness(20, upward ? PanelHeight - CapsuleHeight : 0, 20, 0);
        reveal.BeginAnimation(RectangleGeometry.RectProperty, null);
        reveal.Rect = new Rect(0, upward ? PanelHeight - CapsuleHeight : 0, PanelWidth, CapsuleHeight);
    }
    private Task backupOperation = Task.CompletedTask;
    private bool backupDialogOpen;

    private void AddBackupControl(TrackingStore store)
    {
        var status = Label("", Token("Size11"), true);
        status.TextWrapping = TextWrapping.Wrap;
        status.Visibility = Visibility.Collapsed;
        var backup = ActionButton("备份本地数据", "将已保存记录备份到新的 SQLite 文件", () =>
        {
            if (closing || !backupOperation.IsCompleted) return;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "备份本地数据", FileName = $"TimeFlow-backup-{DateTime.Now:yyyyMMdd-HHmmss}",
                AddExtension = true, DefaultExt = ".db", Filter = "SQLite 备份 (*.db)|*.db", OverwritePrompt = false
            };

            backupDialogOpen = true;
            bool confirmed;
            try { confirmed = dialog.ShowDialog(this) == true; }
            finally
            {
                backupDialogOpen = false;
                if (!PointerWithinSurface()) leaveTimer.Start();
            }
            if (confirmed && !closing) backupOperation = SaveBackup(dialog.FileName);
        });
        settingsPanel.Children.Add(backup);
        settingsPanel.Children.Add(status);

        async Task SaveBackup(string destination)
        {
            status.Text = "正在备份已保存的记录…";
            status.Visibility = Visibility.Visible;
            try
            {
                await session.Ready;
                if (!session.Snapshot.Initialized)
                {
                    status.Text = "记录库尚未就绪，暂不能备份。";
                    return;
                }

                await Task.Run(() => store.BackupTo(destination));
                status.Text = "备份已保存并通过校验。";
            }
            catch (Exception)
            {
                status.Text = System.IO.File.Exists(destination)
                    ? "文件已存在，请选择新文件名。"
                    : "备份失败，请检查目录权限或可用空间。";
            }
        }
    }

    private readonly StackPanel statisticsPanel = new() { Visibility = Visibility.Collapsed };
    private void ShowStatistics()
    {
        settingsPanel.Visibility = Visibility.Collapsed; lowerPanel.Visibility = Visibility.Collapsed; statisticsPanel.Visibility = Visibility.Visible;
        statisticsPanel.Children.Clear();
        statisticsPanel.Children.Add(statisticsTitle);
        statisticsPanel.Children.Add(activeTotal);
        statisticsPanel.Children.Add(idleTotal);
        statisticsPanel.Children.Add(foregroundTotal);
        statisticsPanel.Children.Add(ActionButton("软件使用排行", "查看每日软件使用排行", OpenRanking));
        statisticsPanel.Children.Add(ActionButton("返回待办", "返回主面板", () => { statisticsPanel.Visibility=Visibility.Collapsed; SelectLower(true); }));
    }
    private void OpenFunctionMenu()
    {
        functionMenu = new ContextMenu { Style = (Style)FindResource("PopupMenu"), PlacementTarget = menuButton };
        void Item(string glyph, string label, Action action, bool enabled = true)
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled, Style = (Style)FindResource("FunctionMenuItem"),
                Icon = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), Foreground = Muted } };
            item.Click += (_, _) => action(); functionMenu.Items.Add(item);
        }
        Item("\uE9D9", "时间统计", ShowStatistics);
        Item("\uE81C", "历史记录", () => Dispatcher.BeginInvoke(new Action(BrowseHistory)));
        Item("\uE787", "时间提醒", OpenReminderSettings);
        Item("\uE708", "专注模式（待开发）", () => {}, false);
        Item("\uE713", "偏好设置", () => { statisticsPanel.Visibility = Visibility.Collapsed; settingsPanel.Visibility = Visibility.Visible; lowerPanel.Visibility = Visibility.Collapsed; });
        Item("\uE769", session.Snapshot.Paused ? "继续监控" : "暂停监控", async () => { try { await session.SetPausedAsync(!session.Snapshot.Paused); } catch(Exception ex) { AddEvent(ex.Message); } });
        functionMenu.Items.Add(new Separator()); Item("\uE8BB", "退出程序", Close);
        historyOpen = true; leaveTimer.Stop();
        functionMenu.Closed += (_, _) => { historyOpen = false; if (!surface.IsMouseOver) leaveTimer.Start(); };
        functionMenu.IsOpen = true;
    }
    private void BrowseHistory()
    {
        SelectLower(false);
        var menu = new ContextMenu { Style = (Style)FindResource("PopupMenu") };
        for (int i = 0; i < 7; i++)
        {
            var date = DateOnly.FromDateTime(DateTime.Now).AddDays(-i);
            var item = new MenuItem { Header = i == 0 ? "今天" : date.ToString("MM月dd日"), Style = (Style)FindResource("FunctionMenuItem") };
            item.Click += (_, _) => { displayedDay = date == DateOnly.FromDateTime(DateTime.Now) ? default : date; nextDayRead = default; RefreshDay(); };
            menu.Items.Add(item);
        }
        var picker = new DatePicker { SelectedDate = DateTime.Today, DisplayDateEnd = DateTime.Today, Width = 150 };
        var chooseDate = new MenuItem { Header = picker, StaysOpenOnClick = true };
        picker.ToolTip = "选择其他历史日期";
        picker.SelectedDateChanged += (_, _) =>
        {
            if (picker.SelectedDate is not { } selected) return;
            displayedDay = selected.Date == DateTime.Today ? default : DateOnly.FromDateTime(selected);
            nextDayRead = default; RefreshDay(); menu.IsOpen = false;
        };
        menu.Items.Add(chooseDate);
        // 菜单打开时防止收起，关闭后恢复离开计时。
        leaveTimer.Stop(); historyOpen = true; menu.Closed += (_, _) => { historyOpen = false; if (!surface.IsMouseOver) leaveTimer.Start(); };
        menu.IsOpen = true;
    }
}
