using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using TimeFlow.Core;

namespace TimeFlow.Infrastructure.Windows;

public sealed class WindowsForegroundSampler : IForegroundSampler
{
    public ForegroundSample Capture()
    {
        var warnings = new List<string>();
        var input = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        TimeSpan? idle = GetLastInputInfo(ref input)
            ? InputIdle.FromTicks(unchecked((uint)Environment.TickCount64), input.Tick)
            : null;
        if (idle is null) warnings.Add("输入时间不可用");

        nint window = GetForegroundWindow();
        var title = new StringBuilder(4096);
        uint pid = 0;
        string identity = "unknown", name = "未知应用";
        if (window != 0)
        {
            GetWindowThreadProcessId(window, out pid);
            // 仅窗口标题；不发送读取控件内容的消息。
            GetWindowText(window, title, title.Capacity);
            try
            {
                using var process = Process.GetProcessById(checked((int)pid));
                name = process.ProcessName;
                identity = "process:" + name.ToLowerInvariant();
                try
                {
                    string? path = process.MainModule?.FileName;
                    if (path is not null) identity = "path:" + path.ToLowerInvariant();
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    warnings.Add("路径不可用，使用进程名作为临时身份");
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or OverflowException)
            {
                warnings.Add("目标进程已退出或不可访问");
            }
            // 获取元数据期间前台可能已变化，不能拼接两个软件的信息。
            if (GetForegroundWindow() != window)
                return new(DateTimeOffset.Now, "unknown", "未知应用", "", null, idle, "采样时前台变化，等待下一次采样");
        }
        else warnings.Add("当前无可读取的前台窗口");

        return new(DateTimeOffset.Now, identity, ApplicationNames.Resolve(identity, name), title.ToString(),
            pid > 0 && pid <= int.MaxValue ? (int)pid : null, idle,
            warnings.Count == 0 ? null : string.Join("；", warnings));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo { public uint Size; public uint Tick; }
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")]
    private static extern int GetWindowText(nint window, StringBuilder text, int capacity);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);
}

