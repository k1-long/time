using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TimeFlow.Core.Tracking;
using TimeFlow.Infrastructure.Windows;
using TimeFlow.Infrastructure.Persistence;

namespace TimeFlow.App;

public sealed partial class ProbeWindow
{
    private Window? rankingWindow;

    private Window ToolWindow(string title, double width)
    {
        var window = new Window
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, Background = Paint("BackgroundBrush"),
            Foreground = Ink, FontFamily = FontFamily, WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        return window;
    }

    private void OpenRanking()
    {
        if (rankingWindow is { } existing) { existing.Activate(); return; }
        var window = ToolWindow("TimeFlow · 软件使用排行", 420);
        rankingWindow = window;
        window.Closed += (_, _) => rankingWindow = null;
        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(Label("软件使用排行", Token("AppSize")));
        var controls = new DockPanel { Margin = new Thickness(0, 12, 0, 8) };
        var metric = new ComboBox { Width = 108, ItemsSource = new[] { "使用时间", "活跃时间", "前台时间" }, SelectedIndex = 0 };
        DockPanel.SetDock(metric, Dock.Right);
        controls.Children.Add(metric);
        var picker = new DatePicker
        {
            SelectedDate = displayedDay == default ? DateTime.Today : displayedDay.ToDateTime(TimeOnly.MinValue),
            DisplayDateEnd = DateTime.Today
        };
        controls.Children.Add(picker);
        content.Children.Add(controls);
        var basis = Label("", Token("Size12"), true);
        content.Children.Add(basis);
        var rows = new StackPanel();
        content.Children.Add(new ScrollViewer { Content = rows, MaxHeight = 310, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        window.Content = content;
        int request = 0;
        async void RefreshRanking()
        {
            int version = ++request;
            if (picker.SelectedDate is not { } selected) return;
            bool usage = metric.SelectedIndex == 0;
            bool foreground = metric.SelectedIndex == 2;
            rows.Children.Clear();
            basis.Text = "正在读取记录…";
            try
            {
                await session.Ready;
                var result = await System.Threading.Tasks.Task.Run(() =>
                {
                    var day = panelReader.Read(DateOnly.FromDateTime(selected), TimeZoneInfo.Local);
                    var result = day.Intervals.Where(x => (usage || foreground || x.State == UsageState.Active) &&
                            !(usage && ApplicationNames.IsMusic(x.ApplicationIdentity, x.ApplicationName)))
                        .GroupBy(x => x.ApplicationIdentity)
                        .Select(group => (Name: ApplicationNames.Resolve(group.Key, group.Last().ApplicationName), Identity: (string?)group.Key,
                            Time: group.Sum(x => x.DurationMs))).ToList();
                    if (usage)
                    {
                        var intervals = day.Intervals.Where(x => ApplicationNames.IsMusic(x.ApplicationIdentity, x.ApplicationName))
                            .Select(x => new MusicInterval(x.StartUtcMs, x.DurationMs));
                        long musicTime = MusicPlaybackStore.UnionDuration(intervals.Concat(musicStore.Read(day.StartUtcMs, day.EndUtcMs)));
                        if (musicTime > 0) result.Add(("网易云音乐", null, musicTime));
                    }
                    return result.OrderByDescending(x => x.Time).ThenBy(x => x.Name).ThenBy(x => x.Identity, StringComparer.Ordinal).ToArray();
                });
                if (rankingWindow != window || version != request) return;
                long total = result.Sum(x => x.Time);
                basis.Text = $"占比基于当日总{(usage ? "使用" : foreground ? "前台" : "活跃")}时间 · {ShortTime(total)}";
                basis.ToolTip = usage ? "使用时间为前台时间，网易云还包含后台播放，重叠只计一次。不同软件可同时使用。" : "按所选口径统计已保存记录。";
                if (total == 0) rows.Children.Add(Label("这一天暂无使用记录。", Token("Size13"), true));
                // 以身份顺序编号，避免用时长排序变化时交换同名项的标记。
                var names = result.GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                    .SelectMany(group => group.OrderBy(item => item.Identity, StringComparer.Ordinal).Select((item, offset) =>
                    {
                        string source = item.Identity is { } identity ? ApplicationNames.GetProcessName(identity, "同名") : "使用时间合计";
                        if (string.IsNullOrWhiteSpace(source)) source = "同名";
                        string label = group.Count() == 1 ? item.Name : $"{item.Name}（{source} · {offset + 1}）";
                        return (Key: (item.Name, item.Identity), Label: label);
                    }))
                    .ToDictionary(item => item.Key, item => item.Label);
                int index = 0;
                foreach (var item in result)
                {
                    double share = (double)item.Time / total;
                    var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                    var value = Label($"{ShortTime(item.Time)}  ·  {share:P1}", Token("Size12"), true);
                    DockPanel.SetDock(value, Dock.Right);
                    row.Children.Add(value);
                    string displayName = names[(item.Name, item.Identity)];
                    var name = Label($"{++index}  {displayName}", Token("Size13"));
                    name.ToolTip = displayName;
                    row.Children.Add(name);
                    rows.Children.Add(row);
                    rows.Children.Add(new ProgressBar
                    {
                        Height = 3, Maximum = 1, Value = share, Foreground = Paint("DataBrush"),
                        Background = Paint("SecondaryBrush"), BorderThickness = new Thickness(0),
                        Margin = new Thickness(0, 3, 0, 0)
                    });
                }
            }
            catch
            {
                if (rankingWindow == window && request == version) basis.Text = "读取失败，请重新选择日期或统计口径。";
            }
        }
        picker.SelectedDateChanged += (_, _) => RefreshRanking();
        metric.SelectionChanged += (_, _) => RefreshRanking();
        var refreshTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        refreshTimer.Tick += (_, _) => { if (picker.SelectedDate?.Date == DateTime.Today) RefreshRanking(); };
        window.Closed += (_, _) => refreshTimer.Stop();
        refreshTimer.Start();
        window.Show();
        RefreshRanking();
    }
}
