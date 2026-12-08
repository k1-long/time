using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using TimeFlow.Core;
using TimeFlow.Core.Tracking;
using TimeFlow.Infrastructure.Persistence;
using TimeFlow.Infrastructure.Windows;
using Forms = System.Windows.Forms;

namespace TimeFlow.App;

// 悬浮组件宿主；采集和存储由后台服务负责，界面只读取不可变快照。
public sealed partial class ProbeWindow : Window
{
    private readonly TextBlock clock = new() { FontSize = 32 };
    private readonly TextBlock compact = new() { FontSize = 15, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock details = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) };
    private readonly TextBlock saved = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly TextBlock events = new() { TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox titles = new() { Content = "保存窗口标题（可能含敏感信息）", Margin = new Thickness(0, 0, 0, 8) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Forms.NotifyIcon tray;
    private readonly TrackingSession session;
    private readonly List<string> history = new();
    private readonly nint foregroundBefore;
    private bool subscribed, allowClose, closing;
    private bool sessionLocked, sessionDisconnected;
    private string? lastError;
    private MusicPlaybackMonitor? musicMonitor;
    private MusicPlaybackStore musicStore = null!;
    private long todayActive;
    private int lastTimelineSecond = -1;

    public ProbeWindow(bool smoke, string dataDirectory)
    {
        foregroundBefore = WindowsForegroundSampler.GetForegroundWindow();
        Topmost = true; ShowActivated = false;
        string directory = smoke ? Path.Combine(Path.GetTempPath(), "TimeFlow-UI-" + Guid.NewGuid().ToString("N")) : dataDirectory;
        var store = new TrackingStore(Path.Combine(directory, "timeflow.db"));
        session = new(new WindowsTrackingClock(), smoke ? new SyntheticSampler() : new WindowsForegroundSampler(),
            store, sessionAvailable: smoke ? null : WindowsDesktopAvailability.IsAvailable);
        reminderStore = new ReminderPreferencesStore(Path.Combine(directory, "timeflow.db"));
        musicStore = new MusicPlaybackStore(Path.Combine(directory, "timeflow.db"));
        BuildSurface(Path.Combine(directory, "timeflow.db"), store);
        titles.Click += async (_, _) =>
        {
            titles.IsEnabled = false;
            try { await session.SetSaveTitlesAsync(titles.IsChecked == true); }
            catch (Exception ex) { AddEvent(ex.Message); }
            finally { titles.IsEnabled = true; }
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示", null, (_, _) => Dispatcher.Invoke(Show));
        menu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(Close));
        tray = new Forms.NotifyIcon { Text = "TimeFlow · 持续记录", Icon = System.Drawing.SystemIcons.Information, ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(Show);
        timer.Tick += (_, _) => Render(); timer.Start();
        SourceInitialized += (_, _) => { SystemEvents.SessionSwitch += SessionChanged; SystemEvents.PowerModeChanged += PowerChanged; subscribed = true; };
        Loaded += async (_, _) =>
        {
            await session.Ready; if (smoke) await session.SetSaveTitlesAsync(false); Render(); RunTodo(() => {}); await todoOperation;
            if (!smoke)
            {
                StartMusicMonitor();
                await InitializeReminders();
                return;
            }
            try
            {
                await session.SetSaveTitlesAsync(false);
                string output = Path.Combine(AppContext.BaseDirectory, "probe-results");
                Directory.CreateDirectory(output);
                File.Delete(Path.Combine(output, "ui-smoke-error.txt"));
                File.Delete(Path.Combine(output, "ui-smoke.json"));
                await Task.Delay(1500);
                bool foregroundPreserved = WindowsForegroundSampler.GetForegroundWindow() == foregroundBefore;
                var interactionChecks = await CheckPanelInteraction(output, store);
                await session.FlushAsync();
                var state = session.Snapshot;
                var rows = await Task.Run(store.ReadAll);
                bool nativeTopmost = (GetWindowLong(new WindowInteropHelper(this).Handle, -20) & 8) != 0;
                await File.WriteAllTextAsync(Path.Combine(output, "ui-smoke.json"), JsonSerializer.Serialize(new
                {
                    state.Samples, NativeTopmost = nativeTopmost, ShowActivated,
                    ForegroundUnchanged = foregroundPreserved,
                    InteractionChecks = interactionChecks, DayLoaded = day is not null,
                    TrayVisible = tray.Visible, DpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX,
                    SessionEventsSubscribed = subscribed, state.PendingIntervals,
                    SavedActiveMs = state.SavedTotals.ActiveMilliseconds,
                    StoredSegments = rows.Segments.Count,
                    AllTitlesDisabled = rows.Segments.Count > 0 && rows.Segments.All(x => x.WindowTitle is null)
                }, new JsonSerializerOptions { WriteIndented = true }));
                Close();
            }
            catch (Exception ex)
            {
                string output = Path.Combine(AppContext.BaseDirectory, "probe-results");
                Directory.CreateDirectory(output);
                await File.WriteAllTextAsync(Path.Combine(output, "ui-smoke-error.txt"), ex.ToString());
                Environment.ExitCode = 1; AddEvent(ex.GetType().Name); await session.AbortAsync(); allowClose = true; Close();
            }
        };
        if (smoke) Closed += (_, _) => { if (Directory.Exists(directory)) Directory.Delete(directory, true); };
    }

    private void StartMusicMonitor()
    {
        if (musicMonitor is not null) return;
        musicMonitor = new MusicPlaybackMonitor(musicStore, () => !closing && !reminderLocked && !reminderSuspended &&
            !session.Snapshot.Paused && !session.Snapshot.Locked && !session.Snapshot.Suspended && WindowsDesktopAvailability.IsAvailable());
        musicMonitor.Start();
    }

    private void Render()
    {
        clock.Text = DateTime.Now.ToString("HH:mm:ss");
        var state = session.Snapshot;
        string status = state.Error is not null ? "保存或采集失败" : !state.Initialized ? "初始化中" :
            state.Paused ? "已暂停" : state.Suspended ? "休眠" : state.Locked ? "会话不可用" : "监控中";
        bool idle = InputIdle.IsIdle(state.Current?.IdleDuration) == true;
        statusLabel.Text = state.Error is not null ? "● 记录异常" : state.Paused ? "● 已暂停" : state.Locked || state.Suspended ? "● 等待会话" : idle ? "● 空闲" : state.Initialized ? "● 记录中" : "● 准备中";
        statusLabel.ToolTip = state.Error ?? "自动记录、自动保存";
        appLabel.Text = state.Current?.DisplayName ?? status;
        durationLabel.Text = Format(state.SessionActiveMilliseconds);
        heroClock.Text = clock.Text;
        dateLabel.Text = DateTime.Now.ToString("MM月dd日  dddd");
        expandedStatus.Inlines.Clear();
        expandedStatus.Inlines.Add(new System.Windows.Documents.Run("● ") { Foreground=Paint("AccentBrush") });
        expandedStatus.Inlines.Add(new System.Windows.Documents.Run(statusLabel.Text.TrimStart('●',' ')));
        details.Text = "当前 · " + (state.Current?.DisplayName ?? status);
        compact.Text = $"今日活跃 {ShortTime(todayActive)} · 本轮{ShortTime(state.SessionActiveMilliseconds)}";
        compact.ToolTip = (state.Current?.WindowTitle ?? "") + "\n今日活跃来自已保存记录，约5秒更新。";
        saved.Text = Format(state.SessionActiveMilliseconds);
        activeProgress.Value = Math.Min(1800000, state.SessionActiveMilliseconds);
        activeProgress.ToolTip = "30 分钟刻度，满格后继续累计";
        if (state.Error is null) events.Text = "持续记录 · 本机保存";
        retryButton.Visibility = state.Error is null ? Visibility.Collapsed : Visibility.Visible;
        RefreshDay();
        CheckReminder();
        if (musicMonitor?.Error is { } musicError) { events.Text = musicError; statusLabel.ToolTip = musicError; }
        if (expanded && timeline.Children.Count > 0 && DateTime.Now.Second != lastTimelineSecond) { lastTimelineSecond = DateTime.Now.Second; DrawTimeline(); }
        titles.IsChecked = state.SaveTitles;
        titles.IsEnabled = state.Initialized && state.Error is null;
        if (state.Error is not null && state.Error != lastError) AddEvent(state.Error);
        lastError = state.Error;
    }
    private static string Format(long milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(milliseconds);
        return $"{(long)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}";
    }
    private async void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        // 重连只结束断连状态，锁屏仍需收到解锁事件。
        bool wasUnavailable = sessionLocked || sessionDisconnected;
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock: sessionLocked = true; break;
            case SessionSwitchReason.SessionUnlock: sessionLocked = false; break;
            case SessionSwitchReason.RemoteDisconnect:
            case SessionSwitchReason.ConsoleDisconnect: sessionDisconnected = true; break;
            case SessionSwitchReason.RemoteConnect:
            case SessionSwitchReason.ConsoleConnect: sessionDisconnected = false; break;
        }

        bool unavailable = sessionLocked || sessionDisconnected;
        reminderLocked = unavailable;
        try
        {
            if (unavailable != wasUnavailable) await session.SetLockedAsync(unavailable);
            await Dispatcher.InvokeAsync(() => AddEvent("会话：" + e.Reason));
        }
        catch { /* 错误通过服务快照显示。 */ }
    }
    private async void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) reminderSuspended = true;
        if (e.Mode == PowerModes.Resume) reminderSuspended = false;
        try
        {
            if (e.Mode == PowerModes.Suspend) await session.SetSuspendedAsync(true);
            if (e.Mode == PowerModes.Resume) await session.SetSuspendedAsync(false);
            await Dispatcher.InvokeAsync(() => AddEvent("电源：" + e.Mode));
        }
        catch { }
    }
    private void AddEvent(string text)
    {
        history.Add(DateTime.Now.ToString("HH:mm:ss") + " " + text);
        if (history.Count > 3) history.RemoveAt(0);
        events.Text = text; events.ToolTip = string.Join("\n", history);
    }
    protected override async void OnClosing(CancelEventArgs e)
    {
        if (allowClose) { base.OnClosing(e); return; }
        e.Cancel = true;
        if (closing) return;
        closing = true;
        try { if (musicMonitor is not null) { await musicMonitor.StopAsync(); musicMonitor = null; } await reminderSave; await todoOperation; await backupOperation; await session.StopAsync(); }
        catch
        {
            if (MessageBox.Show(this, "未保存数据写入失败。是否仍退出？选择“是”会丢弃未保存部分。", "退出前保存失败", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            { closing = false; StartMusicMonitor(); return; }
            await session.AbortAsync();
        }
        allowClose = true; Close();
    }
    protected override void OnClosed(EventArgs e)
    {
        reminderWindow?.Close(); reminderSettings?.Close(); rankingWindow?.Close();
        hourlySound.Dispose(); halfHourlySound.Dispose();
        timer.Stop(); enterTimer.Stop(); leaveTimer.Stop();
        if (subscribed) { SystemEvents.SessionSwitch -= SessionChanged; SystemEvents.PowerModeChanged -= PowerChanged; }
        tray.Visible = false; tray.Dispose();
        base.OnClosed(e);
        System.Windows.Application.Current.Shutdown(Environment.ExitCode);
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);
    private sealed class SyntheticSampler : IForegroundSampler
    {
        public ForegroundSample Capture() => new(DateTimeOffset.UtcNow, "synthetic-ui", "UI 验证", "synthetic", null, TimeSpan.Zero, null);
    }
}

