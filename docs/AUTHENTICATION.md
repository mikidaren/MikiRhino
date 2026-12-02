# Provider connections and native authentication

## Choose a connection

The panel automatically uses the gateway and model or routing group selected in Magpie when no valid manually configured connection takes precedence. Settings shows the connected model and compact platform choices. Custom endpoints, browser OAuth, MCP controls and developer details are under the initially closed **Advanced** section.

The platform cards cover Magpie, OpenAI, OpenCode Go, OpenCode Zen, DeepSeek, Anthropic, Gemini, OpenRouter, Qwen China and international, Kimi, GLM, SiliconFlow, Ark, Ollama and LM Studio. Remote services require their own account permissions. The supplied model IDs are editable suggestions; Test connection retrieves that endpoint's current first model-catalog page. Refresh models uses the saved connection. Local Ollama and LM Studio do not require a key.

Paste a key and click **Test connection & load models**. The password field is cleared immediately. A successful test retains the key only in native memory, bound to the provider and canonical API URL, for five minutes. Choose a model and Save to put the key into protected system storage. Cancel, an endpoint/provider change or a different authentication path discards the draft. A repeated test at the same endpoint reuses the native draft. Testing does not replace a saved key.

The exact requested OpenCode compatibility URLs (`/zen/go/v1` and `/zen/v1`) are retained. Their public `/models` endpoints returned HTTP 200 without redirects during the December 2, 2026 integration check. Current [Go](https://opencode.ai/docs/console/go/) and [Console](https://opencode.ai/docs/console/models/) documentation also describes newer `/inference/` routes. Model availability and inference permissions still come from your account and the live catalog.

## Follow Magpie

Restart Rhino after installing MikiRhino. Startup creates `~/.config/miki-rhino`, allowing the [Magpie-Rhino agent](https://github.com/mikidaren/Magpie-Rhino) to discover the installation. The local MCP bridge starts automatically when a document is available. An explicit saved decision to disable automatic startup is preserved. Developer commands `MikiRhinoMcpStart`, `MikiRhinoMcpStop` and `MikiRhinoSelfTest` remain available from Rhino's command line.

MikiRhino automatically reads Magpie's connection file during panel initialization and the ready handshake. If the file does not exist, it probes the default gateway at `http://127.0.0.1:8787/v1` and common loopback ports in the background, within a shared 1.4-second deadline. A gateway must return a usable model list; alternate ports must also identify Magpie. The first available model is selected automatically. Failed discovery leaves the panel usable for choosing another platform.

Magpie owns `~/.config/miki-rhino/magpie-connection.json`. MikiRhino reads it before each turn and model refresh. The whole endpoint/key/model tuple is captured together for a turn. Model strings such as `group/architecture`, `auto/least-cost` and provider-prefixed IDs are preserved. A manual Magpie key explicitly selects manual connection mode; Follow Magpie clears that override for the selected endpoint.

Choosing another model in MikiRhino remains effective until Magpie changes its source model or gateway address. A credential rotation alone preserves that model choice. **Follow Magpie** resumes the model selected in Magpie. Reopening the panel also discovers a gateway started after Rhino; an already discovered connection only needs a lightweight file check before ordinary messages.

The connection file must be a regular file of at most 64 KiB, reached through directories without symbolic links or reparse points. The reader checks path components before and after access. It is not an atomic platform-specific no-follow traversal against simultaneous malicious directory replacement. The request endpoint must be HTTP with literal host `127.0.0.1`, `localhost` or `[::1]`. `gatewayUrl` is metadata, not a fallback request destination. An invalid or disconnected file never falls back to an anonymous gateway; no remote fallback is attempted.

The Magpie key is used only by native C# requests and never copied into settings, WebView events or diagnostics. The panel receives connection status, the normalized local URL and model/routing-group names. Metadata reflecting a credential is rejected.

## Configure browser OAuth

Open **Settings → Advanced → OAuth** and supply a provider label, authorization endpoint, token endpoint, your registered public Client ID, scopes and the API base URL. The API base defaults to `https://api.openai.com/v1`; custom providers must expose an OpenAI-compatible API. All configured endpoints require HTTPS. No third-party client ID or client secret is bundled.

Register this native callback pattern with your authorization server:

```text
http://127.0.0.1:<ephemeral-port>/oauth/callback
```

The path must match exactly, and the server must support varying the loopback port. The app generates a fresh cryptographic state and PKCE S256 verifier for each login, uses the system browser, consumes one callback and closes its listener. The listener also closes on cancellation, failure or its three-minute deadline. Callback pages contain static bilingual text only. Token requests reject redirects and cap response data at 64 KiB.

Credentials are bound to the acquisition profile and API URL and stored only through `ISecretStore` (Windows DPAPI for the current plugin; Keychain remains available to supported native compositions). The store refreshes within 60 seconds of expiry, persists token rotation, and serializes refresh/logout. Logout deletes the protected envelope. OAuth mode then requires a fresh login; it does not silently reuse an older API key. Selecting another connection invalidates a pending browser login. The displayed account label identifies the configured connection; this generic OAuth client does not assert a verified OpenID user identity.

An application's registration must authorize its intended API and scopes. OpenAI documents [identity sign-in](https://developers.openai.com/siwc/website) and a distinct [ChatGPT-plan authorization flow](https://developers.openai.com/cookbook/articles/sign-in-with-chatgpt). Completing identity authorization alone does not establish inference permission. This implementation supplies the requested generic registered-client PKCE engine; it does not bundle OpenAI client registration, a first-party client identity, an ID-token verifier or a separate Responses-API adapter. Use a correctly authorized compatible endpoint or the Magpie route for your account.

Protocol references: [RFC 7636](https://www.rfc-editor.org/rfc/rfc7636), [RFC 8252](https://www.rfc-editor.org/rfc/rfc8252), [RFC 6749 refresh grants](https://www.rfc-editor.org/rfc/rfc6749#section-6).

## Native acceptance checks

Automated tests exercise real loopback mock authorization, callback/state/PKCE verification, refresh/logout, credential binding, and actual DPAPI at rest in Windows CI. Before a release, complete Rhino 8 and Rhino 9 checks with an installed Magpie agent, a registered OAuth client and the intended provider accounts. Include nonadministrator callback-listener startup, default-browser return, WebView focus, live model catalogs and a read-only modeling turn. Account permissions, usage billing and live provider inference cannot be established by the mock tests.

## 中文操作要点

已有 Magpie 连接时，打开面板会自动接入。连接文件尚未生成时，面板会在后台探测本机 Magpie 网关并选择可用模型。网关、凭据和完整模型／路由组会在每轮请求前重新读取。已保存的其他平台凭据会保留。

直接接入平台时，点击顶部模型按钮，选择平台并填写 Key、选择模型后保存。自定义地址、OAuth、MCP 启停、统计与诊断选项都在默认折叠的「高级设置」中。

浏览器 OAuth 需要自有或组织注册的公共客户端，支持上述环回回调及目标 API 权限。高级配置保存后即可启动登录；退出登录会清除系统加密存储中的授权。账号标签是配置名称，不是未经核实的用户身份。
