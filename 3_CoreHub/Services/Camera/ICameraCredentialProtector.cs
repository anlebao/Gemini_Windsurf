namespace VanAn.CoreHub.Services.Camera;

/// <summary>A4: mã hoá credential camera bằng DataProtection — không plaintext ở DB.</summary>
public interface ICameraCredentialProtector
{
    /// <summary>null/empty input → null (camera không cần credential).</summary>
    string? Protect(string? plaintext);

    /// <summary>null/empty input → null. Cipher hỏng → CameraCredentialException.</summary>
    string? Unprotect(string? cipher);
}

public sealed class CameraCredentialException : Exception
{
    public CameraCredentialException(string message, Exception? inner = null)
        : base(message, inner) { }
}
