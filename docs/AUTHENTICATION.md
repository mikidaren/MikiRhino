# Provider connections and native authentication

## Choose a connection

Settings starts with three ChatGPT/OpenAI entry paths. **Follow Magpie** uses the gateway and model or routing group already selected in Magpie. **Browser OAuth** uses a public client registered by you or your organization. **OpenAI API key** opens the official console in your system browser.

The platform cards cover Magpie, OpenAI, OpenCode Go, OpenCode Zen, DeepSeek, Anthropic, Gemini, OpenRouter, Qwen China and international, Kimi, GLM, SiliconFlow, Ark, Ollama and LM Studio. Remote services require their own account permissions. The supplied model IDs are editable suggestions; Test connection retrieves that endpoint's current first model-catalog page. Refresh models uses the saved connection. Local Ollama and LM Studio do not require a key.

Paste a key and click **Test connection & load models**. The password field is cleared immediately. A successful test retains the key only in native memory, bound to the provider and canonical API URL, for five minutes. Choose a model and Save to put the key into protected system storage. Cancel, an endpoint/provider change or a different authentication path discards the draft. A repeated test at the same endpoint reuses the native draft. Testing does not replace a saved key.

The exact requested OpenCode compatibility URLs (`/zen/go/v1` and `/zen/v1`) are retained. Their public `/models` endpoints returned HTTP 200 without redirects during the December 2, 2026 integration check. Current [Go](https://opencode.ai/docs/console/go/) and [Console](https://opencode.ai/docs/console/models/) documentation also describes newer `/inference/` routes. Model availability and inference permissions still come from your account and the live catalog.

## Follow Magpie

Restart Rhino after installing MikiRhino. Startup creates only `~/.config/miki-rhino`, allowing the [Magpie-Rhino agent](https://github.com/mikidaren/Magpie-Rhino) to discover the installation. Connect that agent in Magpie, then choose Follow Magpie in MikiRhino.

Magpie owns `~/.config/miki-rhino/magpie-connection.json`. MikiRhino reads it before each turn and model refresh. The whole endpoint/key/model tuple is captured together for a turn. Model strings such as `group/architecture`, `auto/least-cost` and provider-prefixed IDs are preserved. A manual Magpie key explicitly selects manual connection mode; Follow Magpie clears that override for the selected endpoint.

The connection file must be a regular file of at most 64 KiB, reached through directories without symbolic links or reparse points. The reader checks path components before and after access. It is not an atomic platform-specific no-follow traversal against simultaneous malicious directory replacement. The request endpoint must be HTTP with literal host `127.0.0.1`, `localhost` or `[::1]`. `gatewayUrl` is metadata, not a fallback request destination. Missing, disconnected or invalid connections produce a reconnect message; no remote fallback is attempted.

The Magpie key is used only by native C# requests and never copied into settings, WebView events or diagnostics. The panel receives connection status, the normalized local URL and model/routing-group names. Metadata reflecting a credential is rejected.

## Configure browser OAuth

Open **Advanced OAuth configuration** and supply a provider label, authorization endpoint, token endpoint, your registered public Client ID, scopes and the API base URL. The API base defaults to `https://api.openai.com/v1`; custom providers must expose an OpenAI-compatible API. All configured endpoints require HTTPS. No third-party client ID or client secret is bundled.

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

已有 Magpie 登录时，先在 Magpie 连接 **Magpie-Rhino**，再在 Rhino 设置中点击 **跟随 Magpie**。网关、凭据和完整模型／路由组会在每轮请求前重新读取。

直接接入平台时，选择平台卡片，打开官方控制台获取 Key，粘贴后测试并选择实时模型，再保存。测试后输入框会立即清空，Key 仅在原生内存暂存五分钟；无需再次粘贴。切换平台或取消会清除暂存。

浏览器 OAuth 需要自有或组织注册的公共客户端，支持上述环回回调及目标 API 权限。高级配置保存后即可启动登录；退出登录会清除系统加密存储中的授权。账号标签是配置名称，不是未经核实的用户身份。
