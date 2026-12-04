using System.Globalization;

namespace VanAn.ParkingEdge;

/// <summary>1 segment mp4 trong ring buffer — StartUtc parse từ tên file %Y%m%d-%H%M%S.</summary>
public sealed record SegmentFile(string Path, DateTime StartUtc)
{
    /// <summary>Parse "%Y%m%d-%H%M%S" đầu tên file → UTC. Không match → default.</summary>
    public static DateTime ParseStartUtc(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return name.Length >= 15 && DateTime.TryParseExact(
            name[..15], "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
            ? t : default;
    }
}

/// <summary>
/// D2: abstraction quanh thư mục segment — test dùng in-memory, prod dùng filesystem.
/// Layout: {Root}/{cameraId}/{yyyyMMdd}-{HHmmss}.mp4
/// </summary>
public interface ISegmentStore
{
    string Root { get; }
    IReadOnlyList<SegmentFile> List(Guid cameraId);
    Task<long> TotalBytesAsync(Guid cameraId, CancellationToken ct);
    Task DeleteAsync(string path, CancellationToken ct);
    Task<byte[]> ReadAllBytesAsync(string path, CancellationToken ct);
    string TempPath(string name);
    Task WriteAllBytesAsync(string path, byte[] data, CancellationToken ct);

    /// <summary>Tạo thư mục camera nếu chưa có — ffmpeg không tự tạo dir.</summary>
    void EnsureCameraDir(Guid cameraId) { }
}

/// <summary>Filesystem impl — segment nằm local trên box, KHÔNG bao giờ lên cloud trực tiếp.</summary>
public sealed class FileSystemSegmentStore : ISegmentStore
{
    public FileSystemSegmentStore(string root) => Root = root;
    public string Root { get; }

    private string CameraDir(Guid cameraId) => Path.Combine(Root, cameraId.ToString());

    public void EnsureCameraDir(Guid cameraId) => Directory.CreateDirectory(CameraDir(cameraId));

    public IReadOnlyList<SegmentFile> List(Guid cameraId)
    {
        var dir = CameraDir(cameraId);
        if (!Directory.Exists(dir)) return Array.Empty<SegmentFile>();
        return Directory.EnumerateFiles(dir, "*.mp4")
            .Select(p => new SegmentFile(p, SegmentFile.ParseStartUtc(p)))
            .Where(s => s.StartUtc != default)
            .OrderBy(s => s.StartUtc)
            .ToList();
    }

    public Task<long> TotalBytesAsync(Guid cameraId, CancellationToken ct)
    {
        var dir = CameraDir(cameraId);
        if (!Directory.Exists(dir)) return Task.FromResult(0L);
        long total = Directory.EnumerateFiles(dir).Sum(f => new FileInfo(f).Length);
        return Task.FromResult(total);
    }

    public Task DeleteAsync(string path, CancellationToken ct)
    {
        try { File.Delete(path); } catch (IOException) { /* best-effort */ }
        return Task.CompletedTask;
    }

    public async Task<byte[]> ReadAllBytesAsync(string path, CancellationToken ct) =>
        await File.ReadAllBytesAsync(path, ct);

    public string TempPath(string name)
    {
        var dir = Path.Combine(Root, "_tmp");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, name);
    }

    public async Task WriteAllBytesAsync(string path, byte[] data, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, data, ct);
    }
}
