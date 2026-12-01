# Food4Rhino and Yak listing copy

## English listing

**MikiRhino — BYOK architectural modeling for Rhino**

Inspect a Grasshopper slider, audit a facade's window-to-wall ratio, or compose scaled drawing views on a sheet from a docked Rhino panel. MikiRhino connects your chosen model provider to in-process CAD tools. Approve the design basis, preview changes, and inspect the resulting objects. Each committed batch has its own Rhino undo record.

The OpenBIM tools check conceptual space programs for area, openings and reachability. These checks support design review and carry no building-code or structural certification. Project-relative links keep references with the project. Viewport styles and named-view captures support presentation work. Teams can share office workflows as portable Miki Skills.

- **Platform** — Windows, Rhino 8 on .NET 8 or Rhino 9. The default Rhino 8 Yak package requires 8.21+. Minimum runtime baseline for compatible local builds is 8.20.
- **Providers** — OpenAI-compatible, Anthropic, Gemini and Magpie gateways. Use your own endpoint, model ID and key. Provider account and usage charges follow your provider's terms.
- **Languages and license** — English and Simplified Chinese. MikiRhino source uses the MIT license.
- **Install** — Search for `miki-rhino` in PackageManager once published, restart Rhino, then run `MikiRhino`.

**Yak short description** — A bilingual BYOK workspace for Rhino on Windows. Audit geometry and facades, review spatial programs, plan scaled sheets, inspect Grasshopper parameters and capture named views.

## 中文文案

**MikiRhino — 自带模型密钥的 Rhino 建筑设计工作区**

在停靠面板中检查 Grasshopper 滑块、审查立面窗墙比、编排有比例的图纸，或捕捉命名视图。建模前确认单位与设计依据，预览修改，再按对象核验结果。每批提交都有独立的 Rhino 撤销记录。OpenBIM 可检查房间面积、洞口和跨楼层连通性，适用于概念设计审查，不提供法规或结构认证。团队可用 Miki Skills 共享事务所工作流。

Windows 版支持采用 .NET 8 的 Rhino 8，以及独立构建的 Rhino 9。默认 Rhino 8 Yak 包要求 8.21+，兼容的本地构建最低运行基线为 8.20。可连接 OpenAI 兼容接口、Anthropic、Gemini 或 Magpie 网关，供应商按其条款收费。提供英文和简体中文界面，源码采用 MIT 许可证。发布后在 PackageManager 中搜索 `miki-rhino`，安装并重启，再运行 `MikiRhino`。

**Yak 简介** — Windows Rhino 双语建筑建模工作区。使用自有模型密钥审查几何与立面、检查空间方案、编排图纸、检查 Grasshopper 参数和捕捉命名视图。

## Maintainer submission notes

Use the package name, authors and version in [manifest.yml](../rhino-package/manifest.yml). Run `pwsh -File scripts/verify-release.ps1`, then build each matching Windows distribution with [the Yak packaging instructions](../README.md#build-and-install-locally). Test installation on the supported Rhino major version and capture actual panel/viewport screenshots for the listing. Keep generated archives, checksums, and the offline scorecards with the release evidence. Publish only after the native smoke test and maintainer approval. Use [the project repository](https://github.com/mikidaren/MikiRhino) as the project and support link.
