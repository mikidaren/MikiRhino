# Spec S1-03: Open Miki Skills Engine (`SKILL.md`) & Built-in Architectural Skills

**Status**: Ready after `S1-01` merges (Wave 2 — can run in parallel with `S1-02` & `S1-04`)  
**Dependencies**: `S1-01` (`MikiRhino.Core`)  
**Target PR Scope**: `src/MikiRhino.Skills`, `skills/builtin/`, `tests/MikiRhino.Skills.Tests`, updated `MikiRhino.sln`.

---

## 1. Objective

Create **Miki Skills** — an open, portable, MIT-licensed skill format (`SKILL.md` + optional scripts/templates) serving as MikiRhino's open counterpart to proprietary "Reer Jigs™". Architects and firms can drop a skill folder into `~/.config/miki-rhino/skills/` or `<project>/.miki-rhino/skills/` and immediately expose it both as a `/slash` command in the UI and as a structured tool/prompt guidance pack to the LLM.

---

## 2. Out of Scope (Do NOT Implement Here)

- Do NOT execute Rhino Python or Grasshopper files directly (execution happens in `MikiRhino.Plugin` in later sprints; this module parses, validates, resolves precedence, and projects schemas/prompts).
- Do NOT modify `MikiRhino.Agent` or `ui/`.

---

## 3. Miki Skills v1 Specification (`SKILL.md`)

Each skill resides in `<root>/<skill-folder>/SKILL.md` with YAML frontmatter followed by Markdown instructions:

```markdown
---
id: cad-sync
name: Layer & Block Sync
nameZh: 图层与图块治理
version: 1.0.0
slashCommand: /sync
description: Normalize layers, merge duplicate blocks, audit naming, and compute GFA/WWR metrics.
descriptionZh: 规范图层结构、合并重复图块、清洗命名并核算建筑面积与窗墙比。
executionMode: prompt # prompt | python | grasshopper
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["cad", "audit", "bim"]
entryScript: null # optional relative path, e.g. scripts/sync.py (must stay inside skill directory)
parameters:
  type: object
  properties:
    mode:
      type: string
      enum: ["audit", "normalize", "metrics"]
---

# Guidance for the Modeling Agent
...
```

---

## 4. Exact File Layout

```text
src/
  MikiRhino.Skills/
    MikiRhino.Skills.csproj                 # net8.0 -> MikiRhino.Core (+ YamlDotNet or zero-dep strict frontmatter parser)
    Model/
      SkillExecutionMode.cs                 # Prompt, Python, Grasshopper
      SkillScope.cs                         # BuiltIn, UserGlobal, ProjectLocal
      SkillDefinition.cs                    # Metadata, BodyMarkdown, RootDirectory, ResolvedEntryScriptPath
      SkillValidationError.cs
    Loading/
      SkillFrontmatterParser.cs             # parses --- YAML --- + body strictly and deterministically
      SkillValidator.cs                     # validates id, semver, slashCommand (/name), safe relative entryScript (no path traversal)
      SkillLoader.cs                        # scans BuiltIn -> UserGlobal -> ProjectLocal; ProjectLocal overrides UserGlobal overrides BuiltIn
    Catalog/
      SkillCatalog.cs                       # GetBySlashCommand, Search, ResolveSlashInvocation, ToToolDescriptions
skills/
  builtin/
    sync/SKILL.md                           # /sync — layer normalization, duplicate block audit, GFA/WWR check
    drawing/SKILL.md                        # /drawing — sections, Make2D organization, layout & PDF export guidance
    audit/SKILL.md                          # /audit — exact NURBS/Brep validity, tolerance & open-edge audit
tests/
  MikiRhino.Skills.Tests/
    MikiRhino.Skills.Tests.csproj           # xunit + Microsoft.NET.Test.Sdk
    SkillFrontmatterParserTests.cs
    SkillValidatorTests.cs
    SkillLoaderTests.cs
    SkillCatalogTests.cs
    BuiltinSkillsValidationTests.cs         # loads actual skills/builtin/* from repo and asserts all pass validation
```

---

## 5. Security & Validation Requirements

1. **Path Traversal Guard**: If `entryScript` is specified, resolve its full path and verify it stays strictly inside the skill's own root directory (`Path.GetFullPath`). Reject `../`, absolute paths, or UNC paths.
2. **Deterministic Precedence**:
   - Load order: `BuiltIn` < `UserGlobal` < `ProjectLocal`.
   - Duplicate `id` or duplicate `slashCommand` across scopes: higher-precedence scope cleanly overrides lower-precedence scope.
   - Duplicate `id` or `slashCommand` within the **same** scope: record a `SkillValidationError` and keep deterministic error diagnostics without crashing the loader.
3. **Slash Command Syntax**: `slashCommand` MUST match `^/[a-z][a-z0-9-]{1,31}$`.
4. **License Compliance**: If using a YAML library, use an MIT-licensed package (`YamlDotNet` is MIT) or write a clean focused parser; zero GPL dependencies.

---

## 6. Required Automated Tests

1. `SkillFrontmatterParserTests`: parses valid frontmatter + markdown body; handles missing delimiters, CRLF/LF, and nested JSON-schema `parameters`.
2. `SkillValidatorTests`: rejects invalid `id`, invalid `slashCommand`, empty description, and `entryScript` path traversal (`../../secret.py`, `C:\evil.py`).
3. `SkillLoaderTests`: verifies `ProjectLocal` overrides `UserGlobal` overrides `BuiltIn`; handles missing directories gracefully; reports intra-scope conflicts.
4. `SkillCatalogTests`: resolves `/sync mode=audit` and `/drawing` case-insensitively, projects UI slash-command metadata (`en` and `zh-CN`), and exports tool guidance.
5. `BuiltinSkillsValidationTests`: discovers `skills/builtin` in the repo and validates `sync`, `drawing`, and `audit` skills load cleanly with zero errors.

---

## 7. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
All builds and tests pass cleanly.
