using System.Text;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public sealed record RegionConvertResult(
    string OutputFolder,
    string SourceTitleId,
    string TargetTitleId,
    int CopiedPayloadFileCount,
    bool UpdatedSfoDescriptions);

public static class SaveRegionConverterService
{
    private static readonly HashSet<string> MetadataRootFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "param.sfo",
        "icon0.png",
        "keystone",
        "sce_icon0.png"
    };

    public static (bool IsValid, string? ErrorMessage) ValidatePair(SaveItem? sourceSave, SaveItem? dummyTargetSave)
    {
        if (sourceSave is null)
            return (false, "Select a decrypted save folder to convert.");

        if (sourceSave.Format != SaveFormat.Decrypted || !Directory.Exists(sourceSave.SavePath))
            return (false, "Source save must be a decrypted PS4 save folder on PC (containing PARAM.SFO).");

        if (dummyTargetSave is null)
            return (false, "Select a decrypted dummy save folder from a different region.");

        if (dummyTargetSave.Format != SaveFormat.Decrypted || !Directory.Exists(dummyTargetSave.SavePath))
            return (false, "Target dummy save must be a decrypted PS4 save folder on PC (containing PARAM.SFO).");

        string srcFull = Path.GetFullPath(sourceSave.SavePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string dstFull = Path.GetFullPath(dummyTargetSave.SavePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(srcFull, dstFull, StringComparison.OrdinalIgnoreCase))
            return (false, "You selected the same save folder for both. Select a dummy save from a different region.");

        if (IsSpecificRegion(sourceSave.RegionCode) &&
            IsSpecificRegion(dummyTargetSave.RegionCode) &&
            string.Equals(sourceSave.RegionCode, dummyTargetSave.RegionCode, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"You selected the same region ({dummyTargetSave.RegionCode}). Please select a dummy save from a different region.");
        }

        string srcTid = TitleRegionResolver.NormalizeTitleId(sourceSave.TitleId) ?? sourceSave.TitleId.Trim().ToUpperInvariant();
        string dstTid = TitleRegionResolver.NormalizeTitleId(dummyTargetSave.TitleId) ?? dummyTargetSave.TitleId.Trim().ToUpperInvariant();

        if (!string.Equals(srcTid, "UNKNOWN", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(srcTid, dstTid, StringComparison.OrdinalIgnoreCase))
        {
            return (false, $"You selected the same region / Title ID ({dstTid}). Please select a dummy save from a different region.");
        }

        return (true, null);
    }

    public static RegionConvertResult ConvertDecryptedSaveRegion(
        SaveItem sourceSave,
        SaveItem dummyTargetSave,
        string outputFolder,
        bool copySlotDescriptions = true)
    {
        var (isValid, error) = ValidatePair(sourceSave, dummyTargetSave);
        if (!isValid)
            throw new InvalidOperationException(error);

        string srcFull = Path.GetFullPath(sourceSave.SavePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string dstFull = Path.GetFullPath(dummyTargetSave.SavePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string outFull = Path.GetFullPath(outputFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.Equals(outFull, srcFull, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(outFull, dstFull, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Output folder must be separate from the source and dummy save folders.");
        }

        if (Directory.Exists(outFull))
            Directory.Delete(outFull, recursive: true);
        Directory.CreateDirectory(outFull);

        string dummySceSys = Path.Combine(dstFull, "sce_sys");
        if (Directory.Exists(dummySceSys))
        {
            CopyDirectoryRecursive(dummySceSys, Path.Combine(outFull, "sce_sys"));
        }
        else
        {
            foreach (string metaName in MetadataRootFileNames)
            {
                string srcMeta = Path.Combine(dstFull, metaName);
                if (File.Exists(srcMeta))
                    File.Copy(srcMeta, Path.Combine(outFull, metaName), overwrite: true);
            }
        }

        int copiedPayloadCount = 0;
        foreach (string file in Directory.EnumerateFiles(srcFull, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
                continue;

            string rel = Path.GetRelativePath(srcFull, file);
            if (IsMetadataFile(rel))
                continue;

            string destFile = Path.Combine(outFull, rel);
            string? destDir = Path.GetDirectoryName(destFile);
            if (!string.IsNullOrEmpty(destDir))
                Directory.CreateDirectory(destDir);

            File.Copy(file, destFile, overwrite: true);
            copiedPayloadCount++;
        }

        if (copiedPayloadCount == 0)
            throw new InvalidOperationException("The source save folder contains no game payload files outside sce_sys/.");

        bool updatedSfo = false;
        if (copySlotDescriptions)
        {
            string outSfo = Path.Combine(outFull, "sce_sys", "param.sfo");
            if (!File.Exists(outSfo))
                outSfo = Path.Combine(outFull, "param.sfo");

            if (File.Exists(outSfo))
            {
                var updates = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!string.IsNullOrWhiteSpace(sourceSave.Subtitle))
                    updates["SUBTITLE"] = sourceSave.Subtitle;
                if (!string.IsNullOrWhiteSpace(sourceSave.Detail))
                    updates["DETAIL"] = sourceSave.Detail;

                if (updates.Count > 0)
                {
                    var doc = SfoParser.Parse(outSfo);
                    byte[]? rebuilt = RebuildSfoWithUpdates(doc, updates, out updatedSfo);
                    if (updatedSfo && rebuilt is not null)
                        File.WriteAllBytes(outSfo, rebuilt);
                }
            }
        }

        return new RegionConvertResult(
            outFull,
            sourceSave.TitleId,
            dummyTargetSave.TitleId,
            copiedPayloadCount,
            updatedSfo);
    }

    public static string BuildSuggestedOutputFolderName(SaveItem dummyTargetSave)
    {
        string tid = !string.IsNullOrWhiteSpace(dummyTargetSave.TitleId) &&
                     !string.Equals(dummyTargetSave.TitleId, "UNKNOWN", StringComparison.OrdinalIgnoreCase)
            ? dummyTargetSave.TitleId.Trim().ToUpperInvariant()
            : "CONVERTED";

        string slot = !string.IsNullOrWhiteSpace(dummyTargetSave.SaveDirectoryName)
            ? dummyTargetSave.SaveDirectoryName
            : Path.GetFileName(dummyTargetSave.SavePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        string combined = slot.StartsWith(tid, StringComparison.OrdinalIgnoreCase)
            ? $"{slot}_converted"
            : $"{tid}_{slot}_converted";

        return Ps4FtpService.SanitizeRemoteFolderName(combined);
    }

    public static List<string> ListPayloadRelativePaths(SaveItem save)
    {
        if (!Directory.Exists(save.SavePath))
            return new List<string>();

        return Directory.EnumerateFiles(save.SavePath, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(save.SavePath, f).Replace('\\', '/'))
            .Where(rel => !IsMetadataFile(rel))
            .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static byte[]? RebuildSfoWithUpdates(
        SfoDocument doc,
        IReadOnlyDictionary<string, string> updates,
        out bool changed)
    {
        changed = false;
        if (doc.Entries.Count == 0) return null;

        using var keyStream = new MemoryStream();
        using var dataStream = new MemoryStream();
        var records = new List<(ushort KeyOff, ushort Fmt, uint Len, uint MaxLen, uint DataOff)>(doc.Entries.Count);

        foreach (var entry in doc.Entries)
        {
            ushort keyOff = (ushort)keyStream.Position;
            keyStream.Write(Encoding.UTF8.GetBytes(entry.Key + "\0"));

            byte[] entryBytes = entry.RawBytes;
            uint entryLen = entry.Length;

            if (entry.RawFormat == (ushort)SfoParamFormat.Utf8 &&
                updates.TryGetValue(entry.Key, out string? newVal) &&
                entry.MaxLength > 1)
            {
                byte[] utf8 = EncodeTruncatedUtf8(newVal, (int)entry.MaxLength - 1);
                entryBytes = new byte[utf8.Length + 1];
                Buffer.BlockCopy(utf8, 0, entryBytes, 0, utf8.Length);
                entryLen = (uint)entryBytes.Length;
                changed = true;
            }

            uint dataOff = (uint)dataStream.Position;
            dataStream.Write(entryBytes);
            while (dataStream.Position % 4 != 0)
                dataStream.WriteByte(0);

            records.Add((keyOff, entry.RawFormat, entryLen, entry.MaxLength, dataOff));
        }

        if (!changed) return null;

        while (keyStream.Position % 4 != 0)
            keyStream.WriteByte(0);

        uint keyTableOffset = 0x14u + (uint)(records.Count * 16);
        uint dataTableOffset = keyTableOffset + (uint)keyStream.Length;

        using var final = new MemoryStream();
        using var bw = new BinaryWriter(final);
        bw.Write(new byte[] { 0x00, (byte)'P', (byte)'S', (byte)'F' });
        bw.Write(doc.Version);
        bw.Write(keyTableOffset);
        bw.Write(dataTableOffset);
        bw.Write((uint)records.Count);

        foreach (var r in records)
        {
            bw.Write(r.KeyOff);
            bw.Write(r.Fmt);
            bw.Write(r.Len);
            bw.Write(r.MaxLen);
            bw.Write(r.DataOff);
        }

        bw.Write(keyStream.ToArray());
        bw.Write(dataStream.ToArray());
        return final.ToArray();
    }

    private static byte[] EncodeTruncatedUtf8(string value, int maxBytes)
    {
        if (maxBytes <= 0 || string.IsNullOrEmpty(value))
            return Array.Empty<byte>();

        byte[] raw = Encoding.UTF8.GetBytes(value);
        if (raw.Length <= maxBytes)
            return raw;

        int len = maxBytes;
        while (len > 0 && (raw[len] & 0xC0) == 0x80)
            len--;

        return raw[..len];
    }

    private static bool IsMetadataFile(string relativePath)
    {
        string norm = relativePath.Replace('\\', '/').TrimStart('/');
        if (norm.StartsWith("sce_sys/", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(norm, "sce_sys", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !norm.Contains('/') && MetadataRootFileNames.Contains(norm);
    }

    private static bool IsSpecificRegion(string? region) =>
        !string.IsNullOrWhiteSpace(region) &&
        !string.Equals(region, "UNKNOWN", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(region, "MULTI", StringComparison.OrdinalIgnoreCase);

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string dest = Path.Combine(targetDir, rel);
            string? dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.Copy(file, dest, overwrite: true);
        }
    }
}
