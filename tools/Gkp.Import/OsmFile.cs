using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;

namespace Gkp.Import;

/// <summary>What the header of an extract (.osm.pbf) says about its data. The spatial extension of DuckDB does not show it.</summary>
/// <param name="Date">The day the data are from.</param>
/// <param name="Bounds">The area the data were cut out for.</param>
internal sealed record OsmFile(string? Date, Bounds? Bounds)
{
    /// <summary>The format allows no larger header.</summary>
    private const int MaxLength = 32 * 1024 * 1024;

    /// <summary>
    /// A length, a "BlobHeader" with the size of the "Blob", and in this, mostly compressed, the "HeaderBlock"
    /// (https://wiki.openstreetmap.org/wiki/PBF_Format).
    /// </summary>
    internal static OsmFile Read(Stream file)
    {
        try
        {
            var header = Fields(ReadBytes(file, BinaryPrimitives.ReadInt32BigEndian(ReadBytes(file, 4))));
            if (!header.TryGetValue(1, out var type) || !type.Bytes.AsSpan().SequenceEqual("OSMHeader"u8))
            {
                throw new InvalidDataException("There is no header.");
            }

            var blob = Fields(ReadBytes(file, checked((int)header[3].Number)));
            var block = Fields(blob.TryGetValue(1, out var raw) ? raw.Bytes : Inflate(blob[3].Bytes));
            return new OsmFile(
                block.TryGetValue(32, out var timestamp)
                    ? DateTimeOffset.FromUnixTimeSeconds(timestamp.Number).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : null,
                block.TryGetValue(1, out var box) ? ToBounds(Fields(box.Bytes)) : null);
        }
        catch (Exception exception) when (exception is InvalidDataException or KeyNotFoundException or OverflowException
            or EndOfStreamException or ArgumentException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("This is no extract of OpenStreetMap (.osm.pbf).", exception);
        }
    }

    private static byte[] ReadBytes(Stream stream, int length)
    {
        var bytes = new byte[length is >= 0 and <= MaxLength ? length : throw new InvalidDataException("The header is too long.")];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static byte[] Inflate(byte[] compressed)
    {
        using var stream = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        var block = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (stream.Read(buffer) is > 0 and var length)
        {
            block.Write(buffer, 0, block.Length + length <= MaxLength ? length : throw new InvalidDataException("The header is too long."));
        }

        return block.ToArray();
    }

    /// <summary>In billionths of a degree.</summary>
    private static Bounds ToBounds(Dictionary<int, (long Number, byte[] Bytes)> box)
    {
        double Degrees(int field) => ((box[field].Number >>> 1) ^ -(box[field].Number & 1)) / 1e9;
        return new Bounds(Degrees(1), Degrees(4), Degrees(2), Degrees(3));
    }

    /// <summary>The fields of a message of Protocol Buffers: a number or bytes each. The last one of a repeated field counts.</summary>
    private static Dictionary<int, (long Number, byte[] Bytes)> Fields(byte[] message)
    {
        var fields = new Dictionary<int, (long, byte[])>();
        var next = 0;
        while (next < message.Length)
        {
            var tag = Varint();
            fields[checked((int)(tag >> 3))] = (tag & 7) switch
            {
                0 => (Varint(), []),
                2 => (0, Bytes(checked((int)Varint()))),
                1 => (0, Bytes(8)),
                5 => (0, Bytes(4)),
                _ => throw new InvalidDataException("Unknown type of a field."),
            };
        }

        return fields;

        long Varint()
        {
            long value = 0;
            for (var shift = 0; shift < 64; shift += 7)
            {
                var part = message[next++];
                value |= (long)(part & 0x7F) << shift;
                if (part < 0x80)
                {
                    return value;
                }
            }

            throw new InvalidDataException("A number is too long.");
        }

        byte[] Bytes(int length)
        {
            next += length;
            return message[(next - length)..next];
        }
    }
}
