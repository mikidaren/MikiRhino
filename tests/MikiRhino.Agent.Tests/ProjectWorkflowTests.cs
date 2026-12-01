using MikiRhino.Agent.Workflow;

namespace MikiRhino.Agent.Tests;

public sealed class ProjectWorkflowTests
{
    [Fact]
    public void ExactBasisApprovalAndPlanAreRequiredForArchitecturalWrites()
    {
        var workflow = new ProjectWorkflow();
        workflow.BeginRun("mm");
        workflow.SetGoal("Build a pavilion");
        workflow.SetDesignBasis("Use a 6000 mm span.", "mm");
        Assert.False(workflow.BasisConfirmed);
        Assert.Throws<InvalidOperationException>(() => workflow.RecordBasisApproval("yes"));
        Assert.Throws<InvalidOperationException>(() => workflow.RecordBasisApproval("Use a 6000 mm span. "));
        workflow.RecordBasisApproval("Use a 6000 mm span.");
        Assert.True(workflow.IsBasisApproved("Use a 6000 mm span."));
        Assert.False(workflow.IsBasisApproved("Use a 6000 mm span. "));
        workflow.RecordOperation("create_brep", false, true);
        workflow.RecordOperation("inspect_geometry", true, true);
        Assert.False(workflow.CanComplete());
        workflow.UpdatePlan([new WorkflowStep("build", "Build and verify")]);
        Assert.True(workflow.CanComplete());
        workflow.SetDesignBasis("Use a 7000 mm span.", "mm");
        Assert.False(workflow.BasisConfirmed);
        Assert.False(workflow.CanComplete());
    }

    [Fact]
    public void UnitChangeInvalidatesApprovalAndResetsStepsEvenForUnapprovedBasis()
    {
        var workflow = ApprovedWorkflow();
        workflow.UpdatePlan([new WorkflowStep("build", "Build", WorkflowStepStatus.Done)]);
        workflow.BeginRun("m");
        Assert.False(workflow.BasisConfirmed);
        Assert.False(workflow.IsBasisApproved("Exact basis"));
        Assert.All(workflow.Steps, step => Assert.Equal(WorkflowStepStatus.Pending, step.Status));
        Assert.Throws<InvalidOperationException>(() => workflow.RecordBasisApproval("Exact basis"));
        Assert.Throws<InvalidOperationException>(() => workflow.SetDesignBasis("New basis", "mm"));
        workflow.SetDesignBasis("New basis in metres", "m");
        workflow.RecordBasisApproval("New basis in metres");
        Assert.True(workflow.BasisConfirmed);

        var unapproved = new ProjectWorkflow();
        unapproved.BeginRun("mm");
        unapproved.SetDesignBasis("Unapproved basis", "mm");
        unapproved.UpdatePlan([new WorkflowStep("build", "Build", WorkflowStepStatus.Done)]);
        unapproved.BeginRun("m");
        Assert.Equal(WorkflowStepStatus.Pending, Assert.Single(unapproved.Steps).Status);
        Assert.Throws<InvalidOperationException>(() => unapproved.RecordBasisApproval("Unapproved basis"));
    }

    [Fact]
    public void ChangedBasisNeedsNewReadbackEvenAfterItsExactNoteIsApproved()
    {
        var workflow = ApprovedWorkflow();
        workflow.RecordOperation("create_brep", false, true);
        workflow.RecordOperation("inspect_geometry", true, true);
        Assert.True(workflow.CanComplete());
        workflow.SetDesignBasis("Changed dimensions", "mm");
        workflow.RecordBasisApproval("Changed dimensions");
        Assert.False(workflow.HasFreshReadback);
        Assert.False(workflow.CanComplete());
        workflow.RecordOperation("inspect_geometry", true, true);
        Assert.True(workflow.CanComplete());
    }

    [Fact]
    public void UnitsChangeInvalidatesNonArchitecturalReadbackWithoutABasis()
    {
        var workflow = new ProjectWorkflow();
        workflow.BeginRun("mm");
        workflow.RecordOperation("create_brep", false, true);
        workflow.RecordOperation("inspect_geometry", true, true);
        Assert.True(workflow.CanComplete(false));
        workflow.BeginRun("m");
        Assert.False(workflow.HasFreshReadback);
        Assert.False(workflow.CanComplete(false));
        workflow.RecordOperation("inspect_geometry", true, true);
        Assert.True(workflow.CanComplete(false));
    }

    [Theory]
    [InlineData("mm", 1200d)]
    [InlineData("m", null)]
    public void ReferenceWidthIsKeptOnlyForTheRecordedUnits(string units, double? expectedWidth)
    {
        var reference = new ReferenceInput("mm", 1200);
        var projected = reference.InUnits(units);
        Assert.Equal(expectedWidth, projected.Width);
        Assert.Equal(units, projected.Units);
        Assert.Equal(1200, reference.Width);
    }

    [Theory]
    [InlineData("get_viewport_image")]
    [InlineData("zoom_to_layer")]
    [InlineData("zoom_to_object")]
    [InlineData("set_camera")]
    [InlineData("openbim_export_ifc")]
    [InlineData("get_scene_summary")]
    [InlineData("list_layers")]
    [InlineData("get_selected_objects")]
    [InlineData("capture_viewport")]
    [InlineData("select_objects")]
    [InlineData("highlight_objects")]
    public void CameraInspectionExportAndSelectionDoNotModifyGeometry(string name)
    {
        Assert.False(ProjectWorkflow.IsModifyingTool(name, false));
        var workflow = new ProjectWorkflow();
        workflow.RecordOperation("inspect_geometry", true, true);
        workflow.RecordOperation(name, false, true);
        Assert.True(workflow.HasFreshReadback);
        Assert.False(workflow.HasModifyingOperations);
    }

    [Theory]
    [InlineData("inspect_geometry")]
    [InlineData("list_objects")]
    [InlineData("get_context")]
    [InlineData("openbim_inspect")]
    public void OnlySuccessfulReadbackRestoresFreshnessAfterAnEdit(string readback)
    {
        var workflow = new ProjectWorkflow();
        workflow.RecordOperation(readback, true, true);
        Assert.True(workflow.HasFreshReadback);
        workflow.InvalidateReadback();
        Assert.False(workflow.HasFreshReadback);
        workflow.RecordOperation("create_brep", false, true);
        workflow.RecordOperation(readback, true, false);
        Assert.False(workflow.HasFreshReadback);
        workflow.RecordOperation("get_scene_summary", true, true);
        Assert.False(workflow.HasFreshReadback);
        workflow.RecordOperation(readback, true, true);
        Assert.True(workflow.HasFreshReadback);
        Assert.True(workflow.HasModifyingOperations);
        Assert.True(workflow.CanComplete(false));
        Assert.False(workflow.CanComplete());
    }

    [Fact]
    public void FailureResolutionRequiresExistingOrderedSuccessfulOperationsAndFreshVerification()
    {
        var workflow = ApprovedWorkflow();
        var earlyReadback = workflow.RecordOperation("inspect_geometry", true, true);
        var failed = workflow.RecordOperation("create_brep", false, false);
        var readonlyCorrection = workflow.RecordOperation("get_context", true, true);
        var failedCorrection = workflow.RecordOperation("repair_brep", false, false);
        var correction = workflow.RecordOperation("repair_brep", false, true);
        var failedReadback = workflow.RecordOperation("inspect_geometry", true, false);
        var readback = workflow.RecordOperation("inspect_geometry", true, true);
        Assert.Equal("op-2", failed);
        Assert.Equal(7, workflow.OperationCount);
        Assert.True(workflow.HasUnresolvedFailures);
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure("missing", correction, readback, "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, "missing", readback, "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, correction, "missing", "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, readonlyCorrection, readback, "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, failedCorrection, readback, "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, correction, earlyReadback, "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, correction, failedReadback, "Checked"));
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, correction, readback, " \t"));
        workflow.ResolveFailure(failed, correction, readback, "Verified closure and dimensions.");
        Assert.True(workflow.HasUnresolvedFailures);
        workflow.ResolveFailure(failedCorrection, correction, readback, "Verified repaired faces.");
        Assert.False(workflow.HasUnresolvedFailures);
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, correction, readback, "Checked twice"));
        Assert.True(workflow.CanComplete());
    }

    [Fact]
    public void LaterMutationMakesAnOldFailureResolutionReadbackStale()
    {
        var workflow = ApprovedWorkflow();
        var failed = workflow.RecordOperation("create_brep", false, false);
        var correction = workflow.RecordOperation("repair_brep", false, true);
        var readback = workflow.RecordOperation("inspect_geometry", true, true);
        workflow.RecordOperation("move_object", false, true);
        Assert.Throws<InvalidOperationException>(() => workflow.ResolveFailure(failed, correction, readback, "Old result"));
        var fresh = workflow.RecordOperation("inspect_geometry", true, true);
        workflow.ResolveFailure(failed, correction, fresh, "New dimensions confirmed.");
        Assert.False(workflow.HasUnresolvedFailures);
    }

    [Fact]
    public void AcceptanceRequiresReviewAndRejectsFreshMutationOrUnresolvedFailures()
    {
        var workflow = ApprovedWorkflow();
        workflow.RecordOperation("create_brep", false, true);
        Assert.Throws<InvalidOperationException>(() => workflow.RequestReview());
        workflow.RecordOperation("inspect_geometry", true, true);
        Assert.Throws<InvalidOperationException>(() => workflow.Accept());
        workflow.RequestReview();
        Assert.True(workflow.AwaitingReview);
        workflow.Accept();
        Assert.True(workflow.Accepted);
        Assert.False(workflow.AwaitingReview);
        workflow.RecordOperation("move_object", false, false);
        Assert.False(workflow.Accepted);
        Assert.False(workflow.CanComplete());
    }

    [Fact]
    public void PlansAreValidatedAndCopiedWithoutExposingMutableState()
    {
        var workflow = new ProjectWorkflow();
        var source = new List<WorkflowStep> { new("build", "Build") };
        workflow.UpdatePlan(source);
        source.Clear();
        Assert.Single(workflow.Steps);
        Assert.Throws<InvalidOperationException>(() => workflow.UpdatePlan([]));
        Assert.Throws<InvalidOperationException>(() => workflow.UpdatePlan([new("a", "A"), new("a", "B")]));
        Assert.Throws<InvalidOperationException>(() => workflow.UpdatePlan([new("", "A")]));
        Assert.Throws<InvalidOperationException>(() => workflow.UpdatePlan([new("a", " ")]));
    }

    private static ProjectWorkflow ApprovedWorkflow()
    {
        var workflow = new ProjectWorkflow();
        workflow.BeginRun("mm");
        workflow.SetDesignBasis("Exact basis", "mm");
        workflow.RecordBasisApproval("Exact basis");
        workflow.UpdatePlan([new WorkflowStep("build", "Build")]);
        return workflow;
    }
}
