namespace PS4SaveViewer.Core.Models;

public sealed class TitleMetadata
{
    public required string TitleId { get; set; }
    public string GameName { get; set; } = "Unknown PS4 Title";
    public string RegionCode { get; set; } = "UNKNOWN";
    public string RegionDisplay { get; set; } = "Unknown Region";
    public string DiscRegionCode { get; set; } = "Unknown";
    public string? ContentId { get; set; }
    public string? LatestPatchVersion { get; set; }
    public string? IconUrl { get; set; }
    public string? CachedIconPath { get; set; }
    public string Source { get; set; } = "Title ID Prefix";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

