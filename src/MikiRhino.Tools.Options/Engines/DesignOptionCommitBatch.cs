using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Options.Localization;

namespace MikiRhino.Tools.Options.Engines;

/// <summary>Owns exactly one synchronous commit scope; a failed/cancelled batch disposes without Complete.</summary>
public static class DesignOptionCommitBatch
{
    public static ToolCallResult Execute(ITransactionScope transaction, Func<ToolCallResult> mutate,
        CancellationToken token = default, string locale = "en")
    {
        ToolCallResult? result = null; var committed = false;
        try
        {
            token.ThrowIfCancellationRequested(); result = mutate();
            if (result.Success) { token.ThrowIfCancellationRequested(); transaction.Complete(); committed = true; }
        }
        finally
        {
            try { transaction.Dispose(); }
            catch (Exception) when (committed) { result = FinalizationWarning(result!, locale); }
        }
        return result!;
    }

    public static ToolCallResult FinalizationWarning(ToolCallResult receipt, string locale = "en") => receipt with
    {
        ContentText = JsonSerializer.Serialize(new { committed = true, nativeResult = receipt.ContentText,
            finalizationDiagnostic = new { i18nKey = "options.finalization", message = OptionsI18n.Text("options.finalization", locale) } })
    };
}
