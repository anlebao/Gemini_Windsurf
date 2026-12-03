using Microsoft.AspNetCore.DataProtection;

namespace VanAn.CoreHub.Services.Camera;

/// <summary>DataProtection purpose cố định — purpose khác không unprotect được.</summary>
public class CameraCredentialProtector : ICameraCredentialProtector
{
    public const string Purpose = "vanan-parking-camera-v1";

    private readonly IDataProtector _protector;

    public CameraCredentialProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
    }

    public string? Protect(string? plaintext) =>
        string.IsNullOrEmpty(plaintext) ? null : _protector.Protect(plaintext);

    public string? Unprotect(string? cipher)
    {
        if (string.IsNullOrEmpty(cipher)) return null;
        try
        {
            return _protector.Unprotect(cipher);
        }
        catch (Exception ex)
        {
            throw new CameraCredentialException("Camera credential is corrupted or was protected with a different key.", ex);
        }
    }
}
