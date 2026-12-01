namespace MikiRhino.Agent.Workflow;

public enum WorkflowStepStatus { Pending, Running, Done, Error }

public sealed record WorkflowStep(string Id, string Title, WorkflowStepStatus Status = WorkflowStepStatus.Pending);
