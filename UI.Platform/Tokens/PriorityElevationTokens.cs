namespace VanAn.UI.Platform.Tokens
{
    /// <summary>
    /// PR2C §4.1: VanAn Priority premium elevation palette — C# constants là
    /// SINGLE SOURCE OF TRUTH. <c>PriorityElevationScope</c> render các giá trị này
    /// thành CSS custom properties (--vanan-priority-*); scoped CSS chỉ consume var(),
    /// không duplicate palette. KHÔNG reuse tenant ThemeType.Premium — scope độc lập.
    /// </summary>
    public static class PriorityElevationTokens
    {
        /// <summary>Nền chính — đen sâu.</summary>
        public const string Background = "#0A0A0A";
        /// <summary>Surface card/panel.</summary>
        public const string Surface = "#141414";
        /// <summary>Surface nổi (raised cards, membership card).</summary>
        public const string SurfaceRaised = "#1D1A12";
        /// <summary>Viền vàng tối tinh tế.</summary>
        public const string Border = "#3A321E";
        /// <summary>Accent vàng kim — CTA, tier badge, QR frame.</summary>
        public const string Accent = "#D4AF37";
        /// <summary>Accent sáng — highlight, hover accent text.</summary>
        public const string AccentSoft = "#F0E68C";
        /// <summary>Text chính — trắng ấm.</summary>
        public const string TextPrimary = "#F8F5EA";
        /// <summary>Text phụ — muted warm gray.</summary>
        public const string TextSecondary = "#C7C0AA";
        public const string Success = "#8CCB9B";
        public const string Warning = "#E4C56A";
        public const string Error = "#E98A8A";
        /// <summary>Bo góc card/panel trong scope.</summary>
        public const string RadiusCard = "1rem";
        /// <summary>Shadow cho raised surface.</summary>
        public const string ShadowRaised = "0 12px 32px rgba(0,0,0,.45)";
        /// <summary>Display font cho heading/greeting trong scope.</summary>
        public const string FontDisplay = "Georgia, 'Times New Roman', serif";
    }
}
