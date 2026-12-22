using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public sealed class TitleLookupService : IDisposable
{
    private static readonly byte[] VerXmlHmacKey = Convert.FromHexString(
        "AD62E37F905E06BC19593142281C112CEC0E7EC3E97EFDCAEFCDBAAFA6378D84");

    private static readonly byte[] TmdbHmacKey = Convert.FromHexString(
        "F5DE66D2680E255B2DF79E74F890EBF349262F618BCAE2A9ACCDEE5156CE8DF2CDF2D48C71173CDC2594465B87405D197CF1AED3B7E9671EEB56CA6753C2E6B0");

    private readonly string _cacheDir;
    private readonly string _iconsDir;
    private readonly string _cacheFilePath;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private Dictionary<string, TitleMetadata> _cache = new(StringComparer.OrdinalIgnoreCase);

    public TitleLookupService(string? cacheDirectory = null, HttpClient? httpClient = null)
    {
        _cacheDir = cacheDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PS4SaveViewer");
        _iconsDir = Path.Combine(_cacheDir, "icons");
        _cacheFilePath = Path.Combine(_cacheDir, "title_cache.json");

        Directory.CreateDirectory(_cacheDir);
        Directory.CreateDirectory(_iconsDir);

        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PS4SaveViewer", "1.0"));
        }

        LoadCache();
    }

    public int CachedCount => _cache.Count;

    public TitleMetadata LookupLocal(string? rawTitleId)
    {
        string? titleId = TitleRegionResolver.NormalizeTitleId(rawTitleId);
        if (titleId is null)
        {
            return new TitleMetadata
            {
                TitleId = rawTitleId ?? "UNKNOWN",
                GameName = "Unknown Title",
                RegionCode = "UNKNOWN",
                RegionDisplay = "Unknown Region",
                DiscRegionCode = "Unknown",
                Source = "None"
            };
        }

        if (_cache.TryGetValue(titleId, out var cached))
        {
            return CloneMetadata(cached);
        }

        var offline = OfflineTitleDatabase.TryGet(titleId);
        if (offline is not null)
        {
            return offline;
        }

        var (regionCode, regionDisplay, discRegion) = TitleRegionResolver.ResolveFromTitleIdPrefix(titleId);
        return new TitleMetadata
        {
            TitleId = titleId,
            GameName = $"{titleId} (Unresolved Title)",
            RegionCode = regionCode,
            RegionDisplay = regionDisplay,
            DiscRegionCode = discRegion,
            Source = "Title ID Prefix"
        };
    }

    public async Task<TitleMetadata> LookupOnlineAsync(
        string? rawTitleId,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        string? titleId = TitleRegionResolver.NormalizeTitleId(rawTitleId);
        if (titleId is null)
            return LookupLocal(rawTitleId);

        if (!forceRefresh && _cache.TryGetValue(titleId, out var cached) &&
            cached.Source is not "Title ID Prefix" &&
            !string.IsNullOrWhiteSpace(cached.RegionCode) &&
            cached.RegionCode is not "MULTI" and not "UNKNOWN")
        {
            if (string.IsNullOrEmpty(cached.CachedIconPath) && !string.IsNullOrEmpty(cached.IconUrl))
            {
                cached.CachedIconPath = await TryDownloadIconAsync(titleId, cached.IconUrl, ct);
                await SaveCacheAsync(ct);
            }
            return CloneMetadata(cached);
        }

        var result = OfflineTitleDatabase.TryGet(titleId) ?? LookupLocal(titleId);
        var sources = new List<string>();

        // 1. Sony Update XML (-ver.xml): gives exact Content ID (pinpoints US/EU/JP/AS/KR), game title, and latest patch
        var verInfo = await TryQueryUpdateXmlAsync(titleId, ct);
        if (verInfo is not null)
        {
            if (!string.IsNullOrWhiteSpace(verInfo.Value.Title))
                result.GameName = verInfo.Value.Title!;

            if (!string.IsNullOrWhiteSpace(verInfo.Value.ContentId))
            {
                result.ContentId = verInfo.Value.ContentId;
                var (rc, rd, dr) = TitleRegionResolver.ResolveFromContentId(verInfo.Value.ContentId);
                if (rc != "UNKNOWN")
                {
                    result.RegionCode = rc;
                    result.RegionDisplay = rd;
                    result.DiscRegionCode = dr;
                }
            }

            if (!string.IsNullOrWhiteSpace(verInfo.Value.Version))
                result.LatestPatchVersion = verInfo.Value.Version;

            sources.Add("PlayStation Update XML");
        }

        // 2. Sony TMDB2 JSON: gives official localized title and icon0.png even when no patches exist
        var tmdbInfo = await TryQueryTmdb2Async(titleId, ct);
        if (tmdbInfo is not null)
        {
            if (!string.IsNullOrWhiteSpace(tmdbInfo.Value.Title) &&
                (result.GameName.StartsWith(titleId, StringComparison.OrdinalIgnoreCase) || verInfo?.Title is null))
            {
                result.GameName = tmdbInfo.Value.Title!;
            }

            if (!string.IsNullOrWhiteSpace(tmdbInfo.Value.IconUrl))
            {
                result.IconUrl = tmdbInfo.Value.IconUrl;
                result.CachedIconPath = await TryDownloadIconAsync(titleId, tmdbInfo.Value.IconUrl!, ct);
            }

            sources.Add("PlayStation TMDB2");
        }

        // 3. SerialStation API v1 fallback (especially when region or name is still missing)
        if (result.RegionCode is "MULTI" or "UNKNOWN" ||
            result.GameName.StartsWith(titleId, StringComparison.OrdinalIgnoreCase))
        {
            var ssInfo = await TryQuerySerialStationAsync(titleId, ct);
            if (ssInfo is not null)
            {
                if (!string.IsNullOrWhiteSpace(ssInfo.Value.Name) &&
                    result.GameName.StartsWith(titleId, StringComparison.OrdinalIgnoreCase))
                {
                    result.GameName = ssInfo.Value.Name!;
                }

                if (!string.IsNullOrWhiteSpace(ssInfo.Value.Region) &&
                    result.RegionCode is "MULTI" or "UNKNOWN")
                {
                    var (rc, rd, dr) = TitleRegionResolver.ResolveFromRegionString(ssInfo.Value.Region);
                    if (rc != "UNKNOWN")
                    {
                        result.RegionCode = rc;
                        result.RegionDisplay = rd;
                        result.DiscRegionCode = dr;
                    }
                    else
                    {
                        result.RegionDisplay = ssInfo.Value.Region!;
                    }
                }

                sources.Add("SerialStation API");
            }
        }

        if (sources.Count > 0)
        {
            result.Source = string.Join(" + ", sources);
            result.UpdatedUtc = DateTime.UtcNow;

            await _cacheLock.WaitAsync(ct);
            try
            {
                _cache[titleId] = CloneMetadata(result);
                await SaveCacheCoreAsync(ct);
            }
            finally
            {
                _cacheLock.Release();
            }
        }

        return result;
    }

    public static void ApplyMetadataToSave(SaveItem save, TitleMetadata meta)
    {
        bool metaHasRealTitle = meta.Source is not "Title ID Prefix" and not "None" &&
                                !string.IsNullOrWhiteSpace(meta.GameName) &&
                                !meta.GameName.StartsWith(save.TitleId, StringComparison.OrdinalIgnoreCase);

        if (metaHasRealTitle)
        {
            save.GameName = meta.GameName;
        }
        else if (!string.IsNullOrWhiteSpace(save.SfoMainTitle))
        {
            save.GameName = save.SfoMainTitle;
        }
        else if (!string.IsNullOrWhiteSpace(meta.GameName))
        {
            save.GameName = meta.GameName;
        }

        if (!string.IsNullOrWhiteSpace(meta.RegionCode) && meta.RegionCode != "UNKNOWN")
        {
            save.RegionCode = meta.RegionCode;
            save.RegionDisplay = meta.RegionDisplay;
            save.DiscRegionCode = meta.DiscRegionCode;
        }

        if (!string.IsNullOrWhiteSpace(meta.ContentId))
            save.ContentId = meta.ContentId;

        if (!string.IsNullOrWhiteSpace(meta.LatestPatchVersion))
            save.LatestPatchVersion = meta.LatestPatchVersion;

        if (string.IsNullOrWhiteSpace(save.IconPath) &&
            !string.IsNullOrWhiteSpace(meta.CachedIconPath) &&
            File.Exists(meta.CachedIconPath))
        {
            save.IconPath = meta.CachedIconPath;
        }

        bool hasSfo = save.SfoDocument is not null;
        save.MetadataSource = hasSfo && meta.Source != "Title ID Prefix"
            ? $"PARAM.SFO + {meta.Source}"
            : (hasSfo ? "PARAM.SFO" : meta.Source);
    }

    public static string BuildUpdateXmlUrl(string titleId)
    {
        byte[] payload = Encoding.UTF8.GetBytes($"np_{titleId}");
        byte[] hash = HMACSHA256.HashData(VerXmlHmacKey, payload);
        string hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"https://gs-sec.ww.np.dl.playstation.net/plo/np/{titleId}/{hex}/{titleId}-ver.xml";
    }

    public static string BuildTmdb2Url(string titleId)
    {
        string gameId = $"{titleId}_00";
        byte[] payload = Encoding.UTF8.GetBytes(gameId);
        byte[] hash = HMACSHA1.HashData(TmdbHmacKey, payload);
        string hex = Convert.ToHexString(hash).ToUpperInvariant();
        return $"https://tmdb.np.dl.playstation.net/tmdb2/{gameId}_{hex}/{gameId}.json";
    }

    private async Task<(string? Title, string? ContentId, string? Version)?> TryQueryUpdateXmlAsync(
        string titleId, CancellationToken ct)
    {
        try
        {
            string url = BuildUpdateXmlUrl(titleId);
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;

            string xmlText = await resp.Content.ReadAsStringAsync(ct);
            var doc = XDocument.Parse(xmlText);
            var package = doc.Descendants("package").LastOrDefault();
            if (package is null) return null;

            string? contentId = package.Attribute("content_id")?.Value;
            string? version = package.Attribute("version")?.Value;
            string? title = package.Descendants("title").FirstOrDefault()?.Value?.Trim();

            return (title, contentId, version);
        }
        catch
        {
            return null;
        }
    }

    private async Task<(string? Title, string? IconUrl)?> TryQueryTmdb2Async(
        string titleId, CancellationToken ct)
    {
        try
        {
            string url = BuildTmdb2Url(titleId);
            using var resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            string? title = null;
            if (root.TryGetProperty("names", out var namesEl) && namesEl.ValueKind == JsonValueKind.Array)
            {
                string? fallback = null;
                foreach (var item in namesEl.EnumerateArray())
                {
                    if (!item.TryGetProperty("name", out var nameProp)) continue;
                    string? val = nameProp.GetString();
                    if (string.IsNullOrWhiteSpace(val)) continue;

                    fallback ??= val;
                    if (!item.TryGetProperty("lang", out var langProp))
                    {
                        title = val;
                        break;
                    }
                    string? lang = langProp.GetString();
                    if (string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(lang, "en-US", StringComparison.OrdinalIgnoreCase))
                    {
                        title = val;
                        break;
                    }
                }
                title ??= fallback;
            }

            string? iconUrl = null;
            if (root.TryGetProperty("icons", out var iconsEl) && iconsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in iconsEl.EnumerateArray())
                {
                    if (item.TryGetProperty("icon", out var iconProp))
                    {
                        iconUrl = iconProp.GetString();
                        if (!string.IsNullOrWhiteSpace(iconUrl)) break;
                    }
                }
            }

            return (title, iconUrl);
        }
        catch
        {
            return null;
        }
    }

    private async Task<(string? Name, string? Region)?> TryQuerySerialStationAsync(
        string titleId, CancellationToken ct)
    {
        string hyphenated = titleId.Length == 9
            ? $"{titleId[..4]}-{titleId[4..]}"
            : titleId;

        foreach (string candidate in new[] { titleId, hyphenated })
        {
            try
            {
                string url = $"https://api.serialstation.com/v1/title-ids/{candidate}";
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode) continue;

                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var root = doc.RootElement;

                string? name = TryGetStringProperty(root, "name");
                if (string.IsNullOrWhiteSpace(name) &&
                    root.TryGetProperty("games", out var gamesEl) &&
                    gamesEl.ValueKind == JsonValueKind.Array)
                {
                    var firstGame = gamesEl.EnumerateArray().FirstOrDefault();
                    if (firstGame.ValueKind == JsonValueKind.Object)
                    {
                        name = TryGetStringProperty(firstGame, "name");
                    }
                }

                string? region = ExtractRegionFromJson(root);
                if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(region))
                    return (name, region);
            }
            catch
            {
                // Best-effort lookup
            }
        }

        return null;
    }

    private static string? TryGetStringProperty(JsonElement obj, string propName)
    {
        if (obj.ValueKind == JsonValueKind.Object &&
            obj.TryGetProperty(propName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    private static string? ExtractRegionFromJson(JsonElement root)
    {
        if (root.TryGetProperty("region", out var r))
        {
            if (r.ValueKind == JsonValueKind.String) return r.GetString();
            if (r.ValueKind == JsonValueKind.Object)
                return TryGetStringProperty(r, "name") ?? TryGetStringProperty(r, "code");
        }

        if (root.TryGetProperty("regions", out var rs) && rs.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in rs.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String) return item.GetString();
                if (item.ValueKind == JsonValueKind.Object)
                {
                    var val = TryGetStringProperty(item, "name") ?? TryGetStringProperty(item, "code");
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
        }

        if (root.TryGetProperty("releases", out var rels) && rels.ValueKind == JsonValueKind.Array)
        {
            foreach (var rel in rels.EnumerateArray())
            {
                if (rel.ValueKind != JsonValueKind.Object) continue;
                var val = ExtractRegionFromJson(rel);
                if (!string.IsNullOrWhiteSpace(val)) return val;
            }
        }

        return null;
    }

    private async Task<string?> TryDownloadIconAsync(string titleId, string iconUrl, CancellationToken ct)
    {
        try
        {
            string target = Path.Combine(_iconsDir, $"{titleId}.png");
            if (File.Exists(target) && new FileInfo(target).Length > 0)
                return target;

            byte[] bytes = await _http.GetByteArrayAsync(iconUrl, ct);
            if (bytes.Length < 16) return null;

            await File.WriteAllBytesAsync(target, bytes, ct);
            return target;
        }
        catch
        {
            return null;
        }
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cacheFilePath)) return;
            string json = File.ReadAllText(_cacheFilePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, TitleMetadata>>(json);
            if (loaded is not null)
            {
                _cache = new Dictionary<string, TitleMetadata>(loaded, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            _cache = new Dictionary<string, TitleMetadata>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task SaveCacheAsync(CancellationToken ct)
    {
        await _cacheLock.WaitAsync(ct);
        try
        {
            await SaveCacheCoreAsync(ct);
        }
        finally
        {
            _cacheLock.Release();
        }
    }

    private async Task SaveCacheCoreAsync(CancellationToken ct)
    {
        try
        {
            string json = JsonSerializer.Serialize(_cache, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(_cacheFilePath, json, ct);
        }
        catch
        {
            // Ignore cache persistence errors
        }
    }

    private static TitleMetadata CloneMetadata(TitleMetadata src) => new()
    {
        TitleId = src.TitleId,
        GameName = src.GameName,
        RegionCode = src.RegionCode,
        RegionDisplay = src.RegionDisplay,
        DiscRegionCode = src.DiscRegionCode,
        ContentId = src.ContentId,
        LatestPatchVersion = src.LatestPatchVersion,
        IconUrl = src.IconUrl,
        CachedIconPath = src.CachedIconPath,
        Source = src.Source,
        UpdatedUtc = src.UpdatedUtc
    };

    public void Dispose()
    {
        _cacheLock.Dispose();
        _http.Dispose();
    }
}

