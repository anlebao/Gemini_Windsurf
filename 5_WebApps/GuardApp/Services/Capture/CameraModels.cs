namespace VanAn.GuardApp.Services.Capture;

/// <summary>T2 auth mode — chỉ những gì browser làm được không preflight.</summary>
public enum CameraAuthMode
{
    /// <summary>Camera không cần auth.</summary>
    Anonymous = 0,

    /// <summary>Credential trong query string (?user=&password=) — simple request, không preflight.</summary>
    QueryToken = 1
}

/// <summary>Mã lỗi probe/capture — hiển thị trực tiếp cho owner khi test kết nối.</summary>
public enum CameraProbeCode
{
    Ok = 0,

    /// <summary>Ảnh load được (no-cors) nhưng fetch bị chặn — camera thiếu Access-Control-Allow-Origin.</summary>
    CorsMissing,

    /// <summary>Cả image lẫn fetch đều fail — camera offline/sai IP/port.</summary>
    Unreachable,

    /// <summary>https camera với self-signed cert — browser không cho fetch qua.</summary>
    CertUntrusted,

    /// <summary>http camera trên trang https bị chặn (iOS Safari, strict mixed content).</summary>
    MixedContentBlocked,

    /// <summary>Chrome 142+ chưa cấp quyền local-network access.</summary>
    LnaDenied,

    /// <summary>200 nhưng payload không phải JPEG.</summary>
    InvalidResponse,

    /// <summary>Hết timeout không có phản hồi.</summary>
    Timeout,

    /// <summary>HTTP 401/403 — sai credential hoặc auth mode không hỗ trợ.</summary>
    AuthFailed,

    /// <summary>Nền tảng không hỗ trợ T2 (iOS) hoặc feature bị tắt.</summary>
    UnsupportedPlatform
}

/// <summary>Cấu hình 1 camera — KHÔNG chứa credential (credential ở CredentialVault).</summary>
public sealed record CameraEndpoint(
    string Host,
    int Port,
    string Channel,
    CameraAuthMode Auth,
    string Template);

public sealed record CameraProbeResult(CameraProbeCode Code, long? LatencyMs, string? Detail)
{
    public bool IsOk => Code == CameraProbeCode.Ok;
}

/// <summary>Ok+Jpeg: nguồn trả ảnh trực tiếp (T1/T2). Ok+PhotoKey: nguồn server-side trả R2 key (T3 box) — Jpeg null.</summary>
public sealed record CaptureResult(bool Ok, byte[]? Jpeg, CameraProbeCode? Error, string? Detail, string? PhotoKey = null);

public sealed record CameraCredentials(string User, string Password);

/// <summary>Thông tin nền tảng browser — quyết định T2 có khả dụng không.</summary>
public sealed record CameraSupportInfo(bool IsSecureContext, bool IsIos, string PageScheme);

public sealed record ImageLoadResult(bool Loaded);

public enum FetchOutcome
{
    Ok = 0,

    /// <summary>fetch() reject TypeError — CORS, DNS, refused, LNA… (browser không phân biệt).</summary>
    TypeError,

    /// <summary>AbortController timeout.</summary>
    Timeout,

    /// <summary>Response nhận được nhưng status không OK (>= 400).</summary>
    HttpError
}

public sealed record FetchProbeResult(FetchOutcome Outcome, int? Status, string? ContentType);

public sealed record FetchSnapshotResult(FetchOutcome Outcome, int? Status, string? ContentType, string? Base64);
