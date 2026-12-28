using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Gkp.Import.Tests;

/// <summary>Synthetic objects of OpenStreetMap: as readable JSON with the columns of <c>ST_ReadOSM</c>, or as .osm.pbf.</summary>
internal static class OsmFiles
{
    private const string Columns = """
        read_json($file, columns = {kind: 'varchar', id: 'bigint', tags: 'map(varchar, varchar)', refs: 'bigint[]',
          lat: 'double', lon: 'double', ref_roles: 'varchar[]', ref_types: 'varchar[]'})
        """;

    internal static OsmExtract Load(string json, string? country = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"gkp-import-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, json);
            return OsmExtract.Load(Columns, path, null, "2026-01-31", new Area(Files.Area), country);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The header of an extract, as it stands in front of the data.</summary>
    internal static byte[] Header(DateTimeOffset? date, Bounds? bounds, bool compressed = true) => Block(
        "OSMHeader",
        [
            .. bounds is null ? [] : Field(1, [
                .. Field(1, Zigzag(bounds.West * 1e9)), .. Field(2, Zigzag(bounds.East * 1e9)),
                .. Field(3, Zigzag(bounds.North * 1e9)), .. Field(4, Zigzag(bounds.South * 1e9))]),
            .. Field(4, "OsmSchema-V0.6"u8.ToArray()),
            .. date is null ? [] : Field(32, (ulong)date.Value.ToUnixTimeSeconds()),
        ],
        compressed);

    /// <summary>A triangle: three nodes and a way with the tags.</summary>
    internal static byte[] Triangle((double Lat, double Lon)[] corners, params (string Key, string Value)[] tags)
    {
        string[] texts = ["", .. tags.SelectMany(tag => new[] { tag.Key, tag.Value })];
        byte[] nodes =
        [
            .. Field(1, Differences(corners.Select((_, i) => i + 1L))),
            .. Field(8, Differences(corners.Select(corner => (long)Math.Round(corner.Lat * 1e7)))),
            .. Field(9, Differences(corners.Select(corner => (long)Math.Round(corner.Lon * 1e7)))),
        ];
        byte[] way =
        [
            .. Field(1, 1),
            .. Field(2, [.. tags.SelectMany((_, i) => Varint((ulong)((2 * i) + 1)))]),
            .. Field(3, [.. tags.SelectMany((_, i) => Varint((ulong)((2 * i) + 2)))]),
            .. Field(8, Differences([1, 2, 3, 1])),
        ];
        return Block(
            "OSMData",
            [.. Field(1, [.. texts.SelectMany(text => Field(1, Encoding.UTF8.GetBytes(text)))]), .. Field(2, Field(2, nodes)), .. Field(2, Field(3, way))]);
    }

    private static byte[] Block(string type, byte[] content, bool compressed = true)
    {
        byte[] blob = compressed ? [.. Field(2, (ulong)content.Length), .. Field(3, Deflate(content))] : Field(1, content);
        byte[] header = [.. Field(1, Encoding.UTF8.GetBytes(type)), .. Field(3, (ulong)blob.Length)];
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, header.Length);
        return [.. length, .. header, .. blob];
    }

    private static byte[] Deflate(byte[] content)
    {
        var compressed = new MemoryStream();
        using (var stream = new ZLibStream(compressed, CompressionLevel.Optimal))
        {
            stream.Write(content);
        }

        return compressed.ToArray();
    }

    private static byte[] Field(int number, ulong value) => [.. Varint((ulong)number << 3), .. Varint(value)];

    private static byte[] Field(int number, byte[] value) => [.. Varint(((ulong)number << 3) | 2), .. Varint((ulong)value.Length), .. value];

    /// <summary>Each number as the difference to the one before.</summary>
    private static byte[] Differences(IEnumerable<long> values)
    {
        var bytes = new List<byte>();
        var before = 0L;
        foreach (var value in values)
        {
            bytes.AddRange(Varint(Zigzag(value - before)));
            before = value;
        }

        return [.. bytes];
    }

    private static ulong Zigzag(double value) => Zigzag((long)Math.Round(value));

    private static ulong Zigzag(long value) => (ulong)((value << 1) ^ (value >> 63));

    private static byte[] Varint(ulong value)
    {
        var bytes = new List<byte>();
        for (; value > 0x7F; value >>= 7)
        {
            bytes.Add((byte)(value | 0x80));
        }

        return [.. bytes, (byte)value];
    }
}
