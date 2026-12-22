using System.Text.RegularExpressions;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public sealed partial class SaveScannerService
{
    [GeneratedRegex(@"^[0-9a-fA-F]{8,16}$")]
    private static partial Regex HexAccountFolderRegex();

    private readonly TitleLookupService _lookup;

    public SaveScannerService(TitleLookupService lookup)
    {
        _lookup = lookup;
    }

    public List<SaveItem> ScanPaths(IEnumerable<string> inputPaths)
    {
        var results = new List<SaveItem>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawPath in inputPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath)) continue;
            string fullPath = Path.GetFullPath(rawPath);

            if (File.Exists(fullPath))
            {
                TryAddFileItem(fullPath, results, seenIds);
            }
            else if (Directory.Exists(fullPath))
            {
                ScanDirectoryRecursive(fullPath, results, seenIds);
            }
        }

        return results
            .OrderBy(s => s.GameName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.TitleId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.SaveDirectoryName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void ScanDirectoryRecursive(string dirPath, List<SaveItem> results, HashSet<string> seenIds)
    {
        // 1. Check if this folder itself is a decrypted save directory (has sce_sys/param.sfo or param.sfo)
        string sceSysSfo = Path.Combine(dirPath, "sce_sys", "param.sfo");
        string directSfo = Path.Combine(dirPath, "param.sfo");

        if (File.Exists(sceSysSfo))
        {
            TryAddDecryptedSaveFolder(dirPath, sceSysSfo, results, seenIds);
            return;
        }

        if (File.Exists(directSfo) && !string.Equals(Path.GetFileName(dirPath), "sce_sys", StringComparison.OrdinalIgnoreCase))
        {
            TryAddDecryptedSaveFolder(dirPath, directSfo, results, seenIds);
            return;
        }

        // 2. Check for encrypted USB save files (.bin sealed keys) in this folder
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(dirPath);
        }
        catch
        {
            return;
        }

        foreach (string file in files)
        {
            if (file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) &&
                SealedKeyParser.LooksLikeSealedKeyFile(file))
            {
                TryAddEncryptedSavePair(file, results, seenIds);
            }
        }

        // 3. Recurse into subdirectories
        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(dirPath);
        }
        catch
        {
            return;
        }

        foreach (string subDir in subDirs)
        {
            string name = Path.GetFileName(subDir);
            if (name.StartsWith("$", StringComparison.Ordinal) ||
                string.Equals(name, "System Volume Information", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ScanDirectoryRecursive(subDir, results, seenIds);
        }
    }

    private void TryAddFileItem(string filePath, List<SaveItem> results, HashSet<string> seenIds)
    {
        string fileName = Path.GetFileName(filePath);
        string dir = Path.GetDirectoryName(filePath) ?? string.Empty;

        if (string.Equals(fileName, "param.sfo", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(Path.GetFileName(dir), "sce_sys", StringComparison.OrdinalIgnoreCase))
            {
                string? saveRoot = Path.GetDirectoryName(dir);
                if (!string.IsNullOrEmpty(saveRoot))
                {
                    TryAddDecryptedSaveFolder(saveRoot, filePath, results, seenIds);
                    return;
                }
            }

            TryAddDecryptedSaveFolder(dir, filePath, results, seenIds, sfoOnlyIfEmpty: true);
            return;
        }

        if (fileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) &&
            SealedKeyParser.LooksLikeSealedKeyFile(filePath))
        {
            TryAddEncryptedSavePair(filePath, results, seenIds);
            return;
        }

        string pairedBin = filePath + ".bin";
        if (File.Exists(pairedBin) && SealedKeyParser.LooksLikeSealedKeyFile(pairedBin))
        {
            TryAddEncryptedSavePair(pairedBin, results, seenIds);
        }
    }

    private void TryAddDecryptedSaveFolder(
        string saveRoot,
        string sfoPath,
        List<SaveItem> results,
        HashSet<string> seenIds,
        bool sfoOnlyIfEmpty = false)
    {
        string id = $"DEC:{Path.GetFullPath(saveRoot)}";
        if (!seenIds.Add(id)) return;

        SfoDocument sfo;
        try
        {
            sfo = SfoParser.Parse(sfoPath);
        }
        catch (Exception ex)
        {
            results.Add(new SaveItem
            {
                Id = id,
                Format = SaveFormat.ParamSfoOnly,
                SavePath = saveRoot,
                ParamSfoPath = sfoPath,
                GameName = Path.GetFileName(saveRoot),
                TitleId = InferTitleIdFromPath(saveRoot) ?? "UNKNOWN",
                Notes = $"Failed to parse PARAM.SFO: {ex.Message}"
            });
            return;
        }

        var files = CollectDirectoryFiles(saveRoot);
        long totalSize = files.Sum(f => f.SizeBytes);
        DateTime lastModified = files.Count > 0 ? files.Max(f => f.LastModifiedUtc) : File.GetLastWriteTimeUtc(sfoPath);

        string? iconPath = new[]
        {
            Path.Combine(saveRoot, "sce_sys", "icon0.png"),
            Path.Combine(saveRoot, "icon0.png")
        }.FirstOrDefault(File.Exists);

        string titleId = sfo.TitleId ?? InferTitleIdFromPath(saveRoot) ?? "UNKNOWN";
        string? pathAccountId = InferAccountIdFromPath(saveRoot);
        string? sfoAccountId = sfo.AccountIdHex;

        string accountId;
        string accountSource;
        if (!string.IsNullOrEmpty(sfoAccountId) && !string.IsNullOrEmpty(pathAccountId))
        {
            accountId = sfoAccountId;
            accountSource = string.Equals(sfoAccountId, pathAccountId, StringComparison.OrdinalIgnoreCase)
                ? "PARAM.SFO & Folder Path"
                : $"PARAM.SFO (Folder: {pathAccountId})";
        }
        else if (!string.IsNullOrEmpty(sfoAccountId))
        {
            accountId = sfoAccountId;
            accountSource = "PARAM.SFO";
        }
        else if (!string.IsNullOrEmpty(pathAccountId))
        {
            accountId = pathAccountId;
            accountSource = "Folder Path";
        }
        else
        {
            accountId = "Not specified";
            accountSource = "Unavailable";
        }

        bool isSfoOnly = sfoOnlyIfEmpty && files.Count <= 1;
        string saveDirName = !string.IsNullOrWhiteSpace(sfo.SaveDataDirectory)
            ? sfo.SaveDataDirectory!
            : Path.GetFileName(saveRoot);

        var item = new SaveItem
        {
            Id = id,
            Format = isSfoOnly ? SaveFormat.ParamSfoOnly : SaveFormat.Decrypted,
            TitleId = titleId,
            GameName = sfo.MainTitle ?? titleId,
            SfoMainTitle = sfo.MainTitle ?? string.Empty,
            Subtitle = sfo.SubTitle ?? string.Empty,
            Detail = sfo.Detail ?? string.Empty,
            AccountId = accountId,
            AccountIdSource = accountSource,
            SaveDirectoryName = saveDirName,
            TotalSizeBytes = totalSize,
            LastModifiedUtc = lastModified,
            SavePath = saveRoot,
            ParamSfoPath = sfoPath,
            IconPath = iconPath,
            SfoDocument = sfo,
            Files = files,
            Notes = isSfoOnly
                ? "Standalone PARAM.SFO metadata file."
                : "Decrypted PS4 save folder (PARAM.SFO and save payload are readable)."
        };

        var meta = _lookup.LookupLocal(titleId);
        TitleLookupService.ApplyMetadataToSave(item, meta);

        results.Add(item);
    }

    private void TryAddEncryptedSavePair(string binPath, List<SaveItem> results, HashSet<string> seenIds)
    {
        string dir = Path.GetDirectoryName(binPath) ?? string.Empty;
        string binFileName = Path.GetFileName(binPath);
        string baseName = binFileName[..^4]; // strip .bin
        string containerPath = Path.Combine(dir, baseName);
        bool hasContainer = File.Exists(containerPath);

        string id = $"ENC:{Path.GetFullPath(binPath)}";
        if (!seenIds.Add(id)) return;

        var sealedKey = SealedKeyParser.Parse(binPath);
        var files = new List<SaveFileEntry>();

        if (hasContainer)
        {
            var cInfo = new FileInfo(containerPath);
            files.Add(new SaveFileEntry
            {
                RelativePath = baseName,
                FullPath = containerPath,
                SizeBytes = cInfo.Length,
                LastModifiedUtc = cInfo.LastWriteTimeUtc
            });
        }

        var bInfo = new FileInfo(binPath);
        files.Add(new SaveFileEntry
        {
            RelativePath = binFileName,
            FullPath = binPath,
            SizeBytes = bInfo.Length,
            LastModifiedUtc = bInfo.LastWriteTimeUtc
        });

        string titleId = InferTitleIdFromPath(dir) ?? "UNKNOWN";
        string? accountId = InferAccountIdFromPath(dir);

        var item = new SaveItem
        {
            Id = id,
            Format = hasContainer ? SaveFormat.EncryptedUsb : SaveFormat.SealedKeyOnly,
            TitleId = titleId,
            GameName = titleId,
            AccountId = accountId ?? "Unknown",
            AccountIdSource = accountId is not null ? "Folder Path" : "Unavailable",
            SaveDirectoryName = baseName,
            TotalSizeBytes = files.Sum(f => f.SizeBytes),
            LastModifiedUtc = files.Max(f => f.LastModifiedUtc),
            SavePath = dir,
            SealedKeyPath = binPath,
            ContainerPath = hasContainer ? containerPath : null,
            SealedKey = sealedKey,
            Files = files,
            Notes = hasContainer
                ? "Encrypted PS4 USB save container (PFS encrypted with pfsSKKey). Internal PARAM.SFO and icon0.png cannot be read without PS4 hardware key decryption; Title ID, Region, Account ID, and Sealed Key metadata are extracted directly."
                : "Sealed key (.bin) file without its matching encrypted save container file."
        };

        var meta = _lookup.LookupLocal(titleId);
        TitleLookupService.ApplyMetadataToSave(item, meta);

        results.Add(item);
    }

    private static List<SaveFileEntry> CollectDirectoryFiles(string root)
    {
        var list = new List<SaveFileEntry>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                list.Add(new SaveFileEntry
                {
                    RelativePath = Path.GetRelativePath(root, file),
                    FullPath = file,
                    SizeBytes = info.Length,
                    LastModifiedUtc = info.LastWriteTimeUtc
                });
            }
        }
        catch
        {
            // Return what we collected
        }
        return list.OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string? InferTitleIdFromPath(string path)
    {
        string? current = Path.GetFullPath(path);
        for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(current); depth++)
        {
            string segment = Path.GetFileName(current);
            var normalized = TitleRegionResolver.NormalizeTitleId(segment);
            if (normalized is not null && segment.Length <= 15)
                return normalized;

            current = Path.GetDirectoryName(current);
        }
        return null;
    }

    public static string? InferAccountIdFromPath(string path)
    {
        string? current = Path.GetFullPath(path);
        for (int depth = 0; depth < 6 && !string.IsNullOrEmpty(current); depth++)
        {
            string segment = Path.GetFileName(current);
            if (TitleRegionResolver.NormalizeTitleId(segment) is null &&
                HexAccountFolderRegex().IsMatch(segment))
            {
                return segment.ToLowerInvariant();
            }
            current = Path.GetDirectoryName(current);
        }
        return null;
    }
}

