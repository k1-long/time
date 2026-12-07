using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using TimeFlow.Infrastructure.Persistence;

namespace TimeFlow.Infrastructure.Windows;

public sealed class MusicPlaybackMonitor(MusicPlaybackStore store, Func<bool> available,
    Func<bool>? detectPlaying = null, TimeSpan? samplePeriod = null)
{
    private readonly CancellationTokenSource stop = new();
    private Task? worker;
    public string? Error { get; private set; }
    public bool Playing { get; private set; }

    public static bool DetectPlaying()
    {
        using var enumerator = new MMDeviceEnumerator();
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        bool playing = false;
        foreach (var device in devices)
        {
            using (device)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    using var session = sessions[i];
                    if (session.State != AudioSessionState.AudioSessionStateActive || session.IsSystemSoundsSession) continue;
                    try
                    {
                        using var process = Process.GetProcessById((int)session.GetProcessID);
                        if (process.ProcessName.Equals("cloudmusic", StringComparison.OrdinalIgnoreCase)) playing = true;
                    }
                    catch (ArgumentException) { }
                }
            }
        }
        return playing;
    }

    public void Start() => worker ??= Task.Run(Run);

    private async Task Run()
    {
        using var timer = new PeriodicTimer(samplePeriod ?? TimeSpan.FromSeconds(2));
        long previousTick = 0, start = 0, duration = 0;
        DateTimeOffset previousWall = default;
        string? id = null;
        bool previousPlaying = false;
        try
        {
            while (await timer.WaitForNextTickAsync(stop.Token))
            {
                try
                {
                    bool canObserve = available();
                    bool nowPlaying = canObserve && (detectPlaying ?? DetectPlaying)();
                    long tick = Environment.TickCount64;
                    var wall = DateTimeOffset.UtcNow;
                    long delta = tick - previousTick;
                    bool continuous = delta is > 0 and <= 5000 &&
                        Math.Abs((wall - previousWall).TotalMilliseconds - delta) <= 2000;
                    if (canObserve && previousPlaying && continuous)
                    {
                        if (id is null) { id = Guid.NewGuid().ToString("N"); start = previousWall.ToUnixTimeMilliseconds(); duration = 0; }
                        duration += delta;
                        store.Save(id, start, duration);
                    }
                    if (!nowPlaying || !continuous) id = null;
                    previousPlaying = nowPlaying;
                    Playing = nowPlaying;
                    previousTick = tick;
                    previousWall = wall;
                    Error = null;
                }
                catch
                {
                    previousPlaying = false;
                    Playing = false;
                    id = null;
                    Error = "后台音乐检测或保存失败，正在重试。";
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    public async Task StopAsync()
    {
        stop.Cancel();
        if (worker is not null) await worker;
        stop.Dispose();
    }
}
