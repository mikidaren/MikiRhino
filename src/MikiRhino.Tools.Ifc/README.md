# Optional IFC4 runtime

The MIT plugin ships the exporter **source**, not Python or IfcOpenShell binaries. Install a supplier-audited OCC-only runtime separately under `%LOCALAPPDATA%\MikiRhino\runtimes\ifc`, or set `MIKIRHINO_IFC_RUNTIME` to an explicit local installation. No package download or cloud upload occurs. `openbim_export_ifc` is hidden until validation succeeds, and validation is repeated before execution and publication.

`runtime-manifest.json` uses schema version 1, `licenseProfile: "OCC-Only-Permissive-LGPL"`, `geometryKernels: ["opencascade"]`, `forbiddenModules: ["cgal", "manifold"]`, `pythonExecutable: "python.exe"`, and `moduleSearchPaths: ["Lib/site-packages"]`. `runtimeVersion` identifies the supplier's build. Every installed file except the manifest must have a `files` entry containing `relativePath` (slash-separated), `sha256`, `bytes`, and an approved SPDX `license`. Include license notices in that inventory. Linux test/install layouts can declare `bin/python3` and an explicit relative site-packages directory. Symlinks, path traversal, unlisted files, GPL/AGPL declarations, and CGAL/Manifold names or kernel declarations are rejected.

This is integrity checking against a supplier's manifest, not a signature or an independent audit of its compiled contents. Obtain the manifest and the OCC-only build declaration from a trusted supplier; a self-rewritten manifest is not independent provenance. LGPL is allowed only in this external opt-in runtime; no LGPL/GPL library enters the core or Yak package.

Run `pwsh ./scripts/check-ifc-runtime.ps1 -RuntimeRoot <directory>` before launching Rhino. Python is invoked with individual `-I -S -B` arguments, a minimal environment, a two-minute deadline, and process-tree cancellation. The embedded exporter explicitly chooses the [OpenCASCADE geometry backend](https://docs.ifcopenshell.org/autoapi/ifcopenshell/geom/index.html) and reopens the IFC4 output for semantic and geometry checks. [IFC geometry creation documentation](https://docs.ifcopenshell.org/ifcopenshell-python/geometry_creation.html) describes the swept-solid representation used by the worker.

An export snapshots the explicitly bound document only after checking actual OpenBIM geometry and that no Undo record is open. The model, runtime and destination are checked again before publishing. Files are published with no-replace moves; `overwrite: true` requires explicit destructive-change approval even in YOLO and remains bound to the original destination bytes. Export files are outside CAD Undo. Worker diagnostics use bounded keys rather than copying host paths or stderr into model context.

## 简明中文

核心插件仅包含 MIT 导出脚本，Python 与 IfcOpenShell 运行时需独立安装。清单必须列出全部文件的 SHA-256、大小、许可及仅含 OpenCASCADE 的几何内核声明。缺失、篡改或声明不合规时隐藏导出工具；导出前和发布前再次校验。清单完整性校验不能替代供应商对二进制来源及静态链接库的审计。IFC 导出必须明确批准，拒绝未结束的撤销事务、模型漂移和未经批准的覆盖。
