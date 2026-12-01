using MikiRhino.Agent.Localization;

namespace MikiRhino.Agent.Workflow;

public sealed record WorkflowOperation(string Id, long Sequence, string Name, bool Modifying, bool Success, bool Readback);

public sealed class ProjectWorkflow
{
    private static readonly HashSet<string> ReadbackTools = new(StringComparer.Ordinal)
        { "get_context", "list_objects", "inspect_geometry", "openbim_inspect" };
    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal)
    {
        "get_context", "list_objects", "inspect_geometry", "openbim_inspect", "get_viewport_image",
        "zoom_to_layer", "zoom_to_object", "set_camera", "openbim_export_ifc", "get_scene_summary",
        "list_layers", "get_selected_objects", "capture_viewport", "select_objects", "highlight_objects",
    };
    private readonly List<WorkflowStep> _steps = [];
    private readonly Dictionary<string, WorkflowOperation> _operations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failures = new(StringComparer.Ordinal);
    private string? _approvedBasis;
    private string? _basisUnits;
    private string? _currentUnits;
    private long _sequence;
    private long _lastModifyingSequence;

    public string Goal { get; private set; } = "";
    public string Basis { get; private set; } = "";
    public string? BasisUnits => _basisUnits;
    public string? CurrentUnits => _currentUnits;
    public bool BasisConfirmed { get; private set; }
    public IReadOnlyList<WorkflowStep> Steps => _steps.AsReadOnly();
    public bool AwaitingReview { get; private set; }
    public bool Accepted { get; private set; }
    public bool HasFreshReadback { get; private set; }
    public bool HasUnresolvedFailures => _failures.Count != 0;
    public bool HasModifyingOperations => _lastModifyingSequence != 0;
    public long OperationCount => _sequence;
    public bool CanAccept => CanComplete();
    public IReadOnlyList<string> FailureIds => Array.AsReadOnly(_failures.OrderBy(id => _operations[id].Sequence).ToArray());
    public IReadOnlyList<WorkflowOperation> Operations => Array.AsReadOnly(_operations.Values.OrderBy(operation => operation.Sequence).ToArray());

    public void SetGoal(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal)) throw AgentI18n.Error("workflow.invalidGoal");
        if (!string.Equals(Goal, goal, StringComparison.Ordinal)) { Accepted = false; AwaitingReview = false; }
        Goal = goal;
    }

    public void BeginRun(string units)
    {
        if (string.IsNullOrWhiteSpace(units)) throw AgentI18n.Error("workflow.invalidUnits");
        var unitsChanged = _currentUnits is not null && !string.Equals(_currentUnits, units, StringComparison.Ordinal);
        _currentUnits = units;
        if (unitsChanged || (_basisUnits is not null && !string.Equals(_basisUnits, units, StringComparison.Ordinal)))
            InvalidateBasis();
    }

    public void SetDesignBasis(string note, string units)
    {
        if (string.IsNullOrWhiteSpace(note)) throw AgentI18n.Error("workflow.invalidBasis");
        if (string.IsNullOrWhiteSpace(units)) throw AgentI18n.Error("workflow.invalidUnits");
        if (_currentUnits is not null && !string.Equals(_currentUnits, units, StringComparison.Ordinal))
            throw AgentI18n.Error("workflow.unitsMismatch");
        _currentUnits ??= units;
        if (!string.Equals(Basis, note, StringComparison.Ordinal) || !string.Equals(_basisUnits, units, StringComparison.Ordinal))
            InvalidateBasis();
        Basis = note;
        _basisUnits = units;
    }

    public void RecordBasisApproval(string note)
    {
        if (string.IsNullOrWhiteSpace(Basis) || !string.Equals(Basis, note, StringComparison.Ordinal) ||
            !string.Equals(_basisUnits, _currentUnits, StringComparison.Ordinal))
            throw AgentI18n.Error("workflow.basisApprovalMismatch");
        _approvedBasis = note;
        BasisConfirmed = true;
    }

    public bool IsBasisApproved(string note) => BasisConfirmed &&
        string.Equals(Basis, note, StringComparison.Ordinal) && string.Equals(_approvedBasis, note, StringComparison.Ordinal) &&
        string.Equals(_basisUnits, _currentUnits, StringComparison.Ordinal);

    public void UpdatePlan(IEnumerable<WorkflowStep> steps)
    {
        var proposed = steps?.ToArray();
        if (proposed is null || proposed.Length == 0 || proposed.Any(step => step is null ||
                string.IsNullOrWhiteSpace(step.Id) || string.IsNullOrWhiteSpace(step.Title) || !Enum.IsDefined(step.Status)) ||
            proposed.Select(step => step.Id).Distinct(StringComparer.Ordinal).Count() != proposed.Length)
            throw AgentI18n.Error("workflow.invalidPlan");
        _steps.Clear();
        _steps.AddRange(proposed);
        AwaitingReview = false;
        Accepted = false;
    }

    public static bool IsModifyingTool(string name, bool readOnly) => !readOnly && !ReadOnlyTools.Contains(name);

    public void InvalidateReadback()
    {
        HasFreshReadback = false;
        Accepted = false;
        AwaitingReview = false;
    }

    public string RecordOperation(string name, bool readOnly, bool success)
    {
        if (string.IsNullOrWhiteSpace(name) || _sequence == long.MaxValue) throw AgentI18n.Error("workflow.invalidOperation");
        var sequence = ++_sequence;
        var id = "op-" + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var modifying = IsModifyingTool(name, readOnly);
        var readback = ReadbackTools.Contains(name);
        _operations.Add(id, new(id, sequence, name, modifying, success, readback));
        if (modifying)
        {
            _lastModifyingSequence = sequence;
            InvalidateReadback();
            if (!success) _failures.Add(id);
        }
        else if (readback && success) HasFreshReadback = true;
        return id;
    }

    public void ResolveFailure(string failureId, string correctiveOpId, string readbackOpId, string verification)
    {
        if (string.IsNullOrWhiteSpace(failureId) || string.IsNullOrWhiteSpace(correctiveOpId) || string.IsNullOrWhiteSpace(readbackOpId) ||
            string.IsNullOrWhiteSpace(verification) || !_failures.Contains(failureId) ||
            !_operations.TryGetValue(failureId, out var failure) || !_operations.TryGetValue(correctiveOpId, out var correction) ||
            !_operations.TryGetValue(readbackOpId, out var readback) ||
            !correction.Modifying || !correction.Success || correction.Sequence <= failure.Sequence ||
            !readback.Readback || !readback.Success || readback.Sequence <= correction.Sequence ||
            readback.Sequence <= _lastModifyingSequence || !HasFreshReadback)
            throw AgentI18n.Error("workflow.invalidFailureResolution");
        _failures.Remove(failureId);
    }

    public bool CanComplete(bool architecturalMode = true) => !HasUnresolvedFailures &&
        (!HasModifyingOperations || (HasFreshReadback && (!architecturalMode || (IsBasisApproved(Basis) && _steps.Count > 0))));

    public void RequestReview(bool architecturalMode = true)
    {
        if (!CanComplete(architecturalMode)) throw AgentI18n.Error("workflow.reviewBlocked");
        AwaitingReview = true;
        Accepted = false;
    }

    public void Accept(bool architecturalMode = true)
    {
        if (!AwaitingReview) throw AgentI18n.Error("workflow.reviewRequired");
        if (!CanComplete(architecturalMode)) throw AgentI18n.Error("workflow.reviewBlocked");
        Accepted = true;
        AwaitingReview = false;
    }

    private void InvalidateBasis()
    {
        BasisConfirmed = false;
        _approvedBasis = null;
        InvalidateReadback();
        for (var index = 0; index < _steps.Count; index++) _steps[index] = _steps[index] with { Status = WorkflowStepStatus.Pending };
    }
}
