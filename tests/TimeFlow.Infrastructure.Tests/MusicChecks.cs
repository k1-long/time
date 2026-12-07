using TimeFlow.Infrastructure.Persistence;
using TimeFlow.Infrastructure.Windows;

internal static class MusicChecks
{
    internal static async Task Run(string root, Action<bool,string> check)
    {
        check(ApplicationNames.Resolve("process:msedge","msedge")=="Edge", "Edge friendly display name");
        check(ApplicationNames.Resolve("process:explorer","explorer")=="桌面与文件管理", "Explorer friendly display name");
        check(ApplicationNames.Resolve("process:echo-client","echo-client")=="echo-client", "unconfirmed application names remain unchanged");
        check(ApplicationNames.Resolve("path:c:\\apps\\cloudmusic.exe","cloudmusic")=="网易云音乐", "NetEase friendly name and identity");
        check(MusicPlaybackStore.UnionDuration(new[] { new MusicInterval(0,1000), new MusicInterval(500,1000), new MusicInterval(1600,400) })==1900,
            "music foreground and background overlap counted once");
        string path=Path.Combine(root,"music.db");
        new TrackingStore(path).Initialize();
        var store=new MusicPlaybackStore(path);
        store.Save("one",1000,2000); store.Save("one",1000,2000); store.Save("one",1000,3000);
        check(store.Read(0,10000).Single().Duration==3000, "music checkpoints retry without duplication");
        check(store.Read(2000,3000).Single()==new MusicInterval(2000,1000), "music interval clips to selected date boundaries");
        bool playing = true;
        var monitor = new MusicPlaybackMonitor(store, () => true, () => playing, TimeSpan.FromMilliseconds(50));
        monitor.Start();
        await Task.Delay(250);
        playing = false;
        await Task.Delay(150);
        long stopped = store.Read(0, long.MaxValue).Sum(x => x.Duration);
        await Task.Delay(150);
        await monitor.StopAsync();
        check(stopped > 3000 && store.Read(0,long.MaxValue).Sum(x => x.Duration)==stopped,
            "background monitor saves playback and stops accumulating after pause");
        bool active=MusicPlaybackMonitor.DetectPlaying();
        Console.WriteLine("Music audio session probe succeeded; playing=" + active);
    }
}
