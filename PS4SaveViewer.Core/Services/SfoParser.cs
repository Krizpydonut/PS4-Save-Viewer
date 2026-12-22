using System.Buffers.Binary;
using System.Text;
using PS4SaveViewer.Core.Models;

namespace PS4SaveViewer.Core.Services;

public static class SfoParser
{
    private static readonly byte[] MagicBytes = { 0x00, (byte)'P', (byte)'S', (byte)'F' };

    public static SfoDocument Parse(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
        return Parse(data);
    }

    public static SfoDocument Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 20)
            throw new InvalidDataException("File is too small to be a valid PARAM.SFO.");

        if (!data[..4].SequenceEqual(MagicBytes))
            throw new InvalidDataException("Invalid PARAM.SFO magic header (expected \\0PSF).");

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0x04, 4));
        uint keyTableOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0x08, 4));
        uint dataTableOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0x0C, 4));
        uint entryCount = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(0x10, 4));

        if (entryCount > 4096)
            throw new InvalidDataException($"Suspicious PARAM.SFO entry count: {entryCount}.");

        long requiredIndexEnd = 0x14L + entryCount * 16L;
        if (requiredIndexEnd > data.Length)
            throw new InvalidDataException("PARAM.SFO index table extends past end of file.");

        if (keyTableOffset > (uint)data.Length || dataTableOffset > (uint)data.Length)
            throw new InvalidDataException("PARAM.SFO table offsets exceed file length.");

        var entries = new List<SfoEntry>((int)entryCount);

        for (int i = 0; i < entryCount; i++)
        {
            int idxOffset = 0x14 + i * 16;
            ushort keyOffset = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(idxOffset + 0x00, 2));
            ushort paramFormat = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(idxOffset + 0x02, 2));
            uint paramLen = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(idxOffset + 0x04, 4));
            uint paramMaxLen = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(idxOffset + 0x08, 4));
            uint dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(idxOffset + 0x0C, 4));

            long absKeyStart = (long)keyTableOffset + keyOffset;
            if (absKeyStart >= data.Length)
                throw new InvalidDataException($"Key offset out of bounds at entry {i}.");

            string key = ReadNullTerminatedUtf8(data[(int)absKeyStart..]);

            long absDataStart = (long)dataTableOffset + dataOffset;
            if (absDataStart > data.Length)
                throw new InvalidDataException($"Data offset out of bounds for key '{key}'.");

            int available = (int)Math.Min(paramLen, data.Length - absDataStart);
            byte[] rawBytes = available > 0
                ? data.Slice((int)absDataStart, available).ToArray()
                : Array.Empty<byte>();

            entries.Add(new SfoEntry
            {
                Key = key,
                RawFormat = paramFormat,
                Length = paramLen,
                MaxLength = paramMaxLen,
                DataOffset = dataOffset,
                RawBytes = rawBytes
            });
        }

        return new SfoDocument
        {
            Version = version,
            KeyTableOffset = keyTableOffset,
            DataTableOffset = dataTableOffset,
            Entries = entries
        };
    }

    private static string ReadNullTerminatedUtf8(ReadOnlySpan<byte> span)
    {
        int nul = span.IndexOf((byte)0);
        var slice = nul >= 0 ? span[..nul] : span;
        return Encoding.UTF8.GetString(slice);
    }
}

