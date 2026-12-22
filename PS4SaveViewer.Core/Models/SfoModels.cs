using System.Text;

namespace PS4SaveViewer.Core.Models;

public enum SfoParamFormat : ushort
{
    Utf8Special = 0x0004,
    Binary = 0x0104,
    Utf8 = 0x0204,
    Int32 = 0x0404
}

public sealed class SfoEntry
{
    public required string Key { get; init; }
    public ushort RawFormat { get; init; }
    public uint Length { get; init; }
    public uint MaxLength { get; init; }
    public uint DataOffset { get; init; }
    public required byte[] RawBytes { get; init; }

    public string FormatName => RawFormat switch
    {
        (ushort)SfoParamFormat.Utf8Special => "Binary / UTF-8S (0x0004)",
        (ushort)SfoParamFormat.Binary => "Binary (0x0104)",
        (ushort)SfoParamFormat.Utf8 => "UTF-8 String (0x0204)",
        (ushort)SfoParamFormat.Int32 => "UInt32 / Int32 (0x0404)",
        _ => $"Unknown (0x{RawFormat:X4})"
    };

    public string? StringValue
    {
        get
        {
            if (RawFormat == (ushort)SfoParamFormat.Utf8)
            {
                return Encoding.UTF8.GetString(RawBytes).TrimEnd('\0');
            }
            if (RawFormat == (ushort)SfoParamFormat.Utf8Special && IsMostlyPrintableAsciiOrUtf8(RawBytes))
            {
                return Encoding.UTF8.GetString(RawBytes).TrimEnd('\0');
            }
            return null;
        }
    }

    public uint? UInt32Value
    {
        get
        {
            if (RawFormat == (ushort)SfoParamFormat.Int32 && RawBytes.Length >= 4)
            {
                return BitConverter.ToUInt32(RawBytes, 0);
            }
            return null;
        }
    }

    public string HexPreview
    {
        get
        {
            if (RawBytes.Length == 0) return "(empty)";
            const int maxBytes = 32;
            var slice = RawBytes.Length > maxBytes ? RawBytes.AsSpan(0, maxBytes) : RawBytes.AsSpan();
            var hex = Convert.ToHexString(slice);
            return RawBytes.Length > maxBytes ? $"{hex}... ({RawBytes.Length} B)" : hex;
        }
    }

    public string DisplayValue
    {
        get
        {
            if (RawFormat == (ushort)SfoParamFormat.Int32 && UInt32Value.HasValue)
            {
                return $"{UInt32Value.Value} (0x{UInt32Value.Value:X8})";
            }
            if (Key == "ACCOUNT_ID" && RawBytes.Length == 8)
            {
                var le = BitConverter.ToUInt64(RawBytes, 0);
                return $"{le:x16} (raw: {Convert.ToHexString(RawBytes)})";
            }
            if (RawFormat == (ushort)SfoParamFormat.Utf8)
            {
                return StringValue ?? string.Empty;
            }
            if (!string.IsNullOrEmpty(StringValue))
            {
                return StringValue;
            }
            return HexPreview;
        }
    }

    private static bool IsMostlyPrintableAsciiOrUtf8(byte[] data)
    {
        var trimmed = data.AsSpan().TrimEnd((byte)0);
        if (trimmed.Length == 0) return false;
        foreach (byte b in trimmed)
        {
            if (b < 0x20 && b != '\t' && b != '\n' && b != '\r')
                return false;
        }
        return true;
    }
}

public sealed class SfoDocument
{
    public uint Version { get; init; }
    public uint KeyTableOffset { get; init; }
    public uint DataTableOffset { get; init; }
    public IReadOnlyList<SfoEntry> Entries { get; init; } = Array.Empty<SfoEntry>();

    public SfoEntry? Find(string key) =>
        Entries.FirstOrDefault(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase));

    public string? GetString(string key) => Find(key)?.StringValue;

    public uint? GetUInt32(string key) => Find(key)?.UInt32Value;

    public byte[]? GetBytes(string key) => Find(key)?.RawBytes;

    public string VersionFormatted => $"{(Version >> 8) & 0xFF}.{(Version & 0xFF):D2}";

    public string? SaveDataDirectory => GetString("SAVEDATA_DIRECTORY");

    public string? TitleId
    {
        get
        {
            var explicitId = GetString("TITLE_ID");
            if (!string.IsNullOrWhiteSpace(explicitId))
                return explicitId.Trim().ToUpperInvariant();

            var dir = SaveDataDirectory;
            if (!string.IsNullOrWhiteSpace(dir))
            {
                var match = System.Text.RegularExpressions.Regex.Match(
                    dir.Trim().ToUpperInvariant(),
                    @"^([A-Z]{4}\d{5})");
                if (match.Success)
                    return match.Groups[1].Value;
            }
            return null;
        }
    }

    public string? MainTitle =>
        FirstNonEmpty(GetString("MAINTITLE"), GetString("TITLE"));

    public string? SubTitle => GetString("SUBTITLE");

    public string? Detail => GetString("DETAIL");

    public uint? SaveDataBlocks => GetUInt32("SAVEDATA_BLOCKS");

    public long? AllocatedBlockBytes => SaveDataBlocks.HasValue ? SaveDataBlocks.Value * 32768L : null;

    public string? AccountIdHex
    {
        get
        {
            var entry = Find("ACCOUNT_ID");
            if (entry is null) return null;
            if (entry.RawBytes.Length == 8)
            {
                ulong val = BitConverter.ToUInt64(entry.RawBytes, 0);
                return val.ToString("x16");
            }
            if (entry.RawBytes.Length > 0 && entry.RawBytes.All(b => b is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f' or >= (byte)'A' and <= (byte)'F' or 0))
            {
                var str = Encoding.ASCII.GetString(entry.RawBytes).TrimEnd('\0');
                if (!string.IsNullOrEmpty(str)) return str.ToLowerInvariant();
            }
            return Convert.ToHexString(entry.RawBytes).ToLowerInvariant();
        }
    }

    public string? AccountIdRawHex
    {
        get
        {
            var bytes = GetBytes("ACCOUNT_ID");
            return bytes is { Length: > 0 } ? Convert.ToHexString(bytes).ToLowerInvariant() : null;
        }
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}

