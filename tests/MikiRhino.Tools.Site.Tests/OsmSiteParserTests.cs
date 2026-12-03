using System.Text.Json;
using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Tests;

public sealed class OsmSiteParserTests
{
    private static readonly SiteOrigin Origin = new(48.137, 11.575, 2500);
    internal static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Theory]
    [InlineData("sample-overpass.json")] [InlineData("sample-site.osm")] [InlineData("sample-site.geojson")]
    public async Task ReadsActualFormatFixturesAndResolvesExplicitLevelsAndFallbackHeights(string filename)
    {
        var model = await OsmSiteParser.ParseFileAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", filename), Origin);
        Assert.Equal(new[] { 18.5, 16, 9.6 }, model.Buildings.Select(building => building.HeightM));
        Assert.Equal(5, model.Buildings[1].Levels);
        Assert.Equal("Fixture A", model.Buildings[0].Name);
        Assert.Equal("office", model.Buildings[0].Use);
        Assert.Equal(1, model.MissingHeightFallbackCount);
        Assert.Equal(7, Assert.Single(model.Roads).WidthM);
        Assert.Equal("residential", model.Roads[0].RoadClass);
        Assert.Single(model.WaterPolygons);
        Assert.Single(model.ParkPolygons);
        Assert.All(model.Buildings, building => Assert.Equal(building.FootprintM[0], building.FootprintM[^1]));
        Assert.InRange(model.Buildings[0].FootprintM[1].X, 14, 16);
        Assert.InRange(model.Buildings[0].FootprintM[2].Y, 21, 23);
    }

    [Theory]
    [InlineData("real-eiffel.osm")]
    [InlineData("real-eiffel-derived-overpass.json")]
    [InlineData("real-eiffel-derived.geojson")]
    public async Task ReadsAttributedRealOsmExcerptAndDeclaredFormatConversions(string filename)
    {
        var model = await OsmSiteParser.ParseFileAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", filename));
        var building = Assert.Single(model.Buildings);
        Assert.Equal("way/5013364", building.OsmId);
        Assert.Equal("Tour Eiffel", building.Name);
        Assert.Equal(330, building.HeightM);
        Assert.Equal("tower", building.Use);
        Assert.Equal(129, building.FootprintM.Count);
        Assert.Equal(building.FootprintM[0], building.FootprintM[^1]);
        Assert.False(building.HeightWasFallback);
        Assert.InRange(model.Origin.Latitude, 48.857, 48.860);
        Assert.InRange(model.Origin.Longitude, 2.293, 2.296);
    }

    [Theory]
    [InlineData("18.5m", 18.5)] [InlineData("18.5 m", 18.5)] [InlineData("60 ft", 18.288)] [InlineData("60'", 18.288)]
    public void SupportsExplicitLengthUnits(string height, double expected)
    {
        var json = Fixture("sample-overpass.json").Replace("18.5 m", height, StringComparison.Ordinal);
        Assert.Equal(expected, OsmSiteParser.ParseOverpassJson(json, Origin).Buildings[0].HeightM, 9);
    }

    [Fact]
    public void InfersOfflineOriginAndHandlesDatelineWithoutAveragingToGreenwich()
    {
        var model = OsmSiteParser.ParseOsmXml(Fixture("sample-site.osm"));
        Assert.InRange(model.Origin.Latitude, 48.1368, 48.1378);
        Assert.InRange(model.Origin.Longitude, 11.5748, 11.5760);
        Assert.Equal(2500, model.RadiusM);
        var dateline = GeoJson([[[179.999, 0], [-179.999, 0], [-179.999, .001], [179.999, .001], [179.999, 0]]]);
        var crossing = OsmSiteParser.ParseGeoJson(dateline);
        Assert.True(Math.Abs(crossing.Origin.Longitude) > 179.9);
        Assert.True(crossing.Buildings[0].FootprintM.Max(point => Math.Abs(point.X)) < 250);
    }

    [Fact]
    public void PreservesGeoJsonHolesAndMultiPolygonParts()
    {
        var rings = new[] { GeoBox(0, 0, .002), GeoBox(.0005, .0005, .001) };
        var model = OsmSiteParser.ParseGeoJson(GeoJson(rings), new(0, 0));
        Assert.Single(Assert.Single(model.Buildings).HolesM);
        var report = SiteUrbanMetricsEngine.Analyze(model.Buildings, model.Buildings[0].FootprintM);
        Assert.InRange(report.SiteCoverageRatio, .749999, .750001);
        var multi = JsonSerializer.Serialize(new { type = "Feature", properties = new { building = "yes" }, geometry = new { type = "MultiPolygon", coordinates = new[] { new[] { GeoBox(0, 0, .001) }, new[] { GeoBox(.002, 0, .001) } } } });
        Assert.Equal(2, OsmSiteParser.ParseGeoJson(multi, new(0, 0)).Buildings.Count);
    }

    [Theory]
    [InlineData(.0005, .001)]
    [InlineData(.0002, .0002)]
    [InlineData(.001, .001)]
    public void RejectsOverlappingNestedAndTouchingMultiPolygonOuterParts(double secondX, double secondSize)
    {
        var json = JsonSerializer.Serialize(new { type = "Feature", properties = new { building = "yes" }, geometry = new
        { type = "MultiPolygon", coordinates = new[] { new[] { GeoBox(0, 0, .001) }, new[] { GeoBox(secondX, 0, secondSize) } } } });
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(json, new(0, 0)));
    }

    [Fact]
    public void JoinsReversedOsmRelationFragmentsAndPreservesCourtyardWithoutDuplicateWays()
    {
        object Geometry(double[][] points) => points.Select(point => new { lat = point[1], lon = point[0] }).ToArray();
        var json = JsonSerializer.Serialize(new
        {
            elements = new object[]
            {
                new { type = "way", id = 1, tags = new { building = "yes" }, geometry = Geometry([[0, 0], [.002, 0], [.002, .002]]) },
                new { type = "way", id = 2, geometry = Geometry([[0, 0], [0, .002], [.002, .002]]) },
                new { type = "relation", id = 3, tags = new { type = "multipolygon", building = "yes", height = "18.5 m" }, members = new object[]
                {
                    new { type = "way", @ref = 1, role = "outer" }, new { type = "way", @ref = 2, role = "outer" },
                    new { type = "way", @ref = 4, role = "inner", geometry = Geometry(GeoBox(.0005, .0005, .001)) }
                } }
            }
        });
        var building = Assert.Single(OsmSiteParser.ParseOverpassJson(json, new(0, 0)).Buildings);
        Assert.Equal("relation/3", building.OsmId);
        Assert.Equal(18.5, building.HeightM);
        Assert.Single(building.HolesM);
        Assert.Equal(5, building.FootprintM.Count);
    }

    [Fact]
    public void XmlNodeReferencesResolveBeforeWaysAndOnlyBrokenFeaturesAreSkipped()
    {
        var xml = Fixture("sample-site.osm");
        Assert.Equal(3, OsmSiteParser.ParseOsmXml(xml, Origin).Buildings.Count);
        foreach (var input in new[] {
            xml.Replace("<nd ref=\"1\"/>", "<nd ref=\"9999\"/>", StringComparison.Ordinal),
            xml.Replace("<nd ref=\"1\"/><tag", "<tag", StringComparison.Ordinal) })
        {
            var model = OsmSiteParser.ParseOsmXml(input, Origin);
            Assert.Equal(2, model.Buildings.Count);
            Assert.Single(model.Roads);
            Assert.Equal(1, model.SkippedCount);
            Assert.Single(model.SkippedReasons);
        }
        AssertLocalizedError(() => OsmSiteParser.ParseOsmXml("<osm><way id='1'><nd ref='9999'/><tag k='building' v='yes'/></way></osm>", Origin));
    }

    [Fact]
    public void MixedOverpassKeepsTwoBuildingsAndRoadButSkipsAreaAndIncompleteRelation()
    {
        object Geometry(double[][] points) => points.Select(point => new { lat = point[1], lon = point[0] }).ToArray();
        var valid = new object[]
        {
            new { type = "way", id = 1, tags = new { building = "yes" }, geometry = Geometry(GeoBox(0, 0, .001)) },
            new { type = "way", id = 2, tags = new { building = "yes" }, geometry = Geometry(GeoBox(.002, 0, .001)) },
            new { type = "way", id = 3, tags = new { highway = "residential" }, geometry = Geometry([[0, .002], [.003, .002]]) }
        };
        var invalid = new object[]
        {
            new { type = "way", id = 4, tags = new { highway = "pedestrian", area = "yes" }, geometry = Geometry(GeoBox(.004, 0, .001)) },
            new { type = "relation", id = 5, tags = new { type = "multipolygon", building = "yes" },
                members = new[] { new { type = "way", @ref = 9999, role = "outer" } } }
        };
        var origin = new SiteOrigin(0, 0);
        var model = OsmSiteParser.ParseOverpassJson(JsonSerializer.Serialize(new { elements = valid.Concat(invalid) }), origin);
        Assert.Equal(2, model.Buildings.Count);
        Assert.Single(model.Roads);
        Assert.Equal(2, model.SkippedCount);
        Assert.Equal(2, model.SkippedReasons.Count);
        Assert.Contains("relation: site.invalidData", model.SkippedReasons);
        Assert.Contains("way: site.unsupportedGeometry", model.SkippedReasons);
        AssertLocalizedError(() => OsmSiteParser.ParseOverpassJson(JsonSerializer.Serialize(new { elements = invalid }), origin));

        var many = Enumerable.Range(10, 25).Select(id => (object)new
            { type = "way", id, tags = new { highway = "area" }, geometry = Geometry(GeoBox(.004, 0, .001)) });
        var bounded = OsmSiteParser.ParseOverpassJson(JsonSerializer.Serialize(new { elements = valid.Concat(many) }), origin);
        Assert.Equal(25, bounded.SkippedCount);
        Assert.Equal(20, bounded.SkippedReasons.Count);
    }

    [Fact]
    public void MixedGeoJsonSkipsEntireMalformedMultipartFeature()
    {
        var good = new { type = "Feature", properties = new { building = "yes" },
            geometry = new { type = "Polygon", coordinates = new[] { GeoBox(0, 0, .001) } } };
        var bad = new { type = "Feature", properties = new { building = "yes" },
            geometry = new { type = "MultiPolygon", coordinates = new[] {
                new[] { GeoBox(.002, 0, .001) }, new[] { new double[][] { [.004, 0], [.005, 0], [.005, .001] } } } } };
        var model = OsmSiteParser.ParseGeoJson(JsonSerializer.Serialize(new { type = "FeatureCollection", features = new object[] { good, bad } }), new(0, 0));
        Assert.Single(model.Buildings);
        Assert.Equal(1, model.SkippedCount);
    }

    [Fact]
    public void RejectsOpenSelfIntersectingAndInvalidHolePolygons()
    {
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([[[0, 0], [.001, 0], [.001, .001], [0, .001]]]), new(0, 0)));
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([[[0, 0], [.001, .001], [0, .001], [.001, 0], [0, 0]]]), new(0, 0)));
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([GeoBox(0, 0, .001), GeoBox(.002, .002, .0002)]), new(0, 0)));
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([GeoBox(0, 0, .002), GeoBox(0, .0005, .001)]), new(0, 0)));
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([GeoBox(0, 0, .003), GeoBox(.0005, .0005, .002), GeoBox(.001, .001, .0005)]), new(0, 0)));
    }

    [Theory]
    [InlineData("{")] [InlineData("{}")] [InlineData("{\"elements\":[{}]}")]
    [InlineData("{\"elements\":[],\"remark\":\"SECRET response text\"}")]
    public void MalformedOverpassDataReturnsLocalizedErrorsWithoutInputContent(string json) => AssertLocalizedError(() => OsmSiteParser.ParseOverpassJson(json, Origin));

    [Theory]
    [InlineData("NaN")] [InlineData("Infinity")] [InlineData("-3")]
    [InlineData("1e999")] [InlineData("ten; SECRET")]
    public void MalformedHeightSkipsBuildingRatherThanSilentlyCreatingFallbackGeometry(string height)
    {
        var model = OsmSiteParser.ParseOverpassJson(Fixture("sample-overpass.json").Replace("18.5 m", height, StringComparison.Ordinal), Origin);
        Assert.Equal(2, model.Buildings.Count);
        Assert.DoesNotContain(model.Buildings, building => building.Name == "Fixture A");
        Assert.Equal(1, model.SkippedCount);
        Assert.DoesNotContain(model.SkippedReasons, reason => reason.Contains("SECRET", StringComparison.Ordinal));
    }

    [Fact]
    public void RejectsDtdEntitiesUnsupportedCrsAndRemotePolygonExtent()
    {
        AssertLocalizedError(() => OsmSiteParser.ParseOsmXml("<!DOCTYPE osm [<!ENTITY secret SYSTEM 'file:///etc/passwd'>]><osm version='0.6'>&secret;</osm>", Origin));
        var json = GeoJson([GeoBox(0, 0, .001)]).Replace("\"type\":\"Feature\"", "\"crs\":{},\"type\":\"Feature\"", StringComparison.Ordinal);
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(json, new(0, 0)));
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([GeoBox(1, 1, .001)]), new(0, 0)));
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(GeoJson([GeoBox(180, 91, .001)]), new(0, 0)));
    }

    [Fact]
    public void CompleteRoadMayCrossQueryRadiusButNotFiveKilometreLocalityCap()
    {
        string Road(double end) => JsonSerializer.Serialize(new { type = "Feature", properties = new { highway = "primary" }, geometry = new { type = "LineString", coordinates = new double[][] { [0, 0], [end, 0] } } });
        Assert.Single(OsmSiteParser.ParseGeoJson(Road(.02), new(0, 0, 10)).Roads);
        AssertLocalizedError(() => OsmSiteParser.ParseGeoJson(Road(.06), new(0, 0, 10)));
    }

    [Fact]
    public async Task OfflineFileGuardRejectsOversizeWithoutReadingItsContents()
    {
        var file = Path.Combine(Path.GetTempPath(), $"miki-site-{Guid.NewGuid():N}.osm");
        try
        {
            using (var stream = File.Create(file)) stream.SetLength(OverpassQueryBuilder.MaxPayloadBytes + 1L);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => OsmSiteParser.ParseFileAsync(file, Origin));
            Assert.Equal("site.tooLarge", error.Data["i18nKey"]);
        }
        finally { File.Delete(file); }
    }

    private static void AssertLocalizedError(Action action)
    {
        var error = Assert.Throws<InvalidOperationException>(action);
        Assert.True(error.Data.Contains("i18nKey"));
        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
    }
    private static string GeoJson(double[][][] rings) => JsonSerializer.Serialize(new { type = "Feature", properties = new { building = "yes" }, geometry = new { type = "Polygon", coordinates = rings } });
    private static double[][] GeoBox(double x, double y, double size) => [[x, y], [x + size, y], [x + size, y + size], [x, y + size], [x, y]];
}
