using System.Buffers.Binary;
using System.Text;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public static class SealedKeyParser
{
    private const string ExpectedMagic = "pfsSKKey";

    public static bool LooksLikeSealedKeyFile(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            if (!info.Exists || info.Length < 64 || info.Length > 4096)
                return false;

            Span<byte> header = stackalloc byte[8];
            using var fs = File.OpenRead(filePath);
            int read = fs.Read(header);
            return read == 8 && Encoding.ASCII.GetString(header) == ExpectedMagic;
        }
        catch
        {
            return false;
        }
    }

    public static SealedKeyInfo Parse(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
        return Parse(data);
    }

    public static SealedKeyInfo Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 64)
        {
            return new SealedKeyInfo
            {
                FileSize = data.Length,
                Magic = Encoding.ASCII.GetString(data[..Math.Min(8, data.Length)]),
                IsValidMagic = false,
                LayoutNote = $"File is {data.Length} bytes (expected 64 or 96 bytes for a PS4 pfsSKKey)."
            };
        }

        string magic = Encoding.ASCII.GetString(data[..8]);
        bool validMagic = magic == ExpectedMagic;
        ulong versionFlags = BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(0x08, 8));
        string versionHex = Convert.ToHexString(data.Slice(0x08, 8));
        string ivHex = Convert.ToHexString(data.Slice(0x10, 16));
        string encKeyHex = Convert.ToHexString(data.Slice(0x20, 32));
        string? digestHex = data.Length >= 96 ? Convert.ToHexString(data.Slice(0x40, 32)) : null;

        string layoutNote = data.Length switch
        {
            96 when validMagic => "Standard 96-byte PS4 pfsSKKey (Sealed Key + 32-byte HMAC/SHA-256 digest).",
            64 when validMagic => "64-byte PS4 pfsSKKey (Sealed Key without trailing digest).",
            _ when validMagic => $"{data.Length}-byte pfsSKKey container.",
            _ => $"Unexpected magic '{magic}' (expected 'pfsSKKey')."
        };

        return new SealedKeyInfo
        {
            FileSize = data.Length,
            Magic = magic,
            IsValidMagic = validMagic,
            VersionOrFlags = versionFlags,
            VersionOrFlagsHex = versionHex,
            IvHex = ivHex,
            EncryptedKeyHex = encKeyHex,
            DigestHex = digestHex,
            LayoutNote = layoutNote
        };
    }
}

