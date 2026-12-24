namespace VanAn.CoreHub.Services.Membership
{
    /// <summary>
    /// HTX Admission Rules (task card: htx_admission_rules — 2026-12-24).
    /// Throw khi approve hồ sơ vi phạm admission rules (blocker) mà không có overrideReason.
    /// ViolationsMessage là tiếng Việt, hiển thị trực tiếp cho người duyệt trên UI.
    /// </summary>
    public sealed class AdmissionRuleViolationException : InvalidOperationException
    {
        public IReadOnlyList<string> Violations { get; }

        public AdmissionRuleViolationException(IReadOnlyList<string> violations)
            : base("Hồ sơ vi phạm điều kiện kết nạp của HTX: " + string.Join(" ", violations))
        {
            Violations = violations;
        }
    }
}
