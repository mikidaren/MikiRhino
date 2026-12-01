# Spec S6-02: `/site` Global OSM & Urban Context Engine

**Status**: Ready for ChatGPT Cloud (Sprint 6 — Wave 1, parallel with `S6-01`)  
**Dependencies**: v0.2.0 `main` (ZERO UI overlap with `S6-01`)  
**Target PR Scope**: `src/MikiRhino.Tools.Site` (pure `net8.0`), `tests/MikiRhino.Tools.Site.Tests`, `src/MikiRhino.Plugin/Host/SiteToolsAdapter.cs`, `InProcessCadTools.cs` + `MikiRhino.Plugin.csproj` wiring, `skills/builtin/site/SKILL.md`, `MikiRhino.sln`.

---

## 1. Objective

Deliver `/site` — an open-source, deterministic global OpenStreetMap & urban site context generator that outperforms manual Grasshopper OSM plugins (Elk/Caribou) and paid web converters (CADMapper):
1. Pure `net8.0` geospatial & urban metrics engine (`MikiRhino.Tools.Site`): WGS84-to-local-metric projection `(0,0,0)`, Overpass JSON + `.osm` XML + `.geojson` parsing, height/level extrusion resolution, and surrounding FAR / coverage / setback buildable-envelope analysis.
2. In-process RhinoCommon adapter building native `Extrusion` buildings (with OSM tags stored in Rhino `UserText`), categorized road/water/park layers, and optional `DisplayConduit` setback previews.

---

## 2. Out of Scope

- Do NOT modify `ui/`, `MikiRhino.Providers`, or `MikiRhino.Agent`.
- Do NOT put `RhinoCommon` references inside `src/MikiRhino.Tools.Site`.
- Do NOT execute remote Overpass HTTP calls without explicit SafetyGate approval.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Tools.Site/
    MikiRhino.Tools.Site.csproj             # net8.0 -> Core, Host.Abstractions (ZERO RhinoCommon)
    Models/
      SiteOrigin.cs                         # Latitude, Longitude, RadiusM (10..2500m)
      SiteContextModel.cs                   # Origin, RadiusM, Buildings (FootprintM, HeightM, Levels?, Name?, Use?, OsmId), Roads (CenterlineM, RoadClass, WidthM, Name?), WaterPolygons, ParkPolygons
      SiteUrbanMetricsReport.cs             # BuildingCount, SiteCoverageRatio, EstimatedContextFar, HeightMinM, HeightMedianM, HeightP90M, HeightMaxM, BuildableEnvelopePolygonM?, BuildableAreaM2
    Engines/
      LocalMetricProjection.cs              # WGS84 (lat, lon) <-> local tangent plane metres (X=East, Y=North) centered at origin
      OsmSiteParser.cs                      # Parses Overpass JSON, .osm XML, and .geojson deterministically; resolves height from height tag or building:levels * 3.2m (default 9.6m)
      OverpassQueryBuilder.cs               # Bounded Overpass QL query + HTTPS Overpass endpoint validation
      OsmSiteFetcher.cs                     # Hardened HttpClient (AllowAutoRedirect=false, UseProxy=false, <= 20MB payload limit, timeout)
      SiteUrbanMetricsEngine.cs             # Computes coverage, FAR, height percentiles, and inward rectangular/convex setback buildable envelope
    SiteToolDefinitions.cs                  # site_fetch_osm, site_analyze_context
    Localization/
      SiteI18n.cs                           # en default + zh-CN
skills/
  builtin/
    site/SKILL.md                           # /site skill guidance
tests/
  MikiRhino.Tools.Site.Tests/
    MikiRhino.Tools.Site.Tests.csproj       # xunit
    Fixtures/
      sample-overpass.json
      sample-site.osm
      sample-site.geojson
    LocalMetricProjectionTests.cs
    OsmSiteParserTests.cs
    OsmSiteFetcherTests.cs
    SiteUrbanMetricsEngineTests.cs
```

### RhinoCommon Adapter in `src/MikiRhino.Plugin/Host/SiteToolsAdapter.cs`
Register 2 deterministic tools in `InProcessCadTools`:
1. `site_fetch_osm` (`readOnly: false`, safety-gate approval + atomic `RhinoTransactionScope`):
   - Accepts EITHER `{ latitude, longitude, radiusM, endpointUrl? }` (remote Overpass fetch) OR `{ localFilePath, latitude?, longitude? }` (offline `.osm` / `.geojson` import with safe file size guard).
   - Creates structured layers `Site::Boundary`, `Site::Buildings`, `Site::Roads::<Class>`, `Site::Water`, `Site::Parks`.
   - Builds exact native Rhino `Extrusion` solids for buildings (scaled cleanly to active document units!) and writes `osm:id`, `osm:name`, `osm:levels`, `osm:height_m`, `osm:use` into Rhino `UserText`.
   - Returns summary counts + bounding extent + any missing-height fallback count.
2. `site_analyze_context` (`readOnly: true`):
   - Reads current `Site::Buildings` footprints/heights (or supplied site polygon + `frontSetbackM`, `sideSetbackM`, `rearSetbackM`), computes `SiteUrbanMetricsReport`, and optionally pushes the setback buildable envelope + height/FAR summary onto `IPreviewConduit`.

---

## 4. Required Automated Tests (`tests/MikiRhino.Tools.Site.Tests`)

- `LocalMetricProjectionTests`: round-trips `(lat, lon) -> (x, y) -> (lat, lon)` within `< 0.05m` at 1 km radius; verifies Euclidean distance matches Haversine within `< 0.2%`; rejects radius `<= 0` or `> 2500m`.
- `OsmSiteParserTests`: parses real Overpass JSON, `.osm` XML, and `.geojson` fixtures; tests `height="18.5 m"`, `building:levels="5"` (`16.0m`), and missing-tag fallback (`9.6m`); handles closed vs unclosed ways gracefully.
- `OsmSiteFetcherTests`: uses fake `HttpMessageHandler` verifying HTTPS enforcement (rejects non-loopback `http://`), disabled redirects/proxy, Overpass query bounding box, and `> 20MB` response rejection.
- `SiteUrbanMetricsEngineTests`: computes exact coverage ratio, context FAR, height percentiles (`min`, `median`, `p90`, `max`), and setback buildable polygon area reduction.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new Site tests passing (including `BuiltinSkillsValidationTests` discovering `skills/builtin/site/SKILL.md`).
