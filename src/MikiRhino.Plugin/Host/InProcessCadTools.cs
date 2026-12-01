using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Sync;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>Dispatches canonical core tools directly to RhinoCommon on the UI thread.</summary>
public sealed class InProcessCadTools(RhinoCadHost host, RhinoPreviewConduit preview, string locale = "en") : IToolRegistry
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IReadOnlyList<ToolDescriptor> _tools = InProcessToolDefinitions.ForLocale(locale).Concat(SyncToolDefinitions.ForLocale(locale)).ToArray();
    private readonly SyncToolsAdapter _sync = new(host, preview, locale);
    public IReadOnlyList<ToolDescriptor> ListTools() => _tools;

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        var ownedArguments = arguments.Clone();
        return ExecuteOnUiThread(() =>
        {
            var descriptor = _tools.SingleOrDefault(tool => tool.Name == name)
                ?? throw HostMessages.Error("host.invalidArguments", locale);
            ValidateArguments(descriptor, ownedArguments);
            return Dispatch(name, ownedArguments, context.CancellationToken);
        }, context);
    }

    public Task<ToolCallResult> InvokePythonSkillAsync(PythonSkillDispatch skill, JsonElement arguments, ToolExecutionContext context)
    {
        var ownedArguments = arguments.Clone();
        return ExecuteOnUiThread(() => new RhinoPythonRunner(host, locale, preview)
            .ExecuteSkill(skill, ownedArguments, context.CancellationToken), context);
    }

    private Task<ToolCallResult> ExecuteOnUiThread(Func<ToolCallResult> invoke, ToolExecutionContext context)
    {
        var completion = new TaskCompletionSource<ToolCallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Execute()
        {
            try
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                if (context.DocumentSerial != host.DocumentSerial) throw HostMessages.Error("host.documentChanged", locale);
                host.BoundDocument();
                var result = invoke();
                context.CancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(result);
            }
            catch (OperationCanceledException) { completion.TrySetCanceled(context.CancellationToken); }
            catch (Exception exception)
            {
                var key = exception.Data["i18nKey"] as string ?? "host.toolFailed";
                completion.TrySetResult(new(false, JsonSerializer.Serialize(new { error = HostMessages.Text(key, locale), i18nKey = key }, JsonOptions)));
            }
        }
        if (RhinoApp.InvokeRequired) RhinoApp.InvokeOnUiThread((Action)Execute);
        else Execute();
        return completion.Task;
    }

    private ToolCallResult Dispatch(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        object payload;
        switch (name)
        {
            case "get_scene_summary": payload = host.GetSnapshot(); break;
            case "list_layers": payload = host.ListLayers(); break;
            case "list_objects": payload = host.ListObjects(); break;
            case "get_selected_objects": payload = host.ListObjects(true); break;
            case "inspect_geometry": payload = host.InspectGeometry(Guid.Parse(arguments.GetProperty("objectId").GetString()!)); break;
            case "select_objects":
                var selected = ObjectIds(arguments);
                host.SelectObjects(selected);
                payload = new { selectedObjectIds = selected };
                break;
            case "highlight_objects":
                var highlighted = ObjectIds(arguments);
                preview.HighlightObjects(highlighted);
                payload = new { highlightedObjectIds = highlighted };
                break;
            case "capture_viewport":
                return new(true, JsonSerializer.Serialize(new { mediaType = "image/png" }, JsonOptions),
                    host.CaptureViewportBase64(arguments.TryGetProperty("width", out var w) ? w.GetInt32() : 1280,
                        arguments.TryGetProperty("height", out var h) ? h.GetInt32() : 720));
            case "run_python_script": return new RhinoPythonRunner(host, locale, preview).Execute(arguments.GetProperty("code").GetString()!, cancellationToken);
            case "sync_audit_scene":
            case "sync_plan_cleanup":
            case "sync_apply_cleanup":
            case "sync_compute_gfa":
            case "sync_compute_wwr": return _sync.Invoke(name, arguments, cancellationToken);
            default: throw HostMessages.Error("host.invalidArguments", locale);
        }
        return new(true, JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static Guid[] ObjectIds(JsonElement arguments) => arguments.GetProperty("objectIds").EnumerateArray()
        .Select(value => Guid.Parse(value.GetString()!)).ToArray();

    private void ValidateArguments(ToolDescriptor descriptor, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object) throw HostMessages.Error("host.invalidArguments", locale);
        var schema = descriptor.Parameters;
        var properties = schema.GetProperty("properties");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in arguments.EnumerateObject())
        {
            if (!seen.Add(property.Name) || !properties.TryGetProperty(property.Name, out var rule))
                throw HostMessages.Error("host.invalidArguments", locale);
            bool valid = rule.GetProperty("type").GetString() switch
            {
                "string" => property.Value.ValueKind == JsonValueKind.String && ValidString(property.Value.GetString()!, rule),
                "integer" => property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var number) && number >= rule.GetProperty("minimum").GetInt32() && number <= rule.GetProperty("maximum").GetInt32(),
                "number" => property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetDouble(out var number) && double.IsFinite(number) && number >= rule.GetProperty("minimum").GetDouble() && number <= rule.GetProperty("maximum").GetDouble(),
                "boolean" => property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "array" => ValidIds(property.Value),
                _ => false
            };
            if (!valid) throw HostMessages.Error("host.invalidArguments", locale);
        }
        if (schema.GetProperty("required").EnumerateArray().Any(required => !seen.Contains(required.GetString()!)))
            throw HostMessages.Error("host.invalidArguments", locale);
    }

    private static bool ValidString(string value, JsonElement rule)
    {
        if (rule.TryGetProperty("format", out _)) return Guid.TryParse(value, out var id) && id != Guid.Empty;
        return !string.IsNullOrWhiteSpace(value) && value.Length <= rule.GetProperty("maxLength").GetInt32() &&
            (!rule.TryGetProperty("minLength", out var minimum) || value.Length >= minimum.GetInt32()) &&
            (!rule.TryGetProperty("enum", out var choices) || choices.EnumerateArray().Any(choice => choice.GetString() == value));
    }

    private static bool ValidIds(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > 1000) return false;
        var ids = new HashSet<Guid>();
        return value.EnumerateArray().All(item => item.ValueKind == JsonValueKind.String &&
            Guid.TryParse(item.GetString(), out var id) && id != Guid.Empty && ids.Add(id));
    }
}
