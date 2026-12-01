using System.Text.Json;
using MikiRhino.Agent.Context;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed class ModelingContextProjectionTests
{
    [Fact]
    public void CompactionKeepsLatestExactImageAndTheCompleteDecisionTrail()
    {
        var toolResult = new ToolResultPart("call-1", "Failure: invalid Brep; details must survive.", true);
        var approval = new TextPart("Explicit basis approval: 6000 mm span.");
        ChatMessage[] history = [
            new(ChatRole.Tool, [toolResult, new ImageDataPart("image/png", "duplicate-image")]),
            new(ChatRole.User, [approval]),
            new(ChatRole.Tool, [new TextPart("Readback succeeded."), new ImageDataPart("image/png", "duplicate-image")]),
        ];
        var projected = new ModelingContextProjection().CompactHistory(history);
        Assert.Equal(history.Length, projected.Count);
        Assert.Same(toolResult, projected[0].Content[0]);
        Assert.Same(approval, projected[1].Content[0]);
        var marker = Assert.IsType<TextPart>(projected[0].Content[1]);
        Assert.Contains("Previous identical viewport image omitted", marker.Text);
        Assert.Contains("hash=", marker.Text);
        Assert.Contains("latestTurn=3", marker.Text);
        Assert.DoesNotContain("duplicate-image", marker.Text);
        Assert.IsType<ImageDataPart>(projected[2].Content[1]);
        Assert.IsType<ImageDataPart>(history[0].Content[1]);
        Assert.True(toolResult.IsError);
    }

    [Fact]
    public void DistinctPayloadsAndMediaTypesAreNotCompacted()
    {
        ChatMessage[] history = [
            new(ChatRole.User, [new ImageDataPart("image/png", "one"), new ImageDataPart("image/png", "two")]),
            new(ChatRole.User, [new ImageDataPart("image/jpeg", "one")]),
        ];
        var projected = new ModelingContextProjection().CompactHistory(history);
        Assert.All(projected.SelectMany(message => message.Content), part => Assert.IsType<ImageDataPart>(part));
    }

    [Fact]
    public void NonconsecutiveAndSameTurnDuplicatesRetainOnlyTheLastOccurrence()
    {
        ChatMessage[] history = [
            new(ChatRole.Tool, [new ImageDataPart("image/png", "a")]),
            new(ChatRole.User, [new ImageDataPart("image/png", "b")]),
            new(ChatRole.Tool, [new ImageDataPart("image/png", "a"), new ImageDataPart("image/png", "a")]),
        ];
        var projected = new ModelingContextProjection().CompactHistory(history);
        Assert.IsType<TextPart>(projected[0].Content[0]);
        Assert.IsType<ImageDataPart>(projected[1].Content[0]);
        Assert.IsType<TextPart>(projected[2].Content[0]);
        Assert.IsType<ImageDataPart>(projected[2].Content[1]);
    }

    [Fact]
    public void TierZeroAlwaysIncludesDocumentFactsAndNeverIncludesDetailedObjectData()
    {
        var snapshot = Snapshot();
        var details = Details();
        using var projection = JsonDocument.Parse(new ModelingContextProjection().ProjectScene(snapshot, SceneDetailTier.Tier0, details));
        var document = projection.RootElement.GetProperty("document");
        Assert.Equal("mm", document.GetProperty("units").GetString());
        Assert.Equal(0.01, document.GetProperty("tolerance").GetDouble());
        Assert.Equal("Perspective", document.GetProperty("activeViewport").GetString());
        Assert.Equal(6, document.GetProperty("layerCount").GetInt32());
        Assert.Equal(2, document.GetProperty("selectionCount").GetInt32());
        Assert.False(projection.RootElement.TryGetProperty("layerTree", out _));
        Assert.False(projection.RootElement.TryGetProperty("objects", out _));
    }

    [Fact]
    public void TierOneIncludesRequestedSceneSummariesAndTierTwoOnlyRequestedObjectDetails()
    {
        var projector = new ModelingContextProjection();
        using var tierOne = JsonDocument.Parse(projector.ProjectScene(Snapshot(), SceneDetailTier.Tier1, Details()));
        Assert.Equal("Building::Walls", tierOne.RootElement.GetProperty("layerTree")[0].GetString());
        Assert.Equal("Window A", tierOne.RootElement.GetProperty("blockDefinitions")[0].GetString());
        Assert.False(tierOne.RootElement.TryGetProperty("objects", out _));
        using var tierTwo = JsonDocument.Parse(projector.ProjectScene(Snapshot(), SceneDetailTier.Tier2, Details()));
        var item = Assert.Single(tierTwo.RootElement.GetProperty("objects").EnumerateArray());
        Assert.Equal("wall-1", item.GetProperty("objectId").GetString());
        Assert.True(item.GetProperty("isValid").GetBoolean());
        Assert.Equal(12500, item.GetProperty("volume").GetDouble());
        Assert.Equal(6, item.GetProperty("boundingBox").GetArrayLength());
        Assert.Equal("opening-1", item.GetProperty("throughOpenings")[0].GetString());
        Assert.DoesNotContain("unrequested-object", tierTwo.RootElement.GetRawText());
    }

    [Fact]
    public void TargetedProjectionReportsMissingFactsWithoutInventingGeometry()
    {
        var details = Details() with { TargetObjectIds = ["missing"] };
        using var projection = JsonDocument.Parse(new ModelingContextProjection().ProjectScene(Snapshot(), SceneDetailTier.Tier2, details));
        Assert.Empty(projection.RootElement.GetProperty("objects").EnumerateArray());
        Assert.Equal("missing", projection.RootElement.GetProperty("missingObjectIds")[0].GetString());
        Assert.Throws<InvalidOperationException>(() => new ModelingContextProjection().ProjectScene(Snapshot(), SceneDetailTier.Tier2));
    }

    private static DocumentSnapshot Snapshot() => new(7, "Pavilion", "mm", 0.01, "Perspective", 6, 2);
    private static SceneDetailData Details() => new(
        LayerTree: ["Building::Walls"], BlockDefinitions: ["Window A"], SelectedObjects: ["wall-1: closed Brep"],
        Objects: [
            new SceneObjectDetail("wall-1", "Brep", [0, 0, 0, 10, 5, 250], true, true, 12500, ["opening-1"]),
            new SceneObjectDetail("unrequested-object", "Brep"),
        ], TargetObjectIds: ["wall-1"]);
}
