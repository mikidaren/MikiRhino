using System.Xml.Linq;
using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GrasshopperCanvasSafetyTests
{
    [Fact]
    public void SecondTidyRecognizesGroupsInANewDocumentInstanceAndRejectsForeignCollisions()
    {
        var nodes = GhRecipeStage.Canonical.Select((stage, i) => new GhRecipeNode($"input{i}", "Panel", stage.Id,
            $"Control {i}", PanelText: $"Control {i}")).ToArray();
        var recipe = new GhGraphRecipe("1.0", "Reopen", "", nodes, []);
        var parser = new GhxGraphParser(); var engine = new GhCanvasTidyEngine();
        var xml = new GhGraphCompiler().CompileToGhx(recipe, new GhAutoLayoutEngine().Layout(recipe));
        var graph = parser.Parse(xml); var id = graph.DocumentId!.Value;
        var original = engine.Plan(graph).Groups;

        static XElement Item(XElement chunk, string name) => chunk.Element("items")!.Elements("item").Single(i => (string?)i.Attribute("name") == name);
        static IEnumerable<XElement> Groups(XDocument archive) => archive.Descendants("chunk").Where(c =>
            (string?)c.Attribute("name") == "Object" && Guid.Parse(Item(c, "GUID").Value) == GhComponentCatalog.GroupType);
        static XElement Container(XElement obj) => obj.Element("chunks")!.Elements("chunk").Single(c => (string?)c.Attribute("name") == "Container");

        var saved = XDocument.Parse(xml);
        foreach (var obj in Groups(saved))
        {
            var container = Container(obj);
            var stage = original.Single(g => g.StageId == Item(container, "MikiStageId").Value);
            Item(container, "InstanceGuid").Value = stage.InstanceGuid.ToString();
            Item(container, "Description").Value = GrasshopperTidyGroupOwnership.Marker(id, stage.StageId);
            var items = container.Element("items")!;
            items.Elements("item").Where(i => (string?)i.Attribute("name") is "MikiStageId" or "ID").Remove();
            Item(container, "ID_Count").Value = stage.NodeIds.Count.ToString();
            foreach (var (node, index) in stage.NodeIds.Select((node, index) => (node, index)))
                items.Add(new XElement("item", new XAttribute("name", "ID"), new XAttribute("index", index),
                    new XAttribute("type_name", "gh_guid"), new XAttribute("type_code", 9), node));
            items.SetAttributeValue("count", items.Elements().Count());
        }
        var contents = saved.ToString();
        var reopenedGraph = parser.Parse(contents); Assert.NotSame(graph, reopenedGraph); Assert.Equal(id, reopenedGraph.DocumentId);
        var nextPlan = engine.Plan(reopenedGraph).Groups;
        Assert.All(nextPlan, g => Assert.Equal(g.StageId, GhCanvasTidyEngine.StageGroupIds(id)[g.InstanceGuid]));
        var reopened = Groups(XDocument.Parse(contents)).ToDictionary(obj => Guid.Parse(Item(Container(obj), "InstanceGuid").Value));
        HashSet<XElement> Recover() => GrasshopperTidyGroupOwnership.Recover(id, nextPlan, reopened, [],
            obj => Guid.Parse(Item(obj, "GUID").Value), obj => Item(Container(obj), "Description").Value, "en");
        Assert.True(Recover().SetEquals(reopened.Values));
        var first = original[0]; var group = reopened[first.InstanceGuid]; var marker = Item(Container(group), "Description");
        foreach (var foreign in new[] { "", GrasshopperTidyGroupOwnership.Marker(Guid.NewGuid(), first.StageId),
            GrasshopperTidyGroupOwnership.Marker(id, original[1].StageId) })
        {
            marker.Value = foreign;
            Assert.Equal("gh.documentChanged", Assert.Throws<InvalidOperationException>(() => Recover()).Data["i18nKey"]);
        }
        marker.Value = GrasshopperTidyGroupOwnership.Marker(id, first.StageId);
        Item(group, "GUID").Value = Guid.NewGuid().ToString();
        Assert.Equal("gh.documentChanged", Assert.Throws<InvalidOperationException>(() => Recover()).Data["i18nKey"]);
    }

    [Theory]
    [InlineData(false, "en", "redo")]
    [InlineData(false, "zh-CN", "重做")]
    [InlineData(true, "en", "redo")]
    public void RedoHistoryAtPreflightOrPublicationSurvivesAnAbortedTidy(bool redoAppearsDuringReadback, string locale, string localized)
    {
        var priorUndo = Guid.NewGuid(); var priorRedo = Guid.NewGuid();
        var undo = new List<Guid> { priorUndo }; var redo = new List<Guid>();
        if (!redoAppearsDuringReadback) redo.Add(priorRedo);
        var publication = new GrasshopperTidyUndoPublication(() => redo.Count, locale);
        var wrote = false; var canvasMoved = false; var pushed = false; var own = Guid.NewGuid();
        var error = Assert.Throws<InvalidOperationException>(() =>
        {
            publication.RequireEmptyRedo();
            using var tx = new TransactionLifecycle(_ => { }, () => throw new InvalidOperationException("commit failed"), () => { });
            tx.Begin("Tidy");
            GrasshopperBatchTransaction.Execute(tx, a => a(), () => { }, () =>
            {
                publication.RequireEmptyRedo();
                wrote = canvasMoved = true;
            }, () => { }, () => { redo.Add(priorRedo); return (true, false); }, () => publication.Publish(own, () =>
            {
                pushed = true;
                redo.Clear(); undo.Insert(0, own); // Native GH_UndoServer.PushUndoRecord ordering.
                return own;
            }), () => publication.Rollback(() => canvasMoved = false, id => undo.Remove(id)), () => { }, default, locale);
        });
        Assert.Equal("gh.tidy.redoHistory", error.Data["i18nKey"]); Assert.Contains(localized, error.Message);
        Assert.Equal(redoAppearsDuringReadback, wrote); Assert.False(canvasMoved); Assert.False(pushed);
        Assert.Equal([priorUndo], undo); Assert.Equal([priorRedo], redo);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("failCommit")]
    [InlineData("commit")]
    public void EmptyRedoAllowsPublicationAndRollsBackOnlyTheTidyOnCancellationOrCommitFailure(string outcome)
    {
        using var cancellation = new CancellationTokenSource();
        var prior = Guid.NewGuid(); var own = Guid.NewGuid(); var undo = new List<Guid> { prior }; var redo = new List<Guid>();
        var publication = new GrasshopperTidyUndoPublication(() => redo.Count, "en");
        var canvasMoved = false; var pushCount = 0;
        using var tx = new TransactionLifecycle(_ => { }, () =>
        {
            if (outcome == "failCommit") throw new InvalidOperationException("commit failed");
        }, () => { });
        publication.RequireEmptyRedo();
        tx.Begin("Tidy");
        var error = Record.Exception(() => GrasshopperBatchTransaction.Execute(tx, a => a(), () => { }, () =>
        {
            publication.RequireEmptyRedo(); canvasMoved = true;
        }, () => { }, () => (true, false), () => publication.Publish(own, () =>
        {
            redo.Clear(); undo.Insert(0, own); pushCount++;
            if (outcome == "cancel") cancellation.Cancel();
            return own;
        }), () => publication.Rollback(() => canvasMoved = false, id => undo.Remove(id)), () => { }, cancellation.Token, "en"));
        Assert.Equal(1, pushCount); Assert.Empty(redo);
        if (outcome == "cancel") Assert.IsType<OperationCanceledException>(error);
        else if (outcome == "failCommit") Assert.Equal("commit failed", Assert.IsType<InvalidOperationException>(error).Message);
        else Assert.Null(error);
        Assert.Equal(outcome == "commit", canvasMoved);
        Assert.Equal(outcome == "commit" ? new[] { own, prior } : [prior], undo);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FailedUndoRegistrationRollsBackCanvasAndRemovesOnlyItsOwnRecord(bool append, bool returnWrongId)
    {
        var prior = Guid.NewGuid(); var own = Guid.NewGuid(); var history = new List<Guid> { prior };
        var canvasMoved = false; var committed = false; var disposed = false;
        var transaction = new TransactionLifecycle(_ => { }, () => committed = true, () => disposed = true);
        transaction.Begin("Tidy");
        var publication = new GrasshopperTidyUndoPublication(() => 0, "en");
        Assert.Throws<InvalidOperationException>(() => GrasshopperBatchTransaction.Execute(transaction, action => action(), () => { },
            () => canvasMoved = true, () => { }, () => (true, false), () => publication.Publish(own, () =>
            {
                Assert.False(committed);
                if (append) history.Add(own);
                return returnWrongId ? prior : throw new InvalidOperationException("registration failed");
            }), () => publication.Rollback(() => canvasMoved = false, id => history.Remove(id)),
            () => Assert.False(canvasMoved), CancellationToken.None, "en"));
        Assert.False(committed); Assert.True(disposed); Assert.False(canvasMoved); Assert.Equal([prior], history);
    }
}
