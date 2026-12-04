using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Context;
using MikiRhino.Agent.Localization;
using MikiRhino.Agent.Metering;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Providers;
using MikiRhino.Providers.Contracts;
using MikiRhino.Skills.Catalog;

namespace MikiRhino.Agent.Session;

public sealed class ModelingSession
{
    private const int MaximumResponseCharacters = 4 * 1024 * 1024;
    private const int MaximumToolCalls = 64;
    private const int ProjectContextMaxBytes = 8192;
    // The model receives plain text. Preserve comparison symbols and CJK inside the delimited JSON section.
    private static readonly JsonSerializerOptions ConstraintJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Func<ProviderKind, IModelProvider> _resolveProvider;
    private readonly ISecretStore _secrets;
    private readonly IToolRegistry _tools;
    private readonly ISafetyGate _safety;
    private readonly ModelingContextProjection _projection;
    private readonly List<ChatMessage> _history = [];
    private readonly object _historyLock = new();
    private string? _endpointFingerprint;
    private uint? _documentSerial;
    private long _sequence;
    private int _running;

    public ModelingSession(IModelProvider provider, ISecretStore secrets, IToolRegistry tools, ISafetyGate safety,
        ProjectWorkflow? workflow = null, ModelingContextProjection? projection = null, SkillCatalog? skillCatalog = null)
        : this(kind => provider.Kind == kind ? provider : throw AgentI18n.Error("session.providerMismatch"),
            secrets, tools, safety, workflow, projection, skillCatalog)
    {
        ArgumentNullException.ThrowIfNull(provider);
    }

    public ModelingSession(Func<ProviderKind, IModelProvider> resolveProvider, ISecretStore secrets,
        IToolRegistry tools, ISafetyGate safety, ProjectWorkflow? workflow = null, ModelingContextProjection? projection = null,
        SkillCatalog? skillCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(resolveProvider);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(safety);
        _resolveProvider = resolveProvider;
        _secrets = secrets;
        _tools = tools;
        _safety = safety;
        Workflow = workflow ?? new();
        _projection = projection ?? new();
        SkillActivation = skillCatalog is null ? null : new SkillActivationRegistry(skillCatalog);
    }

    public ProjectWorkflow Workflow { get; private set; }
    public SkillActivationRegistry? SkillActivation { get; }
    public bool ToolCompletionUnknown { get; private set; }
    public bool IsRunning => Volatile.Read(ref _running) != 0;
    public IReadOnlyList<ChatMessage> History
    {
        get { lock (_historyLock) return Array.AsReadOnly(_history.ToArray()); }
    }

    public void Clear()
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) throw AgentI18n.Error("session.busy");
        try
        {
            lock (_historyLock) _history.Clear();
            _endpointFingerprint = null;
            _documentSerial = null;
            Workflow = new();
            ToolCompletionUnknown = false;
            SkillActivation?.Reset();
        }
        finally { Volatile.Write(ref _running, 0); }
    }

    public async Task<ModelingSessionResult> RunAsync(string prompt, ProviderEndpointConfig config, DocumentSnapshot document,
        ModelingRunOptions? options = null, ModelingSessionEvents? events = null, CancellationToken cancellationToken = default,
        ViewportMarkupAttachment? markup = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(document);
        options ??= new();
        options.Validate();
        options = options with { Constraints = DesignConstraint.Snapshot(options.Constraints) };
        if (string.IsNullOrWhiteSpace(prompt)) throw AgentI18n.Error("session.invalidPrompt", options.Locale);
        markup?.Validate();
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) throw AgentI18n.Error("session.busy", options.Locale);
        var run = new RunState(options, events ?? new(), document);
        try
        {
            string outcome;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                outcome = await RunCoreAsync(prompt, config, run, cancellationToken, markup).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                outcome = "cancelled";
            }
            catch (Exception error)
            {
                var key = error.Data["i18nKey"] as string;
                Add(new(ChatRole.System, [new TextPart(AgentI18n.Text(key ?? "agent.unknownError", options.Locale))]), run, visible: true);
                outcome = "failed";
            }
            run.Meter.Finish(outcome);
            var metrics = run.Meter.Snapshot();
            run.Events.MetricsUpdated?.Invoke(metrics);
            run.Events.StatusChanged?.Invoke(outcome);
            return new(outcome, metrics, ToolCompletionUnknown);
        }
        finally { Volatile.Write(ref _running, 0); }
    }

    private async Task<string> RunCoreAsync(string prompt, ProviderEndpointConfig config, RunState run, CancellationToken cancellationToken,
        ViewportMarkupAttachment? markup)
    {
        if (run.Document.DocumentSerial == 0 || (_documentSerial.HasValue && _documentSerial != run.Document.DocumentSerial))
            throw AgentI18n.Error("session.documentChanged", run.Options.Locale);
        var fingerprint = ModelProviderRouter.GetEndpointFingerprint(config);
        if (History.Count > 0 && _endpointFingerprint is not null && _endpointFingerprint != fingerprint)
        {
            if (!await ApproveAsync(ApprovalKind.EndpointSwitch, "session.endpointTitle",
                    AgentI18n.Text("session.endpointDescription", run.Options.Locale) + "\n" + config.BaseUri.AbsoluteUri, run, cancellationToken).ConfigureAwait(false))
                return "declined";
        }
        var provider = _resolveProvider(config.Kind);
        if (provider is null || provider.Kind != config.Kind) throw AgentI18n.Error("session.providerMismatch", run.Options.Locale);
        var availableDescriptors = _tools.ListTools();
        run.HasProjectBrain = availableDescriptors.Any(tool => tool.Name == "project_brain_query" && tool.ReadOnly && !tool.Destructive);
        run.ProjectQuery = prompt.Length <= 256 ? prompt : prompt[..(char.IsHighSurrogate(prompt[255]) ? 255 : 256)];
        var progressive = run.Options.ProgressiveSkillDiscovery && SkillActivation is not null;
        if (availableDescriptors.Any(tool => progressive && SkillActivationRegistry.IsMetaTool(tool.Name)))
            throw AgentI18n.Error("session.invalidTools", run.Options.Locale);
        Workflow.BeginRun(run.Document.Units);
        Workflow.SetGoal(prompt);
        _documentSerial = run.Document.DocumentSerial;
        // Consent binds retained history even when credential retrieval fails before transmission.
        _endpointFingerprint = fingerprint;
        var userContent = new List<ChatContentPart> { new TextPart(prompt) };
        if (markup is not null)
        {
            userContent.Add(new TextPart(JsonSerializer.Serialize(new { viewportCamera = markup.CameraSummary, markupNote = markup.MarkupNote })));
            userContent.Add(new ImageDataPart("image/png", markup.ImageDataUrl[ViewportMarkupAttachment.PngPrefix.Length..]));
        }
        Add(new(ChatRole.User, userContent.AsReadOnly()), run);
        run.Events.StatusChanged?.Invoke("running");
        var system = AgentI18n.Text("session.basePrompt", run.Options.Locale) + "\n" +
            (run.Options.ParametricMode ? AgentI18n.Text("session.parametricPrompt", run.Options.Locale) + "\n" : "") +
            (progressive ? AgentI18n.Text("session.progressiveSkillsPrompt", run.Options.Locale) + "\n" : "") +
            (run.Options.ArchitecturalMode ? AgentI18n.Text("session.architecturalPrompt", run.Options.Locale) + "\n" : "") +
            _projection.ProjectScene(run.Document, locale: run.Options.Locale);
        for (var call = 0; call < run.Options.MaxModelCalls; call++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var descriptors = SkillActivation?.Filter(availableDescriptors, progressive, run.Options.Locale) ?? availableDescriptors;
            var definitions = BuildDefinitions(descriptors, run.Options.Locale);
            var freshProject = await ReadProjectContextAsync(run, cancellationToken).ConfigureAwait(false);
            if (freshProject?.Json != run.ProjectContext?.Json) run.ProjectVerificationPassed = false;
            run.ProjectContext = freshProject;
            run.ProjectRefreshRequired = false;
            var request = new ChatCompletionRequest(_projection.CompactHistory(History, run.Options.Locale), system, definitions,
                run.Options.EnablePromptCaching, run.Options.MaxOutputTokens);
            var response = await ReadResponseAsync(provider, config, request, run, cancellationToken).ConfigureAwait(false);
            if (response.Tools.Count == 0)
            {
                if (run.ProjectGeometryChanged && run.HasProjectBrain)
                {
                    var latest = await ReadProjectContextAsync(run, cancellationToken).ConfigureAwait(false);
                    if (latest?.Json != run.ProjectContext?.Json)
                    {
                        run.ProjectVerificationPassed = false;
                        run.ProjectRefreshRequired = true;
                    }
                }
                var verified = CanComplete(run);
                if (verified)
                    foreach (var chunk in response.TextChunks) run.Events.TextDelta?.Invoke(response.Id, chunk);
                Add(new(ChatRole.Assistant, [new TextPart(response.Text)]), run, response.Id, verified);
                if (verified)
                {
                    ToolCompletionUnknown = false;
                    Workflow.RequestReview(run.Options.ArchitecturalMode);
                    return "completed";
                }
                var reminder = Workflow.HasUnresolvedFailures ? "session.repairRequired" : run.NeedsBasis ? "session.basisRequired" :
                    NeedsProjectVerification(run) || run.ProjectRefreshRequired ? "session.projectBrainVerifyRequired" : "session.readbackRequired";
                if (Workflow.HasUnresolvedFailures) run.Meter.RecordRepairReminder(); else run.Meter.RecordContinuationReminder();
                Add(new(ChatRole.User, [new TextPart(AgentI18n.Text(reminder, run.Options.Locale))]), run, visible: false);
                continue;
            }
            var content = new List<ChatContentPart>();
            if (response.Text.Length > 0) content.Add(new TextPart(response.Text));
            content.AddRange(response.Tools);
            // Text preceding a tool delta can claim work before approval. Keep it in the decision trail,
            // but publish only a completed text-only answer after workflow verification.
            Add(new(ChatRole.Assistant, content.AsReadOnly()), run, response.Id, visible: false);
            var completed = new HashSet<string>(StringComparer.Ordinal);
            run.InToolBatch = true;
            try
            {
                foreach (var tool in response.Tools)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var result = await ExecuteToolAsync(tool, descriptors, run, cancellationToken).ConfigureAwait(false);
                    completed.Add(tool.Id);
                    if (result.Declined)
                    {
                        CompleteUnexecuted(response.Tools, completed, run);
                        return "declined";
                    }
                }
            }
            catch
            {
                CompleteUnexecuted(response.Tools, completed, run);
                throw;
            }
            finally
            {
                run.InToolBatch = false;
                foreach (var image in run.PendingImages)
                    Add(new(ChatRole.User, [new ImageDataPart("image/png", image)]), run, visible: false);
                run.PendingImages.Clear();
            }
        }
        Add(new(ChatRole.System, [new TextPart(AgentI18n.Text("session.limitReached", run.Options.Locale))]), run);
        return "limitReached";
    }

    private static bool NeedsProjectVerification(RunState run) => run.ProjectGeometryChanged &&
        run.ProjectContext is { } context && (context.Conflicts || context.HasContracts && !run.ProjectVerificationPassed);

    private bool CanComplete(RunState run) => !run.NeedsBasis && !run.ProjectRefreshRequired &&
        !NeedsProjectVerification(run) && Workflow.CanComplete(run.Options.ArchitecturalMode);

    // System-only, bounded data projection. This is not a synthetic assistant tool call or
    // retained conversation memory; a new request always resolves the currently bound document.
    private async Task<ProjectRunContext?> ReadProjectContextAsync(RunState run, CancellationToken token)
    {
        if (!run.HasProjectBrain) return null;
        var result = await _tools.InvokeAsync("project_brain_query", JsonSerializer.SerializeToElement(new
        {
            query = run.ProjectQuery, maxEntries = 64, maxBytes = ProjectContextMaxBytes
        }), new(run.Document.DocumentSerial, token)).ConfigureAwait(false);
        if (!result.Success || Encoding.UTF8.GetByteCount(result.ContentText) > ProjectContextMaxBytes)
            throw AgentI18n.Error("session.projectBrainUnavailable", run.Options.Locale);
        using var parsed = JsonDocument.Parse(result.ContentText);
        var root = parsed.RootElement;
        if (!root.TryGetProperty("available", out var available) ||
            available.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw AgentI18n.Error("session.projectBrainUnavailable", run.Options.Locale);
        if (!available.GetBoolean()) return null;
        var projectId = root.GetProperty("projectId").GetGuid();
        var revision = root.GetProperty("revision").GetInt32();
        if (projectId == Guid.Empty || revision < 1) throw AgentI18n.Error("session.projectBrainUnavailable", run.Options.Locale);
        var conflicts = root.GetProperty("conflictKeys").GetArrayLength() > 0;
        var contracts = root.GetProperty("entries").EnumerateArray().Any(row =>
            row.GetProperty("kind").GetString() is "UserRequirement" or "ConfirmedDecision" &&
            row.TryGetProperty("constraint", out var constraint) && constraint.ValueKind == JsonValueKind.Object);
        return new(result.ContentText, projectId, revision, conflicts, contracts);
    }

    private static bool IsAcceptedProjectReport(ToolCallResult result, ProjectRunContext? context)
    {
        if (!result.Success || context is null) return false;
        try
        {
            using var parsed = JsonDocument.Parse(result.ContentText);
            var root = parsed.RootElement;
            return root.GetProperty("projectId").GetGuid() == context.ProjectId &&
                root.GetProperty("revision").GetInt32() == context.Revision &&
                root.GetProperty("canAccept").GetBoolean() && root.GetProperty("status").GetString() == "PASS" &&
                root.GetProperty("conflictKeys").GetArrayLength() == 0 &&
                root.GetProperty("contractChecks").GetArrayLength() > 0 &&
                root.GetProperty("contractChecks").EnumerateArray().All(check => check.GetProperty("status").GetString() == "PASS");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        { return false; }
    }

    private async Task<ModelResponse> ReadResponseAsync(IModelProvider provider, ProviderEndpointConfig config,
        ChatCompletionRequest request, RunState run, CancellationToken cancellationToken)
    {
        var id = NextId("message");
        var text = new StringBuilder();
        var textChunks = new List<string>();
        var calls = new SortedDictionary<int, ToolFragments>();
        string? reason = null;
        ChatUsage? usage = null;
        var received = false;
        var apiKey = await _secrets.GetSecretAsync(config.ProfileId, cancellationToken).ConfigureAwait(false);
        var rules = DesignConstraint.Snapshot(run.Options.Constraints, string.IsNullOrEmpty(apiKey) ? [] : [apiKey])
            .Where(row => row.Enabled).Select(row => new { row.Label, row.RuleText }).ToArray();
        if (rules.Length > 0)
            request = request with { SystemPrompt = request.SystemPrompt + "\n" + AgentI18n.Text("session.constraintsPrompt", run.Options.Locale) +
                "\n" + JsonSerializer.Serialize(rules, ConstraintJson) + "\n[/PINNED DESIGN CONSTRAINTS]" };
        if (run.ProjectContext is { } project)
        {
            // Reject a reflected active credential even if a manually edited manifest bypassed generic redaction.
            using var projectJson = JsonDocument.Parse(project.Json);
            if (ReflectsCredential(projectJson.RootElement, apiKey, string.IsNullOrEmpty(apiKey) ? null : JsonSerializer.Serialize(apiKey)[1..^1]))
                throw AgentI18n.Error("session.projectBrainUnavailable", run.Options.Locale);
            request = request with { SystemPrompt = request.SystemPrompt + "\n" +
                AgentI18n.Text("session.projectBrainPrompt", run.Options.Locale) + "\n" + project.Json + "\n[/PROJECT BRAIN DATA]" };
        }
        var messageBytes = JsonSerializer.SerializeToUtf8Bytes(new { request.SystemPrompt,
            Messages = request.Messages.Select(message => new { message.Role, Content = message.Content.Select(part => (object)part).ToArray() }) }).LongLength;
        var schemaBytes = JsonSerializer.SerializeToUtf8Bytes(request.Tools).LongLength;
        run.Meter.StartModelCall(messageBytes, schemaBytes);
        try
        {
            await foreach (var delta in provider.StreamCompletionAsync(config, apiKey, request, cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (delta)
                {
                    case TextDelta chunk:
                        if (reason is not null || chunk.Text.Length > MaximumResponseCharacters - text.Length)
                            throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
                        text.Append(chunk.Text);
                        if (chunk.Text.Length > 0)
                        {
                            run.Meter.RecordFirstText();
                            textChunks.Add(chunk.Text);
                        }
                        break;
                    case ToolCallDelta fragment:
                        if (reason is not null || fragment.Index < 0 || fragment.Index >= MaximumToolCalls)
                            throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
                        if (!calls.TryGetValue(fragment.Index, out var fragments)) calls.Add(fragment.Index, fragments = new());
                        fragments.Append(fragment, run.Options.Locale);
                        break;
                    case UsageDelta snapshot:
                        usage = new(snapshot.Usage.InputTokens ?? usage?.InputTokens, snapshot.Usage.OutputTokens ?? usage?.OutputTokens,
                            snapshot.Usage.CachedInputTokens ?? usage?.CachedInputTokens, snapshot.Usage.CacheWriteTokens ?? usage?.CacheWriteTokens);
                        break;
                    case CompletedReason completion:
                        if (reason is not null) throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
                        reason = completion.Reason;
                        break;
                    default: throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
                }
            }
            received = reason is not null;
            if (reason is null) throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
            if (reason is not ("stop" or "end_turn" or "stop_sequence" or "STOP" or "tool_calls" or "tool_use"))
                throw AgentI18n.Error("session.truncated", run.Options.Locale);
            if ((calls.Count == 0 && text.Length == 0) || (calls.Count == 0 && reason is "tool_calls" or "tool_use"))
                throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
            // Validate complete values before any response can enter history, workflow, approvals or callbacks.
            // Deltas may split credentials, and JSON strings may represent them with escaped characters.
            var responseText = text.ToString();
            var escapedKey = string.IsNullOrEmpty(apiKey) ? null : JsonSerializer.Serialize(apiKey)[1..^1];
            if (ReflectsCredential(responseText, apiKey, escapedKey))
                throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
            var used = History.SelectMany(message => message.Content).OfType<ToolUsePart>().Select(tool => tool.Id).ToHashSet(StringComparer.Ordinal);
            var withinResponse = new HashSet<string>(StringComparer.Ordinal);
            var tools = new List<ToolUsePart>();
            foreach (var fragments in calls.Values)
            {
                var tool = fragments.Complete(run.Options.Locale, apiKey, escapedKey);
                if (!withinResponse.Add(tool.Id)) throw AgentI18n.Error("session.invalidResponse", run.Options.Locale);
                while (!used.Add(tool.Id)) tool = tool with { Id = NextId("tool") };
                tools.Add(tool);
            }
            return new(id, responseText, tools.AsReadOnly(), textChunks.AsReadOnly());
        }
        finally
        {
            apiKey = null;
            run.Meter.CompleteModelCall(usage, responseReceived: received);
            run.Events.MetricsUpdated?.Invoke(run.Meter.Snapshot());
        }
    }

    private static bool ReflectsCredential(string? value, string? key, string? escapedKey) =>
        !string.IsNullOrEmpty(key) && value is not null &&
        (value.Contains(key, StringComparison.Ordinal) || value.Contains(escapedKey!, StringComparison.Ordinal));

    private static bool ReflectsCredential(JsonElement value, string? key, string? escapedKey) => value.ValueKind switch
    {
        JsonValueKind.String => ReflectsCredential(value.GetString(), key, escapedKey),
        JsonValueKind.Object => value.EnumerateObject().Any(property =>
            ReflectsCredential(property.Name, key, escapedKey) || ReflectsCredential(property.Value, key, escapedKey)),
        JsonValueKind.Array => value.EnumerateArray().Any(item => ReflectsCredential(item, key, escapedKey)),
        _ => false
    };

    private async Task<ToolOutcome> ExecuteToolAsync(ToolUsePart tool, IReadOnlyList<ToolDescriptor> descriptors,
        RunState run, CancellationToken cancellationToken)
    {
        using var json = JsonDocument.Parse(tool.ArgumentsJson);
        var arguments = json.RootElement;
        var descriptor = descriptors.FirstOrDefault(item => item.Name == tool.Name)?.ForArguments(arguments);
        if (SkillActivation is not null && !SkillActivation.CanInvoke(tool.Name, run.Options.ProgressiveSkillDiscovery))
            return CompleteTool(tool, new(false, AgentI18n.Text("session.skillUnavailable", run.Options.Locale)), null, run);
        var skillMetaTool = SkillActivation is not null && run.Options.ProgressiveSkillDiscovery && SkillActivationRegistry.IsMetaTool(tool.Name);
        var internalTool = tool.Name is "set_design_basis" or "update_project_plan" or "resolve_failure";
        var requiresApproval = !internalTool && descriptor is not null &&
            (descriptor.Destructive || ProjectWorkflow.IsModifyingTool(tool.Name, descriptor.ReadOnly));
        // Approved project metadata and IFC file writes do not edit document geometry.
        var metadataOnly = tool.Name is "project_brain_initialize" or "project_brain_add_documents" or "project_brain_record" ||
            tool.Name == "openbim_export_ifc" && descriptor?.ReadOnly == true;
        var modifying = requiresApproval && !metadataOnly;
        if (descriptor is null && !internalTool)
            return CompleteTool(tool, new(false, AgentI18n.Text("session.unknownTool", run.Options.Locale)), null, run);
        if (modifying && run.Options.ArchitecturalMode && (!Workflow.IsBasisApproved(Workflow.Basis) || Workflow.Steps.Count == 0))
        {
            run.NeedsBasis = true;
            return CompleteTool(tool, new(false, AgentI18n.Text("session.basisRequired", run.Options.Locale)), null, run);
        }
        if (modifying && run.ProjectContext?.Conflicts == true)
            return CompleteTool(tool, new(false, AgentI18n.Text("session.projectBrainConflict", run.Options.Locale)), null, run);
        var approvedBasis = Workflow.Basis;
        var approvedPlan = Workflow.Steps.ToArray();
        if (requiresApproval && !await ApproveAsync(descriptor!.Destructive ? ApprovalKind.DestructiveChange : ApprovalKind.ToolWrite,
                descriptor.Destructive ? "session.destructiveTitle" : "session.writeTitle",
                descriptor.Description + "\n" + tool.Name + "\n" + tool.ArgumentsJson, run, cancellationToken,
                requiresExplicitApproval: descriptor.ReadOnly && descriptor.Destructive).ConfigureAwait(false))
            return CompleteTool(tool, new(false, AgentI18n.Text("session.approvalDeclined", run.Options.Locale)), null, run, declined: true);
        if (modifying && (Workflow.CurrentUnits != run.Document.Units ||
            (run.Options.ArchitecturalMode && (Workflow.Basis != approvedBasis || !Workflow.IsBasisApproved(approvedBasis) ||
                Workflow.BasisUnits != run.Document.Units || !Workflow.Steps.SequenceEqual(approvedPlan)))))
        {
            run.NeedsBasis = true;
            return CompleteTool(tool, new(false, AgentI18n.Text("session.basisChanged", run.Options.Locale)), null, run);
        }
        if (modifying && run.HasProjectBrain)
        {
            // Recheck after the approval wait. Do not execute a plan from a stale project revision.
            var current = await ReadProjectContextAsync(run, cancellationToken).ConfigureAwait(false);
            if (current?.Json != run.ProjectContext?.Json)
            {
                run.ProjectRefreshRequired = true;
                run.ProjectVerificationPassed = false;
                return CompleteTool(tool, new(false, AgentI18n.Text("session.projectBrainChanged", run.Options.Locale)), null, run);
            }
        }
        run.Events.ToolStarted?.Invoke(tool.Id, tool.Name);
        run.Meter.RecordToolDispatch();
        if (tool.Name == "ask_user") run.Meter.RecordUserQuestion();
        string? operationId = null;
        ToolCallResult result;
        var invoked = false;
        var declined = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (skillMetaTool)
                result = SkillActivation!.Invoke(tool.Name, arguments, run.Options.Locale);
            else if (internalTool)
            {
                var outcome = await ExecuteWorkflowToolAsync(tool, arguments, run, cancellationToken).ConfigureAwait(false);
                result = outcome.Result;
                declined = outcome.Declined;
            }
            else
            {
                if (modifying)
                {
                    Workflow.InvalidateReadback();
                    run.ProjectGeometryChanged = true;
                    run.ProjectVerificationPassed = false;
                }
                invoked = true;
                result = await _tools.InvokeAsync(tool.Name, arguments, new(run.Document.DocumentSerial, cancellationToken)).ConfigureAwait(false);
                operationId = Workflow.RecordOperation(tool.Name, !modifying, result.Success);
                if (tool.Name == "project_brain_verify")
                    run.ProjectVerificationPassed = IsAcceptedProjectReport(result, run.ProjectContext);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (invoked)
            {
                operationId = Workflow.RecordOperation(tool.Name, !modifying, false);
                if (modifying) ToolCompletionUnknown = true;
            }
            CompleteTool(tool, new(false, AgentI18n.Text("session.toolCancelled", run.Options.Locale)), operationId, run);
            throw;
        }
        catch (Exception error)
        {
            if (invoked)
            {
                operationId = Workflow.RecordOperation(tool.Name, !modifying, false);
                if (modifying) ToolCompletionUnknown = true;
            }
            var key = error.Data["i18nKey"] as string;
            result = new(false, AgentI18n.Text(key ?? "session.toolFailed", run.Options.Locale));
        }
        return CompleteTool(tool, result, operationId, run, declined);
    }

    private async Task<ToolOutcome> ExecuteWorkflowToolAsync(ToolUsePart tool, JsonElement arguments,
        RunState run, CancellationToken cancellationToken)
    {
        switch (tool.Name)
        {
            case "set_design_basis":
                var note = RequiredString(arguments, "note", run.Options.Locale);
                Workflow.SetDesignBasis(note, run.Document.Units);
                if (!await ApproveAsync(ApprovalKind.DesignBasis, "session.basisTitle", note, run, cancellationToken).ConfigureAwait(false))
                    return new(new(false, AgentI18n.Text("session.approvalDeclined", run.Options.Locale)), true);
                if (Workflow.Basis != note || Workflow.BasisUnits != run.Document.Units || Workflow.CurrentUnits != run.Document.Units)
                {
                    run.NeedsBasis = true;
                    return new(new(false, AgentI18n.Text("session.basisChanged", run.Options.Locale)));
                }
                Workflow.RecordBasisApproval(note);
                break;
            case "update_project_plan":
                if (!arguments.TryGetProperty("steps", out var steps) || steps.ValueKind != JsonValueKind.Array)
                    throw AgentI18n.Error("session.invalidArguments", run.Options.Locale);
                Workflow.UpdatePlan(steps.EnumerateArray().Select(step => new WorkflowStep(
                    RequiredString(step, "id", run.Options.Locale), RequiredString(step, "title", run.Options.Locale))));
                break;
            case "resolve_failure":
                Workflow.ResolveFailure(RequiredString(arguments, "failureId", run.Options.Locale),
                    RequiredString(arguments, "correctiveOpId", run.Options.Locale),
                    RequiredString(arguments, "readbackOpId", run.Options.Locale), RequiredString(arguments, "verification", run.Options.Locale));
                break;
        }
        run.NeedsBasis = run.Options.ArchitecturalMode && (!Workflow.IsBasisApproved(Workflow.Basis) || Workflow.Steps.Count == 0);
        return new(new(true, AgentI18n.Text("session.toolSucceeded", run.Options.Locale)));
    }

    private async Task<bool> ApproveAsync(ApprovalKind kind, string titleKey, string description, RunState run, CancellationToken cancellationToken,
        bool requiresExplicitApproval = false)
    {
        var request = new ApprovalRequest(NextId("approval"), kind, AgentI18n.Text(titleKey, run.Options.Locale), description)
        { RequiresExplicitApproval = requiresExplicitApproval };
        var approved = await _safety.RequestApprovalAsync(request, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        run.Meter.RecordApproval(approved);
        var record = AgentI18n.Text("session.approvalRecord", run.Options.Locale, request.ApprovalId, kind, approved, description);
        if (run.InToolBatch) run.PendingApprovalRecords.Add(record);
        else Add(new(ChatRole.System, [new TextPart(record)]), run, visible: false);
        return approved;
    }

    private ToolOutcome CompleteTool(ToolUsePart tool, ToolCallResult result, string? operationId, RunState run, bool declined = false)
    {
        if (!result.Success) run.Meter.RecordToolError();
        var content = JsonSerializer.Serialize(new { operationId, success = result.Success, content = result.ContentText,
            approvalRecords = run.PendingApprovalRecords.ToArray(),
            createdIds = result.CreatedIds ?? [], modifiedIds = result.ModifiedIds ?? [], deletedIds = result.DeletedIds ?? [] });
        run.PendingApprovalRecords.Clear();
        Add(new(ChatRole.Tool, [new ToolResultPart(tool.Id, content, !result.Success)]), run);
        if (result.ViewportImageBase64 is not null)
            run.PendingImages.Add(result.ViewportImageBase64);
        run.CompletedToolIds.Add(tool.Id);
        run.Events.ToolCompleted?.Invoke(tool.Id, tool.Name, result);
        run.Events.MetricsUpdated?.Invoke(run.Meter.Snapshot());
        return new(result, declined);
    }

    private void CompleteUnexecuted(IReadOnlyList<ToolUsePart> tools, HashSet<string> completed, RunState run)
    {
        foreach (var tool in tools)
            if (!completed.Contains(tool.Id) && !run.CompletedToolIds.Contains(tool.Id))
                CompleteTool(tool, new(false, AgentI18n.Text("session.notExecuted", run.Options.Locale)), null, run);
    }

    private void Add(ChatMessage message, RunState run, string? id = null, bool visible = true)
    {
        message = message with { Content = Array.AsReadOnly(message.Content.ToArray()) };
        lock (_historyLock) _history.Add(message);
        if (visible) run.Events.MessageCommitted?.Invoke(id ?? NextId("message"), message);
    }

    private string NextId(string prefix) => prefix + "-" + Interlocked.Increment(ref _sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string RequiredString(JsonElement value, string property, string locale)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(property, out var field) || field.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(field.GetString())) throw AgentI18n.Error("session.invalidArguments", locale);
        return field.GetString()!;
    }

    private static IReadOnlyList<ToolDefinition> BuildDefinitions(IReadOnlyList<ToolDescriptor> descriptors, string locale)
    {
        var definitions = new List<ToolDefinition>
        {
            new("set_design_basis", AgentI18n.Text("session.setBasisTool", locale), Schema("""{"type":"object","properties":{"note":{"type":"string"}},"required":["note"],"additionalProperties":false}""")),
            new("update_project_plan", AgentI18n.Text("session.updatePlanTool", locale), Schema("""{"type":"object","properties":{"steps":{"type":"array","minItems":1,"items":{"type":"object","properties":{"id":{"type":"string"},"title":{"type":"string"}},"required":["id","title"],"additionalProperties":false}}},"required":["steps"],"additionalProperties":false}""")),
            new("resolve_failure", AgentI18n.Text("session.resolveFailureTool", locale), Schema("""{"type":"object","properties":{"failureId":{"type":"string"},"correctiveOpId":{"type":"string"},"readbackOpId":{"type":"string"},"verification":{"type":"string"}},"required":["failureId","correctiveOpId","readbackOpId","verification"],"additionalProperties":false}""")),
        };
        if (descriptors is null || descriptors.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name) ||
                string.IsNullOrWhiteSpace(item.Description) || item.Parameters.ValueKind != JsonValueKind.Object))
            throw AgentI18n.Error("session.invalidTools", locale);
        definitions.AddRange(descriptors.Select(item => new ToolDefinition(item.Name, item.Description, item.Parameters.Clone())));
        if (definitions.Select(item => item.Name).Distinct(StringComparer.Ordinal).Count() != definitions.Count)
            throw AgentI18n.Error("session.invalidTools", locale);
        return definitions.AsReadOnly();
    }

    private static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed record ModelResponse(string Id, string Text, IReadOnlyList<ToolUsePart> Tools, IReadOnlyList<string> TextChunks);
    private sealed record ToolOutcome(ToolCallResult Result, bool Declined = false);
    private sealed record ProjectRunContext(string Json, Guid ProjectId, int Revision, bool Conflicts, bool HasContracts);
    private sealed class RunState(ModelingRunOptions options, ModelingSessionEvents events, DocumentSnapshot document)
    {
        public ModelingRunOptions Options { get; } = options;
        public ModelingSessionEvents Events { get; } = events;
        public DocumentSnapshot Document { get; } = document;
        public ModelingRunMeter Meter { get; } = new();
        public HashSet<string> CompletedToolIds { get; } = new(StringComparer.Ordinal);
        public List<string> PendingApprovalRecords { get; } = [];
        public List<string> PendingImages { get; } = [];
        public bool InToolBatch { get; set; }
        public bool NeedsBasis { get; set; }
        public bool HasProjectBrain { get; set; }
        public string ProjectQuery { get; set; } = "";
        public ProjectRunContext? ProjectContext { get; set; }
        public bool ProjectRefreshRequired { get; set; }
        public bool ProjectGeometryChanged { get; set; }
        public bool ProjectVerificationPassed { get; set; }
    }

    private sealed class ToolFragments
    {
        private string? _id;
        private string? _name;
        private string? _signature;
        private readonly StringBuilder _arguments = new();
        public void Append(ToolCallDelta delta, string locale)
        {
            if (delta.ArgumentsJsonDelta.Length > MaximumResponseCharacters - _arguments.Length)
                throw AgentI18n.Error("session.invalidResponse", locale);
            AppendIdentity(ref _id, delta.Id);
            AppendIdentity(ref _name, delta.Name);
            if (delta.ThoughtSignature is not null)
            {
                if (_signature is not null && _signature != delta.ThoughtSignature) throw AgentI18n.Error("session.invalidResponse", locale);
                _signature = delta.ThoughtSignature;
            }
            _arguments.Append(delta.ArgumentsJsonDelta);
        }
        private static void AppendIdentity(ref string? current, string? fragment)
        {
            if (string.IsNullOrEmpty(fragment)) return;
            if (current is null) current = fragment;
            else if (current != fragment) current += fragment;
        }
        public ToolUsePart Complete(string locale, string? key, string? escapedKey)
        {
            if (string.IsNullOrWhiteSpace(_id) || string.IsNullOrWhiteSpace(_name)) throw AgentI18n.Error("session.invalidResponse", locale);
            var arguments = _arguments.ToString();
            if (ReflectsCredential(_id, key, escapedKey) || ReflectsCredential(_name, key, escapedKey) ||
                ReflectsCredential(arguments, key, escapedKey) || ReflectsCredential(_signature, key, escapedKey))
                throw AgentI18n.Error("session.invalidResponse", locale);
            try
            {
                using var json = JsonDocument.Parse(arguments);
                if (json.RootElement.ValueKind != JsonValueKind.Object) throw AgentI18n.Error("session.invalidArguments", locale);
                if (!string.IsNullOrEmpty(key) && ReflectsCredential(json.RootElement, key, escapedKey))
                    throw AgentI18n.Error("session.invalidResponse", locale);
            }
            catch (JsonException) { throw AgentI18n.Error("session.invalidArguments", locale); }
            return new(_id, _name, arguments, _signature);
        }
    }
}
