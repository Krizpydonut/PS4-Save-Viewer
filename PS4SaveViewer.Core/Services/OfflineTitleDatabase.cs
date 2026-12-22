using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

/// <summary>
/// Curated offline fallback index of well-known PS4 Title IDs and regional SKUs.
/// Used immediately when offline or before online lookup completes.
/// </summary>
public static class OfflineTitleDatabase
{
    private sealed record Entry(string Name, string RegionCode, string? ContentPrefix = null);

    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CUSA00419"] = new("Grand Theft Auto V", "US", "UP"),
        ["CUSA00411"] = new("Grand Theft Auto V", "EU", "EP"),
        ["CUSA00207"] = new("The Last of Us Remastered", "EU", "EP"),
        ["CUSA00552"] = new("The Last of Us Remastered", "US", "UP"),
        ["CUSA07820"] = new("The Last of Us Part II", "US", "UP"),
        ["CUSA10249"] = new("The Last of Us Part II", "EU", "EP"),
        ["CUSA07408"] = new("God of War", "US", "UP"),
        ["CUSA07410"] = new("God of War", "EU", "EP"),
        ["CUSA34384"] = new("God of War Ragnarök", "US", "UP"),
        ["CUSA34386"] = new("God of War Ragnarök", "EU", "EP"),
        ["CUSA02299"] = new("Marvel's Spider-Man", "US", "UP"),
        ["CUSA11993"] = new("Marvel's Spider-Man", "EU", "EP"),
        ["CUSA20177"] = new("Marvel's Spider-Man: Miles Morales", "US", "UP"),
        ["CUSA03041"] = new("Red Dead Redemption 2", "US", "UP"),
        ["CUSA08519"] = new("Red Dead Redemption 2", "EU", "EP"),
        ["CUSA00900"] = new("Bloodborne", "US", "UP"),
        ["CUSA00208"] = new("Bloodborne", "EU", "EP"),
        ["CUSA03173"] = new("Bloodborne: The Old Hunters Edition", "JP", "JP"),
        ["CUSA18723"] = new("ELDEN RING", "US", "UP"),
        ["CUSA28863"] = new("ELDEN RING", "EU", "EP"),
        ["CUSA11456"] = new("Ghost of Tsushima", "US", "UP"),
        ["CUSA13323"] = new("Ghost of Tsushima", "EU", "EP"),
        ["CUSA16579"] = new("Cyberpunk 2077", "US", "UP"),
        ["CUSA16596"] = new("Cyberpunk 2077", "EU", "EP"),
        ["CUSA00527"] = new("The Witcher 3: Wild Hunt", "US", "UP"),
        ["CUSA01439"] = new("The Witcher 3: Wild Hunt", "EU", "EP"),
        ["CUSA01967"] = new("Horizon Zero Dawn", "US", "UP"),
        ["CUSA10211"] = new("Horizon Zero Dawn: Complete Edition", "US", "UP"),
        ["CUSA10213"] = new("Horizon Zero Dawn: Complete Edition", "EU", "EP"),
        ["CUSA28561"] = new("Horizon Forbidden West", "US", "UP"),
        ["CUSA00341"] = new("Uncharted 4: A Thief's End", "US", "UP"),
        ["CUSA00917"] = new("Uncharted 4: A Thief's End", "EU", "EP"),
        ["CUSA03694"] = new("Dark Souls III", "US", "UP"),
        ["CUSA03365"] = new("Dark Souls III", "EU", "EP"),
        ["CUSA12047"] = new("Sekiro: Shadows Die Twice", "US", "UP"),
        ["CUSA13910"] = new("Sekiro: Shadows Die Twice", "EU", "EP"),
        ["CUSA04777"] = new("Persona 5", "US", "UP"),
        ["CUSA06638"] = new("Persona 5", "EU", "EP"),
        ["CUSA17416"] = new("Persona 5 Royal", "US", "UP"),
        ["CUSA17419"] = new("Persona 5 Royal", "EU", "EP"),
        ["CUSA07211"] = new("Final Fantasy VII Remake", "US", "UP"),
        ["CUSA07187"] = new("Final Fantasy VII Remake", "EU", "EP"),
        ["CUSA01633"] = new("Final Fantasy XV", "US", "UP"),
        ["CUSA01615"] = new("Final Fantasy XV", "EU", "EP"),
        ["CUSA07713"] = new("Monster Hunter: World", "US", "UP"),
        ["CUSA07708"] = new("Monster Hunter: World", "EU", "EP"),
        ["CUSA09193"] = new("Resident Evil 2", "US", "UP"),
        ["CUSA09171"] = new("Resident Evil 2", "EU", "EP"),
        ["CUSA17924"] = new("Resident Evil Village", "US", "UP"),
        ["CUSA18008"] = new("Resident Evil Village", "EU", "EP"),
        ["CUSA04901"] = new("NieR:Automata", "US", "UP"),
        ["CUSA04480"] = new("NieR:Automata", "EU", "EP"),
        ["CUSA00744"] = new("Minecraft: PlayStation 4 Edition", "US", "UP"),
        ["CUSA00265"] = new("Minecraft: PlayStation 4 Edition", "EU", "EP"),
        ["CUSA07022"] = new("Fortnite", "US", "UP"),
        ["CUSA07669"] = new("Fortnite", "EU", "EP"),
        ["CUSA02557"] = new("Fallout 4", "US", "UP"),
        ["CUSA02961"] = new("Fallout 4", "EU", "EP"),
        ["PLJM84045"] = new("Fallout 4", "JP", "JP"),
        ["CUSA05333"] = new("The Elder Scrolls V: Skyrim Special Edition", "US", "UP"),
        ["CUSA05486"] = new("The Elder Scrolls V: Skyrim Special Edition", "EU", "EP"),
        ["CUSA08574"] = new("Call of Duty: Modern Warfare", "US", "UP"),
        ["CUSA15277"] = new("Call of Duty: Modern Warfare", "EU", "EP"),
        ["CUSA31624"] = new("Hogwarts Legacy", "US", "UP"),
        ["CUSA12771"] = new("It Takes Two", "US", "UP"),
        ["CUSA16745"] = new("It Takes Two", "EU", "EP"),
        ["CUSA11260"] = new("Death Stranding", "US", "UP"),
        ["CUSA12605"] = new("Death Stranding", "EU", "EP"),
    };

    public static TitleMetadata? TryGet(string? titleId)
    {
        var normalized = TitleRegionResolver.NormalizeTitleId(titleId);
        if (normalized is null || !Entries.TryGetValue(normalized, out var entry))
            return null;

        var (regionCode, regionDisplay, discRegion) = entry.ContentPrefix is not null
            ? TitleRegionResolver.ResolveFromContentId($"{entry.ContentPrefix}0000")
            : TitleRegionResolver.ResolveFromRegionString(entry.RegionCode);

        return new TitleMetadata
        {
            TitleId = normalized,
            GameName = entry.Name,
            RegionCode = regionCode,
            RegionDisplay = regionDisplay,
            DiscRegionCode = discRegion,
            Source = "Offline Built-in DB"
        };
    }
}

