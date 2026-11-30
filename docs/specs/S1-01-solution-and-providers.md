# Spec S1-01: Solution Scaffold, Core Contracts & Multi-Provider LLM Engine

**Status**: Ready for ChatGPT Cloud (Wave 1)  
**Dependencies**: None (first `.NET` PR in repo)  
**Target PR Scope**: `MikiRhino.sln`, `MikiRhino.Core`, `MikiRhino.Providers`, and their xUnit test projects.

---

## 1. Objective

Establish the clean `.NET 8` solution foundation for MikiRhino, including:
1. Secure configuration & `ISecretStore` (DPAPI on Windows, in-memory for tests, explicit opt-in fallback for dev).
2. Unified `IModelProvider` abstraction & `ModelProviderRouter` supporting **OpenAI-compatible**, **Anthropic Messages** (with Prompt Caching), **Google Gemini**, and **Magpie Local Gateway Preset**.
3. Hardened HTTP transport (HTTPS enforcement for remote endpoints, loopback HTTP exception, redirects disabled, proxy disabled by default) with full streaming SSE + usage capture.

---

## 2. Out of Scope (Do NOT Implement Here)

- Do NOT create `MikiRhino.Agent`, `MikiRhino.Skills`, `MikiRhino.Host.Abstractions`, or `MikiRhino.Plugin` (covered in `S1-02`, `S1-03`, `S1-05`).
- Do NOT touch `ui/` (covered in `S1-04`).
- Do NOT add any `RhinoCommon` or `Eto` package references.

---

## 3. Exact File Layout

```text
MikiRhino.sln
src/
  MikiRhino.Core/
    MikiRhino.Core.csproj                   # net8.0
    Configuration/
      ProviderKind.cs                       # enum: OpenAiCompatible, Anthropic, Gemini, MagpieGateway
      ProviderEndpointConfig.cs             # validated endpoint, model, headers, path normalization
      WorkspaceSettings.cs                  # non-secret persisted settings (selected provider, model, locale, yolo)
      SettingsStore.cs                      # atomic temp-file replace JSON persistence
    Security/
      ISecretStore.cs                       # GetSecretAsync, SetSecretAsync, DeleteSecretAsync
      WindowsDpapiSecretStore.cs            # OperatingSystem.IsWindows() ProtectedData / CryptProtectData
      InMemorySecretStore.cs                # thread-safe test double
      EndpointValidator.cs                  # HTTPS remote + loopback HTTP checks + base URL normalization
    Localization/
      I18nCatalog.cs                        # lightweight key resolver for core messages (en default, zh-CN)
  MikiRhino.Providers/
    MikiRhino.Providers.csproj              # net8.0 -> references MikiRhino.Core
    Contracts/
      ChatRole.cs
      ChatContentPart.cs                    # TextPart, ImageDataPart, ToolUsePart, ToolResultPart
      ChatMessage.cs
      ToolDefinition.cs
      ChatUsage.cs                          # nullable InputTokens, OutputTokens, CachedInputTokens, CacheWriteTokens
      ChatCompletionRequest.cs
      ChatStreamDelta.cs                    # TextDelta, ToolCallDelta, UsageDelta, CompletedReason
      ModelDescriptor.cs                    # Id, DisplayName, SupportsTools, ProviderKind
      IModelProvider.cs
    Http/
      HardenedHttpClientFactory.cs          # AllowAutoRedirect=false, UseProxy=false
      SseStreamReader.cs                    # shared UTF-8 SSE line parser
    Providers/
      OpenAiCompatibleProvider.cs           # /models + /chat/completions streaming & non-streaming
      AnthropicMessagesProvider.cs          # /v1/messages + cache_control ephemeral + SSE + usage
      GeminiProvider.cs                     # v1beta streamGenerateContent + functionDeclarations + usageMetadata
      MagpieGatewayPreset.cs                # OpenAI-compatible wrapper preserving magpie_label / group metadata
    ModelProviderRouter.cs                  # resolves ProviderKind -> IModelProvider + mid-session switch detector
tests/
  MikiRhino.Core.Tests/
    MikiRhino.Core.Tests.csproj             # xunit + Microsoft.NET.Test.Sdk
    EndpointValidatorTests.cs
    SettingsStoreTests.cs
    SecretStoreTests.cs
  MikiRhino.Providers.Tests/
    MikiRhino.Providers.Tests.csproj        # xunit + Microsoft.NET.Test.Sdk
    FakeHttpMessageHandler.cs
    OpenAiCompatibleProviderTests.cs
    AnthropicMessagesProviderTests.cs
    GeminiProviderTests.cs
    ModelProviderRouterTests.cs
```

---

## 4. Key Public Interfaces & Contracts

### `src/MikiRhino.Core/Security/ISecretStore.cs`
```csharp
namespace MikiRhino.Core.Security;

public interface ISecretStore
{
    Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default);
    Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default);
    Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default);
}
```

### `src/MikiRhino.Core/Security/EndpointValidator.cs`
- `ValidateAndNormalize(ProviderKind kind, string rawBaseUrl, bool allowMissingKeyForLoopback)`:
  - Reject empty/malformed URLs with a clear typed exception (`InvalidOperationException` / `ArgumentException`).
  - Remote hosts MUST use `https://`. `http://` is permitted ONLY for loopback (`localhost`, `127.0.0.1`, `::1`).
  - For `OpenAiCompatible` / `MagpieGateway`: if the URI has root path (`/` or empty), normalize by appending `/v1`; if it already has a custom path (e.g., `/v1` or `/gateway/openai`), preserve it without duplicating `/v1`.
  - Provide `RedactForDiagnostics(ProviderEndpointConfig)` that never includes secrets or raw query tokens.

### `src/MikiRhino.Providers/Contracts/IModelProvider.cs`
```csharp
namespace MikiRhino.Providers.Contracts;

public interface IModelProvider
{
    ProviderKind Kind { get; }
    Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(
        ProviderEndpointConfig config,
        string? apiKey,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(
        ProviderEndpointConfig config,
        string? apiKey,
        ChatCompletionRequest request,
        CancellationToken cancellationToken = default);
}
```

---

## 5. Behavioral & Security Requirements

1. **No Secrets in `WorkspaceSettings`**: `WorkspaceSettings` JSON serialization MUST NOT contain API keys. Keys are saved solely through `ISecretStore` keyed by profile ID.
2. **Atomic Persistence**: `SettingsStore.SaveAsync` MUST write to a temporary file in the target directory and perform atomic replace (`File.Move(..., overwrite: true)` / `File.Replace`).
3. **Anthropic Prompt Caching**: When `ChatCompletionRequest.EnablePromptCaching` is `true`, `AnthropicMessagesProvider` attaches `cache_control: { "type": "ephemeral" }` to the system prompt block and tool definitions, and parses `cache_read_input_tokens` + `cache_creation_input_tokens` into `ChatUsage`.
4. **Mid-Session Endpoint Switch Detection**: `ModelProviderRouter` exposes `RequiresEndpointSwitchConfirmation(string? previousFingerprint, ProviderEndpointConfig nextConfig)` returning `true` when continuing a non-empty conversation against a different normalized endpoint/provider.
5. **Cancellation & Truncation**: Surface `finish_reason` (`length`, `content_filter`, `max_tokens`) cleanly in `CompletedReason` instead of silently truncating.

---

## 6. Required Automated Tests

1. `EndpointValidatorTests`:
   - Rejects `http://api.openai.com/v1`; allows `https://api.openai.com/v1`.
   - Allows `http://localhost:8080`, `http://127.0.0.1:11434`, `http://[::1]:5000`.
   - Appends `/v1` on bare host, preserves explicit `/custom/prefix` and `/v1`.
2. `SettingsStoreTests`:
   - Round-trips `WorkspaceSettings` cleanly via temp directory; confirms no secret properties exist in serialized JSON.
3. `SecretStoreTests`:
   - `InMemorySecretStore` set/get/delete.
   - `WindowsDpapiSecretStore`: round-trip test guarded by `[Fact]` checking `OperatingSystem.IsWindows()` (skips cleanly or runs platform-specific assertion without failing Linux CI).
4. `OpenAiCompatibleProviderTests`:
   - Parses `/models` including `magpie_label` and `tool_call: false` filtering.
   - Streams multi-chunk SSE text + split JSON tool-call arguments + final `usage` chunk.
   - Verifies `AllowAutoRedirect == false` and `UseProxy == false` on `HardenedHttpClientFactory`.
5. `AnthropicMessagesProviderTests`:
   - Verifies `x-api-key` + `anthropic-version` headers, `cache_control` payload when enabled, SSE `content_block_delta` (`text_delta` & `input_json_delta`), and `cache_read_input_tokens` parsing.
6. `GeminiProviderTests`:
   - Verifies `functionDeclarations` serialization, streaming `candidates[0].content.parts`, `functionCall` extraction, and `usageMetadata` parsing.
7. `ModelProviderRouterTests`:
   - Routes each `ProviderKind` accurately and flags endpoint changes requiring user confirmation.

---

## 7. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
All projects compile with zero warnings and 100% of unit tests pass on Linux CI.
