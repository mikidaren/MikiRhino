namespace MikiRhino.OpenBim.Models;

public sealed record BuildingProject
{
    public required string ProjectId { get; init; }
    public required string Name { get; init; }
    public int Revision { get; init; }
    public Level[] Levels { get; init; } = [];
    public Grid[] Grids { get; init; } = [];
    public ComponentType[] ComponentTypes { get; init; } = [];
    public ComponentInstance[] Instances { get; init; } = [];
    public SpacePolygon[] Spaces { get; init; } = [];
    public WallSegment[] Walls { get; init; } = [];
    public SlabElement[] Slabs { get; init; } = [];
    public Opening[] Openings { get; init; } = [];
    public StairLink[] Stairs { get; init; } = [];
}
