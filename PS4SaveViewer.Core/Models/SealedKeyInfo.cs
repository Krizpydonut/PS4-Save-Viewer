namespace PS4SaveViewer.Core.Models;

public sealed class SealedKeyInfo
{
    public long FileSize { get; init; }
    public string Magic { get; init; } = string.Empty;
    public bool IsValidMagic { get; init; }
    public ulong VersionOrFlags { get; init; }
    public string VersionOrFlagsHex { get; init; } = string.Empty;
    public string IvHex { get; init; } = string.Empty;
    public string EncryptedKeyHex { get; init; } = string.Empty;
    public string? DigestHex { get; init; }
    public string LayoutNote { get; init; } = string.Empty;
}

