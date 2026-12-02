# S9-05 — Default Rhino 8/9 toolbar

## Goal and scope

Install the `miki-rhino` Yak package and restart Rhino 8.20+ or Rhino 9 to
find a visible **MikiRhino** toolbar and a branded panel tab. Deliver one
PR from `feat/s9-05-default-rhino-toolbar`, based on `944cb6f`.

## Assets and commands

- Ship `src/MikiRhino.Plugin/Resources/MikiRhino.Plugin.rui` beside
  `MikiRhino.Plugin.rhp`; copy the same bytes into build output, ZIP and Yak.
- Use self-contained Rhino RUI XML with fixed GUID identities, embedded SVG
  icons for both themes, and bitmap fallbacks. References and alternate image
  representations resolve to their owning identities.
- Provide the `MikiRhino` group with four buttons and English/Chinese tooltips:

| Button | Left macro | Behavior |
| --- | --- | --- |
| MikiRhino | `! _MikiRhino` | Show/hide the existing AI panel |
| MCP Start | `! _MikiRhinoMcpStart` | Start the local 70-tool bridge |
| MCP Stop | `! _MikiRhinoMcpStop` | Stop the bridge |
| Self Test | `! _MikiRhinoSelfTest` | Run the existing health check in an empty document |

- Embed a multi-resolution ICO and vector panel icon. Register the ICO with
  `Panels.RegisterPanel`; a damaged or absent icon must not abort plugin load.
- The existing Self Test creates temporary test geometry and rolls it back;
  retain its empty/unmodified-document guard and describe that behavior
  accurately instead of labeling the operation read-only.

## First-run behavior

- `WorkspaceSettings.ToolbarInitialized` defaults to `false`, including when
  reading old settings that omit the property.
- Schedule first-run work from `OnLoad` without synchronously waiting for
  settings I/O. Access native toolbars on the Rhino UI thread after startup.
- Reuse the loaded RUI when available; otherwise open the plugin's sibling
  RUI. Show the `MikiRhino` group and persist success only after it is visible.
- A failed load or save leaves initialization retryable. Catch bootstrap
  errors without failing `OnLoad` or replacing valid settings.
- Once initialized, preserve the user's toolbar visibility. The
  `MikiRhinoToolbar` command explicitly restores it at any time.
- Prevent a panel's older settings snapshot from clearing a persisted
  initialization flag, including across Rhino processes. Preserve unrelated
  settings during the bootstrap save.
- Release any startup event registration on shutdown.

## Verification and acceptance

- .NET tests cover XML parsing, valid/unique identity GUIDs and resolved
  references, the four exact macros, SVG and bitmap representations, actual
  embedded panel-icon resource streams, old settings, and initialization
  success/failure and persistence behavior.
- Packaging checks cover `rh8` and `rh9`, adjacency of RHP/RUI, archive content,
  the RUI's SHA-256 manifest entry, and rejection of missing/tampered RUI bytes.
- Run Release builds and full .NET tests for both Rhino targets with zero
  warnings/errors, Vitest, UI build and package checks. Ubuntu and Windows CI
  must pass, including Windows PowerShell 5.1 and real Yak packaging on Windows.
- Native Rhino acceptance: first-install visibility, all four buttons, closing
  and restarting, `MikiRhinoToolbar` recovery, both themes, high DPI and panel
  tab icon. These checks require Rhino and are reported separately from CI.

## Primary format references

- [McNeel: creating and deploying plugin toolbars](https://developer.rhino3d.com/en/guides/rhinocommon/create-deploy-plugin-toolbar/)
- [McNeel: package structure](https://developer.rhino3d.com/guides/yak/the-anatomy-of-a-package/)
- [McNeel SVG RUI fixture](https://github.com/mcneel/UISystem/blob/rhino-9.x/tests/UI.Tests/Resources/specifics/svg_icon.rui)
- [McNeel SVG with bitmap fallback fixture](https://github.com/mcneel/UISystem/blob/rhino-9.x/tests/UI.Tests/Resources/prefer_svg_over_bitmap.rui)
