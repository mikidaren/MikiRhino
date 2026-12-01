using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class MarkupAndSlidersBridgeTests
{
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==";
    private static readonly ParameterControlItem[] Controls = [new("width", "Width", 1, 10, .5, 4, "m")];

    [Fact]
    public void MarkupRequestsAndEventsRoundTripWithDocumentCaptureIdentity()
    {
        var capture = new CaptureForMarkupRequest(1280, 720, "42");
        Assert.Equal(capture, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("1", capture)).Request);
        var image = new MarkupCapturedEvent("Perspective", "eye=[1,2,3]", Png, "capture-1", "42");
        Assert.Equal(image, UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("2", image)).Event);
        var prompt = new SendPromptRequest("Change the red wall", true, IncludeSelection: false, DocumentId: "42",
            AnnotatedViewportImage: Png, MarkupNote: "arrow", CameraSummary: image.CameraSummary, MarkupCaptureId: image.CaptureId);
        Assert.Equal(prompt, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("3", prompt)).Request);
        Assert.DoesNotContain(Png, prompt.ToString()); Assert.DoesNotContain(Png, image.ToString());
        Assert.DoesNotContain(Png, new ViewportMarkupAttachment(Png).ToString());
    }

    [Theory]
    [InlineData(319, 720)] [InlineData(1281, 720)] [InlineData(1280, 239)] [InlineData(1280, 961)]
    public void CaptureSizeBoundsAreEnforced(int width, int height) =>
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("1", new CaptureForMarkupRequest(width, height)));

    [Theory]
    [InlineData("data:image/svg+xml;base64,PHN2Zy8+")]
    [InlineData("https://example.test/image.png")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("data:image/png;base64,iVBORw0KGgo@@@@")]
    public void InvalidImageNeverCrossesTheBridge(string image) =>
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("1", new SendPromptRequest("x", false, AnnotatedViewportImage: image)));

    [Fact]
    public void OversizedImagesAndCameraOrNoteAreRejectedOnBothParseAndSerialize()
    {
        var payload = JsonNode.Parse(UiBridgeCodec.SerializeRequest("1", new SendPromptRequest("x", false)))!;
        payload["payload"]!["annotatedViewportImage"] = "data:image/png;base64," + new string('A', 4 * 1024 * 1024);
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(payload.ToJsonString()));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("1", new SendPromptRequest("x", false,
            AnnotatedViewportImage: Png, CameraSummary: new string('x', 2049))));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("1", new SendPromptRequest("x", false,
            AnnotatedViewportImage: Png, MarkupNote: new string('x', 2049))));
    }

    [Fact]
    public void PngValidationChecksActualChunksChecksumsDecompressedRowsAndDimensions()
    {
        Assert.True(ViewportMarkupAttachment.IsValidPng(Png));
        var bytes = Convert.FromBase64String(Png[ViewportMarkupAttachment.PngPrefix.Length..]);
        string Encode(byte[] data) => ViewportMarkupAttachment.PngPrefix + Convert.ToBase64String(data);
        var corrupt = bytes.ToArray(); corrupt[48] ^= 1;
        Assert.False(ViewportMarkupAttachment.IsValidPng(Encode(corrupt)));
        Assert.False(ViewportMarkupAttachment.IsValidPng(Encode(bytes[..^12]))); // missing IEND
        Assert.False(ViewportMarkupAttachment.IsValidPng(Encode([.. bytes, 0]))); // trailing payload
        var dimensions = bytes.ToArray();
        RewriteWidth(dimensions, 1281);
        Assert.False(ViewportMarkupAttachment.IsValidPng(Encode(dimensions)));
        RewriteWidth(dimensions, 2); // valid header/checksum but IDAT contains only one pixel
        Assert.False(ViewportMarkupAttachment.IsValidPng(Encode(dimensions)));
    }

    [Fact]
    public void LegalNearLimitMarkupAndItsEnvelopePassTheSharedNativeIngressBudget()
    {
        var original = Convert.FromBase64String(Png[ViewportMarkupAttachment.PngPrefix.Length..]);
        var metadataLength = (ViewportMarkupAttachment.MaximumDataUrlCharacters - ViewportMarkupAttachment.PngPrefix.Length - 512) / 4 * 3 - original.Length - 12;
        var chunk = new byte[metadataLength + 12];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)metadataLength);
        "tEXt"u8.CopyTo(chunk.AsSpan(4));
        chunk.AsSpan(8, metadataLength).Fill((byte)'x'); chunk[16] = 0; // Legal Latin-1 PNG text with a short keyword.
        uint crc = uint.MaxValue;
        foreach (var value in chunk.AsSpan(4, metadataLength + 4))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : 0xedb88320U ^ (crc >> 1);
        }
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(metadataLength + 8), ~crc);
        var image = ViewportMarkupAttachment.PngPrefix + Convert.ToBase64String([.. original[..33], .. chunk, .. original[33..]]);
        Assert.True(ViewportMarkupAttachment.IsValidPng(image));
        Assert.True(image.Length <= ViewportMarkupAttachment.MaximumDataUrlCharacters);
        var prompt = new SendPromptRequest("Edit this wall", false, AnnotatedViewportImage: image,
            MarkupNote: new string('n', 2048), CameraSummary: new string('c', 2048));
        var envelope = UiBridgeCodec.SerializeRequest("boundary", prompt);
        Assert.True(envelope.Length > 4 * 1024 * 1024); // The old native-only cap silently discarded this supported request.
        Assert.True(UiBridgeCodec.IsWithinMessageLimit(envelope));
        Assert.Equal(prompt, UiBridgeCodec.ParseRequest(envelope).Request);
        var oversized = new string('x', 12 * 1024 * 1024 + 1);
        Assert.False(UiBridgeCodec.IsWithinMessageLimit(oversized));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(oversized));
    }

    [Fact]
    public void ParameterBridgeRoundTripsCardsAndSeparatePreviewCommitIntents()
    {
        var card = new ParameterControlsEvent("card", "Canopy", "Grasshopper", "123", Controls, "42");
        var roundtrip = Assert.IsType<ParameterControlsEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("1", card)).Event);
        Assert.Equal(card.CardId, roundtrip.CardId); Assert.Equal(Controls, roundtrip.Controls);
        Assert.Equal(card.DocumentId, roundtrip.DocumentId);
        foreach (var commit in new[] { false, true })
        {
            var request = new ApplyParametersRequest(card.CardId, card.TargetKind, card.TargetId, new Dictionary<string, double> { ["width"] = 5.5 }, commit);
            var parsed = Assert.IsType<ApplyParametersRequest>(UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("2", request)).Request);
            Assert.Equal(commit, parsed.Commit); Assert.Equal(5.5, parsed.Values["width"]);
        }
        var message = new MessageCommittedEvent(new("message", "assistant", "", ParameterControls: card));
        var parsedMessage = Assert.IsType<MessageCommittedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("3", message)).Event);
        Assert.Equal(card.CardId, parsedMessage.Message.ParameterControls!.CardId);
    }

    [Fact]
    public void OnlyHostIssuedDocumentRevisionTargetAndExactParameterSetAreAccepted()
    {
        var registry = new ParameterCardRegistry();
        var card = registry.Issue(42, "revision", "Canopy", "PythonSkill", "canopy", Controls);
        var request = new ApplyParametersRequest(card.CardId, card.TargetKind, card.TargetId, new Dictionary<string, double> { ["width"] = 5.5 }, false);
        Assert.Same(card, registry.Require(request, 42, "revision"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(request, 43, "revision"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(request, 42, "changed"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(request with { CardId = "invented" }, 42, "revision"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(request with { TargetId = "other-script" }, 42, "revision"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(request with { TargetKind = "Grasshopper" }, 42, "revision"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(request with { Values = new Dictionary<string, double> { ["width"] = 5.5, ["unapproved"] = 0 } }, 42, "revision"));
        registry.Clear(); Assert.Throws<InvalidOperationException>(() => registry.Require(request, 42, "revision"));
    }

    [Theory]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)] [InlineData(0)] [InlineData(11)] [InlineData(4.1)]
    public void ServerRejectsNonfiniteOutOfBoundsOrOffStepValues(double value)
    {
        var registry = new ParameterCardRegistry();
        var card = registry.Issue(42, "revision", "Canopy", "PythonSkill", "canopy", Controls);
        var request = new ApplyParametersRequest(card.CardId, card.TargetKind, card.TargetId, new Dictionary<string, double> { ["width"] = value }, true);
        Assert.Throws<InvalidOperationException>(() => registry.Require(request, 42, "revision"));
    }

    [Fact]
    public void CardSchemasAreBoundedUniqueDefensiveSnapshots()
    {
        var registry = new ParameterCardRegistry(); var controls = Controls.ToArray();
        var card = registry.Issue(42, "revision", "Canopy", "PythonSkill", "canopy", controls);
        controls[0] = controls[0] with { Max = 999 };
        Assert.Equal(10, card.Controls[0].Max);
        Assert.False(ParameterCardRegistry.ValidControls([Controls[0], Controls[0]]));
        Assert.False(ParameterCardRegistry.ValidControls([Controls[0] with { Step = 0 }]));
        Assert.False(ParameterCardRegistry.ValidControls([Controls[0] with { Step = 100 }]));
        Assert.False(ParameterCardRegistry.ValidControls([Controls[0] with { Min = 1e20, Max = 1e21, Step = 1, Value = 1e20 }]));
        Assert.False(ParameterCardRegistry.ValidControls(Enumerable.Range(0, 33).Select(index => Controls[0] with { Name = index.ToString() }).ToArray()));
    }

    [Fact]
    public void DuplicateParameterJsonNamesAndUnknownTargetsAreRejected()
    {
        const string json = """{"kind":"request","id":"x","type":"applyParameters","payload":{"cardId":"card","targetKind":"PythonSkill","targetId":"skill","values":{"width":2,"width":3},"commit":false}}""";
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json.Replace("PythonSkill", "Shell", StringComparison.Ordinal)));
    }

    private static void RewriteWidth(byte[] png, uint width)
    {
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16, 4), width);
        uint crc = uint.MaxValue;
        foreach (var value in png.AsSpan(12, 17))
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) == 0 ? crc >> 1 : 0xedb88320U ^ (crc >> 1);
        }
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29, 4), ~crc);
    }
}
