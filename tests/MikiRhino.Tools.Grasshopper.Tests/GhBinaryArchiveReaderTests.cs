using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using MikiRhino.Tools.Grasshopper.Engines;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhBinaryArchiveReaderTests
{
    private static byte[] Fixture(string name = "native-pavilion.gh") =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    private static byte[] Unpack(byte[] bytes)
    {
        using var source = new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var destination = new MemoryStream(); source.CopyTo(destination); return destination.ToArray();
    }
    private static byte[] Gzip(byte[] payload)
    {
        using var bytes = new MemoryStream();
        using (var gzip = new GZipStream(bytes, CompressionLevel.Fastest, true)) gzip.Write(payload);
        return bytes.ToArray();
    }
    [Fact]
    public void BothSdkWritersAndGzipEnvelopeProduceTheSameGraphAsXml()
    {
        var parser = new GhxGraphParser();
        var expected = GhTestData.Graph();
        foreach (var bytes in new[] { Fixture(), Gzip(Unpack(Fixture())), Unpack(Fixture()) })
        {
            var graph = parser.ParseBytes(bytes);
            Assert.Equal(expected.Components, graph.Components);
            Assert.Equal(expected.Wires, graph.Wires);
            Assert.Equal(expected.Parameters.Select(p => (p.InstanceGuid, p.Min, p.Max, p.Decimals, p.CurrentValue.ToString())),
                graph.Parameters.Select(p => (p.InstanceGuid, p.Min, p.Max, p.Decimals, p.CurrentValue.ToString())));
        }
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-tower.gh");
        var tower = parser.ParseFile(path);
        Assert.Equal(path, tower.DefinitionPath);
        Assert.Equal(5, tower.Components.Select(c => c.StageId).Distinct().Count());
        Assert.Contains(tower.Components, c => c.Width > 0 && c.X >= 0);
        Assert.NotEmpty(tower.Wires);
        Assert.Equal(5, tower.Groups!.Count);
        Assert.All(tower.Groups, g => { Assert.NotEqual(Guid.Empty, g.InstanceGuid); Assert.NotEmpty(g.Members); });
        Assert.Contains(tower.Components, c => c.PivotX.HasValue && c.PivotY.HasValue);
        using var forward = new NonSeekable(Fixture());
        Assert.Equal(expected.Wires, new GhBinaryArchiveReader().Read(forward).Wires);
    }
    [Fact]
    public void RejectsTrailingBytesTruncationAndInvalidGzipFooter()
    {
        var raw = Unpack(Fixture());
        foreach (var bytes in new[] { Fixture(), Gzip(raw), raw })
        {
            Invalid([..bytes, 42]); Invalid(bytes[..^1]); Invalid(bytes[..(bytes.Length / 2)]);
        }
        var gzip = Gzip(raw); gzip[^8] ^= 0x11;
        Invalid(gzip);
    }
    [Fact]
    public void EnforcesWireBudgetsBeforeAllocating()
    {
        using var input = new NonSeekable(new byte[GhBinaryArchiveReader.MaximumCompressedBytes + 1]);
        Assert.Equal("gh.archiveTooLarge", Assert.Throws<InvalidOperationException>(() => new GhBinaryArchiveReader().Read(input)).Data["i18nKey"]);
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, true))
        {
            var block = new byte[65536];
            for (var i = 0; i < GhBinaryArchiveReader.MaximumInflatedBytes / block.Length + 1; i++) gzip.Write(block);
        }
        Invalid(packed.ToArray(), "gh.archiveTooLarge");
        var raw = Unpack(Fixture());
        var unknownType = (byte[])raw.Clone(); BinaryPrimitives.WriteInt32LittleEndian(unknownType.AsSpan(36), 999);
        Invalid(unknownType);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(9), int.MaxValue); Invalid(raw, "gh.archiveTooLarge");
        Invalid(Gzip([0xff, 0xff, 0xff, 0xff, 0x1f]));
        Invalid(Gzip([0x81, 0x00, 0x72]));
        Invalid(Gzip([1, 0xff]));
        Invalid(Gzip([0x81, 0x80, 0x40]), "gh.archiveTooLarge");
        using var deep = new MemoryStream();
        using (var writer = new BinaryWriter(deep, Encoding.UTF8, true))
            for (var i = 0; i < 34; i++)
            { writer.Write(i == 0 ? "Root" : "c"); writer.Write(-1); writer.Write(0); writer.Write(i == 33 ? 0 : 1); }
        Invalid(Gzip(deep.ToArray()), "gh.archiveTooLarge");
    }
    private static void Invalid(byte[] bytes, string key = "gh.invalidArchive") => Assert.Equal(key,
        Assert.Throws<InvalidOperationException>(() => new GhBinaryArchiveReader().Read(new MemoryStream(bytes))).Data["i18nKey"]);
    private sealed class NonSeekable(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
    }
}
