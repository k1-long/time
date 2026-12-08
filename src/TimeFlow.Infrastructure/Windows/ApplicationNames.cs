using System.Diagnostics;

namespace TimeFlow.Infrastructure.Windows;

public static class ApplicationNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge"]="Edge", ["explorer"]="桌面与文件管理", ["ApplicationFrameHost"]="Windows 应用窗口",
        ["SearchHost"]="Windows 搜索", ["StartMenuExperienceHost"]="开始菜单",
        ["ShellExperienceHost"]="Windows 系统界面", ["ShellHost"]="Windows 系统界面",
        ["LockApp"]="Windows 锁屏", ["OpenWith"]="打开方式选择器", ["Photos"]="照片",
        ["WindowsTerminal"]="Windows 终端", ["TimeFlow.App"]="TimeFlow", ["cloudmusic"]="网易云音乐",
        ["Weixin"]="微信", ["WeChatAppEx"]="微信组件", ["Doubao"]="豆包", ["wpp"]="WPS 演示"
    };

    public static bool IsMusic(string identity, string name) =>
        GetProcessName(identity, name).Equals("cloudmusic", StringComparison.OrdinalIgnoreCase);

    public static string GetProcessName(string identity, string fallback)
    {
        if (identity.StartsWith("path:", StringComparison.OrdinalIgnoreCase))
            return Path.GetFileNameWithoutExtension(identity[5..]);
        return identity.StartsWith("process:", StringComparison.OrdinalIgnoreCase) ? identity[8..] : fallback;
    }

    public static string Resolve(string identity, string fallback)
    {
        string stem = GetProcessName(identity, fallback);
        if (Names.TryGetValue(stem, out string? value)) return value;
        // 旧记录沿用原始身份，名称显示单独解析；不通过改名误合并不同软件。
        if (identity.StartsWith("path:", StringComparison.OrdinalIgnoreCase) &&
            (stem.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) || stem.Equals("Codex", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(identity[5..]);
                if (info.ProductName?.Equals("Codex", StringComparison.OrdinalIgnoreCase) == true) return "Codex";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return Names.TryGetValue(fallback, out value) ? value : fallback;
    }
}
