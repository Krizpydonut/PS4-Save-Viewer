using System.Text;
using System.Text.Json;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public static class SaveExporter
{
    public static string BuildTextSummary(SaveItem item)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Game Name:       {item.GameName}");
        sb.AppendLine($"Title ID:        {item.TitleId}");
        sb.AppendLine($"Region:          {item.RegionDisplay}");
        sb.AppendLine($"Disc Region:     {item.DiscRegionCode}");
        if (!string.IsNullOrWhiteSpace(item.ContentId))
            sb.AppendLine($"Content ID:      {item.ContentId}");
        if (!string.IsNullOrWhiteSpace(item.LatestPatchVersion))
            sb.AppendLine($"Latest Patch:    {item.LatestPatchVersion}");
        sb.AppendLine($"Format:          {item.FormatLabel}");
        sb.AppendLine($"Account ID:      {item.AccountId} ({item.AccountIdSource})");
        sb.AppendLine($"Save Slot/Dir:   {item.SaveDirectoryName}");
        if (!string.IsNullOrWhiteSpace(item.Subtitle))
            sb.AppendLine($"Subtitle:        {item.Subtitle}");
        if (!string.IsNullOrWhiteSpace(item.Detail))
            sb.AppendLine($"Detail:          {item.Detail}");
        sb.AppendLine($"Total Size:      {item.FormattedSize} ({item.TotalSizeBytes:N0} bytes)");
        sb.AppendLine($"Last Modified:   {item.LastModifiedLocal}");
        sb.AppendLine($"Metadata Source: {item.MetadataSource}");
        sb.AppendLine($"Path:            {item.SavePath}");
        return sb.ToString();
    }

    public static void ExportJson(string outputPath, IEnumerable<SaveItem> items)
    {
        var dto = items.Select(i => new
        {
            i.TitleId,
            i.GameName,
            i.Subtitle,
            i.Detail,
            i.RegionCode,
            i.RegionDisplay,
            i.DiscRegionCode,
            i.ContentId,
            i.LatestPatchVersion,
            Format = i.FormatLabel,
            i.AccountId,
            i.AccountIdSource,
            i.SaveDirectoryName,
            i.TotalSizeBytes,
            i.FormattedSize,
            i.LastModifiedLocal,
            i.MetadataSource,
            i.SavePath,
            SfoParameters = i.SfoDocument?.Entries.Select(e => new
            {
                e.Key,
                Format = e.FormatName,
                e.Length,
                Value = e.DisplayValue
            }),
            SealedKey = i.SealedKey is null ? null : new
            {
                i.SealedKey.Magic,
                i.SealedKey.IsValidMagic,
                i.SealedKey.FileSize,
                i.SealedKey.VersionOrFlagsHex,
                i.SealedKey.IvHex,
                i.SealedKey.EncryptedKeyHex,
                i.SealedKey.DigestHex
            }
        });

        string json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputPath, json, Encoding.UTF8);
    }

    public static void ExportCsv(string outputPath, IEnumerable<SaveItem> items)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TitleId,GameName,RegionCode,RegionDisplay,ContentId,Format,AccountId,SaveSlot,Subtitle,SizeBytes,LastModified,Path");

        foreach (var i in items)
        {
            sb.AppendLine(string.Join(",",
                Csv(i.TitleId),
                Csv(i.GameName),
                Csv(i.RegionCode),
                Csv(i.RegionDisplay),
                Csv(i.ContentId ?? ""),
                Csv(i.FormatLabel),
                Csv(i.AccountId),
                Csv(i.SaveDirectoryName),
                Csv(i.Subtitle),
                i.TotalSizeBytes,
                Csv(i.LastModifiedLocal),
                Csv(i.SavePath)));
        }

        File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
    }

    private static string Csv(string value)
    {
        string escaped = value.Replace("\"", "\"\"");
        return $"\"{escaped}\"";
    }
}

