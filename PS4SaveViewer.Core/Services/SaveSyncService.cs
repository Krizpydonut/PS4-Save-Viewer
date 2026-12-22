using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public enum SaveSyncStatus
{
    None,
    Synced,
    NewerOnPs4,
    NewerOnPc,
    NotBackedUp
}

public sealed record SaveSyncInfo(
    SaveSyncStatus Status,
    string BadgeText,
    string DetailText);

public static class SaveSyncService
{
    public static Dictionary<string, SaveSyncInfo> CompareWithBackupFolder(
        IEnumerable<SaveItem> activeSaves,
        string pcBackupFolder,
        TitleLookupService lookup)
    {
        var scanner = new SaveScannerService(lookup);
        var localBackups = scanner.ScanPaths(new[] { pcBackupFolder });

        var byCompositeKey = new Dictionary<string, List<SaveItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var local in localBackups)
        {
            string key = BuildSlotKey(local);
            if (!byCompositeKey.TryGetValue(key, out var list))
            {
                list = new List<SaveItem>();
                byCompositeKey[key] = list;
            }
            list.Add(local);
        }

        var results = new Dictionary<string, SaveSyncInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var save in activeSaves)
        {
            string key = BuildSlotKey(save);
            if (!byCompositeKey.TryGetValue(key, out var matches) || matches.Count == 0)
            {
                results[save.Id] = new SaveSyncInfo(
                    SaveSyncStatus.NotBackedUp,
                    "NOT ON PC",
                    $"No matching backup found in '{pcBackupFolder}'.");
                continue;
            }

            var sizeMatch = matches.FirstOrDefault(m => FilesMatchByPathAndSize(save, m));
            if (sizeMatch is not null)
            {
                results[save.Id] = new SaveSyncInfo(
                    SaveSyncStatus.Synced,
                    "BACKED UP",
                    $"Matches PC backup files & sizes ({sizeMatch.Files.Count} file(s), {sizeMatch.FormattedSize}) • PC: {sizeMatch.LastModifiedLocal}.");
                continue;
            }

            var latestLocal = matches.OrderByDescending(m => m.LastModifiedUtc).First();

            if (save.LastModifiedUtc == DateTime.MinValue || latestLocal.LastModifiedUtc == DateTime.MinValue)
            {
                results[save.Id] = new SaveSyncInfo(
                    SaveSyncStatus.Synced,
                    "IN BACKUP",
                    $"Found in PC backup ({latestLocal.SavePath}).");
                continue;
            }

            // FTP LIST timestamps have 1-minute resolution; treat differences <= 2 minutes as synced
            double diffSeconds = (save.LastModifiedUtc - latestLocal.LastModifiedUtc).TotalSeconds;
            if (Math.Abs(diffSeconds) <= 120)
            {
                results[save.Id] = new SaveSyncInfo(
                    SaveSyncStatus.Synced,
                    "BACKED UP",
                    $"Matches PC backup ({latestLocal.LastModifiedLocal}).");
            }
            else if (diffSeconds > 120)
            {
                results[save.Id] = new SaveSyncInfo(
                    SaveSyncStatus.NewerOnPs4,
                    save.IsRemoteFtp ? "NEWER ON PS4" : "NEWER HERE",
                    $"Current save ({save.LastModifiedLocal}, {save.FormattedSize}) is newer than PC backup ({latestLocal.LastModifiedLocal}, {latestLocal.FormattedSize}).");
            }
            else
            {
                results[save.Id] = new SaveSyncInfo(
                    SaveSyncStatus.NewerOnPc,
                    "NEWER ON PC",
                    $"PC backup ({latestLocal.LastModifiedLocal}, {latestLocal.FormattedSize}) is newer than this save ({save.LastModifiedLocal}, {save.FormattedSize}).");
            }
        }

        return results;
    }

    private static bool FilesMatchByPathAndSize(SaveItem a, SaveItem b)
    {
        var mapA = BuildFileSizeMap(a.Files);
        var mapB = BuildFileSizeMap(b.Files);
        if (mapA.Count == 0 || mapA.Count != mapB.Count)
            return false;

        foreach (var (path, size) in mapA)
        {
            if (!mapB.TryGetValue(path, out long otherSize) || otherSize != size)
                return false;
        }
        return true;
    }

    private static Dictionary<string, long> BuildFileSizeMap(IEnumerable<SaveFileEntry> files)
    {
        var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            string norm = f.RelativePath.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(norm) || norm.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
                continue;
            map[norm] = f.SizeBytes;
        }
        return map;
    }

    private static string BuildSlotKey(SaveItem save)
    {
        string title = (save.TitleId ?? "UNKNOWN").Trim().ToUpperInvariant();
        string slot = (save.SaveDirectoryName ?? string.Empty).Trim().ToUpperInvariant();
        return $"{title}|{slot}";
    }
}
