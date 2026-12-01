# Grasshopper component metadata and binary archives

The catalog contains 104 native Grasshopper 1 components shared by the pinned Windows Rhino 8 and Rhino 9 builds. Each definition records its component class in each SDK, its defining assembly, the two assembly versions and its family. The width and height are initial layout estimates. Tidy reads the bounds of existing objects.

| Vendor installer | SHA-256 |
| --- | --- |
| [rhino_en-us_8.21.25188.17001.exe](https://files.mcneel.com/dujour/exe/20250707/rhino_en-us_8.21.25188.17001.exe) | `d0932b8c8c2739e808aa89b52d36c3c6a9b311c5770a43a9e357efa0ee8b0a55` |
| [rhino_9.0.26300.09401.exe](https://files.mcneel.com/dujour/exe/20261027/rhino_9.0.26300.09401.exe) | `55e86ef535acf7c53f8110e85daf7ef6dc602a9c285b8e9168b461f0779159c9` |

Extract the installer's Burn container and its Rhino MSI without launching Rhino. Compare the embedded MSI digest with the Burn manifest. Open the assemblies below from the MSI's Core and PlugIns cabinets in an IL metadata reader such as ILSpy. The following SHA-256 fingerprints identify the assembly files used for this table.

| Assembly file | Rhino 8.21.25188.17001 | Rhino 9.0.26300.9401 |
| --- | --- | --- |
| Grasshopper.dll | `4d1435aff08c745de14a22d747c6482a79b2e272244a6cc487d09af5f9ef2496` | `71cfdde3604f5a7d55c6874c596ba2deb146a48e3030ee014c3b17823a6f22d3` |
| CurveComponents.gha | `c75ea20f1745f292554bc7acfdd621955869b894f417c741e04c0822a2fc5cca` | `78419c5022ef17a646ca5247ba618292c2a2fc3849e71f77971a90111bcde75b` |
| SurfaceComponents.gha | `fa8ad078f699641873a90e9b7454ab995c6399be7f49a9086835bfb129058dd8` | `a2a9bd3fb3e4bffd30279a470c0a3db35359c80c8d84a4f9aa904e07f33d5e7d` |
| XformComponents.gha | `9a6802bb0041f8a2e0291124641316b32d154e76a57716d98659ebbca7677948` | `d6f3381dfeb28d4ee78ca9640caf1cb053e0d56c964f33e6ae2efaff23647fc1` |
| MathComponents.gha | `51c1ea4f19ee948071781cc8c602720b82cddee3d6d1f6a93700f779dcf0fd73` | `260e1e05e01aa276e9f604546f3a5bf67e40edd027b8354d628f694c72215867` |
| VectorComponents.gha | `7df254eb2c4ce3acba8fb4b5154476827267337ce3b683f640add1bb491ce8a2` | `3c6a7ac63f30355640081da4005dd7d3416c660db82844a2439c0e7eed487d77` |
| RhinoCodePluginGH.gha | `726b3a70f980d9e27bc2960af8a0221c642dab9e55627f0b98b9de846c17ed14` | `93c5183ccc5fae11c74abf7c9458658b9b5043451d17c4223c80cf74e89a9595` |
| Core.RhinoCodePlatform.GH1.dll | `e6d131c53ccccb18303fb66933cebfaab08b03982938737daa935464b1a5aa3d` | `e2afce949e519a11b3a7564d739ef8f83201f0e27f121a26c3ea685f96bb6234` |

For each listed class, compare the `ComponentGuid` getter and constructor description with the other SDK. Read the input and output registration methods, including inherited registrations. The order of `Add…Parameter` calls gives port order. Read their name, nickname, parameter type and `GH_ParamAccess` arguments, then apply assignments to `Optional`. Variable components also initialize their default names, access and optionality in `VariableParameterMaintenance`. The generic arithmetic inputs use the native alphabetic name sequence. The default Entwine inputs use its flattened path names. The catalog keeps the native default port shape. Existing canvas ports are inspected individually.

For component sockets, `GhPortDefinition.Registration` records the native `Add…Parameter` method suffix separately for each SDK. For the untyped `AddParameter` overload, it records the concrete parameter class passed to the method. Standalone objects and the Python component's dynamically created parameters have no fixed registration entry. Their recipe aliases and the Python archive parameter GUIDs remain available. `ValueType` is the recipe compiler's compatibility type.

| Socket | Recipe type | Rhino 8 registration | Rhino 9 registration |
| --- | --- | --- | --- |
| Boundary Surfaces / Surfaces output | Brep | Surface | Surface |
| Extrude / Extrusion output | Surface | Geometry | Geometry |
| Rotate / Angle input | Number | Angle | Angle |
| Rectangle / Rectangle output | Rectangle | Generic | Geometry |

Number Slider and Panel forward their GUID getters to `SliderGuid` and `PanelID`. The Python 3 component passes `GH_ArchiveIO.GH1ScriptComponentPython3` to its base class. This GUID is initialized in RhinoCodePlatform.GH1, and the language component inherits port creation from `BaseScriptComponent`. Standalone parameters have no child sockets. Their recipe ports address the object itself. Version 1 recipe archives retain the full-name display nicknames previously emitted for some stock components.

Both versions contain the original Pipe GUID. Rhino 9 retains the compatible three-input implementation as `Component_PipeSurface_OBSOLETE`. Its newer four-input Pipe has a different GUID. Bounding Box registers two outputs both named Box, and calls HideParameter(1). A recipe using Box addresses the first, visible output. Live wire inspection preserves both parameter identities.

The binary reader follows `GH_Archive.Serialize_Binary`, `GH_Chunk.Write` and `GH_Item.Write` in McNeel GH_IO. Native archives use raw DEFLATE and counted items and child chunks. The reader also accepts gzip-wrapped and uncompressed chunk payloads. It rejects unknown item type codes because the format provides no independent payload length. See the two pinned vendor-writer fixtures and reproduction instructions under `tests/MikiRhino.Tools.Grasshopper.Tests/Fixtures`.
