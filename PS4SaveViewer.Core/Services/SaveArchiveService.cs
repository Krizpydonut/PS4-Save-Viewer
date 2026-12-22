using System.IO.Compression;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public sealed record ExtractedZipSave(string SaveFolder, SfoDocument Sfo, string TitleId, string SuggestedFolderName);

public static class SaveArchiveService
{
    public static string BuildOrganizedZipFileName(SaveItem save)
    {
        string rawName = string.IsNullOrWhiteSpace(save.GameName) ? save.TitleId : save.GameName;
        string cleanName = SanitizeFileName(rawName);
        if (cleanName.Length > 60) cleanName = cleanName[..60].Trim();

        string titleId = string.IsNullOrWhiteSpace(save.TitleId) ? "UNKNOWN" : save.TitleId;
        string region = string.IsNullOrWhiteSpace(save.RegionCode) || save.RegionCode == "UNKNOWN"
            ? ""
            : $" [{save.RegionCode}]";
        string slot = string.IsNullOrWhiteSpace(save.SaveDirectoryName)
            ? ""
            : $" [{SanitizeFileName(save.SaveDirectoryName)}]";
        string date = DateTime.Now.ToString("yyyy-MM-dd");

        return $"{cleanName} [{titleId}]{region}{slot} [{date}].zip";
    }

    public static string BuildGroupBackupZipFileName(string gameName, string titleId, string regionCode, int saveCount)
    {
        string rawName = string.IsNullOrWhiteSpace(gameName) ? titleId : gameName;
        string cleanName = SanitizeFileName(rawName);
        if (cleanName.Length > 60) cleanName = cleanName[..60].Trim();

        string cleanTitleId = string.IsNullOrWhiteSpace(titleId) ? "UNKNOWN" : titleId;
        string region = string.IsNullOrWhiteSpace(regionCode) || regionCode == "UNKNOWN"
            ? ""
            : $" [{regionCode}]";
        string countTag = saveCount == 1 ? "" : $" [{saveCount} saves]";
        string date = DateTime.Now.ToString("yyyy-MM-dd");

        return $"{cleanName} [{cleanTitleId}]{region}{countTag} [{date}].zip";
    }

    public static async Task CreateBackupZipAsync(
        SaveItem save,
        string outputZipPath,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        await CreateGroupBackupZipAsync(new[] { save }, outputZipPath, progress, ct);
    }

    public static async Task CreateGroupBackupZipAsync(
        IReadOnlyList<SaveItem> saves,
        string outputZipPath,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (saves.Count == 0) return;

        string? outDir = Path.GetDirectoryName(outputZipPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        if (File.Exists(outputZipPath))
            File.Delete(outputZipPath);

        string tempRoot = Path.Combine(Path.GetTempPath(), $"ps4sv_zip_{Guid.NewGuid():N}");
        var usedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var archive = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);

            for (int i = 0; i < saves.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var save = saves[i];

                string baseFolder = BuildBackupRootFolderName(save);
                string folderName = baseFolder;
                int suffix = 2;
                while (!usedFolders.Add(folderName))
                    folderName = $"{baseFolder}_{suffix++}";

                await AppendSaveToArchiveAsync(save, archive, folderName, saves.Count > 1, progress, tempRoot, i, ct);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, recursive: true); } catch { }
            }
        }
    }

    private static async Task AppendSaveToArchiveAsync(
        SaveItem save,
        ZipArchive archive,
        string rootFolder,
        bool prefixEncryptedWithFolder,
        IProgress<string>? progress,
        string tempRoot,
        int index,
        CancellationToken ct)
    {
        if (save.IsRemoteFtp)
        {
            string subTemp = Path.Combine(tempRoot, index.ToString());
            string downloaded = await Ps4FtpService.DownloadRemoteSaveToPcAsync(save, subTemp, progress, ct);
            progress?.Report($"Compressing {save.DisplayTitle} ({save.SaveDirectoryName})...");
            AddDirectoryToArchive(downloaded, archive, rootFolder);
            return;
        }

        if (save.Format == SaveFormat.Decrypted && Directory.Exists(save.SavePath))
        {
            progress?.Report($"Compressing {save.DisplayTitle} ({save.SaveDirectoryName})...");
            await Task.Run(() => AddDirectoryToArchive(save.SavePath, archive, rootFolder), ct);
            return;
        }

        progress?.Report($"Compressing {save.DisplayTitle} ({save.SaveDirectoryName})...");
        await Task.Run(() =>
        {
            foreach (var file in save.Files)
            {
                if (!File.Exists(file.FullPath)) continue;
                string rel = file.RelativePath.Replace('\\', '/');
                string entryName = prefixEncryptedWithFolder ? $"{rootFolder}/{rel}" : rel;
                archive.CreateEntryFromFile(file.FullPath, entryName, CompressionLevel.Optimal);
            }
        }, ct);
    }

    public static List<ExtractedZipSave> ExtractDecryptedSavesFromZip(string zipPath, string extractRoot)
    {
        if (!File.Exists(zipPath))
            throw new FileNotFoundException("ZIP file not found.", zipPath);

        Directory.CreateDirectory(extractRoot);
        string fullRoot = Path.GetFullPath(extractRoot);
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;

        using (var archive = ZipFile.OpenRead(zipPath))
        {
            foreach (var entry in archive.Entries)
            {
                string destPath = Path.GetFullPath(Path.Combine(fullRoot, entry.FullName));
                if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Unsafe ZIP entry path detected: {entry.FullName}");

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destPath);
                }
                else
                {
                    string? parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent))
                        Directory.CreateDirectory(parent);
                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }
        }

        var found = new List<ExtractedZipSave>();
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string sfoPath in Directory.EnumerateFiles(extractRoot, "param.sfo", SearchOption.AllDirectories))
        {
            string? sfoDir = Path.GetDirectoryName(sfoPath);
            if (string.IsNullOrEmpty(sfoDir)) continue;

            string saveRoot = string.Equals(Path.GetFileName(sfoDir), "sce_sys", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(sfoDir) ?? sfoDir
                : sfoDir;

            if (!seenFolders.Add(Path.GetFullPath(saveRoot))) continue;

            try
            {
                var sfo = SfoParser.Parse(sfoPath);
                string cleanSaveRoot = saveRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string titleId = sfo.TitleId
                    ?? SaveScannerService.InferTitleIdFromPath(saveRoot)
                    ?? TitleRegionResolver.NormalizeTitleId(Path.GetFileName(cleanSaveRoot))
                    ?? TitleRegionResolver.NormalizeTitleId(Path.GetFileNameWithoutExtension(zipPath))
                    ?? "UNKNOWN";
                string suggested = !string.IsNullOrWhiteSpace(sfo.SaveDataDirectory)
                    ? sfo.SaveDataDirectory!
                    : Path.GetFileName(cleanSaveRoot);
                found.Add(new ExtractedZipSave(saveRoot, sfo, titleId, Ps4FtpService.SanitizeRemoteFolderName(suggested)));
            }
            catch
            {
                // Skip malformed SFO
            }
        }

        return found;
    }

    private static string BuildBackupRootFolderName(SaveItem save)
    {
        string title = !string.IsNullOrWhiteSpace(save.TitleId) &&
                       !string.Equals(save.TitleId, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
            ? save.TitleId.Trim().ToUpperInvariant()
            : string.Empty;
        string slot = SanitizeFileName(string.IsNullOrWhiteSpace(save.SaveDirectoryName) ? "save" : save.SaveDirectoryName);

        if (!string.IsNullOrEmpty(title))
            return slot.StartsWith(title, StringComparison.OrdinalIgnoreCase) ? slot : $"{title}_{slot}";
        return slot;
    }

    private static void AddDirectoryToArchive(string sourceDir, ZipArchive archive, string? rootFolderName = null)
    {
        foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
            string rel = Path.GetRelativePath(sourceDir, file).Replace('\\', '/');
            if (!string.IsNullOrEmpty(rootFolderName))
                rel = $"{rootFolderName}/{rel}";
            archive.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
        }
    }

    private static string SanitizeFileName(string input)
    {
        string result = input.Trim();
        foreach (char c in Path.GetInvalidFileNameChars())
            result = result.Replace(c, '_');
        return string.IsNullOrWhiteSpace(result) ? "PS4_Save" : result;
    }
}
