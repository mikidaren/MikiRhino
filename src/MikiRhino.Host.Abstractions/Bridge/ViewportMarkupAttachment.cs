using System.Buffers.Binary;
using System.IO.Compression;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions.Bridge;

/// <summary>Ephemeral, bounded markup input. Never include its bytes in summaries or diagnostics.</summary>
public sealed record ViewportMarkupAttachment(string ImageDataUrl, string? CameraSummary = null, string? MarkupNote = null)
{
    public const int MaximumDataUrlCharacters = 4 * 1024 * 1024;
    public const string PngPrefix = "data:image/png;base64,";
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(index =>
    {
        uint value = (uint)index;
        for (var bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? 0xedb88320U ^ (value >> 1) : value >> 1;
        return value;
    }).ToArray();

    public override string ToString() => nameof(ViewportMarkupAttachment) + " { Image = [REDACTED] }";

    public void Validate()
    {
        if (!IsValidPng(ImageDataUrl) || CameraSummary?.Length > 2048 || MarkupNote?.Length > 2048)
            throw HostI18n.Error("host.bridge.invalid");
    }

    /// <summary>Validates PNG structure, checksums, dimensions and bounded decompressed rows without native imaging APIs.</summary>
    public static bool IsValidPng(string? value)
    {
        if (value is null || value.Length > MaximumDataUrlCharacters || !value.StartsWith(PngPrefix, StringComparison.Ordinal)) return false;
        var base64 = value.AsSpan(PngPrefix.Length);
        if (base64.Length == 0 || base64.Length % 4 != 0 || base64.TrimEnd('=').IndexOfAnyExcept(
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/".AsSpan()) >= 0 || base64.Length - base64.TrimEnd('=').Length > 2) return false;
        try
        {
            var data = Convert.FromBase64String(value[PngPrefix.Length..]);
            if (data.Length < 57 || !data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return false;
            var offset = 8; var rowBytes = 0; var rows = 0; var paletteRequired = false; var paletteSeen = false;
            var headerSeen = false; var imageSeen = false; var ended = false; var imageEnded = false;
            using var image = new MemoryStream();
            while (offset <= data.Length - 12)
            {
                var length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
                if (length > data.Length - offset - 12) return false;
                var count = (int)length;
                var chunk = data.AsSpan(offset + 4, count + 4);
                uint checksum = uint.MaxValue;
                foreach (var item in chunk) checksum = CrcTable[(checksum ^ item) & 255] ^ (checksum >> 8);
                if (~checksum != BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + count + 8, 4))) return false;
                var type = chunk[..4]; var payload = chunk[4..];
                if (!headerSeen && !type.SequenceEqual("IHDR"u8)) return false;
                if (type.SequenceEqual("IHDR"u8))
                {
                    if (headerSeen || count != 13) return false;
                    var width = BinaryPrimitives.ReadUInt32BigEndian(payload[..4]);
                    var height = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(4, 4));
                    if (width is < 1 or > 1280 || height is < 1 or > 1280 || payload[10] != 0 || payload[11] != 0 || payload[12] != 0) return false;
                    var depth = payload[8]; var color = payload[9];
                    var channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
                    if (channels == 0 || !(depth is 8 or 16 || color is 0 or 3 && depth is 1 or 2 or 4) || color == 3 && depth == 16) return false;
                    rowBytes = checked((int)((width * channels * depth + 7) / 8)); rows = (int)height;
                    headerSeen = true; paletteRequired = color == 3;
                }
                else if (type.SequenceEqual("PLTE"u8))
                {
                    if (paletteSeen || imageSeen || count is < 3 or > 768 || count % 3 != 0) return false;
                    paletteSeen = true;
                }
                else if (type.SequenceEqual("IDAT"u8))
                {
                    if (imageEnded || paletteRequired && !paletteSeen) return false;
                    image.Write(payload); imageSeen = true;
                }
                else if (type.SequenceEqual("IEND"u8))
                {
                    if (count != 0 || !imageSeen || offset + 12 != data.Length) return false;
                    ended = true; break;
                }
                else
                {
                    // Unknown critical chunks cannot be decoded safely; ancillary metadata is ignored.
                    if ((type[0] & 32) == 0) return false;
                    if (imageSeen) imageEnded = true;
                }
                offset += count + 12;
            }
            if (!ended) return false;
            image.Position = 0;
            using var decoded = new ZLibStream(image, CompressionMode.Decompress);
            var row = new byte[rowBytes];
            for (var index = 0; index < rows; index++)
            {
                var filter = decoded.ReadByte();
                if (filter is < 0 or > 4) return false;
                decoded.ReadExactly(row);
            }
            return decoded.ReadByte() == -1;
        }
        catch (Exception error) when (error is FormatException or InvalidDataException or EndOfStreamException or OverflowException)
        { return false; }
    }
}
