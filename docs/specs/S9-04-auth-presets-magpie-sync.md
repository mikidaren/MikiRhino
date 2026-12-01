# S9-04 — Auth, provider presets and Magpie synchronization

User-authorized implementation specification, based on `main` at `c62a6b0`.

## Behavior

- Create `~/.config/miki-rhino` on startup without blocking Rhino or writing credentials.
- Read Magpie's connection file before every turn and model refresh unless a user supplied a manual Magpie key. Reject unsafe paths, files above 64 KiB and non-HTTP/nonliteral-loopback endpoints. Preserve the complete model or routing group.
- Provide a dependency-free .NET 8 Authorization Code + PKCE S256 engine with a single-use loopback callback, state verification, timeout, protected token persistence, refresh and logout. Configure the application's own public-client OAuth profile; ship no borrowed client identity or secret.
- Keep Magpie credentials and OAuth tokens native. Public bridge contracts contain connection/authorization status and display metadata only. Bind credentials to the provider, canonical API endpoint and OAuth profile.
- Include the user's 16 provider presets, metadata, grouped cards, exact HTTPS console-link allowlist and model discovery after a write-only credential test. Retain editable endpoint/model fields for provider changes and account-specific catalogs.
- Present the three ChatGPT/OpenAI entry paths: reuse Magpie, configured public-client OAuth, and an OpenAI API key. Preserve existing bilingual Liquid Glass themes and keyboard access.

## Verification

Reader/path/SSRF/size/redaction tests; authenticated discovery; real loopback mock OAuth with S256, state, cancellation, persistence, refresh and logout; credential binding; bridge injection and external URL policy; 16 preset validation; Settings card/quick-entry/write-only input tests. Build and test both Rhino targets without warnings, enforce single-file UI gzip `< 70000` bytes, run packaging, and obtain successful Ubuntu/Windows CI including Windows PowerShell 5.1.

## Integration boundaries

The standard OAuth engine authenticates only applications registered for the requested redirect and API permissions. Identity authorization alone does not grant model inference. Real Rhino/WebView, Magpie account, provider entitlement and registered OAuth client smoke tests require those installations/accounts.
