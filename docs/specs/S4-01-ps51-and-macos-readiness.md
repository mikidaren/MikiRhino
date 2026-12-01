# Spec S4-01: Windows PowerShell 5.1 Compatibility & macOS Keychain Readiness

**Status**: Ready for ChatGPT Cloud (Sprint 4 — Wave 1, parallel with `S4-02`, `S4-03`, `S4-04`)  
**Dependencies**: Milestone 3 merged on `main`  
**Target PR Scope**: `scripts/*.ps1`, `src/MikiRhino.Core/Security/` (`MacOsKeychainSecretStore.cs`, `SecretStoreFactory.cs`), `tests/MikiRhino.Core.Tests/SecretStoreFactoryTests.cs`, `.github/workflows/ci.yml` (add Windows PowerShell 5.1 check), `docs/ARCHITECTURE.md` (macOS Yak & Eto notes).

---

## 1. Objective

Eliminate real-world installation friction on stock Windows 11 machines (where `powershell.exe` 5.1 is installed by default and `pwsh` 7.2+ may not be installed) and unlock macOS studio secret-store readiness:
1. Refactor all PowerShell scripts (`scripts/packaging-common.ps1`, `scripts/build-yak.ps1`, `scripts/install-local.ps1`, `scripts/test-packaging.ps1`, `scripts/check-ifc-runtime.ps1`, `scripts/verify-release.ps1`) so they execute cleanly under **both Windows PowerShell 5.1 (`powershell.exe`) and PowerShell 7+ (`pwsh`)**.
2. Add `MacOsKeychainSecretStore` and `SecretStoreFactory` in `MikiRhino.Core` for clean cross-platform secret storage.

---

## 2. Out of Scope

- Do NOT alter `MikiRhino.Plugin.csproj`'s Windows primary target (`net8.0-windows`) or remove Windows DPAPI support.
- Do NOT disable or weaken any existing packaging, release, or SHA-256 verification checks.

---

## 3. Exact Requirements

### 3.1 Dual PowerShell 5.1 + 7+ Compatibility (`scripts/*.ps1`)
- Remove `#requires -Version 7.2` from all scripts.
- Replace PowerShell 7-only syntax across all `scripts/*.ps1`:
  - Replace null-coalescing `??`, ternary `?:`, and pipeline chain `&&`/`||` with standard PowerShell 5.1 constructs (`if/else`, helper functions).
  - Replace multi-argument `Join-Path a b c` with nested 2-argument `Join-Path` calls (or `[System.IO.Path]::Combine`).
  - Replace `ConvertFrom-Json -AsHashtable` with standard `ConvertFrom-Json` + explicit `PSCustomObject` property access / helper conversion.
  - Ensure `Get-FileHash`, `Compress-Archive`, and UTF-8 file writes (`[System.IO.File]::WriteAllText(..., [System.Text.UTF8Encoding]::new($false))`) avoid PS 5.1 UTF-8 BOM pitfalls when writing JSON/manifests.
- Add a CI step on `windows-latest` running `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1` (in addition to `pwsh`) to prove stock Windows PowerShell 5.1 compatibility.

### 3.2 `MacOsKeychainSecretStore` & `SecretStoreFactory` (`src/MikiRhino.Core/Security/`)
- `MacOsKeychainSecretStore : ISecretStore`:
  - Uses `OperatingSystem.IsMacOS()` guard (throws `PlatformNotSupportedException` on non-macOS).
  - Invokes `/usr/bin/security` via injectable process runner (`Func<ProcessStartInfo, ...>` or interface for unit testing!) using `add-generic-password -U`, `find-generic-password -w`, `delete-generic-password` with service `"com.mikidaren.mikirhino"` and account `profileKey`.
  - **Security**: Never pass the secret value on command-line arguments if avoidable OR if `/usr/bin/security -w` is used, use interactive/stdin `-i` mode (`security -i`) so secrets do NOT appear in `ps` process argument listings! Also never log or echo secret values in exceptions.
- `SecretStoreFactory.CreateDefault(string secretsDirectory)`:
  - `OperatingSystem.IsWindows()` -> `WindowsDpapiSecretStore(secretsDirectory)`
  - `OperatingSystem.IsMacOS()` -> `MacOsKeychainSecretStore()`
  - Otherwise -> throws `PlatformNotSupportedException` with clear i18n key (`core.secretStoreUnsupported`), never silently falling back to plaintext disk storage.
- Wire `MikiRhinoPanel.cs` (if desired, or keep `SecretStoreFactory.CreateDefault(...)` cleanly usable by Plugin).

### 3.3 Unit Tests (`tests/MikiRhino.Core.Tests/SecretStoreFactoryTests.cs`)
- Tests `MacOsKeychainSecretStore` argument formatting, stdin secret passing (verifies secret NEVER appears in `ProcessStartInfo.Arguments` / `ArgumentList`), and error handling via mocked process runner (runs on both Linux and Windows!).
- Tests `SecretStoreFactory.CreateDefault` platform selection and non-plaintext guarantee.

---

## 4. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
# On Windows:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1
```
All builds, tests, and Windows PowerShell 5.1 script tests pass with 0 warnings and 0 errors.
