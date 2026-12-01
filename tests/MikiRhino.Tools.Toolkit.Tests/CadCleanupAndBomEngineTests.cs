using MikiRhino.Tools.Toolkit.Engines;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Tests;

public sealed class CadCleanupAndBomEngineTests
{
    [Fact]
    public void FlatteningClosesSmallGapAndSubtractsPartialReverseOverlaps()
    {
        var result=CadCleanupAndBomEngine.Clean([
            new("a",[new(0,0,4),new(2,0,4)]),new("b",[new(3,0,7),new(1,0,7)]),
            new("c",[new(0,1,2),new(1,1,2),new(1,2,2),new(.001,1,2)])],.0001,.002);
        Assert.Equal(3,result.FlattenedCurves); Assert.Equal(1,result.RemovedSegments); Assert.Equal(1,result.ClosedCurves);
        Assert.All(result.Curves,c => Assert.All(c.VerticesM,p => Assert.Equal(0,p.Z)));
        Assert.Equal(new[]{new PointM(3,0),new PointM(2,0)},result.Curves.Single(c=>c.Id=="b").VerticesM);
        Assert.True(result.Curves.Single(c=>c.Id=="c").Closed);
    }
    [Fact]
    public void DeduplicationDoesNotCollapseParallelSeparatedLines()
    {
        var result=CadCleanupAndBomEngine.Clean([new("a",[new(0,0),new(2,0)]),new("b",[new(2,0),new(0,0)]),new("c",[new(0,.1),new(2,.1)])],.001,.001);
        Assert.Equal(2,result.Curves.Count); Assert.Equal(1,result.RemovedSegments);
    }
    [Fact]
    public void ShapeSignatureIsTranslationReversalAndStartInvariantButRetainsShape()
    {
        PointM[] a=[new(0,0),new(2,0),new(2,1),new(0,1),new(0,0)];
        PointM[] b=[new(12,11),new(12,10),new(10,10),new(10,11),new(12,11)];
        var sig=CadCleanupAndBomEngine.ShapeSignature(a,.001,true);
        Assert.Equal(sig,CadCleanupAndBomEngine.ShapeSignature(b,.001,true));
        Assert.NotEqual(sig,CadCleanupAndBomEngine.ShapeSignature([new(0,0),new(3,0),new(3,1),new(0,1)],.001,true));
        Assert.Single(CadCleanupAndBomEngine.GroupBlocks([new("a",sig,default),new("b",sig,new(10,10)),new("c","different",default)]));
    }
    [Theory]
    [InlineData("=CMD()")][InlineData("+1+1")][InlineData("-cmd")][InlineData("@SUM(A1)")][InlineData("\t=CMD()")][InlineData("\r=CMD()")][InlineData("  =CMD()")][InlineData("\n@CMD()")]
    public void CsvNeutralizesFormulaPrefixes(string malicious) => Assert.StartsWith("\"'",CadCleanupAndBomEngine.CsvCell(malicious));
    [Fact]
    public void BomAggregatesAndQuotesEmbeddedNewlinesQuotesAndCommas()
    {
        var rows=CadCleanupAndBomEngine.Aggregate([new("=CMD()","a,\"b\"\r\nc","L","1","Wood",2,3,4),new("=CMD()","a,\"b\"\r\nc","L","1","Wood",2,3,4)]);
        Assert.Equal(2,rows.Single().Count); Assert.Equal(8,rows.Single().VolumeM3);
        var csv=CadCleanupAndBomEngine.ToCsv(rows);
        Assert.Contains("\"'=CMD()\",\"a,\"\"b\"\"\r\nc\"",csv); Assert.EndsWith("\r\n",csv);
        Assert.Contains("\"count\": 2",CadCleanupAndBomEngine.ToJson(rows));
    }
    [Fact]
    public void UnknownBomQuantitiesRemainNullAndCsvCellsStayBlank()
    {
        var rows=CadCleanupAndBomEngine.Aggregate([new("part","surface","L","","",AreaM2:2)]);
        Assert.Null(rows[0].VolumeM3); Assert.Null(rows[0].LengthM); Assert.Equal(2,rows[0].AreaM2);
        Assert.Contains("\"volumeM3\": null",CadCleanupAndBomEngine.ToJson(rows));
        Assert.Contains("\"1\",\"\",\"2\",\"\"\r\n",CadCleanupAndBomEngine.ToCsv(rows));
    }
    [Fact]
    public void ExportRejectsEscapesLinksAndOverwriting()
    {
        var root=Path.Combine(Path.GetTempPath(),"miki-toolkit-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try
        {
            foreach(var path in new[]{"../outside.csv","/tmp/escape.csv","a\\b.csv","evil:stream.csv","a.json.exe","CON.csv","LPT1.json"})
                Assert.Throws<InvalidOperationException>(()=>CadCleanupAndBomEngine.Export(root,path,[]));
            var pathOk=CadCleanupAndBomEngine.Export(root,"bom.csv",[]); Assert.True(File.Exists(pathOk));
            Assert.Throws<InvalidOperationException>(()=>CadCleanupAndBomEngine.Export(root,"bom.csv",[]));
            if(!OperatingSystem.IsWindows())
            {
                Directory.CreateSymbolicLink(Path.Combine(root,"linked"),Path.GetTempPath());
                Assert.Throws<InvalidOperationException>(()=>CadCleanupAndBomEngine.Export(root,"linked/bom.csv",[]));
                File.CreateSymbolicLink(Path.Combine(root,"dangling.csv"),Path.Combine(root,"absent"));
                Assert.Throws<InvalidOperationException>(()=>CadCleanupAndBomEngine.Export(root,"dangling.csv",[]));
            }
        }
        finally { Directory.Delete(root,true); }
    }
}
