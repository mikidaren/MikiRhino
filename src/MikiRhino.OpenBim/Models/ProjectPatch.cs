namespace MikiRhino.OpenBim.Models;
public sealed record Delta<T>(T[]? Upsert = null, string[]? Remove = null) where T : IElement;
public sealed record ProjectPatch(int ExpectedRevision, Delta<Level>? Levels = null, Delta<Grid>? Grids = null,
    Delta<ComponentType>? ComponentTypes = null, Delta<SpacePolygon>? Spaces = null, Delta<WallSegment>? Walls = null,
    Delta<SlabElement>? Slabs = null, Delta<Opening>? Openings = null, Delta<StairLink>? Stairs = null,
    Delta<ComponentInstance>? Instances = null);
public sealed record ProjectChange(BuildingProject Project, IReadOnlyList<string> AffectedIds);
