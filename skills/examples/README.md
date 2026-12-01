# Community architectural skills

Three MIT examples show the Miki Skills execution modes. Copy each complete
folder, including its `LICENSE` and resources, into
`~/.config/miki-rhino/skills/` or `<saved-project>/.miki-rhino/skills/`.
Reload the MikiRhino panel/catalog after copying. These are MikiRhino project
skills; no separate agent-skill installer is needed.

| Command | Mode | Result |
| --- | --- | --- |
| `/daylight-courtyard` | Prompt, read only | Courtyard H/W and measured facade WWR review, with daylight-factor evidence kept separate. |
| `/facade-louvers` | Python, modifying | Horizontal or vertical closed extrusion fins in the explicitly bound document. |
| `/pavilion-canopy` | Grasshopper, modifying | An open, ribbed canopy study built from wired native components in an already-open definition. |

The modifying examples require an approved design basis and explicit execution
approval. Read each `SKILL.md` before running it. The Python example converts
metres to existing document units. The Grasshopper example requires a metre
document and produces preview geometry; it does not bake objects automatically.
Keep a fresh geometry readback before reporting a completed CAD change.

`pavilion-canopy/SKILL.md` records the native component provenance and a manual
Rhino verification procedure. Portable tests validate metadata, file boundaries,
archive wiring and parameter binding; they do not run Grasshopper's solver.
