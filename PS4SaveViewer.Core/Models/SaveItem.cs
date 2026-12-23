namespace PS4SaveViewer.Core.Models;

public enum SaveFormat
{
    Decrypted,
    EncryptedUsb,
    ParamSfoOnly,
    SealedKeyOnly,
    Ps4Ftp,
    Ps4FakeUsbDecrypted,
    Ps4FakeUsbEncrypted
}

public sealed class SaveFileEntry
{
    public required string RelativePath { get; init; }
    public required string FullPath { get; init; }
    public long SizeBytes { get; init; }
    public DateTime LastModifiedUtc { get; init; }

    public string FormattedSize => FormatSize(SizeBytes);
    public string LastModifiedLocal => LastModifiedUtc == DateTime.MinValue
        ? "-"
        : LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F2} MB";
        double gb = mb / 1024.0;
        return $"{gb:F2} GB";
    }
}

public sealed class SaveItem
{
    public required string Id { get; init; }
    public SaveFormat Format { get; init; }
    public string TitleId { get; set; } = "UNKNOWN";
    public string GameName { get; set; } = "Unknown Title";
    public string SfoMainTitle { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string RegionCode { get; set; } = "UNKNOWN";
    public string RegionDisplay { get; set; } = "Unknown Region";
    public string DiscRegionCode { get; set; } = "Unknown";
    public string? ContentId { get; set; }
    public string? LatestPatchVersion { get; set; }
    public string MetadataSource { get; set; } = "Local";

    public string AccountId { get; set; } = string.Empty;
    public string AccountIdSource { get; set; } = "Unknown";
    public string SaveDirectoryName { get; set; } = string.Empty;

    public long TotalSizeBytes { get; set; }
    public DateTime LastModifiedUtc { get; set; }

    public required string SavePath { get; init; }
    public string? RemoteHost { get; init; }
    public int RemotePort { get; init; }
    public string? RemotePath { get; init; }
    public string? ParamSfoPath { get; init; }
    public string? IconPath { get; set; }
    public string? SealedKeyPath { get; init; }
    public string? ContainerPath { get; init; }

    public SfoDocument? SfoDocument { get; init; }
    public SealedKeyInfo? SealedKey { get; init; }
    public List<SaveFileEntry> Files { get; init; } = new();
    public string Notes { get; set; } = string.Empty;

    public string FormatLabel => Format switch
    {
        SaveFormat.Decrypted => "Decrypted Save",
        SaveFormat.EncryptedUsb => "Encrypted USB Save",
        SaveFormat.ParamSfoOnly => "PARAM.SFO Only",
        SaveFormat.SealedKeyOnly => "Sealed Key (.bin)",
        SaveFormat.Ps4Ftp => "PS4 HDD (FTP)",
        SaveFormat.Ps4FakeUsbDecrypted => "Fake USB (Decrypted)",
        SaveFormat.Ps4FakeUsbEncrypted => "Fake USB (Encrypted)",
        _ => "Unknown"
    };

    public string FormatBadge => Format switch
    {
        SaveFormat.Decrypted => "DECRYPTED",
        SaveFormat.EncryptedUsb => "ENCRYPTED",
        SaveFormat.ParamSfoOnly => "SFO",
        SaveFormat.SealedKeyOnly => "KEY .BIN",
        SaveFormat.Ps4Ftp => "PS4 HDD",
        SaveFormat.Ps4FakeUsbDecrypted => "FAKE USB",
        SaveFormat.Ps4FakeUsbEncrypted => "FAKE USB",
        _ => "UNKNOWN"
    };

    public bool IsEncrypted => Format is SaveFormat.EncryptedUsb or SaveFormat.SealedKeyOnly or SaveFormat.Ps4Ftp or SaveFormat.Ps4FakeUsbEncrypted;

    public bool IsRemoteFtp => Format is SaveFormat.Ps4Ftp or SaveFormat.Ps4FakeUsbDecrypted or SaveFormat.Ps4FakeUsbEncrypted;

    public bool CanSendToFakeUsb => Format == SaveFormat.Decrypted && Directory.Exists(SavePath);

    public bool CanDownloadFromPs4 => IsRemoteFtp && !string.IsNullOrWhiteSpace(RemoteHost) && !string.IsNullOrWhiteSpace(RemotePath);

    public bool CanDecryptWithPayload => Format == SaveFormat.Ps4Ftp && !string.IsNullOrWhiteSpace(RemoteHost) && !string.IsNullOrWhiteSpace(RemotePath);

    public bool CanDelete => Format != SaveFormat.Ps4Ftp;

    public string FormattedSize => SaveFileEntry.FormatSize(TotalSizeBytes);

    public string LastModifiedLocal => LastModifiedUtc == DateTime.MinValue
        ? "-"
        : LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    public string DisplayTitle => string.IsNullOrWhiteSpace(GameName) ? TitleId : GameName;

    public string DisplaySubtitle
    {
        get
        {
            bool hasSfoTitle = !string.IsNullOrWhiteSpace(SfoMainTitle) &&
                               !string.Equals(SfoMainTitle, GameName, StringComparison.OrdinalIgnoreCase);

            if (hasSfoTitle && !string.IsNullOrWhiteSpace(Subtitle) &&
                !string.Equals(SfoMainTitle, Subtitle, StringComparison.OrdinalIgnoreCase))
            {
                return $"{SfoMainTitle} • {Subtitle}";
            }

            if (!string.IsNullOrWhiteSpace(Subtitle))
                return Subtitle;

            if (hasSfoTitle)
                return SfoMainTitle;

            return !string.IsNullOrWhiteSpace(SaveDirectoryName)
                ? $"Slot: {SaveDirectoryName}"
                : FormatLabel;
        }
    }
}

