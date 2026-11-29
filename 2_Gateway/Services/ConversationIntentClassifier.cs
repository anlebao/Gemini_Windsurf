using VanAn.Shared.Helpers;

namespace VanAn.Gateway.Services
{
    /// <summary>
    /// Interaction Ecosystem I4.5 — deterministic intent routing (task card I4.5, Q-I4.5-2).
    /// Classify nhu cầu khách → chọn catalog (offerings vs products vs stores) trước khi
    /// concierge orchestrate. KHÔNG dùng LLM (giữ deterministic-only pipeline của I3);
    /// keyword lists vi accent-free — query được Normalize (bỏ dấu) trước khi match.
    /// Ambiguous khi không/mixed signal — KHÔNG silent chọn sai flow (T-I8).
    /// </summary>
    public enum ConversationIntent
    {
        /// <summary>Tìm cửa hàng/địa điểm nói chung — không có signal rõ.</summary>
        Ambiguous = 0,
        /// <summary>Nhu cầu mua hàng/đặt món — điều hướng order flow.</summary>
        Order = 1,
        /// <summary>Nhu cầu đặt lịch/dịch vụ hẹn giờ — điều hướng booking flow.</summary>
        Booking = 2,
    }

    public static class ConversationIntentClassifier
    {
        // Accent-free — khớp sau SearchTextNormalizer.Normalize (bỏ dấu + lowercase).
        // Từ đơn quá lỏng ("kham"⊂"khám phá", "xam"⊂"xám", "ca"⊂"ca sĩ") → chỉ giữ
        // cụm từ đủ đặc trưng; ambiguous còn tốt hơn là route sai (T-I8).
        private static readonly string[] BookingSignals =
        [
            "dat lich", "hen", "massage", "massa", "cat toc", "spa", "dat ban",
            "sua chua", "sua xe", "sua may lanh", "di kham", "kham benh", "kham suc khoe",
            "don nha", "don dep", "goi dau", "nail", "lam mong", "bao tri", "ve sinh may lanh",
            "phun xam", "xam hinh", "triet long", "waxing", "tap gym", "gym", "yoga",
            "thue phong", "dat phong", "giat ui", "giat la", "may do", "chup anh",
            "dich thuat", "trong tre", "day kem", "hoc them", "rua xe", "cham soc",
            "cat tia", "uon toc", "nhuom toc", "tam trang", "teeth", "nha khoa"
        ];

        private static readonly string[] OrderSignals =
        [
            "mua", "giao hang", "ship", "dat do an", "dat hang", "dat mon", "mon an",
            "tra sua", "cafe", "ca phe", "banh", "quan ao", "giay", "thuoc", "thuc pham",
            "menu", "con hang", "gia bao nhieu", "com", "pho", "bun", "mi", "lau",
            "nuoc uong", "do uong", "do an", "rau cu", "thit", "hoa qua", "trai cay",
            "dien thoai", "phu kien", "my pham", "sach", "hoa tuoi", "banh kem", "pizza"
        ];

        /// <summary>Chỉ booking-signal → Booking; chỉ order-signal → Order; cả hai hoặc
        /// không signal → Ambiguous (không đoán sai flow — trả cả hai nhóm candidates).</summary>
        public static ConversationIntent Classify(string? query)
        {
            var normalized = SearchTextNormalizer.Normalize(query);
            if (normalized.Length == 0)
                return ConversationIntent.Ambiguous;

            // Word-boundary match — pad hai đầu để signal ở đầu/cuối cũng khớp;
            // tránh substring false-positive ("hen" ⊂ "khen/phen").
            var padded = $" {normalized} ";
            var booking = BookingSignals.Any(s => padded.Contains($" {s} ", StringComparison.Ordinal));
            var order = OrderSignals.Any(s => padded.Contains($" {s} ", StringComparison.Ordinal));

            return (booking, order) switch
            {
                (true, false) => ConversationIntent.Booking,
                (false, true) => ConversationIntent.Order,
                _ => ConversationIntent.Ambiguous
            };
        }
    }
}
