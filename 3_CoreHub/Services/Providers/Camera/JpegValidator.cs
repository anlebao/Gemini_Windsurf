namespace VanAn.CoreHub.Services.Providers.Camera;

/// <summary>A2/A3: validate JPEG snapshot — magic bytes + size cap.</summary>
public static class JpegValidator
{
    /// <summary>Snapshot tối đa 2 MB (đủ cho 4K JPEG; > 2 MB coi như bất thường).</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    public static bool IsJpeg(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
}
