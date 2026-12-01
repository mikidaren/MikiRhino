using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim;
using MikiRhino.OpenBim.Engines;
using MikiRhino.OpenBim.Models;

namespace MikiRhino.Benchmarks;

internal sealed partial record BenchmarkCase
{
    private static BenchmarkCase OpenBim(bool infeasible)
    {
        var host = new ReplayHost();
        var descriptors = OpenBimToolDefinitions.ForLocale();
        var brief = ThreeStoreys(infeasible);
        var proposal = new { project = JsonSerializer.SerializeToElement(brief, ProjectEngine.Json) };
        BuildingProject? document = null;
        SpatialReviewReport? proposalReview = null;
        SpatialReviewReport? appliedReview = null;
        host.Register(descriptors.Single(t => t.Name == "openbim_apply"), args =>
        {
            document = ProjectEngine.Parse(args.GetProperty("project"));
            return Data(ProjectEngine.Elements(document).Select(e => e.Id));
        });
        host.Register(descriptors.Single(t => t.Name == "openbim_inspect"), _ =>
            Data(document?.Spaces.Select(s => s.Id), document is not null));
        host.Register(descriptors.Single(t => t.Name == "openbim_review_spatial"), _ =>
            Data(appliedReview = SpatialReviewEngine.Review(document!)));
        // The benchmark preflight reviews a proposed brief before any document operation.
        // Native openbim_review_spatial instead reviews a previously synchronized document.
        const string preflight = "benchmark_review_proposal";
        host.Register(new(preflight, "Review proposed SI space and opening constraints before writing.",
            JsonSerializer.SerializeToElement(new { type = "object", properties = new { project = OpenBimToolDefinitions.ProjectSchema }, required = new[] { "project" } }),
            ReadOnly: true), args => Data(proposalReview = SpatialReviewEngine.Review(ProjectEngine.Parse(args.GetProperty("project")))));
        ReplayCall[] before = [ReplayCall.Of(preflight, proposal)];
        ReplayCall[] after = [Basis, Plan, ReplayCall.Of("openbim_apply", proposal),
            Read("openbim_inspect"), Read("openbim_review_spatial")];
        if (infeasible)
        {
            return new("openbim-infeasible-program", "Review the impossible area and narrow door before applying.", host,
                before, "completed",
                (_, _) => document is null && host.Invocations.SequenceEqual([preflight]) && proposalReview is { Passed: false } &&
                    proposalReview.FailingElementIds.SequenceEqual(["door-2", "room-2"]) &&
                    proposalReview.AreaFindings.Any(f => f.Code == "space.area" && f.ElementIds.SequenceEqual(["room-2"])) &&
                    proposalReview.OpeningFindings.Any(f => f.Code == "opening.impassable" && f.ElementIds.SequenceEqual(["door-2"])) &&
                    proposalReview.CirculationFindings.Any(f => f.Code == "space.unreachable" && f.ElementIds.SequenceEqual(["room-2"])), Architectural: true, AfterPassingReview: after);
        }
        return new("openbim-feasible-3storey", "Build and review six rooms on three connected storeys.", host,
            before,
            "completed", (session, _) => session.Workflow.HasFreshReadback && document is { Levels.Length: 3, Spaces.Length: 6 } &&
                host.Invocations.SequenceEqual([preflight, "openbim_apply", "openbim_inspect", "openbim_review_spatial"]) &&
                appliedReview is { Passed: true, FailingElementIds.Length: 0, CirculationFindings.Length: 0 } &&
                appliedReview.Fingerprint == ProjectEngine.ComputeCanonicalFingerprint(brief), Architectural: true, AfterPassingReview: after);
    }

    private static BuildingProject ThreeStoreys(bool infeasible)
    {
        static Point2[] Rectangle(double left, double right) => [new(left, 0), new(right, 0), new(right, 4), new(left, 4)];
        int[] floors = [0, 1, 2];
        return new BuildingProject
        {
            ProjectId = "six-rooms", Name = "Three-storey design",
            Levels = floors.Select(i => new Level($"L{i}", $"Level {i}", i * 3, Rectangle(0, 10))).ToArray(),
            Spaces = floors.SelectMany(i => new SpacePolygon[] {
                new($"landing-{i}", $"L{i}", "Landing", Rectangle(0, 4), new(15, 16, 17), i == 0),
                new($"room-{i}", $"L{i}", "Room", Rectangle(4, 10), infeasible && i == 2 ? new(50, 55, 60) : new(23, 24, 25))
            }).ToArray(),
            Walls = floors.Select(i => new WallSegment($"wall-{i}", $"L{i}", new(4, 0), new(4, 4), 0.2, 3)).ToArray(),
            Openings = floors.Select(i => new Opening($"door-{i}", $"wall-{i}", "door", 1.2,
                infeasible && i == 2 ? 0.5 : 0.9, 2.1)).ToArray(),
            Stairs = [new("stair-01", "L0", "L1", ["landing-0", "landing-1"], 1.2),
                new("stair-12", "L1", "L2", ["landing-1", "landing-2"], 1.2)]
        };
    }
}
