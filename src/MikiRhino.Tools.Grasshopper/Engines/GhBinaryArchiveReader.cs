using System.Buffers.Binary;
using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

/// <summary>Reads the counted chunk/item format written by McNeel GH_IO. An unknown type has no
/// payload-length field, so the archive must be rejected instead of guessing the next boundary.</summary>
public sealed class GhBinaryArchiveReader
{
    public const int MaximumCompressedBytes = 20 * 1024 * 1024;
    public const int MaximumInflatedBytes = 50 * 1024 * 1024;
    public const int MaximumDepth = 32;
    public const int MaximumEntries = 100000;
    public const int MaximumStringBytes = 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public GhGraphSnapshot Read(Stream stream, string locale = "en")
    {
        try
        {
            using var compressed = BoundedCopy(stream, MaximumCompressedBytes, locale);
            var bytes = compressed.GetBuffer();
            var length = checked((int)compressed.Length);
            if (bytes.AsSpan(0, length).StartsWith("\u0004Root"u8))
                return ReadTree(compressed, locale);
            var gzip = length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b;
            var start = gzip ? GzipHeader(bytes.AsSpan(0, length)) : 0;
            var end = gzip ? length - 8 : length;
            if (end <= start) throw new FormatException();
            using var member = new DeflateMember(bytes, start, end - start);
            using var inflater = new DeflateStream(member, CompressionMode.Decompress);
            using var inflated = BoundedCopy(inflater, MaximumInflatedBytes, locale);
            if (member.Position != member.Length) throw new FormatException();
            if (gzip && (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 4)) != inflated.Length ||
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end)) != Crc32(inflated.GetBuffer().AsSpan(0, (int)inflated.Length))))
                throw new FormatException();
            return ReadTree(inflated, locale);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or ArgumentException or OverflowException)
        { throw GhI18n.Error("gh.invalidArchive", locale); }
    }

    // DeflateStream buffers ahead and accepts a premature zero-byte read. Reserving the final byte
    // distinguishes trailing data without byte-at-a-time I/O. Reading past it signals truncation.
    private sealed class DeflateMember(byte[] buffer, int offset, int count) : MemoryStream(buffer, offset, count, false)
    {
        public override int Read(byte[] destination, int start, int size)
        {
            var left = (int)(Length - Position);
            if (size > 0 && left == 0) throw new EndOfStreamException();
            return base.Read(destination, start, Math.Min(size, left > 1 ? left - 1 : left));
        }
        public override int Read(Span<byte> destination)
        {
            var left = (int)(Length - Position);
            if (!destination.IsEmpty && left == 0) throw new EndOfStreamException();
            return base.Read(destination[..Math.Min(destination.Length, left > 1 ? left - 1 : left)]);
        }
    }

    private static MemoryStream BoundedCopy(Stream input, int limit, string locale)
    {
        if (input.CanSeek && input.Length - input.Position > limit) throw GhI18n.Error("gh.archiveTooLarge", locale);
        var result = new MemoryStream();
        var buffer = new byte[32768];
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            var needed = checked((int)result.Length + count);
            if (needed > limit) throw GhI18n.Error("gh.archiveTooLarge", locale);
            if (needed > result.Capacity) result.Capacity = Math.Min(limit, Math.Max(needed, result.Capacity * 2));
            result.Write(buffer, 0, count);
        }
        result.Position = 0;
        return result;
    }

    private static int GzipHeader(ReadOnlySpan<byte> member)
    {
        if (member.Length < 18 || member[2] != 8 || (member[3] & 0xe0) != 0) throw new FormatException();
        var flags = member[3]; var pos = 10;
        if ((flags & 4) != 0)
        {
            if (pos + 2 > member.Length - 8) throw new FormatException();
            pos += 2 + BinaryPrimitives.ReadUInt16LittleEndian(member[pos..]);
        }
        foreach (var flag in new[] { 8, 16 })
            if ((flags & flag) != 0)
            {
                if (pos >= member.Length - 8) throw new FormatException();
                var end = member[pos..^8].IndexOf((byte)0);
                if (end < 0) throw new FormatException();
                pos += end + 1;
            }
        if ((flags & 2) != 0)
        {
            if (pos + 2 > member.Length - 8 || (ushort)Crc32(member[..pos]) != BinaryPrimitives.ReadUInt16LittleEndian(member[pos..]))
                throw new FormatException();
            pos += 2;
        }
        return pos;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(i =>
    {
        uint value = (uint)i;
        for (var bit = 0; bit < 8; bit++) value = (value >> 1) ^ ((value & 1) != 0 ? 0xedb88320u : 0u);
        return value;
    }).ToArray();

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes) crc = CrcTable[(crc ^ b) & 255] ^ (crc >> 8);
        return ~crc;
    }

    private static GhGraphSnapshot ReadTree(MemoryStream stream, string locale)
    {
        using var reader = new BinaryReader(stream, Utf8, leaveOpen: true);
        var remaining = MaximumEntries - 1;
        long Available() => stream.Length - stream.Position;
        void Skip(long bytes)
        {
            if (bytes < 0 || bytes > Available()) throw new FormatException();
            stream.Position += bytes;
        }
        string ReadString()
        {
            int length = 0;
            for (var shift = 0; shift <= 28; shift += 7)
            {
                var octet = reader.ReadByte();
                if (shift == 28 && octet > 7 || shift > 0 && octet == 0) throw new FormatException();
                length |= (octet & 127) << shift;
                if ((octet & 128) != 0) continue;
                if (length > MaximumStringBytes) throw GhI18n.Error("gh.archiveTooLarge", locale);
                var start = (int)stream.Position;
                Skip(length);
                return Utf8.GetString(stream.GetBuffer(), start, length);
            }
            throw new FormatException();
        }
        XElement Header(string tag)
        {
            var name = ReadString(); var index = reader.ReadInt32();
            if (name.Length == 0 || index < -1) throw new FormatException();
            return new XElement(tag, new XAttribute("name", name), index < 0 ? null : new XAttribute("index", index));
        }
        void Item(XElement item)
        {
            var type = reader.ReadInt32();
            switch (type)
            {
                case 1: item.Add(reader.ReadByte() switch { 0 => "false", 1 => "true", _ => throw new FormatException() }); break;
                case 2: item.Add(reader.ReadByte()); break;
                case 3: item.Add(reader.ReadInt32()); break;
                case 4: item.Add(reader.ReadInt64()); break;
                case 5: item.Add(reader.ReadSingle()); break;
                case 6: item.Add(reader.ReadDouble()); break;
                case 7: item.Add(reader.ReadDecimal()); break;
                case 8: Skip(8); break;
                case 9:
                    var start = (int)stream.Position;
                    Skip(16);
                    item.Add(new Guid(stream.GetBuffer().AsSpan(start, 16)).ToString("D")); break;
                case 10: item.Add(ReadString()); break;
                case 20 or 21 or 37: Skip((long)reader.ReadInt32() * (type == 21 ? 8 : 1)); break;
                case 30 or 31 or 34 or 35:
                    var isFloat = type is 31 or 35;
                    foreach (var axis in type is 30 or 31 ? PointAxes : RectangleAxes)
                        item.Add(new XElement(axis, isFloat ? reader.ReadSingle().ToString(CultureInfo.InvariantCulture)
                            : reader.ReadInt32().ToString(CultureInfo.InvariantCulture)));
                    break;
                case 32 or 33: Skip(8); break;
                case 36:
                    var color = reader.ReadUInt32();
                    item.Add(new XElement("ARGB", FormattableString.Invariant($"{color >> 24};{(color >> 16) & 255};{(color >> 8) & 255};{color & 255}")));
                    break;
                case 50 or 60: Skip(16); break;
                case 51: Skip(24); break;
                case 52 or 61: Skip(32); break;
                case 70 or 71: Skip(48); break;
                case 72: Skip(72); break;
                case 80: Skip(12); break;
                default: throw new FormatException();
            }
        }
        XElement Chunk(int depth)
        {
            var node = Header(depth == 1 ? "Archive" : "chunk");
            var items = reader.ReadInt32(); var children = reader.ReadInt32();
            if (items < 0 || children < 0) throw new FormatException();
            var count = (long)items + children;
            if (count > remaining || depth >= MaximumDepth && children != 0) throw GhI18n.Error("gh.archiveTooLarge", locale);
            if (count > Available() / 9) throw new FormatException();
            remaining -= (int)count;
            if (items > 0)
            {
                var table = new XElement("items"); node.Add(table);
                var ids = new HashSet<(string?, string?)>();
                for (var i = 0; i < items; i++)
                {
                    var item = Header("item");
                    if (!ids.Add(((string?)item.Attribute("name"), (string?)item.Attribute("index")))) throw new FormatException();
                    Item(item); table.Add(item);
                }
            }
            if (children > 0)
            {
                var table = new XElement("chunks"); node.Add(table);
                var ids = new HashSet<(string?, string?)>();
                for (var i = 0; i < children; i++)
                {
                    var child = Chunk(depth + 1);
                    if (!ids.Add(((string?)child.Attribute("name"), (string?)child.Attribute("index")))) throw new FormatException();
                    table.Add(child);
                }
            }
            return node;
        }
        var root = Chunk(1);
        if (Available() != 0 || (string?)root.Attribute("name") != "Root") throw new FormatException();
        return GhxGraphParser.ReadArchive(new XDocument(root), locale);
    }

    private static readonly string[] PointAxes = ["X", "Y"];
    private static readonly string[] RectangleAxes = ["X", "Y", "W", "H"];
}
