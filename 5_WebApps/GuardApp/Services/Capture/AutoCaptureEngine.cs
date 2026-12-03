namespace VanAn.GuardApp.Services.Capture;

/// <summary>
/// T1: vote buffer cho auto-capture — detector (OCR/plate detect ở JS, nạp sau) đẩy
/// từng phiếu {plate, confidence}; khi ≥ minVotes cho cùng 1 biển trong window và
/// confidence trung bình ≥ minConfidence → trigger chụp 1 lần rồi reset + cooldown.
/// Pure C# — không phụ thuộc JS.
/// </summary>
public sealed class AutoCaptureEngine
{
    private readonly int _minVotes;
    private readonly double _minConfidence;
    private readonly TimeSpan _window;
    private readonly TimeSpan _cooldown;
    private readonly List<Vote> _votes = new();
    private DateTime? _triggeredAt;

    private sealed record Vote(string Plate, double Confidence, DateTime AtUtc);

    public AutoCaptureEngine(
        int minVotes = 3,
        double minConfidence = 60.0,
        TimeSpan? window = null,
        TimeSpan? cooldown = null)
    {
        _minVotes = minVotes;
        _minConfidence = minConfidence;
        _window = window ?? TimeSpan.FromSeconds(4);
        _cooldown = cooldown ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>Biển vừa trigger (null nếu chưa có).</summary>
    public string? CandidatePlate { get; private set; }

    /// <summary>
    /// Nạp 1 phiếu detect. Trả true đúng 1 lần khi đủ điều kiện trigger —
    /// caller nên chụp ảnh ngay khi nhận true.
    /// </summary>
    public bool AddVote(string plateNormalized, double confidence, DateTime atUtc)
    {
        if (string.IsNullOrWhiteSpace(plateNormalized)) return false;

        _votes.RemoveAll(v => atUtc - v.AtUtc > _window);

        // Cooldown sau trigger trước — tránh bắn liên tiếp cùng 1 xe.
        if (_triggeredAt is { } t && atUtc - t < _cooldown)
            return false;

        var plate = plateNormalized.Trim().ToUpperInvariant();
        _votes.Add(new Vote(plate, confidence, atUtc));

        var group = _votes
            .GroupBy(v => v.Plate)
            .OrderByDescending(g => g.Count())
            .First();

        if (group.Count() < _minVotes ||
            group.Average(v => v.Confidence) < _minConfidence)
            return false;

        CandidatePlate = group.Key;
        _votes.Clear();
        _triggeredAt = atUtc;
        return true;
    }

    /// <summary>Reset thủ công (xe mới vào khung / guard bấm chụp tay).</summary>
    public void Reset()
    {
        _votes.Clear();
        CandidatePlate = null;
    }
}
