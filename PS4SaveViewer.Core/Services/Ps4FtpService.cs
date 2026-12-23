using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public enum Ps4ScanSource
{
    HddOnly,
    FakeUsbOnly,
    Both
}

public sealed record Ps4AccountInfo(string UserId, string Username)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Username)
        ? UserId
        : $"{Username} ({UserId})";
}

public sealed record DecryptTransferResult(
    string LocalFolder,
    string RemoteDecryptedPath,
    int TransferredFileCount,
    int PayloadReportedFileCount);

public static partial class Ps4FtpService
{
    public const string FakeUsbApolloRoot = "/data/fakeusb/PS4/APOLLO";
    public const string FakeUsbSaveDataRoot = "/data/fakeusb/PS4/SAVEDATA";
    public const string DecryptedSavesRoot = "/data/decryptedSaves";
    public const int DefaultBinLoaderPort = 9090;

    [GeneratedRegex(@"^[0-9a-fA-F]{8,16}$")]
    private static partial Regex UserFolderRegex();

    [GeneratedRegex(@"^/user/home/([^/]+)/savedata/([^/]+)/?$", RegexOptions.IgnoreCase)]
    private static partial Regex HddSavePathRegex();

    public static async Task<List<Ps4AccountInfo>> DiscoverAccountsAsync(
        string host,
        int port = 2121,
        CancellationToken ct = default)
    {
        using var ftp = new Ps4FtpClient(host, port);
        await ftp.ConnectAsync(ct: ct);

        var homeEntries = await ftp.ListDirectoryAsync("/user/home", ct);
        var accounts = new List<Ps4AccountInfo>();

        foreach (var entry in homeEntries.Where(e => e.IsDirectory && UserFolderRegex().IsMatch(e.Name)))
        {
            string userId = entry.Name.ToLowerInvariant();
            string username = string.Empty;

            try
            {
                byte[]? nameBytes = await ftp.DownloadBytesAsync($"/user/home/{entry.Name}/username.dat", 256, ct);
                if (nameBytes is { Length: > 0 })
                    username = ExtractUsername(nameBytes);
            }
            catch { }

            accounts.Add(new Ps4AccountInfo(userId, username));
        }

        return accounts.OrderBy(a => a.UserId, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static async Task<List<SaveItem>> ScanSavesAsync(
        string host,
        int port,
        string? selectedUserId,
        TitleLookupService lookup,
        IProgress<string>? progress = null,
        CancellationToken ct = default,
        Ps4ScanSource source = Ps4ScanSource.Both)
    {
        using var ftp = new Ps4FtpClient(host, port);
        progress?.Report($"Connecting to {host}:{port}...");
        await ftp.ConnectAsync(ct: ct);

        var results = new List<SaveItem>();

        if (source is Ps4ScanSource.HddOnly or Ps4ScanSource.Both)
        {
            await ScanHddSavesCoreAsync(ftp, host, port, selectedUserId, lookup, progress, results, ct);
        }

        if (source is Ps4ScanSource.FakeUsbOnly or Ps4ScanSource.Both)
        {
            await ScanFakeUsbCoreAsync(ftp, host, port, lookup, progress, results, ct);
        }

        return results
            .OrderBy(s => s.GameName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.TitleId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.SaveDirectoryName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<bool> FakeUsbFolderExistsAsync(
        string host,
        int port,
        string targetFolderName,
        CancellationToken ct = default)
    {
        string safeName = SanitizeRemoteFolderName(targetFolderName);
        using var ftp = new Ps4FtpClient(host, port);
        await ftp.ConnectAsync(ct: ct);
        return await ftp.DirectoryExistsAsync($"{FakeUsbApolloRoot}/{safeName}", ct);
    }

    public static async Task<Dictionary<string, SaveItem>> InspectFakeUsbConflictsAsync(
        string host,
        int port,
        IEnumerable<string> targetFolderNames,
        TitleLookupService lookup,
        CancellationToken ct = default)
    {
        var results = new Dictionary<string, SaveItem>(StringComparer.OrdinalIgnoreCase);
        var uniqueNames = targetFolderNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(SanitizeRemoteFolderName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (uniqueNames.Count == 0) return results;

        using var ftp = new Ps4FtpClient(host, port);
        await ftp.ConnectAsync(ct: ct);

        var rootEntries = await ftp.ListDirectoryAsync(FakeUsbApolloRoot, ct);
        if (rootEntries.Count == 0) return results;

        var existingDirs = new HashSet<string>(
            rootEntries.Where(e => e.IsDirectory).Select(e => e.Name),
            StringComparer.OrdinalIgnoreCase);

        string cacheIconDir = GetFtpIconCacheDir();

        foreach (string safeName in uniqueNames)
        {
            ct.ThrowIfCancellationRequested();
            if (!existingDirs.Contains(safeName)) continue;

            string dirPath = $"{FakeUsbApolloRoot}/{safeName}";
            var allRemoteFiles = new List<(string RelPath, FtpEntry Entry)>();
            await CollectRemoteFilesRecursiveAsync(ftp, dirPath, string.Empty, 0, allRemoteFiles, ct);

            var item = await BuildFakeUsbSaveItemAsync(
                ftp, host, port, dirPath, safeName, allRemoteFiles, cacheIconDir, lookup, allowFallbackWithoutSfo: true, ct);
            if (item is not null)
                results[safeName] = item;
        }

        return results;
    }

    public static async Task<string> UploadDecryptedSaveToFakeUsbAsync(
        string host,
        int port,
        string localSaveFolder,
        string targetFolderName,
        bool overwriteExisting,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(localSaveFolder))
            throw new DirectoryNotFoundException($"Local save folder not found: {localSaveFolder}");

        string safeName = SanitizeRemoteFolderName(targetFolderName);
        string remoteSaveRoot = $"{FakeUsbApolloRoot}/{safeName}";

        using var ftp = new Ps4FtpClient(host, port);
        progress?.Report($"Connecting to {host}:{port}...");
        await ftp.ConnectAsync(ct: ct);

        await ftp.EnsureDirectoryExistsAsync(FakeUsbApolloRoot, ct);

        bool exists = await ftp.DirectoryExistsAsync(remoteSaveRoot, ct);
        if (exists)
        {
            if (!overwriteExisting)
                throw new IOException($"Remote folder '{remoteSaveRoot}' already exists.");

            progress?.Report($"Removing existing {safeName} on Fake USB...");
            await ftp.DeleteDirectoryRecursiveAsync(remoteSaveRoot, ct);
        }

        await ftp.EnsureDirectoryExistsAsync(remoteSaveRoot, ct);

        var files = Directory.EnumerateFiles(localSaveFolder, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var createdDirs = new HashSet<string>(StringComparer.Ordinal) { remoteSaveRoot };

        for (int i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string localFile = files[i];
            string rel = Path.GetRelativePath(localSaveFolder, localFile).Replace('\\', '/');
            string remoteFile = $"{remoteSaveRoot}/{rel}";

            int lastSlash = remoteFile.LastIndexOf('/');
            if (lastSlash > 0)
            {
                string parentDir = remoteFile[..lastSlash];
                if (createdDirs.Add(parentDir))
                    await ftp.EnsureDirectoryExistsAsync(parentDir, ct);
            }

            progress?.Report($"Uploading ({i + 1}/{files.Count}): {rel}");
            await ftp.UploadFileAsync(localFile, remoteFile, ct);
        }

        return remoteSaveRoot;
    }

    public static async Task<string> DownloadRemoteSaveToPcAsync(
        SaveItem save,
        string localDestinationRoot,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!save.CanDownloadFromPs4 || string.IsNullOrWhiteSpace(save.RemoteHost) || string.IsNullOrWhiteSpace(save.RemotePath))
            throw new InvalidOperationException("This save does not have a valid remote PS4 FTP source.");

        Directory.CreateDirectory(localDestinationRoot);

        string folderName = SanitizeLocalFolderName(
            !string.IsNullOrWhiteSpace(save.SaveDirectoryName)
                ? save.SaveDirectoryName
                : save.TitleId);

        if (!folderName.Contains(save.TitleId, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(save.TitleId, "UNKNOWN", StringComparison.OrdinalIgnoreCase))
        {
            folderName = $"{save.TitleId}_{folderName}";
        }

        string targetFolder = Path.Combine(localDestinationRoot, folderName);
        Directory.CreateDirectory(targetFolder);

        using var ftp = new Ps4FtpClient(save.RemoteHost, save.RemotePort);
        progress?.Report($"Connecting to {save.RemoteHost}:{save.RemotePort}...");
        await ftp.ConnectAsync(ct: ct);

        for (int i = 0; i < save.Files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var fileEntry = save.Files[i];
            string relUnix = fileEntry.RelativePath.Replace('\\', '/').TrimStart('/');
            string remoteFile = $"{save.RemotePath.TrimEnd('/')}/{relUnix}";
            string localFile = Path.Combine(targetFolder, relUnix.Replace('/', Path.DirectorySeparatorChar));

            progress?.Report($"Downloading ({i + 1}/{save.Files.Count}): {relUnix}");
            await ftp.DownloadToFileAsync(remoteFile, localFile, ct);

            if (fileEntry.LastModifiedUtc != DateTime.MinValue)
            {
                try { File.SetLastWriteTimeUtc(localFile, fileEntry.LastModifiedUtc); } catch { }
            }
        }

        if (save.LastModifiedUtc != DateTime.MinValue)
        {
            try { Directory.SetLastWriteTimeUtc(targetFolder, save.LastModifiedUtc); } catch { }
        }

        return targetFolder;
    }

    public static bool TryExtractHddSaveTarget(SaveItem save, out string userId, out string titleDir, out string dirName)
    {
        userId = string.Empty;
        titleDir = string.Empty;
        dirName = save.SaveDirectoryName ?? string.Empty;

        if (save.Format != SaveFormat.Ps4Ftp || string.IsNullOrWhiteSpace(save.RemotePath) || string.IsNullOrWhiteSpace(dirName))
            return false;

        var m = HddSavePathRegex().Match(save.RemotePath.Trim());
        if (!m.Success) return false;

        userId = m.Groups[1].Value;
        titleDir = m.Groups[2].Value;
        return !string.IsNullOrWhiteSpace(userId) && !string.IsNullOrWhiteSpace(titleDir);
    }

    public static async Task SendPayloadToPs4Async(
        string host,
        int binLoaderPort,
        byte[] payloadBytes,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new ArgumentException("PS4 IP address is required.", nameof(host));
        if (payloadBytes is null || payloadBytes.Length == 0)
            throw new ArgumentException("Payload buffer is empty.", nameof(payloadBytes));

        using var tcp = new TcpClient();
        using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        connectCts.CancelAfter(TimeSpan.FromSeconds(10));

        await tcp.ConnectAsync(host.Trim(), binLoaderPort, connectCts.Token);
        await using var stream = tcp.GetStream();

        const int chunkSize = 16384;
        for (int offset = 0; offset < payloadBytes.Length; offset += chunkSize)
        {
            ct.ThrowIfCancellationRequested();
            int len = Math.Min(chunkSize, payloadBytes.Length - offset);
            await stream.WriteAsync(payloadBytes.AsMemory(offset, len), ct);
        }

        await stream.FlushAsync(ct);
    }

    public static async Task<DecryptTransferResult> DecryptAndDownloadHddSaveAsync(
        SaveItem save,
        byte[] payloadBytes,
        string localDestinationRoot,
        int binLoaderPort = DefaultBinLoaderPort,
        bool removeRemoteTempAfterDownload = true,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!TryExtractHddSaveTarget(save, out string userId, out string titleDir, out string dirName) ||
            string.IsNullOrWhiteSpace(save.RemoteHost))
        {
            throw new InvalidOperationException("Only encrypted internal PS4 HDD saves can be decrypted with the PS4 payload.");
        }

        string host = save.RemoteHost;
        int ftpPort = save.RemotePort > 0 ? save.RemotePort : 2121;

        string folderName = BuildFakeUsbTargetFolderName(save);
        string remoteOutDir = $"{DecryptedSavesRoot}/{folderName}";
        string jobRemotePath = $"{DecryptedSavesRoot}/.job.txt";
        string statusRemotePath = $"{DecryptedSavesRoot}/.status.txt";

        using var ftp = new Ps4FtpClient(host, ftpPort);
        progress?.Report($"Preparing decryption job on {host}:{ftpPort}...");
        await ftp.ConnectAsync(ct: ct);

        await ftp.EnsureDirectoryExistsAsync(DecryptedSavesRoot, ct);
        try { await ftp.DeleteFileAsync(statusRemotePath, ct); } catch { }
        if (await ftp.DirectoryExistsAsync(remoteOutDir, ct))
        {
            progress?.Report($"Cleaning previous temporary folder {remoteOutDir}...");
            await ftp.DeleteDirectoryRecursiveAsync(remoteOutDir, ct);
        }

        string jobText = $"USER_ID={userId}\nTITLE_ID={titleDir}\nDIR_NAME={dirName}\nOUT_DIR={remoteOutDir}\n";
        await ftp.UploadBytesAsync(jobRemotePath, Encoding.UTF8.GetBytes(jobText), ct);

        progress?.Report($"Sending decryption payload to {host}:{binLoaderPort}...");
        await SendPayloadToPs4Async(host, binLoaderPort, payloadBytes, ct);

        progress?.Report("Payload sent! Waiting for PS4 to mount and decrypt save...");
        DateTime startUtc = DateTime.UtcNow;
        bool sawAnyStatus = false;
        string lastReportedLine = string.Empty;
        int reportedFiles = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            byte[]? statusBytes = await ftp.DownloadBytesAsync(statusRemotePath, 32768, ct);
            if (statusBytes is { Length: > 0 })
            {
                sawAnyStatus = true;
                var statusMap = ParseKeyValueStatus(Encoding.UTF8.GetString(statusBytes));
                statusMap.TryGetValue("STATE", out string? state);
                statusMap.TryGetValue("MSG", out string? msg);
                statusMap.TryGetValue("FILES", out string? filesStr);
                int.TryParse(filesStr, out reportedFiles);

                string uiMsg = string.IsNullOrWhiteSpace(msg)
                    ? $"PS4 status: {state ?? "WORKING"}"
                    : (reportedFiles > 0 && string.Equals(state, "COPYING", StringComparison.OrdinalIgnoreCase)
                        ? $"PS4: {msg} ({reportedFiles} file(s))"
                        : $"PS4: {msg}");

                if (!string.Equals(uiMsg, lastReportedLine, StringComparison.Ordinal))
                {
                    lastReportedLine = uiMsg;
                    progress?.Report(uiMsg);
                }

                if (string.Equals(state, "ERROR", StringComparison.OrdinalIgnoreCase))
                {
                    try { await ftp.DeleteFileAsync(jobRemotePath, ct); } catch { }
                    throw new IOException(string.IsNullOrWhiteSpace(msg) ? "PS4 payload reported an error." : msg);
                }

                if (string.Equals(state, "COMPLETE", StringComparison.OrdinalIgnoreCase))
                    break;
            }
            else if (!sawAnyStatus && (DateTime.UtcNow - startUtc).TotalSeconds > 25)
            {
                throw new TimeoutException(
                    $"Timed out waiting for PS4 payload response on port {binLoaderPort}. Ensure GoldHEN BinLoader Server is enabled in GoldHEN Settings.");
            }

            if ((DateTime.UtcNow - startUtc).TotalMinutes > 5)
                throw new TimeoutException("Timed out waiting for PS4 decryption to complete.");

            await Task.Delay(500, ct);
        }

        // Pull all decrypted files from /data/decryptedSaves/<FolderName> to PC
        var allRemoteFiles = new List<(string RelPath, FtpEntry Entry)>();
        await CollectRemoteFilesRecursiveAsync(ftp, remoteOutDir, string.Empty, 0, allRemoteFiles, ct);
        if (allRemoteFiles.Count == 0)
            throw new IOException($"PS4 reported completion, but no decrypted files were found in '{remoteOutDir}'.");

        string localTargetFolder = Path.Combine(localDestinationRoot, SanitizeLocalFolderName(folderName));
        Directory.CreateDirectory(localTargetFolder);

        for (int i = 0; i < allRemoteFiles.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (relPath, entry) = allRemoteFiles[i];
            string relUnix = relPath.Replace('\\', '/').TrimStart('/');
            string remoteFile = $"{remoteOutDir.TrimEnd('/')}/{relUnix}";
            string localFile = Path.Combine(localTargetFolder, relUnix.Replace('/', Path.DirectorySeparatorChar));

            progress?.Report($"Transferring decrypted file ({i + 1}/{allRemoteFiles.Count}): {relUnix}");
            await ftp.DownloadToFileAsync(remoteFile, localFile, ct);

            if (entry.ModifiedUtc != DateTime.MinValue)
            {
                try { File.SetLastWriteTimeUtc(localFile, entry.ModifiedUtc); } catch { }
            }
        }

        try { await ftp.DeleteFileAsync(jobRemotePath, ct); } catch { }
        try { await ftp.DeleteFileAsync(statusRemotePath, ct); } catch { }
        if (removeRemoteTempAfterDownload)
        {
            try { await ftp.DeleteDirectoryRecursiveAsync(remoteOutDir, ct); } catch { }
        }

        return new DecryptTransferResult(
            localTargetFolder,
            remoteOutDir,
            allRemoteFiles.Count,
            reportedFiles > 0 ? reportedFiles : allRemoteFiles.Count);
    }

    private static Dictionary<string, string> ParseKeyValueStatus(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawLine in text.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r', '\n');
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();
            map[key] = val;
        }
        return map;
    }

    public static async Task DeleteSaveAsync(SaveItem save, CancellationToken ct = default)
    {
        if (!save.CanDelete)
            throw new InvalidOperationException("Internal PS4 HDD saves cannot be deleted safely over plain FTP.");

        if (save.Format == SaveFormat.Ps4FakeUsbDecrypted)
        {
            if (string.IsNullOrWhiteSpace(save.RemoteHost) || string.IsNullOrWhiteSpace(save.RemotePath))
                throw new InvalidOperationException("Missing remote FTP location.");

            using var ftp = new Ps4FtpClient(save.RemoteHost, save.RemotePort);
            await ftp.ConnectAsync(ct: ct);
            await ftp.DeleteDirectoryRecursiveAsync(save.RemotePath, ct);
            return;
        }

        if (save.Format == SaveFormat.Ps4FakeUsbEncrypted)
        {
            if (string.IsNullOrWhiteSpace(save.RemoteHost) || string.IsNullOrWhiteSpace(save.RemotePath))
                throw new InvalidOperationException("Missing remote FTP location.");

            using var ftp = new Ps4FtpClient(save.RemoteHost, save.RemotePort);
            await ftp.ConnectAsync(ct: ct);
            foreach (var file in save.Files)
            {
                string remoteFile = $"{save.RemotePath.TrimEnd('/')}/{file.RelativePath.TrimStart('/')}";
                await ftp.DeleteFileAsync(remoteFile, ct);
            }
            return;
        }

        if (save.Format == SaveFormat.Decrypted)
        {
            if (Directory.Exists(save.SavePath))
                Directory.Delete(save.SavePath, recursive: true);
            return;
        }

        // Local EncryptedUsb / ParamSfoOnly / SealedKeyOnly: delete only the specific files belonging to this save
        foreach (var file in save.Files)
        {
            if (File.Exists(file.FullPath))
                File.Delete(file.FullPath);
        }

        if (save.Files.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(save.ParamSfoPath) && File.Exists(save.ParamSfoPath))
                File.Delete(save.ParamSfoPath);
            if (!string.IsNullOrWhiteSpace(save.SealedKeyPath) && File.Exists(save.SealedKeyPath))
                File.Delete(save.SealedKeyPath);
            if (!string.IsNullOrWhiteSpace(save.ContainerPath) && File.Exists(save.ContainerPath))
                File.Delete(save.ContainerPath);
        }
    }

    private static async Task ScanHddSavesCoreAsync(
        Ps4FtpClient ftp,
        string host,
        int port,
        string? selectedUserId,
        TitleLookupService lookup,
        IProgress<string>? progress,
        List<SaveItem> results,
        CancellationToken ct)
    {
        var targetAccounts = new List<Ps4AccountInfo>();
        if (!string.IsNullOrWhiteSpace(selectedUserId))
        {
            string uid = selectedUserId.Trim();
            string uname = await TryReadUsernameAsync(ftp, uid, ct);
            targetAccounts.Add(new Ps4AccountInfo(uid, uname));
        }
        else
        {
            var homeEntries = await ftp.ListDirectoryAsync("/user/home", ct);
            foreach (var entry in homeEntries.Where(e => e.IsDirectory && UserFolderRegex().IsMatch(e.Name)))
            {
                string uname = await TryReadUsernameAsync(ftp, entry.Name, ct);
                targetAccounts.Add(new Ps4AccountInfo(entry.Name, uname));
            }
        }

        string cacheIconDir = GetFtpIconCacheDir();

        foreach (var account in targetAccounts)
        {
            ct.ThrowIfCancellationRequested();
            string saveRoot = $"/user/home/{account.UserId}/savedata";
            progress?.Report($"Scanning PS4 HDD saves for {account.DisplayName}...");

            var titleDirs = await ftp.ListDirectoryAsync(saveRoot, ct);
            foreach (var titleDir in titleDirs.Where(d => d.IsDirectory))
            {
                ct.ThrowIfCancellationRequested();
                string? titleId = TitleRegionResolver.NormalizeTitleId(titleDir.Name);
                if (titleId is null) continue;

                string titlePath = $"{saveRoot}/{titleDir.Name}";
                var files = await ftp.ListDirectoryAsync(titlePath, ct);
                var binFiles = files.Where(f => !f.IsDirectory && f.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();

                string? metaIconPath = null;
                SfoDocument? metaSfo = null;
                var metaDirFiles = await TryListMetaDirectoryAsync(ftp, account.UserId, titleDir.Name, ct);
                if (metaDirFiles.Count > 0)
                {
                    var sfoMeta = metaDirFiles.FirstOrDefault(f => f.Name.Equals("param.sfo", StringComparison.OrdinalIgnoreCase));
                    if (sfoMeta is not null)
                    {
                        metaSfo = await TryDownloadSfoAsync(ftp, $"{sfoMeta.ParentPath}/{sfoMeta.Entry.Name}", ct);
                    }

                    var iconMeta = metaDirFiles.FirstOrDefault(f => f.Name.Equals("icon0.png", StringComparison.OrdinalIgnoreCase));
                    if (iconMeta is not null)
                    {
                        metaIconPath = await TryDownloadIconAsync(
                            ftp,
                            $"{iconMeta.ParentPath}/{iconMeta.Entry.Name}",
                            Path.Combine(cacheIconDir, $"{account.UserId}_{titleId}.png"),
                            ct);
                    }
                }

                if (binFiles.Count == 0)
                {
                    var nonDirs = files.Where(f => !f.IsDirectory).ToList();
                    if (nonDirs.Count == 0) continue;

                    results.Add(BuildHddFtpSaveItem(
                        host, port, account, titleId, titlePath,
                        slotName: titleDir.Name,
                        pairFiles: nonDirs,
                        sealedKey: null,
                        metaSfo: metaSfo,
                        metaIconPath: metaIconPath,
                        lookup: lookup));
                    continue;
                }

                foreach (var binEntry in binFiles)
                {
                    string baseName = binEntry.Name[..^4];
                    var containerEntry = files.FirstOrDefault(f =>
                        !f.IsDirectory &&
                        (f.Name.Equals($"sdimg_{baseName}", StringComparison.OrdinalIgnoreCase) ||
                         f.Name.Equals(baseName, StringComparison.OrdinalIgnoreCase)));

                    SealedKeyInfo? sealedKey = await TryDownloadSealedKeyAsync(ftp, $"{titlePath}/{binEntry.Name}", ct);

                    var pair = new List<FtpEntry>();
                    if (containerEntry is not null) pair.Add(containerEntry);
                    pair.Add(binEntry);

                    results.Add(BuildHddFtpSaveItem(
                        host, port, account, titleId, titlePath,
                        slotName: baseName,
                        pairFiles: pair,
                        sealedKey: sealedKey,
                        metaSfo: metaSfo,
                        metaIconPath: metaIconPath,
                        lookup: lookup));
                }
            }
        }
    }

    private static async Task ScanFakeUsbCoreAsync(
        Ps4FtpClient ftp,
        string host,
        int port,
        TitleLookupService lookup,
        IProgress<string>? progress,
        List<SaveItem> results,
        CancellationToken ct)
    {
        progress?.Report("Scanning Fake USB (/data/fakeusb/)...");
        string cacheIconDir = GetFtpIconCacheDir();

        // 1. Scan decrypted Apollo saves under /data/fakeusb/PS4/APOLLO
        await ScanFakeUsbApolloDirAsync(ftp, host, port, FakeUsbApolloRoot, 0, cacheIconDir, lookup, results, ct);

        // 2. Scan encrypted USB saves under /data/fakeusb/PS4/SAVEDATA
        await ScanFakeUsbSaveDataDirAsync(ftp, host, port, FakeUsbSaveDataRoot, 0, lookup, results, ct);
    }

    private static async Task ScanFakeUsbApolloDirAsync(
        Ps4FtpClient ftp,
        string host,
        int port,
        string dirPath,
        int depth,
        string cacheIconDir,
        TitleLookupService lookup,
        List<SaveItem> results,
        CancellationToken ct)
    {
        if (depth > 3) return;
        ct.ThrowIfCancellationRequested();

        var entries = await ftp.ListDirectoryAsync(dirPath, ct);
        if (entries.Count == 0) return;

        bool hasSceSys = entries.Any(e => e.IsDirectory && e.Name.Equals("sce_sys", StringComparison.OrdinalIgnoreCase));
        bool hasDirectSfo = entries.Any(e => !e.IsDirectory && e.Name.Equals("param.sfo", StringComparison.OrdinalIgnoreCase));

        if (hasSceSys || (hasDirectSfo && depth > 0))
        {
            var allRemoteFiles = new List<(string RelPath, FtpEntry Entry)>();
            await CollectRemoteFilesRecursiveAsync(ftp, dirPath, string.Empty, 0, allRemoteFiles, ct);

            string folderName = dirPath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "Save";
            var item = await BuildFakeUsbSaveItemAsync(
                ftp, host, port, dirPath, folderName, allRemoteFiles, cacheIconDir, lookup, allowFallbackWithoutSfo: false, ct);
            if (item is not null)
            {
                results.Add(item);
                return;
            }
        }

        foreach (var sub in entries.Where(e => e.IsDirectory))
        {
            await ScanFakeUsbApolloDirAsync(ftp, host, port, $"{dirPath}/{sub.Name}", depth + 1, cacheIconDir, lookup, results, ct);
        }
    }

    private static async Task<SaveItem?> BuildFakeUsbSaveItemAsync(
        Ps4FtpClient ftp,
        string host,
        int port,
        string dirPath,
        string folderName,
        List<(string RelPath, FtpEntry Entry)> allRemoteFiles,
        string cacheIconDir,
        TitleLookupService lookup,
        bool allowFallbackWithoutSfo,
        CancellationToken ct)
    {
        var sfoFile = allRemoteFiles.FirstOrDefault(f =>
            f.RelPath.Equals("sce_sys/param.sfo", StringComparison.OrdinalIgnoreCase) ||
            f.RelPath.Equals("param.sfo", StringComparison.OrdinalIgnoreCase));

        SfoDocument? sfo = sfoFile.Entry is not null
            ? await TryDownloadSfoAsync(ftp, $"{dirPath}/{sfoFile.RelPath}", ct)
            : null;

        if (sfo is null && !allowFallbackWithoutSfo)
            return null;

        var iconFile = allRemoteFiles.FirstOrDefault(f =>
            f.RelPath.Equals("sce_sys/icon0.png", StringComparison.OrdinalIgnoreCase) ||
            f.RelPath.Equals("icon0.png", StringComparison.OrdinalIgnoreCase));

        string? localIcon = null;
        if (iconFile.Entry is not null)
        {
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(dirPath)))[..10];
            localIcon = await TryDownloadIconAsync(
                ftp,
                $"{dirPath}/{iconFile.RelPath}",
                Path.Combine(cacheIconDir, $"fakeusb_{hash}.png"),
                ct);
        }

        string titleId = sfo?.TitleId ?? SaveScannerService.InferTitleIdFromPath(dirPath) ?? "UNKNOWN";
        string accountId = sfo?.AccountIdHex ?? "Not specified";

        var item = new SaveItem
        {
            Id = $"FAKEUSB:{host}:{port}{dirPath}",
            Format = SaveFormat.Ps4FakeUsbDecrypted,
            TitleId = titleId,
            GameName = sfo?.MainTitle ?? (sfo is null ? folderName : titleId),
            SfoMainTitle = sfo?.MainTitle ?? string.Empty,
            Subtitle = sfo?.SubTitle ?? string.Empty,
            Detail = sfo?.Detail ?? string.Empty,
            AccountId = accountId,
            AccountIdSource = sfo?.AccountIdHex is not null ? "PARAM.SFO (Fake USB)" : "Unavailable",
            SaveDirectoryName = !string.IsNullOrWhiteSpace(sfo?.SaveDataDirectory) ? sfo!.SaveDataDirectory! : folderName,
            TotalSizeBytes = allRemoteFiles.Sum(f => f.Entry.SizeBytes),
            LastModifiedUtc = allRemoteFiles.Count > 0 ? allRemoteFiles.Max(f => f.Entry.ModifiedUtc) : DateTime.MinValue,
            SavePath = $"ftp://{host}:{port}{dirPath}",
            RemoteHost = host,
            RemotePort = port,
            RemotePath = dirPath,
            IconPath = localIcon,
            SfoDocument = sfo,
            Files = allRemoteFiles.Select(f => new SaveFileEntry
            {
                RelativePath = f.RelPath,
                FullPath = $"ftp://{host}:{port}{dirPath}/{f.RelPath}",
                SizeBytes = f.Entry.SizeBytes,
                LastModifiedUtc = f.Entry.ModifiedUtc
            }).OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase).ToList(),
            Notes = $"Decrypted save stored in PS4 Fake USB ({dirPath}). You can download it back to PC or import it inside Apollo."
        };

        TitleLookupService.ApplyMetadataToSave(item, lookup.LookupLocal(titleId));
        return item;
    }

    private static async Task ScanFakeUsbSaveDataDirAsync(
        Ps4FtpClient ftp,
        string host,
        int port,
        string dirPath,
        int depth,
        TitleLookupService lookup,
        List<SaveItem> results,
        CancellationToken ct)
    {
        if (depth > 3) return;
        ct.ThrowIfCancellationRequested();

        var entries = await ftp.ListDirectoryAsync(dirPath, ct);
        if (entries.Count == 0) return;

        var binFiles = entries.Where(e => !e.IsDirectory && e.Name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();
        if (binFiles.Count > 0)
        {
            string titleId = SaveScannerService.InferTitleIdFromPath(dirPath) ?? "UNKNOWN";
            string? accountId = SaveScannerService.InferAccountIdFromPath(dirPath);

            foreach (var binEntry in binFiles)
            {
                string baseName = binEntry.Name[..^4];
                var containerEntry = entries.FirstOrDefault(e => !e.IsDirectory && e.Name.Equals(baseName, StringComparison.OrdinalIgnoreCase));
                var sealedKey = await TryDownloadSealedKeyAsync(ftp, $"{dirPath}/{binEntry.Name}", ct);
                if (sealedKey is not { IsValidMagic: true } && containerEntry is null)
                    continue;

                var pair = new List<FtpEntry>();
                if (containerEntry is not null) pair.Add(containerEntry);
                pair.Add(binEntry);

                var item = new SaveItem
                {
                    Id = $"FAKEUSB_ENC:{host}:{port}{dirPath}/{binEntry.Name}",
                    Format = SaveFormat.Ps4FakeUsbEncrypted,
                    TitleId = titleId,
                    GameName = titleId,
                    AccountId = accountId ?? "Unknown",
                    AccountIdSource = accountId is not null ? "Fake USB Path" : "Unavailable",
                    SaveDirectoryName = baseName,
                    TotalSizeBytes = pair.Sum(f => f.SizeBytes),
                    LastModifiedUtc = pair.Max(f => f.ModifiedUtc),
                    SavePath = $"ftp://{host}:{port}{dirPath}",
                    RemoteHost = host,
                    RemotePort = port,
                    RemotePath = dirPath,
                    SealedKey = sealedKey,
                    Files = pair.Select(f => new SaveFileEntry
                    {
                        RelativePath = f.Name,
                        FullPath = $"ftp://{host}:{port}{dirPath}/{f.Name}",
                        SizeBytes = f.SizeBytes,
                        LastModifiedUtc = f.ModifiedUtc
                    }).ToList(),
                    Notes = $"Encrypted USB save stored in PS4 Fake USB ({dirPath})."
                };

                TitleLookupService.ApplyMetadataToSave(item, lookup.LookupLocal(titleId));
                results.Add(item);
            }
        }

        foreach (var sub in entries.Where(e => e.IsDirectory))
        {
            await ScanFakeUsbSaveDataDirAsync(ftp, host, port, $"{dirPath}/{sub.Name}", depth + 1, lookup, results, ct);
        }
    }

    private static async Task CollectRemoteFilesRecursiveAsync(
        Ps4FtpClient ftp,
        string baseDir,
        string relPrefix,
        int depth,
        List<(string RelPath, FtpEntry Entry)> output,
        CancellationToken ct)
    {
        if (depth > 3) return;
        string current = string.IsNullOrEmpty(relPrefix) ? baseDir : $"{baseDir}/{relPrefix}";
        var entries = await ftp.ListDirectoryAsync(current, ct);

        foreach (var e in entries)
        {
            string rel = string.IsNullOrEmpty(relPrefix) ? e.Name : $"{relPrefix}/{e.Name}";
            if (e.IsDirectory)
                await CollectRemoteFilesRecursiveAsync(ftp, baseDir, rel, depth + 1, output, ct);
            else
                output.Add((rel, e));
        }
    }

    private static SaveItem BuildHddFtpSaveItem(
        string host,
        int port,
        Ps4AccountInfo account,
        string titleId,
        string remoteTitlePath,
        string slotName,
        List<FtpEntry> pairFiles,
        SealedKeyInfo? sealedKey,
        SfoDocument? metaSfo,
        string? metaIconPath,
        TitleLookupService lookup)
    {
        long totalSize = pairFiles.Sum(f => f.SizeBytes);
        DateTime lastMod = pairFiles.Max(f => f.ModifiedUtc);
        string accountLabel = account.DisplayName;

        var item = new SaveItem
        {
            Id = $"FTP://{host}:{port}{remoteTitlePath}/{slotName}",
            Format = SaveFormat.Ps4Ftp,
            TitleId = titleId,
            GameName = metaSfo?.MainTitle ?? titleId,
            SfoMainTitle = metaSfo?.MainTitle ?? string.Empty,
            Subtitle = metaSfo?.SubTitle ?? string.Empty,
            Detail = metaSfo?.Detail ?? string.Empty,
            AccountId = accountLabel,
            AccountIdSource = "PS4 /user/home/ (FTP)",
            SaveDirectoryName = slotName,
            TotalSizeBytes = totalSize,
            LastModifiedUtc = lastMod,
            SavePath = $"ftp://{host}:{port}{remoteTitlePath}",
            RemoteHost = host,
            RemotePort = port,
            RemotePath = remoteTitlePath,
            IconPath = metaIconPath,
            SfoDocument = metaSfo,
            SealedKey = sealedKey,
            Files = pairFiles.Select(f => new SaveFileEntry
            {
                RelativePath = f.Name,
                FullPath = $"ftp://{host}:{port}{remoteTitlePath}/{f.Name}",
                SizeBytes = f.SizeBytes,
                LastModifiedUtc = f.ModifiedUtc
            }).ToList(),
            Notes = $"Loaded directly from PS4 HDD via FTP ({host}:{port}). Save container (sdimg) is encrypted on the console HDD."
        };

        var meta = lookup.LookupLocal(titleId);
        TitleLookupService.ApplyMetadataToSave(item, meta);
        return item;
    }

    private static async Task<string> TryReadUsernameAsync(Ps4FtpClient ftp, string userId, CancellationToken ct)
    {
        try
        {
            byte[]? nameBytes = await ftp.DownloadBytesAsync($"/user/home/{userId}/username.dat", 256, ct);
            if (nameBytes is { Length: > 0 })
                return ExtractUsername(nameBytes);
        }
        catch { }
        return string.Empty;
    }

    private static async Task<SfoDocument?> TryDownloadSfoAsync(Ps4FtpClient ftp, string remotePath, CancellationToken ct)
    {
        try
        {
            byte[]? sfoBytes = await ftp.DownloadBytesAsync(remotePath, 256 * 1024, ct);
            if (sfoBytes is { Length: >= 20 })
                return SfoParser.Parse(sfoBytes);
        }
        catch { }
        return null;
    }

    private static async Task<string?> TryDownloadIconAsync(Ps4FtpClient ftp, string remotePath, string localPath, CancellationToken ct)
    {
        try
        {
            byte[]? iconBytes = await ftp.DownloadBytesAsync(remotePath, 2 * 1024 * 1024, ct);
            if (iconBytes is { Length: > 16 } && iconBytes[0] == 0x89 && iconBytes[1] == 0x50)
            {
                await File.WriteAllBytesAsync(localPath, iconBytes, ct);
                return localPath;
            }
        }
        catch { }
        return null;
    }

    private static async Task<SealedKeyInfo?> TryDownloadSealedKeyAsync(Ps4FtpClient ftp, string remotePath, CancellationToken ct)
    {
        try
        {
            byte[]? keyBytes = await ftp.DownloadBytesAsync(remotePath, 512, ct);
            if (keyBytes is { Length: >= 64 })
                return SealedKeyParser.Parse(keyBytes);
        }
        catch { }
        return null;
    }

    private sealed record RemoteMetaFile(string ParentPath, FtpEntry Entry, string Name);

    private static async Task<List<RemoteMetaFile>> TryListMetaDirectoryAsync(
        Ps4FtpClient ftp,
        string userId,
        string titleDirName,
        CancellationToken ct)
    {
        foreach (string candidate in new[]
        {
            $"/user/home/{userId}/savedata_meta/user/{titleDirName}",
            $"/user/home/{userId}/savedata_meta/{titleDirName}"
        })
        {
            try
            {
                var entries = await ftp.ListDirectoryAsync(candidate, ct);
                if (entries.Count > 0)
                    return entries.Where(e => !e.IsDirectory).Select(e => new RemoteMetaFile(candidate, e, e.Name)).ToList();
            }
            catch { }
        }
        return new List<RemoteMetaFile>();
    }

    private static string GetFtpIconCacheDir()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PS4SaveViewer",
            "ftp_icons");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string SanitizeRemoteFolderName(string input)
    {
        string trimmed = input.Trim();
        foreach (char c in new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' })
            trimmed = trimmed.Replace(c, '_');
        trimmed = trimmed.Trim('.');
        return string.IsNullOrWhiteSpace(trimmed) ? "PS4_SAVE" : trimmed;
    }

    public static string BuildFakeUsbTargetFolderName(SaveItem save)
    {
        string raw = !string.IsNullOrWhiteSpace(save.SaveDirectoryName)
            ? save.SaveDirectoryName
            : Path.GetFileName(save.SavePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (string.IsNullOrWhiteSpace(raw))
            raw = save.TitleId;

        if (!string.IsNullOrWhiteSpace(save.TitleId) &&
            !string.Equals(save.TitleId, "UNKNOWN", StringComparison.OrdinalIgnoreCase) &&
            !raw.Contains(save.TitleId, StringComparison.OrdinalIgnoreCase))
        {
            raw = $"{save.TitleId}_{raw}";
        }

        return SanitizeRemoteFolderName(raw);
    }

    private static string SanitizeLocalFolderName(string input)
    {
        string name = input.Trim();
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "PS4_SAVE" : name;
    }

    public static string ExtractUsername(byte[] data)
    {
        if (data.Length == 0) return string.Empty;

        // Standard username.dat starts with UTF-8 text at offset 0 terminated by \0
        int nul = Array.IndexOf(data, (byte)0);
        if (nul > 0)
        {
            string head = Encoding.UTF8.GetString(data, 0, Math.Min(nul, 32)).Trim();
            if (IsValidUsernameText(head)) return head;
        }
        else if (nul < 0)
        {
            string whole = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 32)).Trim();
            if (IsValidUsernameText(whole)) return whole;
        }

        // Fallback if username.dat has a small binary header before the UTF-8 string
        int limit = Math.Min(data.Length, 64);
        int start = -1;
        for (int i = 0; i < limit; i++)
        {
            byte b = data[i];
            bool printable = b >= 0x20 && b != 0x7F;
            if (printable && start < 0)
            {
                start = i;
            }
            else if (!printable && start >= 0)
            {
                int len = i - start;
                if (len >= 2)
                {
                    string candidate = Encoding.UTF8.GetString(data, start, Math.Min(len, 32)).Trim();
                    if (IsValidUsernameText(candidate)) return candidate;
                }
                start = -1;
            }
        }

        if (start >= 0 && limit - start >= 2)
        {
            string tail = Encoding.UTF8.GetString(data, start, Math.Min(limit - start, 32)).Trim();
            if (IsValidUsernameText(tail)) return tail;
        }

        return string.Empty;
    }

    private static bool IsValidUsernameText(string text)
    {
        if (text.Length == 0 || text.Length > 32) return false;
        foreach (char c in text)
        {
            if (char.IsControl(c)) return false;
        }
        return true;
    }
}
