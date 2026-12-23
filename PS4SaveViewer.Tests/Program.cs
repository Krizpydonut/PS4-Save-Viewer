using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PS4SaveViewer.Core.Models;
using PS4SaveViewer.Core.Services;

namespace PS4SaveViewer.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static async Task<int> Main()
    {
        Console.WriteLine("Running PS4SaveViewer Test Suite...\n");

        Run("SfoParser parses valid PS4 PARAM.SFO", TestSfoParserValid);
        Run("SfoParser rejects invalid magic and truncated buffers", TestSfoParserInvalid);
        Run("SealedKeyParser parses 96-byte and 64-byte pfsSKKey", TestSealedKeyParser);
        Run("TitleRegionResolver resolves prefixes and Content IDs", TestTitleRegionResolver);
        await RunAsync("TitleLookupService HMAC URLs, mocked HTTP lookup, and disk cache", TestTitleLookupService);
        Run("SaveScannerService scans encrypted USB & decrypted saves", TestSaveScanner);
        Run("SaveExporter exports text, JSON, and CSV", TestSaveExporter);
        await RunAsync("Ps4FtpService parses FTP listings and scans mock PS4 FTP", TestPs4FtpService);
        await RunAsync("SaveArchiveService creates backup ZIP, extracts saves, and blocks Zip-Slip", TestSaveArchiveService);
        Run("SaveNotesService persists per-save notes to JSON", TestSaveNotesService);
        Run("SaveSyncService compares active saves against PC backup folder", TestSaveSyncService);
        Run("SaveRegionConverterService validates region pairs and swaps decrypted payload safely", TestSaveRegionConverterService);

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void TestSfoParserValid()
    {
        byte[] sfoBytes = BuildSyntheticSfo(
            accountId: 0x1122334455667788UL,
            mainTitle: "God of War",
            subTitle: "Manual Save 01",
            detail: "Midgard - Lake of Nine",
            saveDir: "CUSA07408_00",
            blocks: 512,
            listParam: 42);

        SfoDocument doc = SfoParser.Parse(sfoBytes);
        Assert(doc.VersionFormatted == "1.01", $"Unexpected version: {doc.VersionFormatted}");
        Assert(doc.Entries.Count == 7, $"Expected 7 entries, got {doc.Entries.Count}");
        Assert(doc.TitleId == "CUSA07408", $"Expected CUSA07408, got {doc.TitleId}");
        Assert(doc.MainTitle == "God of War", $"Unexpected MainTitle: {doc.MainTitle}");
        Assert(doc.SubTitle == "Manual Save 01", $"Unexpected SubTitle: {doc.SubTitle}");
        Assert(doc.Detail == "Midgard - Lake of Nine", $"Unexpected Detail: {doc.Detail}");
        Assert(doc.AccountIdHex == "1122334455667788", $"Unexpected AccountIdHex: {doc.AccountIdHex}");
        Assert(doc.SaveDataBlocks == 512, $"Unexpected SaveDataBlocks: {doc.SaveDataBlocks}");
        Assert(doc.AllocatedBlockBytes == 16_777_216L, $"Unexpected AllocatedBlockBytes: {doc.AllocatedBlockBytes}");
        Assert(doc.GetUInt32("SAVEDATA_LIST_PARAM") == 42, "Unexpected SAVEDATA_LIST_PARAM");
    }

    private static void TestSfoParserInvalid()
    {
        bool threwMagic = false;
        try
        {
            SfoParser.Parse(new byte[32]);
        }
        catch (InvalidDataException)
        {
            threwMagic = true;
        }
        Assert(threwMagic, "Expected InvalidDataException on bad magic.");

        bool threwShort = false;
        try
        {
            SfoParser.Parse(new byte[10]);
        }
        catch (InvalidDataException)
        {
            threwShort = true;
        }
        Assert(threwShort, "Expected InvalidDataException on short buffer.");
    }

    private static void TestSealedKeyParser()
    {
        byte[] key96 = BuildSyntheticSealedKey(96);
        var info96 = SealedKeyParser.Parse(key96);
        Assert(info96.IsValidMagic, "Expected valid magic for 96-byte key");
        Assert(info96.Magic == "pfsSKKey", $"Unexpected magic: {info96.Magic}");
        Assert(info96.FileSize == 96, "Expected 96 bytes");
        Assert(info96.IvHex.Length == 32, "Expected 16-byte IV hex (32 chars)");
        Assert(info96.EncryptedKeyHex.Length == 64, "Expected 32-byte key hex (64 chars)");
        Assert(info96.DigestHex is { Length: 64 }, "Expected 32-byte digest hex");

        byte[] key64 = BuildSyntheticSealedKey(64);
        var info64 = SealedKeyParser.Parse(key64);
        Assert(info64.IsValidMagic, "Expected valid magic for 64-byte key");
        Assert(info64.DigestHex is null, "64-byte layout should have null digest");

        var invalid = SealedKeyParser.Parse(new byte[12]);
        Assert(!invalid.IsValidMagic, "12-byte buffer must not be valid magic");
    }

    private static void TestTitleRegionResolver()
    {
        Assert(TitleRegionResolver.NormalizeTitleId("cusa-00411") == "CUSA00411", "Normalization failed");
        Assert(TitleRegionResolver.ResolveFromContentId("UP9000-CUSA07408_00-00000000GODOFWAR").RegionCode == "US", "UP should map to US");
        Assert(TitleRegionResolver.ResolveFromContentId("EP1004-CUSA00411_00-GTAVDIGITALDOWNL").RegionCode == "EU", "EP should map to EU");
        Assert(TitleRegionResolver.ResolveFromContentId("JP0001-CUSA00001_00-TEST").RegionCode == "JP", "JP should map to JP");
        Assert(TitleRegionResolver.ResolveFromContentId("HP0001-CUSA00001_00-TEST").RegionCode == "AS", "HP should map to AS");
        Assert(TitleRegionResolver.ResolveFromContentId("KP0001-CUSA00001_00-TEST").RegionCode == "KR", "KP should map to KR");

        Assert(TitleRegionResolver.ResolveFromTitleIdPrefix("PLJM84045").RegionCode == "JP", "PLJM should map to JP");
        Assert(TitleRegionResolver.ResolveFromTitleIdPrefix("PCJS50001").RegionCode == "JP", "PCJS should map to JP");
        Assert(TitleRegionResolver.ResolveFromTitleIdPrefix("PLAS10001").RegionCode == "AS", "PLAS should map to AS");
        Assert(TitleRegionResolver.ResolveFromTitleIdPrefix("PCKS10001").RegionCode == "KR", "PCKS should map to KR");
        Assert(TitleRegionResolver.ResolveFromTitleIdPrefix("CUSA99999").RegionCode == "MULTI", "Unknown CUSA should map to MULTI");
    }

    private static async Task TestTitleLookupService()
    {
        string verUrl = TitleLookupService.BuildUpdateXmlUrl("CUSA06638");
        Assert(verUrl.StartsWith("https://gs-sec.ww.np.dl.playstation.net/plo/np/CUSA06638/", StringComparison.Ordinal), "Bad ver.xml prefix");
        Assert(verUrl.EndsWith("/CUSA06638-ver.xml", StringComparison.Ordinal), "Bad ver.xml suffix");

        string tmdbUrl = TitleLookupService.BuildTmdb2Url("CUSA00756");
        Assert(tmdbUrl.StartsWith("https://tmdb.np.dl.playstation.net/tmdb2/CUSA00756_00_", StringComparison.Ordinal), "Bad tmdb2 prefix");
        Assert(tmdbUrl.EndsWith("/CUSA00756_00.json", StringComparison.Ordinal), "Bad tmdb2 suffix");

        string tempCache = Path.Combine(Path.GetTempPath(), $"ps4sv_cache_{Guid.NewGuid():N}");
        try
        {
            byte[] fakePng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0, 1, 2, 3, 4, 5, 6 };
            var handler = new FakeHttpHandler(url =>
            {
                if (url.EndsWith("-ver.xml", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            <titlepatch titleid="CUSA98765">
                              <tag name="1" mandatory="true">
                                <package version="01.15" size="123456" content_id="EP1000-CUSA98765_00-MOCKGAMEDEMO0000">
                                  <paramsfo><title>Mock Adventure EU</title></paramsfo>
                                </package>
                              </tag>
                            </titlepatch>
                            """, Encoding.UTF8, "application/xml")
                    };
                }
                if (url.EndsWith("_00.json", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""
                            {
                              "npTitleId": "CUSA98765_00",
                              "names": [{ "name": "Mock Adventure EU" }],
                              "icons": [{ "icon": "https://example.invalid/icon0.png" }]
                            }
                            """, Encoding.UTF8, "application/json")
                    };
                }
                if (url.EndsWith("icon0.png", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ByteArrayContent(fakePng)
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            });

            using (var http = new HttpClient(handler))
            using (var lookup = new TitleLookupService(tempCache, http))
            {
                var meta = await lookup.LookupOnlineAsync("CUSA98765");
                Assert(meta.GameName == "Mock Adventure EU", $"Unexpected GameName: {meta.GameName}");
                Assert(meta.RegionCode == "EU", $"Expected EU, got {meta.RegionCode}");
                Assert(meta.LatestPatchVersion == "01.15", $"Expected 01.15, got {meta.LatestPatchVersion}");
                Assert(meta.ContentId == "EP1000-CUSA98765_00-MOCKGAMEDEMO0000", "Unexpected ContentId");
                Assert(!string.IsNullOrEmpty(meta.CachedIconPath) && File.Exists(meta.CachedIconPath), "Icon was not cached");
            }

            // Verify generic SFO MAINTITLE ("System Data") is enriched with resolved GameName
            var systemSave = new SaveItem
            {
                Id = "dec-system-data",
                Format = SaveFormat.Decrypted,
                TitleId = "CUSA98765",
                GameName = "System Data",
                SfoMainTitle = "System Data",
                Subtitle = "Save Slot 1",
                SavePath = tempCache
            };
            using (var lookup2 = new TitleLookupService(tempCache))
            {
                var cached = lookup2.LookupLocal("CUSA98765");
                Assert(cached.GameName == "Mock Adventure EU", "Disk cache reload failed");
                Assert(cached.RegionCode == "EU", "Disk cache region reload failed");

                TitleLookupService.ApplyMetadataToSave(systemSave, cached);
                Assert(systemSave.DisplayTitle == "Mock Adventure EU", $"Expected resolved game title, got {systemSave.DisplayTitle}");
                Assert(systemSave.DisplaySubtitle == "System Data • Save Slot 1", $"Unexpected DisplaySubtitle: {systemSave.DisplaySubtitle}");
            }
        }
        finally
        {
            if (Directory.Exists(tempCache))
                Directory.Delete(tempCache, recursive: true);
        }
    }

    private static void TestSaveScanner()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ps4sv_scan_{Guid.NewGuid():N}");
        string tempCache = Path.Combine(tempRoot, "cache");
        try
        {
            // 1. Create encrypted USB save: PS4/SAVEDATA/1a2b3c4d5e6f7890/CUSA00411/SAVEDATA00 (+ .bin)
            string encDir = Path.Combine(tempRoot, "USB", "PS4", "SAVEDATA", "1a2b3c4d5e6f7890", "CUSA00411");
            Directory.CreateDirectory(encDir);
            File.WriteAllBytes(Path.Combine(encDir, "SAVEDATA00"), new byte[4096]);
            File.WriteAllBytes(Path.Combine(encDir, "SAVEDATA00.bin"), BuildSyntheticSealedKey(96));

            // 2. Create decrypted save: Decrypted/CUSA07408/SLOT00/sce_sys/param.sfo + icon0.png + save.dat
            string decDir = Path.Combine(tempRoot, "Decrypted", "CUSA07408", "SLOT00");
            string sceSys = Path.Combine(decDir, "sce_sys");
            Directory.CreateDirectory(sceSys);
            File.WriteAllBytes(
                Path.Combine(sceSys, "param.sfo"),
                BuildSyntheticSfo(0xAABBCCDDEEFF0011UL, "God of War", "Save Slot 1", "Realm Travel", "CUSA07408_00", 1024, 1));
            File.WriteAllBytes(Path.Combine(sceSys, "icon0.png"), new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(decDir, "save.dat"), new byte[2048]);

            using var lookup = new TitleLookupService(tempCache);
            var scanner = new SaveScannerService(lookup);
            var items = scanner.ScanPaths(new[] { tempRoot });

            Assert(items.Count == 2, $"Expected 2 saves, found {items.Count}");

            var enc = items.Single(i => i.Format == SaveFormat.EncryptedUsb);
            Assert(enc.TitleId == "CUSA00411", $"Expected CUSA00411, got {enc.TitleId}");
            Assert(enc.GameName == "Grand Theft Auto V", $"Expected offline DB match, got {enc.GameName}");
            Assert(enc.RegionCode == "EU", $"Expected EU, got {enc.RegionCode}");
            Assert(enc.AccountId == "1a2b3c4d5e6f7890", $"Unexpected AccountId: {enc.AccountId}");
            Assert(enc.SealedKey is { IsValidMagic: true }, "Sealed key should be valid");
            Assert(enc.Files.Count == 2, "Encrypted save should list container + .bin");

            var dec = items.Single(i => i.Format == SaveFormat.Decrypted);
            Assert(dec.TitleId == "CUSA07408", $"Expected CUSA07408, got {dec.TitleId}");
            Assert(dec.GameName == "God of War", $"Expected God of War, got {dec.GameName}");
            Assert(dec.RegionCode == "US", $"Expected US from offline DB, got {dec.RegionCode}");
            Assert(dec.AccountId == "aabbccddeeff0011", $"Unexpected AccountId: {dec.AccountId}");
            Assert(!string.IsNullOrEmpty(dec.IconPath), "Expected sce_sys/icon0.png");
            Assert(dec.Files.Count == 3, "Decrypted save should list all 3 files");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void TestSaveExporter()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ps4sv_exp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var items = new List<SaveItem>
            {
                new()
                {
                    Id = "test-1",
                    Format = SaveFormat.Decrypted,
                    TitleId = "CUSA00419",
                    GameName = "Grand Theft Auto V",
                    RegionCode = "US",
                    RegionDisplay = "North America (US)",
                    DiscRegionCode = "R1",
                    AccountId = "0123456789abcdef",
                    SaveDirectoryName = "CUSA00419_00",
                    TotalSizeBytes = 102400,
                    LastModifiedUtc = DateTime.UtcNow,
                    SavePath = @"D:\Saves\CUSA00419"
                }
            };

            string summary = SaveExporter.BuildTextSummary(items[0]);
            Assert(summary.Contains("Grand Theft Auto V") && summary.Contains("CUSA00419"), "Summary missing expected fields");

            string jsonPath = Path.Combine(tempDir, "out.json");
            SaveExporter.ExportJson(jsonPath, items);
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            Assert(doc.RootElement.GetArrayLength() == 1, "Expected 1 JSON item");

            string csvPath = Path.Combine(tempDir, "out.csv");
            SaveExporter.ExportCsv(csvPath, items);
            string[] lines = File.ReadAllLines(csvPath);
            Assert(lines.Length == 2 && lines[1].Contains("CUSA00419"), "CSV export invalid");
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private static async Task TestPs4FtpService()
    {
        var (pasvIp, pasvPort) = Ps4FtpClient.ParsePasvEndpoint("Entering Passive Mode (192,168,1,50,8,73)", "127.0.0.1");
        Assert(pasvIp == "192.168.1.50" && pasvPort == (8 * 256 + 73), "PASV parse failed");

        var zeroPasv = Ps4FtpClient.ParsePasvEndpoint("Entering Passive Mode (0,0,0,0,10,5)", "10.0.0.2");
        Assert(zeroPasv.Host == "10.0.0.2" && zeroPasv.Port == (10 * 256 + 5), "Zero PASV fallback failed");

        var dirEntry = Ps4FtpClient.ParseUnixListLine("drwxr-xr-x 1 root wheel 4096 Dec 22 20:15 CUSA00411");
        Assert(dirEntry is { IsDirectory: true, Name: "CUSA00411" }, "Unix dir LIST parse failed");

        var fileEntry = Ps4FtpClient.ParseUnixListLine("-rw-r--r-- 1 root wheel 16777216 Dec 22 20:15 sdimg_SAVE00");
        Assert(fileEntry is { IsDirectory: false, Name: "sdimg_SAVE00", SizeBytes: 16777216 }, "Unix file LIST parse failed");

        Assert(Ps4FtpService.ExtractUsername(Encoding.UTF8.GetBytes("Krizpy\0\0\0\0")) == "Krizpy", "Username extraction failed");

        // Spin up a tiny loopback mock GoldHEN FTP server
        byte[] sealedKey = BuildSyntheticSealedKey(96);
        byte[] sfoBytes = BuildSyntheticSfo(0x123456789ABCDEF0UL, "Grand Theft Auto V", "Story Save 1", "Los Santos", "CUSA00411_00", 512, 1);
        byte[] iconBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };

        using var ftpServer = new MockFtpServer(new Dictionary<string, List<string>>
        {
            ["/user/home"] = new() { "drwxr-xr-x 1 root wheel 0 Dec 22 20:00 10000000" },
            ["/user/home/10000000/savedata"] = new() { "drwxr-xr-x 1 root wheel 0 Dec 22 20:00 CUSA00411" },
            ["/user/home/10000000/savedata/CUSA00411"] = new()
            {
                "-rw-r--r-- 1 root wheel 16777216 Dec 22 20:15 sdimg_SAVE00",
                "-rw-r--r-- 1 root wheel 96 Dec 22 20:15 SAVE00.bin"
            },
            ["/user/home/10000000/savedata_meta/user/CUSA00411"] = new()
            {
                "-rw-r--r-- 1 root wheel 256 Dec 22 20:15 param.sfo",
                "-rw-r--r-- 1 root wheel 18 Dec 22 20:15 icon0.png"
            }
        },
        new Dictionary<string, byte[]>
        {
            ["/user/home/10000000/username.dat"] = Encoding.UTF8.GetBytes("PlayerOne\0\0"),
            ["/user/home/10000000/savedata/CUSA00411/SAVE00.bin"] = sealedKey,
            ["/user/home/10000000/savedata_meta/user/CUSA00411/param.sfo"] = sfoBytes,
            ["/user/home/10000000/savedata_meta/user/CUSA00411/icon0.png"] = iconBytes
        });

        ftpServer.Start();
        var accounts = await Ps4FtpService.DiscoverAccountsAsync("127.0.0.1", ftpServer.Port);
        Assert(accounts.Count == 1 && accounts[0].UserId == "10000000" && accounts[0].Username == "PlayerOne", "Account discovery failed");

        string tempCache = Path.Combine(Path.GetTempPath(), $"ps4sv_ftp_{Guid.NewGuid():N}");
        try
        {
            using var lookup = new TitleLookupService(tempCache);
            var saves = await Ps4FtpService.ScanSavesAsync("127.0.0.1", ftpServer.Port, "10000000", lookup, source: Ps4ScanSource.HddOnly);
            Assert(saves.Count == 1, $"Expected 1 FTP save, got {saves.Count}");
            var save = saves[0];
            Assert(save.Format == SaveFormat.Ps4Ftp, "Expected Ps4Ftp format");
            Assert(save.TitleId == "CUSA00411", $"Expected CUSA00411, got {save.TitleId}");
            Assert(save.GameName == "Grand Theft Auto V", $"Unexpected game name: {save.GameName}");
            Assert(save.RegionCode == "EU", $"Expected EU, got {save.RegionCode}");
            Assert(save.AccountId == "PlayerOne (10000000)", $"Unexpected AccountId: {save.AccountId}");
            Assert(save.SealedKey is { IsValidMagic: true }, "Expected parsed sealed key");
            Assert(save.SfoDocument is not null && save.Subtitle == "Story Save 1", "Expected parsed meta PARAM.SFO");

            // Test uploading a decrypted save to Fake USB (/data/fakeusb/PS4/APOLLO/), conflict check, overwrite, scan, and download back to PC
            string localUploadDir = Path.Combine(tempCache, "upload_src");
            string localSceSys = Path.Combine(localUploadDir, "sce_sys");
            Directory.CreateDirectory(localSceSys);
            File.WriteAllBytes(Path.Combine(localSceSys, "param.sfo"), sfoBytes);
            File.WriteAllBytes(Path.Combine(localSceSys, "icon0.png"), iconBytes);
            File.WriteAllBytes(Path.Combine(localUploadDir, "world.dat"), Encoding.UTF8.GetBytes("MODDED_WORLD"));

            // Seed stale file inside Fake USB to verify overwrite removes old files cleanly
            ftpServer.SeedFakeUsbFile("/data/fakeusb/PS4/APOLLO/CUSA00411_00/stale.txt", Encoding.UTF8.GetBytes("OLD"));
            Assert(await Ps4FtpService.FakeUsbFolderExistsAsync("127.0.0.1", ftpServer.Port, "CUSA00411_00"), "Expected existing Fake USB folder");

            string uploadedPath = await Ps4FtpService.UploadDecryptedSaveToFakeUsbAsync(
                "127.0.0.1", ftpServer.Port, localUploadDir, "CUSA00411_00", overwriteExisting: true);
            Assert(uploadedPath == "/data/fakeusb/PS4/APOLLO/CUSA00411_00", $"Unexpected uploaded path: {uploadedPath}");
            Assert(!ftpServer.HasFile("/data/fakeusb/PS4/APOLLO/CUSA00411_00/stale.txt"), "Stale file should be removed on clean overwrite");

            var fakeUsbSaves = await Ps4FtpService.ScanSavesAsync("127.0.0.1", ftpServer.Port, null, lookup, source: Ps4ScanSource.FakeUsbOnly);
            Assert(fakeUsbSaves.Count == 1, $"Expected 1 Fake USB save, got {fakeUsbSaves.Count}");
            var fSave = fakeUsbSaves[0];
            Assert(fSave.Format == SaveFormat.Ps4FakeUsbDecrypted, "Expected Ps4FakeUsbDecrypted format");
            Assert(fSave.CanDownloadFromPs4, "Fake USB save should be downloadable");
            Assert(!string.IsNullOrEmpty(fSave.IconPath), "Expected Fake USB icon0.png downloaded");

            var conflicts = await Ps4FtpService.InspectFakeUsbConflictsAsync(
                "127.0.0.1",
                ftpServer.Port,
                new[] { "CUSA00411_00", "DOES_NOT_EXIST" },
                lookup);
            Assert(conflicts.Count == 1 && conflicts.ContainsKey("CUSA00411_00"), "Expected conflict detection for CUSA00411_00 only");
            Assert(conflicts["CUSA00411_00"].TotalSizeBytes > 0 && !string.IsNullOrEmpty(conflicts["CUSA00411_00"].IconPath), "Expected conflict metadata & icon");

            string downloadRoot = Path.Combine(tempCache, "downloaded");
            string downloadedFolder = await Ps4FtpService.DownloadRemoteSaveToPcAsync(fSave, downloadRoot);
            string downloadedWorld = Path.Combine(downloadedFolder, "world.dat");
            Assert(File.Exists(downloadedWorld), "Downloaded world.dat missing");
            Assert(File.ReadAllText(downloadedWorld) == "MODDED_WORLD", "Downloaded payload mismatch");
            Assert(File.Exists(Path.Combine(downloadedFolder, "sce_sys", "param.sfo")), "Downloaded sce_sys/param.sfo missing");
            if (fSave.LastModifiedUtc != DateTime.MinValue)
            {
                var worldEntry = fSave.Files.First(f => f.RelativePath.EndsWith("world.dat", StringComparison.OrdinalIgnoreCase));
                Assert(Math.Abs((File.GetLastWriteTimeUtc(downloadedWorld) - worldEntry.LastModifiedUtc).TotalSeconds) <= 2,
                    "Downloaded file did not preserve remote LastModifiedUtc");
            }

            // Test deleting Fake USB save over FTP and local downloaded decrypted save
            await Ps4FtpService.DeleteSaveAsync(fSave);
            Assert(!await Ps4FtpService.FakeUsbFolderExistsAsync("127.0.0.1", ftpServer.Port, "CUSA00411_00"), "Fake USB save was not deleted");

            var localScanned = new SaveScannerService(lookup).ScanPaths(new[] { downloadedFolder });
            Assert(localScanned.Count == 1, "Expected 1 local downloaded save");
            Assert(Ps4FtpService.BuildFakeUsbTargetFolderName(new SaveItem
            {
                Id = "t1",
                SavePath = "C:\\Saves\\SLOT01",
                TitleId = "CUSA00411",
                SaveDirectoryName = "SLOT01"
            }) == "CUSA00411_SLOT01", "Expected TitleId_Slot target folder name");
            Assert(Ps4FtpService.BuildFakeUsbTargetFolderName(new SaveItem
            {
                Id = "t2",
                SavePath = "C:\\Saves\\CUSA00411_SLOT01",
                TitleId = "CUSA00411",
                SaveDirectoryName = "CUSA00411_SLOT01"
            }) == "CUSA00411_SLOT01", "Should not duplicate TitleId prefix in target folder name");

            await Ps4FtpService.DeleteSaveAsync(localScanned[0]);
            Assert(!Directory.Exists(downloadedFolder), "Local save folder was not deleted");

            // Test BinLoader payload decryption + /data/decryptedSaves status polling + transfer to PC
            Assert(save.CanDecryptWithPayload, "PS4 HDD save should support payload decryption");
            using var mockBinLoader = new TcpListener(IPAddress.Loopback, 0);
            mockBinLoader.Start();
            int binPort = ((IPEndPoint)mockBinLoader.LocalEndpoint).Port;
            byte[] fakePayload = File.Exists(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PS4SaveViewer.App", "Assets", "ps4_save_decrypt.bin"))
                ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PS4SaveViewer.App", "Assets", "ps4_save_decrypt.bin"))
                : new byte[] { 0xE9, 0x00, 0x00, 0x00, 0x00, 0xC3 };

            var payloadTask = Task.Run(async () =>
            {
                using var tcpClient = await mockBinLoader.AcceptTcpClientAsync();
                using var net = tcpClient.GetStream();
                using var ms = new MemoryStream();
                await net.CopyToAsync(ms);
                Assert(ms.Length == fakePayload.Length, $"BinLoader expected {fakePayload.Length} payload bytes, got {ms.Length}");

                // Simulate PS4 payload writing decrypted output + COMPLETE status
                ftpServer.SeedFakeUsbFile("/data/decryptedSaves/CUSA00411_SAVE00/sce_sys/param.sfo", sfoBytes);
                ftpServer.SeedFakeUsbFile("/data/decryptedSaves/CUSA00411_SAVE00/save_decrypted.dat", Encoding.UTF8.GetBytes("DECRYPTED_HDD_SAVE"));
                ftpServer.SeedFakeUsbFile("/data/decryptedSaves/.status.txt",
                    Encoding.UTF8.GetBytes("STATE=COMPLETE\nFILES=2\nOUT_DIR=/data/decryptedSaves/CUSA00411_SAVE00\nMSG=Decryption Complete!\n"));
            });

            var statuses = new List<string>();
            var decryptOut = Path.Combine(tempCache, "decrypted_pc");
            var res = await Ps4FtpService.DecryptAndDownloadHddSaveAsync(
                save,
                fakePayload,
                decryptOut,
                binLoaderPort: binPort,
                removeRemoteTempAfterDownload: true,
                progress: new Progress<string>(s => statuses.Add(s)));

            await payloadTask;
            Assert(res.TransferredFileCount == 2, $"Expected 2 decrypted files transferred, got {res.TransferredFileCount}");
            Assert(File.ReadAllText(Path.Combine(res.LocalFolder, "save_decrypted.dat")) == "DECRYPTED_HDD_SAVE",
                "Transferred decrypted file content mismatch");
            Assert(File.Exists(Path.Combine(res.LocalFolder, "sce_sys", "param.sfo")),
                "Transferred decrypted sce_sys/param.sfo missing");
            Assert(!ftpServer.HasFile("/data/decryptedSaves/.job.txt"), "Remote .job.txt should be cleaned up");
            Assert(!ftpServer.HasFile("/data/decryptedSaves/.status.txt"), "Remote .status.txt should be cleaned up");
            Assert(!ftpServer.HasFile("/data/decryptedSaves/CUSA00411_SAVE00/save_decrypted.dat"), "Remote temp folder should be cleaned up");
        }
        finally
        {
            if (Directory.Exists(tempCache))
                Directory.Delete(tempCache, recursive: true);
        }
    }

    private static async Task TestSaveArchiveService()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ps4sv_arch_{Guid.NewGuid():N}");
        try
        {
            string saveDir = Path.Combine(tempRoot, "CUSA00411_00");
            Directory.CreateDirectory(Path.Combine(saveDir, "sce_sys"));
            await File.WriteAllBytesAsync(
                Path.Combine(saveDir, "sce_sys", "param.sfo"),
                BuildSyntheticSfo(0x1122334455667788, "Minecraft", "Survival", "World 1", "WORLD01", 8, 1));
            await File.WriteAllTextAsync(Path.Combine(saveDir, "world.dat"), "ZIP_WORLD");

            var lookup = new TitleLookupService(
                Path.Combine(tempRoot, "cache"),
                new HttpClient(new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));
            var scanned = new SaveScannerService(lookup).ScanPaths(new[] { saveDir });
            Assert(scanned.Count == 1, "Expected 1 scanned save for archive test");

            string suggestedName = SaveArchiveService.BuildOrganizedZipFileName(scanned[0]);
            Assert(suggestedName.Contains("CUSA00411") && suggestedName.EndsWith(".zip"), $"Unexpected ZIP name: {suggestedName}");

            string zipPath = Path.Combine(tempRoot, "backups", suggestedName);
            await SaveArchiveService.CreateBackupZipAsync(scanned[0], zipPath);
            Assert(File.Exists(zipPath), "Backup ZIP was not created");

            string extractDir = Path.Combine(tempRoot, "extracted");
            var extracted = SaveArchiveService.ExtractDecryptedSavesFromZip(zipPath, extractDir);
            Assert(extracted.Count == 1, $"Expected 1 extracted save, got {extracted.Count}");
            Assert(extracted[0].TitleId == "CUSA00411", $"Unexpected TitleId: {extracted[0].TitleId}");
            Assert(File.ReadAllText(Path.Combine(extracted[0].SaveFolder, "world.dat")) == "ZIP_WORLD", "Extracted payload mismatch");

            // Group backup ZIP containing multiple saves
            string saveDir2 = Path.Combine(tempRoot, "CUSA00411_01");
            Directory.CreateDirectory(Path.Combine(saveDir2, "sce_sys"));
            await File.WriteAllBytesAsync(
                Path.Combine(saveDir2, "sce_sys", "param.sfo"),
                BuildSyntheticSfo(0x1122334455667788, "Minecraft", "Creative", "World 2", "WORLD02", 8, 2));
            await File.WriteAllTextAsync(Path.Combine(saveDir2, "world.dat"), "ZIP_WORLD_2");

            var bothScanned = new SaveScannerService(lookup).ScanPaths(new[] { saveDir, saveDir2 });
            string groupZip = Path.Combine(tempRoot, "backups", SaveArchiveService.BuildGroupBackupZipFileName("Minecraft", "CUSA00411", "MULTI", bothScanned.Count));
            await SaveArchiveService.CreateGroupBackupZipAsync(bothScanned, groupZip);
            var groupExtracted = SaveArchiveService.ExtractDecryptedSavesFromZip(groupZip, Path.Combine(tempRoot, "group_extracted"));
            Assert(groupExtracted.Count == 2, $"Expected 2 saves extracted from group ZIP, got {groupExtracted.Count}");

            // Verify Zip-Slip traversal protection
            string slipZip = Path.Combine(tempRoot, "slip.zip");
            using (var archive = ZipFile.Open(slipZip, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../../evil.txt");
                using var sw = new StreamWriter(entry.Open());
                sw.Write("bad");
            }

            bool rejected = false;
            try
            {
                SaveArchiveService.ExtractDecryptedSavesFromZip(slipZip, Path.Combine(tempRoot, "slip_out"));
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            Assert(rejected, "Expected Zip-Slip entry to throw InvalidDataException");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void TestSaveNotesService()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ps4sv_notes_{Guid.NewGuid():N}");
        try
        {
            var save = new SaveItem
            {
                Id = "save-id-1",
                SavePath = Path.Combine(tempRoot, "CUSA00411_SLOT01"),
                TitleId = "CUSA00411",
                SaveDirectoryName = "SLOT01",
                GameName = "Minecraft"
            };

            var notes1 = new SaveNotesService(tempRoot);
            Assert(notes1.GetNote(save) == string.Empty, "Expected empty initial note");
            notes1.SetNote(save, "  Ready for boss fight  ");

            var notes2 = new SaveNotesService(tempRoot);
            Assert(notes2.GetNote(save) == "Ready for boss fight", "Note did not persist across service instances");

            notes2.SetNote(save, "   ");
            var notes3 = new SaveNotesService(tempRoot);
            Assert(notes3.GetNote(save) == string.Empty, "Cleared note was not removed");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void TestSaveSyncService()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ps4sv_sync_{Guid.NewGuid():N}");
        try
        {
            string backupRoot = Path.Combine(tempRoot, "pc_backups");
            DateTime baseTime = DateTime.UtcNow.AddHours(-2);

            void CreateBackupSave(string titleId, string slot, DateTime lastWriteUtc)
            {
                string folder = Path.Combine(backupRoot, $"{titleId}_{slot}");
                string sfoPath = Path.Combine(folder, "sce_sys", "param.sfo");
                Directory.CreateDirectory(Path.GetDirectoryName(sfoPath)!);
                File.WriteAllBytes(sfoPath, BuildSyntheticSfo(1, titleId, slot, "Detail", slot, 4, 0));
                File.SetLastWriteTimeUtc(sfoPath, lastWriteUtc);
                Directory.SetLastWriteTimeUtc(folder, lastWriteUtc);
            }

            CreateBackupSave("CUSA00001", "SLOT1", baseTime);
            CreateBackupSave("CUSA00002", "SLOT2", baseTime.AddMinutes(-15));
            CreateBackupSave("CUSA00003", "SLOT3", baseTime.AddMinutes(15));
            CreateBackupSave("CUSA00005", "SLOT5", baseTime);
            long sfoSize5 = new FileInfo(Path.Combine(backupRoot, "CUSA00005_SLOT5", "sce_sys", "param.sfo")).Length;

            var activeSaves = new[]
            {
                new SaveItem { Id = "1", SavePath = "ftp://127.0.0.1/SLOT1", Format = SaveFormat.Ps4FakeUsbDecrypted, TitleId = "CUSA00001", SaveDirectoryName = "SLOT1", LastModifiedUtc = baseTime.AddSeconds(30) },
                new SaveItem { Id = "2", SavePath = "ftp://127.0.0.1/SLOT2", Format = SaveFormat.Ps4FakeUsbDecrypted, TitleId = "CUSA00002", SaveDirectoryName = "SLOT2", LastModifiedUtc = baseTime },
                new SaveItem { Id = "3", SavePath = "ftp://127.0.0.1/SLOT3", Format = SaveFormat.Ps4FakeUsbDecrypted, TitleId = "CUSA00003", SaveDirectoryName = "SLOT3", LastModifiedUtc = baseTime },
                new SaveItem { Id = "4", SavePath = "ftp://127.0.0.1/SLOT4", Format = SaveFormat.Ps4FakeUsbDecrypted, TitleId = "CUSA00004", SaveDirectoryName = "SLOT4", LastModifiedUtc = baseTime },
                new SaveItem
                {
                    Id = "5",
                    SavePath = "ftp://127.0.0.1/SLOT5",
                    Format = SaveFormat.Ps4FakeUsbDecrypted,
                    TitleId = "CUSA00005",
                    SaveDirectoryName = "SLOT5",
                    LastModifiedUtc = baseTime.AddHours(-8),
                    Files = new List<SaveFileEntry>
                    {
                        new SaveFileEntry { RelativePath = "sce_sys/param.sfo", FullPath = "ftp://127.0.0.1/SLOT5/sce_sys/param.sfo", SizeBytes = sfoSize5 }
                    }
                }
            };

            var lookup = new TitleLookupService(
                Path.Combine(tempRoot, "cache"),
                new HttpClient(new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))));

            var results = SaveSyncService.CompareWithBackupFolder(activeSaves, backupRoot, lookup);
            Assert(results["1"].Status == SaveSyncStatus.Synced, $"Expected Synced, got {results["1"].Status}");
            Assert(results["2"].Status == SaveSyncStatus.NewerOnPs4, $"Expected NewerOnPs4, got {results["2"].Status}");
            Assert(results["3"].Status == SaveSyncStatus.NewerOnPc, $"Expected NewerOnPc, got {results["3"].Status}");
            Assert(results["4"].Status == SaveSyncStatus.NotBackedUp, $"Expected NotBackedUp, got {results["4"].Status}");
            Assert(results["5"].Status == SaveSyncStatus.Synced, $"Expected Synced on matching file sizes despite 8h clock skew, got {results["5"].Status}");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void TestSaveRegionConverterService()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ps4sv_region_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            string sourceDir = Path.Combine(tempRoot, "eu_source");
            string dummyEuDir = Path.Combine(tempRoot, "eu_dummy");
            string dummyUsDir = Path.Combine(tempRoot, "us_dummy");
            string outDir = Path.Combine(tempRoot, "converted_us");

            Directory.CreateDirectory(Path.Combine(sourceDir, "sce_sys"));
            Directory.CreateDirectory(Path.Combine(sourceDir, "nested"));
            File.WriteAllBytes(
                Path.Combine(sourceDir, "sce_sys", "param.sfo"),
                BuildSyntheticSfo(0x1111222233334444UL, "Game EU", "Chapter 5", "Level 42", "SAVEDATA01", 8, 1));
            File.WriteAllBytes(Path.Combine(sourceDir, "sce_sys", "keystone"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(sourceDir, "sce_sys", "icon0.png"), [4, 5]);
            File.WriteAllBytes(Path.Combine(sourceDir, "save.dat"), [10, 20, 30, 40]);
            File.WriteAllBytes(Path.Combine(sourceDir, "nested", "chunk.bin"), [50, 60]);

            Directory.CreateDirectory(Path.Combine(dummyEuDir, "sce_sys"));
            File.WriteAllBytes(
                Path.Combine(dummyEuDir, "sce_sys", "param.sfo"),
                BuildSyntheticSfo(0x9999888877776666UL, "Game EU 2", "Empty", "None", "SAVEDATA00", 4, 0));

            Directory.CreateDirectory(Path.Combine(dummyUsDir, "sce_sys"));
            File.WriteAllBytes(
                Path.Combine(dummyUsDir, "sce_sys", "param.sfo"),
                BuildSyntheticSfo(0x9999888877776666UL, "Game US", "New Save", "Empty", "SAVEDATA00", 4, 0));
            File.WriteAllBytes(Path.Combine(dummyUsDir, "sce_sys", "keystone"), [9, 8, 7]);
            File.WriteAllBytes(Path.Combine(dummyUsDir, "old_dummy.dat"), [99]);

            var sourceSave = new SaveItem
            {
                Id = "src-eu",
                SavePath = sourceDir,
                Format = SaveFormat.Decrypted,
                TitleId = "CUSA00001",
                RegionCode = "EU",
                GameName = "Game EU",
                Subtitle = "Chapter 5",
                Detail = "Level 42",
                SaveDirectoryName = "SAVEDATA01"
            };

            var dummyEuSameRegion = new SaveItem
            {
                Id = "dst-eu",
                SavePath = dummyEuDir,
                Format = SaveFormat.Decrypted,
                TitleId = "CUSA00099",
                RegionCode = "EU",
                GameName = "Game EU 2",
                SaveDirectoryName = "SAVEDATA00"
            };

            var dummyUsDiffRegion = new SaveItem
            {
                Id = "dst-us",
                SavePath = dummyUsDir,
                Format = SaveFormat.Decrypted,
                TitleId = "CUSA00002",
                RegionCode = "US",
                GameName = "Game US",
                Subtitle = "New Save",
                Detail = "Empty",
                SaveDirectoryName = "SAVEDATA00"
            };

            var sameSaveCheck = SaveRegionConverterService.ValidatePair(sourceSave, sourceSave);
            Assert(!sameSaveCheck.IsValid, "Same folder pair should be rejected.");

            var sameRegionCheck = SaveRegionConverterService.ValidatePair(sourceSave, dummyEuSameRegion);
            Assert(!sameRegionCheck.IsValid, "Same region pair should be rejected.");
            Assert(sameRegionCheck.ErrorMessage?.Contains("same region", StringComparison.OrdinalIgnoreCase) == true,
                $"Expected same region error message, got: {sameRegionCheck.ErrorMessage}");

            var validCheck = SaveRegionConverterService.ValidatePair(sourceSave, dummyUsDiffRegion);
            Assert(validCheck.IsValid, $"Valid cross-region pair was rejected: {validCheck.ErrorMessage}");

            var result = SaveRegionConverterService.ConvertDecryptedSaveRegion(sourceSave, dummyUsDiffRegion, outDir, copySlotDescriptions: true);
            Assert(result.CopiedPayloadFileCount == 2, $"Expected 2 payload files copied, got {result.CopiedPayloadFileCount}");
            Assert(result.TargetTitleId == "CUSA00002", $"Expected target CUSA00002, got {result.TargetTitleId}");
            Assert(result.UpdatedSfoDescriptions, "Expected SFO descriptions to be updated.");

            Assert(File.Exists(Path.Combine(outDir, "save.dat")) && File.ReadAllBytes(Path.Combine(outDir, "save.dat")).SequenceEqual(new byte[] { 10, 20, 30, 40 }),
                "Converted payload save.dat mismatch.");
            Assert(File.Exists(Path.Combine(outDir, "nested", "chunk.bin")) && File.ReadAllBytes(Path.Combine(outDir, "nested", "chunk.bin")).SequenceEqual(new byte[] { 50, 60 }),
                "Converted nested payload chunk.bin mismatch.");
            Assert(!File.Exists(Path.Combine(outDir, "old_dummy.dat")),
                "Dummy payload file old_dummy.dat should not be in converted output.");
            Assert(File.ReadAllBytes(Path.Combine(outDir, "sce_sys", "keystone")).SequenceEqual(new byte[] { 9, 8, 7 }),
                "Target dummy keystone was not preserved.");

            var parsedOut = SfoParser.Parse(File.ReadAllBytes(Path.Combine(outDir, "sce_sys", "param.sfo")));
            Assert(parsedOut.MainTitle == "Game US", $"Expected target MainTitle 'Game US', got '{parsedOut.MainTitle}'");
            Assert(parsedOut.GetString("SAVEDATA_DIRECTORY") == "SAVEDATA00", $"Expected target SAVEDATA_DIRECTORY 'SAVEDATA00', got '{parsedOut.GetString("SAVEDATA_DIRECTORY")}'");
            Assert(parsedOut.AccountIdHex == "9999888877776666", $"Expected target AccountId preserved, got {parsedOut.AccountIdHex}");
            Assert(parsedOut.SubTitle == "Chapter 5", $"Expected SubTitle 'Chapter 5', got '{parsedOut.SubTitle}'");
            Assert(parsedOut.Detail == "Level 42", $"Expected Detail 'Level 42', got '{parsedOut.Detail}'");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class MockFtpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Dictionary<string, List<string>> _dirs;
        private readonly Dictionary<string, byte[]> _files;
        private readonly HashSet<string> _createdDirs = new(StringComparer.Ordinal);
        private readonly CancellationTokenSource _cts = new();

        public int Port { get; private set; }

        public MockFtpServer(Dictionary<string, List<string>> dirs, Dictionary<string, byte[]> files)
        {
            _dirs = dirs;
            _files = files;
            foreach (var k in dirs.Keys) _createdDirs.Add(k);
        }

        public void SeedFakeUsbFile(string fullPath, byte[] bytes)
        {
            lock (_files)
            {
                _files[fullPath] = bytes;
                string? dir = fullPath[..fullPath.LastIndexOf('/')];
                while (!string.IsNullOrEmpty(dir))
                {
                    _createdDirs.Add(dir);
                    int idx = dir.LastIndexOf('/');
                    dir = idx > 0 ? dir[..idx] : string.Empty;
                }
            }
        }

        public bool HasFile(string fullPath)
        {
            lock (_files) { return _files.ContainsKey(fullPath); }
        }

        public void Start()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoopAsync);
        }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    _ = Task.Run(() => HandleClientAsync(client));
                }
                catch
                {
                    break;
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client)
        {
            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true })
            {
                await writer.WriteLineAsync("220 Mock PS4 FTP Ready");
                TcpListener? dataListener = null;

                while (!_cts.IsCancellationRequested)
                {
                    string? line = await reader.ReadLineAsync(_cts.Token);
                    if (line is null) break;

                    string[] parts = line.Split(' ', 2);
                    string cmd = parts[0].ToUpperInvariant();
                    string arg = parts.Length > 1 ? parts[1].Trim() : string.Empty;

                    if (cmd == "USER") await writer.WriteLineAsync("230 Login ok");
                    else if (cmd == "TYPE") await writer.WriteLineAsync("200 Type set");
                    else if (cmd == "CWD")
                    {
                        bool exists;
                        lock (_files) { exists = arg == "/" || _createdDirs.Contains(arg.TrimEnd('/')); }
                        await writer.WriteLineAsync(exists ? "250 Directory changed" : "550 Not found");
                    }
                    else if (cmd == "MKD")
                    {
                        lock (_files) { _createdDirs.Add(arg.TrimEnd('/')); }
                        await writer.WriteLineAsync($"257 \"{arg}\" created");
                    }
                    else if (cmd == "DELE")
                    {
                        bool removed;
                        lock (_files) { removed = _files.Remove(arg); }
                        await writer.WriteLineAsync(removed ? "250 File deleted" : "550 Not found");
                    }
                    else if (cmd == "RMD")
                    {
                        bool removed;
                        lock (_files) { removed = _createdDirs.Remove(arg.TrimEnd('/')); }
                        await writer.WriteLineAsync(removed ? "250 Directory removed" : "550 Not found");
                    }
                    else if (cmd == "PASV")
                    {
                        dataListener?.Stop();
                        dataListener = new TcpListener(IPAddress.Loopback, 0);
                        dataListener.Start();
                        int p = ((IPEndPoint)dataListener.LocalEndpoint).Port;
                        await writer.WriteLineAsync($"227 Entering Passive Mode (127,0,0,1,{p >> 8},{p & 0xFF})");
                    }
                    else if (cmd == "LIST" && dataListener is not null)
                    {
                        var dataClient = await dataListener.AcceptTcpClientAsync(_cts.Token);
                        List<string> entries = BuildDirListing(arg.TrimEnd('/'));
                        await writer.WriteLineAsync("150 Opening data connection");
                        using (dataClient)
                        using (var ds = dataClient.GetStream())
                        using (var dw = new StreamWriter(ds, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true })
                        {
                            foreach (var e in entries) await dw.WriteLineAsync(e);
                        }
                        await writer.WriteLineAsync("226 Transfer complete");
                        dataListener.Stop();
                        dataListener = null;
                    }
                    else if (cmd == "RETR" && dataListener is not null)
                    {
                        var dataClient = await dataListener.AcceptTcpClientAsync(_cts.Token);
                        byte[]? bytes;
                        lock (_files) { _files.TryGetValue(arg, out bytes); }
                        if (bytes is not null)
                        {
                            await writer.WriteLineAsync("150 Opening data connection");
                            using (dataClient)
                            using (var ds = dataClient.GetStream())
                            {
                                await ds.WriteAsync(bytes, _cts.Token);
                            }
                            await writer.WriteLineAsync("226 Transfer complete");
                        }
                        else
                        {
                            dataClient.Dispose();
                            await writer.WriteLineAsync("550 File not found");
                        }
                        dataListener.Stop();
                        dataListener = null;
                    }
                    else if (cmd == "STOR" && dataListener is not null)
                    {
                        var dataClient = await dataListener.AcceptTcpClientAsync(_cts.Token);
                        await writer.WriteLineAsync("150 Opening data connection");
                        using var ms = new MemoryStream();
                        using (dataClient)
                        using (var ds = dataClient.GetStream())
                        {
                            await ds.CopyToAsync(ms, _cts.Token);
                        }
                        lock (_files) { _files[arg] = ms.ToArray(); }
                        await writer.WriteLineAsync("226 Transfer complete");
                        dataListener.Stop();
                        dataListener = null;
                    }
                    else
                    {
                        await writer.WriteLineAsync("502 Unsupported");
                    }
                }
            }
        }

        private List<string> BuildDirListing(string dir)
        {
            lock (_files)
            {
                if (_dirs.TryGetValue(dir, out var staticEntries))
                    return staticEntries;

                var result = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                string prefix = dir + "/";

                foreach (string d in _createdDirs)
                {
                    if (!d.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string rest = d[prefix.Length..];
                    string child = rest.Split('/')[0];
                    if (seen.Add("D:" + child))
                        result.Add($"drwxr-xr-x 1 root wheel 0 Dec 22 20:15 {child}");
                }

                foreach (var kv in _files)
                {
                    if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string rest = kv.Key[prefix.Length..];
                    if (rest.Contains('/')) continue;
                    if (seen.Add("F:" + rest))
                        result.Add($"-rw-r--r-- 1 root wheel {kv.Value.Length} Dec 22 20:15 {rest}");
                }

                return result;
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            _cts.Dispose();
        }
    }

    private static byte[] BuildSyntheticSealedKey(int size)
    {
        byte[] buf = new byte[size];
        Encoding.ASCII.GetBytes("pfsSKKey").CopyTo(buf, 0);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(0x08, 8), 2);
        for (int i = 0x10; i < size; i++) buf[i] = (byte)(i & 0xFF);
        return buf;
    }

    private static byte[] BuildSyntheticSfo(
        ulong accountId,
        string mainTitle,
        string subTitle,
        string detail,
        string saveDir,
        uint blocks,
        uint listParam)
    {
        var entries = new List<(string Key, ushort Format, byte[] Data, uint MaxLen)>
        {
            ("ACCOUNT_ID", 0x0004, BitConverter.GetBytes(accountId), 8),
            ("DETAIL", 0x0204, NullTermUtf8(detail), 1024),
            ("MAINTITLE", 0x0204, NullTermUtf8(mainTitle), 128),
            ("SAVEDATA_BLOCKS", 0x0404, BitConverter.GetBytes(blocks), 4),
            ("SAVEDATA_DIRECTORY", 0x0204, NullTermUtf8(saveDir), 32),
            ("SAVEDATA_LIST_PARAM", 0x0404, BitConverter.GetBytes(listParam), 4),
            ("SUBTITLE", 0x0204, NullTermUtf8(subTitle), 128)
        };

        using var keyStream = new MemoryStream();
        using var dataStream = new MemoryStream();
        var indexRecords = new List<(ushort KeyOff, ushort Fmt, uint Len, uint MaxLen, uint DataOff)>();

        foreach (var e in entries)
        {
            ushort keyOff = (ushort)keyStream.Position;
            byte[] keyBytes = Encoding.UTF8.GetBytes(e.Key + "\0");
            keyStream.Write(keyBytes);

            uint dataOff = (uint)dataStream.Position;
            dataStream.Write(e.Data);
            while (dataStream.Position % 4 != 0) dataStream.WriteByte(0);

            indexRecords.Add((keyOff, e.Format, (uint)e.Data.Length, e.MaxLen, dataOff));
        }

        while (keyStream.Position % 4 != 0) keyStream.WriteByte(0);

        uint keyTableOffset = 0x14u + (uint)(entries.Count * 16);
        uint dataTableOffset = keyTableOffset + (uint)keyStream.Length;

        using var final = new MemoryStream();
        using var bw = new BinaryWriter(final);
        bw.Write(new byte[] { 0x00, (byte)'P', (byte)'S', (byte)'F' });
        bw.Write(0x00000101u);
        bw.Write(keyTableOffset);
        bw.Write(dataTableOffset);
        bw.Write((uint)entries.Count);

        foreach (var r in indexRecords)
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

    private static byte[] NullTermUtf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        private readonly Func<string, HttpResponseMessage> _responder;

        public FakeHttpHandler(Func<string, HttpResponseMessage> responder) => _responder = responder;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(_responder(request.RequestUri?.ToString() ?? string.Empty));
    }
}

