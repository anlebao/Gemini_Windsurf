namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): Result of a tunnel/relay health probe against a Cell.
    /// Mirrors ShopInstanceHealthResult shape.
    /// </summary>
    public sealed record CellHealthResult
    {
        public string Status { get; init; } = "Unknown";
        public long LatencyMs { get; init; }
        public DateTime CheckedAt { get; init; } = DateTime.UtcNow;
        public string? ErrorMessage { get; init; }

        public static CellHealthResult Healthy(long latencyMs) => new()
        {
            Status = "Healthy",
            LatencyMs = latencyMs,
            CheckedAt = DateTime.UtcNow
        };

        public static CellHealthResult Down(string error, long latencyMs = 0) => new()
        {
            Status = "Down",
            LatencyMs = latencyMs,
            CheckedAt = DateTime.UtcNow,
            ErrorMessage = error
        };
    }
}
