using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace TimeFlow.App;
public partial class App : Application
{
    private Mutex? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool smoke = e.Args.Contains("--ui-smoke");
        int directoryIndex = Array.IndexOf(e.Args, "--data-dir");
        string directory = directoryIndex >= 0 && directoryIndex + 1 < e.Args.Length
            ? Path.GetFullPath(e.Args[directoryIndex + 1])
            : Path.Combine(Environment.CurrentDirectory, "data");
        if (!smoke)
        {
            string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory.ToUpperInvariant())));
            instance = new Mutex(true, "Local\\TimeFlow-" + key, out bool created);
            if (!created) { instance.Dispose(); instance = null; MessageBox.Show("同一数据目录的 TimeFlow 已在运行，请从托盘打开。"); Shutdown(); return; }
        }
        ThemePalette.Prepare();
        var window = new ProbeWindow(smoke, directory);
        MainWindow = window;
        window.Show();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        if (instance is not null) { instance.ReleaseMutex(); instance.Dispose(); }
        base.OnExit(e);
    }
}

