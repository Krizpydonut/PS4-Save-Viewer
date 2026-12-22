using System.Buffers.Binary;
using System.Net;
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

