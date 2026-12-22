using System.Text.RegularExpressions;

namespace PS4SaveViewer.Core.Services;

public static partial class TitleRegionResolver
{
    [GeneratedRegex(@"([A-Z]{4})[-_]?(\d{5})", RegexOptions.IgnoreCase)]
    private static partial Regex TitleIdRegex();

    public static string? NormalizeTitleId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var match = TitleIdRegex().Match(input.Trim().ToUpperInvariant());
        return match.Success ? $"{match.Groups[1].Value}{match.Groups[2].Value}" : null;
    }

    public static (string RegionCode, string RegionDisplay, string DiscRegion) ResolveFromContentId(string? contentId)
    {
        if (string.IsNullOrWhiteSpace(contentId) || contentId.Length < 2)
            return ("UNKNOWN", "Unknown Region", "Unknown");

        string prefix = contentId.Trim().ToUpperInvariant()[..2];
        return prefix switch
        {
            "UP" => ("US", "North America (US)", "R1 (All / Americas)"),
            "EP" => ("EU", "Europe / PAL (EU)", "R2 (Europe / Middle East / AU)"),
            "JP" => ("JP", "Japan (JP)", "R2 (Japan)"),
            "HP" => ("AS", "Asia / HK / TW / SEA (AS)", "R3 (Asia)"),
            "KP" => ("KR", "South Korea (KR)", "R3 (Korea)"),
            "CP" => ("CN", "China (CN)", "R6 / Mainland China"),
            _ => ("UNKNOWN", "Unknown Region", "Unknown")
        };
    }

    public static (string RegionCode, string RegionDisplay, string DiscRegion) ResolveFromTitleIdPrefix(string? titleId)
    {
        var normalized = NormalizeTitleId(titleId);
        if (normalized is null)
            return ("UNKNOWN", "Unknown Region", "Unknown");

        string prefix = normalized[..4];
        return prefix switch
        {
            "PLJM" or "PCJS" or "PLJS" => ("JP", "Japan (JP)", "R2 (Japan)"),
            "PLAS" or "PCAS" => ("AS", "Asia / HK / TW / SEA (AS)", "R3 (Asia)"),
            "PCKS" or "PLKS" => ("KR", "South Korea (KR)", "R3 (Korea)"),
            "PCCS" or "PLCS" => ("CN", "China (CN)", "China"),
            "CUSP" => ("EU", "Europe / PAL (EU)", "R2 (Europe / PAL)"),
            "CUSA" => ("MULTI", "CUSA (US / EU / AS — Region depends on SKU)", "R1 / R2 / R3 (Check Online or Content ID)"),
            _ => ("UNKNOWN", $"Prefix {prefix} (Unknown Region)", "Unknown")
        };
    }

    public static (string RegionCode, string RegionDisplay, string DiscRegion) ResolveFromRegionString(string? regionText)
    {
        if (string.IsNullOrWhiteSpace(regionText))
            return ("UNKNOWN", "Unknown Region", "Unknown");

        string r = regionText.Trim().ToLowerInvariant();

        if (r.Contains("usa") || r.Contains("united states") || r.Contains("america") || r == "us" || r == "na")
            return ("US", "North America (US)", "R1 (All / Americas)");

        if (r.Contains("europe") || r.Contains("uk") || r.Contains("germany") || r.Contains("france") ||
            r.Contains("spain") || r.Contains("italy") || r.Contains("pal") || r.Contains("australia") ||
            r.Contains("russia") || r == "eu")
            return ("EU", "Europe / PAL (EU)", "R2 (Europe / Middle East / AU)");

        if (r.Contains("japan") || r == "jp")
            return ("JP", "Japan (JP)", "R2 (Japan)");

        if (r.Contains("korea") || r == "kr")
            return ("KR", "South Korea (KR)", "R3 (Korea)");

        if (r.Contains("asia") || r.Contains("hong kong") || r.Contains("taiwan") || r.Contains("singapore") || r == "as" || r == "hk")
            return ("AS", "Asia / HK / TW / SEA (AS)", "R3 (Asia)");

        if (r.Contains("china") || r == "cn")
            return ("CN", "China (CN)", "Mainland China");

        return ("UNKNOWN", regionText.Trim(), "Unknown");
    }
}

