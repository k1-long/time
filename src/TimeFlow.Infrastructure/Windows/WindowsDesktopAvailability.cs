using System.Runtime.InteropServices;

namespace TimeFlow.Infrastructure.Windows;

public static class WindowsDesktopAvailability
{
    public static bool IsAvailable()
    {
        // 只检查输入桌面能否访问，不切换桌面、不读取桌面或控件内容。
        nint desktop = OpenInputDesktop(0, false, 0x0100);
        if (desktop == 0) return false;
        CloseDesktop(desktop);
        return true;
    }
    [DllImport("user32.dll")]
    private static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(nint desktop);
}
