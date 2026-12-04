using System.Diagnostics;

namespace VanAn.ParkingEdge;

/// <summary>
/// D2: abstraction quanh process ffmpeg — test fake được (không chạy ffmpeg thật).
/// </summary>
public interface IRecorderProcess : IDisposable
{
    bool HasExited { get; }
    int ExitCode { get; }
    Task<int> WaitForExitAsync(CancellationToken ct);
    void Kill();
}

public interface IRecorderProcessRunner
{
    IRecorderProcess Start(string fileName, string args);
}

/// <summary>D2: tuỳ chọn recorder — đọc từ Edge:* config, default rẻ/ít tốn.</summary>
public sealed class RecorderOptions
{
    /// <summary>Đường dẫn ffmpeg binary.</summary>
    public string FfmpegPath { get; init; } = "ffmpeg";
    /// <summary>Độ dài 1 segment trong ring buffer (giây).</summary>
    public int SegmentSeconds { get; init; } = 30;
    /// <summary>Chu kỳ watchdog kiểm tra process chết (giây).</summary>
    public int WatchdogSeconds { get; init; } = 10;
    /// <summary>Delay tối thiểu giữa 2 lần respawn cùng camera (giây) — backoff crash-loop.</summary>
    public int RestartDelaySeconds { get; init; } = 10;
    /// <summary>Retention ring buffer (giờ) — segment cũ hơn bị janitor xoá.</summary>
    public int RetentionHours { get; init; } = 72;
    /// <summary>Cap tổng dung lượng segment/camera (MB). 0 = không cap (chỉ retention).</summary>
    public int MaxStorageMb { get; init; }
    /// <summary>Chu kỳ janitor sweep (phút).</summary>
    public int JanitorSweepMinutes { get; init; } = 15;
}

/// <summary>Wrapper System.Diagnostics.Process — stderr đọc async tránh deadlock buffer.</summary>
internal sealed class FfmpegProcess : IRecorderProcess
{
    private readonly Process _process;
    private readonly Task _stderrDrain;

    public FfmpegProcess(Process process, Task stderrDrain)
    {
        _process = process;
        _stderrDrain = stderrDrain;
    }

    public bool HasExited => _process.HasExited;
    public int ExitCode => _process.HasExited ? _process.ExitCode : -1;

    public async Task<int> WaitForExitAsync(CancellationToken ct)
    {
        await _process.WaitForExitAsync(ct);
        await _stderrDrain;
        return _process.ExitCode;
    }

    public void Kill()
    {
        try { _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* already exited */ }
    }

    public void Dispose() => _process.Dispose();
}

/// <summary>Spawn ffmpeg thật trên box (Windows/Linux đều dùng PATH hoặc Edge:FfmpegPath).</summary>
public sealed class FfmpegProcessRunner(ILogger<FfmpegProcessRunner> logger) : IRecorderProcessRunner
{
    public IRecorderProcess Start(string fileName, string args)
    {
        var psi = new ProcessStartInfo(fileName, args)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start {fileName}");

        // Drain stderr — ffmpeg -nostdin log ra stderr; không đọc → buffer đầy → deadlock.
        var stderrDrain = Task.Run(async () =>
        {
            var line = await process.StandardError.ReadLineAsync();
            while (line is not null)
            {
                logger.LogDebug("ffmpeg[{Pid}]: {Line}", process.Id, line);
                line = await process.StandardError.ReadLineAsync();
            }
        });

        return new FfmpegProcess(process, stderrDrain);
    }
}
