# Spec S4-02: Built-in Loopback Standard MCP Server (Streamable HTTP + SafetyGate)

**Status**: Ready for ChatGPT Cloud (Sprint 4 — Wave 1, parallel with `S4-01`, `S4-03`, `S4-04`)  
**Dependencies**: Milestone 3 merged on `main`  
**Target PR Scope**: `src/MikiRhino.McpServer` (pure `net8.0`, zero RhinoCommon), `tests/MikiRhino.McpServer.Tests`, `src/MikiRhino.Plugin/Commands/MikiRhinoMcpCommands.cs`, `MikiRhinoPanel.cs` status/snippet integration (optional minimal hook), `MikiRhino.sln`.

---

## 1. Objective

Turn MikiRhino into a zero-setup **standard MCP Hub for Rhino 8 & 9** so external AI clients (Claude Desktop, Cursor, Antigravity, ChatGPT) can connect directly to all in-process MikiRhino CAD/OpenBIM/Sync/Drawing/GH/Render tools over Streamable HTTP MCP without any Python bridge or `RhinoAI`:
1. Pure BCL `net8.0` loopback HTTP MCP server (`127.0.0.1` only, `TcpListener` / `HttpListener`, zero ASP.NET bloat or GPL deps).
2. Strict security: off by default, cryptographically random per-session Bearer token verified with `CryptographicOperations.FixedTimeEquals`, and **mandatory `ISafetyGate` enforcement** on every modifying `tools/call`.

---

## 2. Out of Scope

- Do NOT listen on `0.0.0.0`, LAN interfaces, or non-loopback hosts.
- Do NOT auto-start the MCP server on Rhino launch (user explicitly toggles or runs `MikiRhinoMcpStart`).
- Do NOT bypass `SafetyGate` or `DocumentSerial` checks for external MCP callers unless the user explicitly enables external-MCP auto-approve.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.McpServer/
    MikiRhino.McpServer.csproj              # net8.0 -> Core, Host.Abstractions, Agent (ZERO RhinoCommon)
    McpServerOptions.cs                     # Port (0 = ephemeral), BindAddress ("127.0.0.1" enforced), RequireApprovalForWrites (true default)
    McpClientSnippetBuilder.cs              # Emits masked or copyable mcp.json config for Claude Desktop / Cursor / Antigravity
    McpServerHost.cs                        # Loopback HTTP JSON-RPC 2.0 server (initialize, ping, tools/list, tools/call; MCP-Protocol-Version: 2025-03-26; Mcp-Session-Id; Bearer auth)
    Localization/
      McpI18n.cs                            # en default + zh-CN
src/MikiRhino.Plugin/
  Commands/
    MikiRhinoMcpCommands.cs                 # MikiRhinoMcpStart, MikiRhinoMcpStop (prints loopback URL + masked snippet, copies full token on explicit command option)
tests/
  MikiRhino.McpServer.Tests/
    MikiRhino.McpServer.Tests.csproj        # xunit
    McpServerSecurityTests.cs               # rejects 0.0.0.0/remote bind, rejects missing/wrong Bearer token (401), checks constant-time comparison
    McpProtocolRoundTripTests.cs            # real loopback HTTP initialize -> tools/list -> tools/call (read & write w/ SafetyGate allow/deny)
    McpClientSnippetBuilderTests.cs         # verifies masked vs explicit unmasked snippet formatting
```

---

## 4. Protocol & Security Requirements

1. **Loopback Only**: `McpServerOptions` validates `IPAddress.IsLoopback` and throws if any non-loopback address is configured.
2. **Bearer Authentication**: Every `/mcp` HTTP request MUST include `Authorization: Bearer <token>`. Missing/invalid tokens return `HTTP 401` with zero internal details. Never log the raw token.
3. **JSON-RPC 2.0 Methods**:
   - `initialize`: returns `protocolVersion: "2025-03-26"`, serverInfo `{ name: "miki-rhino", version: "0.2.0" }`, `capabilities: { tools: {} }`, and `Mcp-Session-Id` header.
   - `ping`: returns `{}`.
   - `tools/list`: projects `IToolRegistry.ListTools()` with `name`, `description`, `inputSchema`, `annotations.readOnlyHint`.
   - `tools/call`: validates tool existence, checks `ISafetyGate` when `!readOnly` and `RequireApprovalForWrites` is enabled, invokes `IToolRegistry.InvokeAsync`, and returns standard MCP `{ content: [{ type: "text", text: ... }], isError }`.
4. **Clean Shutdown**: `DisposeAsync()` stops accepting new connections and drains active requests cleanly without hanging tests.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new MCP Server tests passing on both Ubuntu and Windows.
