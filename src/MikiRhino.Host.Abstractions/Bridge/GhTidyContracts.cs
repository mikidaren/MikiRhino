using System.Text;
using System.Text.Json;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record GhTidyCanvasRequest(string GhDocumentId, bool ApplyLayout, bool RenameGenericSliders) : UiToHostRequest;
public sealed record GhTidyRejectedEvent(string GhDocumentId, string? Message = null) : HostToUiEvent;
public sealed record GhCanvasExplainedEvent(string GhDocumentId, bool Applied, string MarkdownSummary, int MovedCount,
    int RenamedCount, int GroupCount) : HostToUiEvent;

public static partial class UiBridgeCodec
{
    private static bool GhTidyPayload(string type, JsonElement p) => type switch
    {
        "ghTidyCanvas" => Object(p, Required("ghDocumentId", GhRuntimeId), Required("applyLayout", Boolean), Required("renameGenericSliders", Boolean)),
        "ghTidyRejected" => Object(p, Required("ghDocumentId", GhRuntimeId), Optional("message", x => NonEmptyText(x) && BoundedText(x, 256))),
        "ghCanvasExplained" => Object(p, Required("ghDocumentId", GhRuntimeId), Required("applied", Boolean),
            Required("markdownSummary", x => NonEmptyText(x) && Encoding.UTF8.GetByteCount(x.GetString()!) <= 16384),
            Required("movedCount", x => IntegerBetween(x, 0, 10000)), Required("renamedCount", x => IntegerBetween(x, 0, 10000)),
            Required("groupCount", x => IntegerBetween(x, 0, 5))) && p.GetProperty("renamedCount").GetInt32() <= p.GetProperty("movedCount").GetInt32(),
        _ => false
    };
}
