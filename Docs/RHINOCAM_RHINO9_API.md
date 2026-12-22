# RhinoCAM API target: Rhino 9

This note records findings from the supplied `SDK.zip` (2026-12-23).

## Contents reviewed

The archive contains:

- `Doc/RhinoCAM API User doc.pdf`
- Python API examples, including initialization, geometry selection, Knowledge Base loading, MOp creation/selection, Setup creation, tool parameters, stock, Work Zero, and postprocessor examples
- a .NET Rhino plug-in example
- `rhinocam_api_report.md`, which summarizes documentation and runtime-reflection findings for RhinoCAM 2025/2026

The archive does **not** contain the actual `MecSoftCAMNet.dll` binary. The .NET example is an older Rhino 6 / .NET Framework 4.5 project and must not be copied as the target framework for the Rhino 9 plug-in.

## Product split

- Rhino 8 builds remain `net7.0` and `net8.0`. Keep common ScriptShelf features there.
- RhinoCAM operations automation that depends on the newer MOp/MOp Set APIs targets Rhino 9 only, in the `net10.0` build.
- The Rhino 8 RhinoCAM tab may keep the read-only layer picker/geometry preview, but it must not call unsupported CAM API methods.
- The Rhino 9 build must still detect that RhinoCAM is installed and its API assembly has been loaded before attempting CAM operations.

## API usage shown by supplied examples

The examples establish this workflow:

1. `MecSoftCAM.API.Initialize()`
2. `MecSoftCAM.API.SetActiveModule(ModuleType.MILL)` for milling
3. Create/select tools through `ToolManager`
4. Create/select a Setup through `MOpManager`
5. Create the required MOp through methods such as `Create2AxFacingMOp`, `Create2AxPocketingMOp`, `Create2AxProfilingMOp`, `CreateDrillMOp`, or 3-axis methods
6. Select Rhino geometry and call `SelectionManager.PopulateMOpWithSelectedGeometry(mop)`
7. Regenerate through `MOpManager.RegenerateMOp(mop)` or `RegenerateAll()`
8. Call `MecSoftCAM.API.Uninitialize()`

The supplied `SelectGeometryAddedByUsingRhinoAPI.py` example explicitly calls `MecSoftCAM.API.SyncDatabase()` after adding geometry to the Rhino document through RhinoCommon. The plug-in should use the same synchronization step when it creates Rhino geometry programmatically before asking RhinoCAM to consume it.

The `KnowledgeBases.py` example loads a `.vkb` with `MOpManager.LoadKnowledgeBase(path)`, then regenerates and post-processes. This supports a template approach: RhinoCAM Knowledge Base for CAM operation data, ScriptShelf JSON for layer/GUID mapping and automation rules.

## MOp Set findings recorded in the supplied report

The accompanying report describes the newer RhinoCAM 2026 API as exposing:

- `MOpSetMOp` as the MOp Set browser-folder object
- `SetName/GetName`, suppress/unsuppress, regenerate, delete, and post methods on that object
- `MOpManager.MOpMoveIntoMOpSet(mop, mopSet)`
- `MOpManager.MOpMoveIntoMOpSetAfter(mop, mopSet, prevMOp)`
- `MOpManager.MOpMoveIntoMOpSetBefore(mop, mopSet, nextMOp)`
- related move methods on `MOp`

The report states these move methods are absent from the RhinoCAM 2025 API and present in the 2026 API.

**Important limitation:** the report did not find a public `CreateMOpSetMOp` factory or another documented method to create a new MOp Set folder. Therefore the first implementation should support filling/reordering operations inside an already existing MOp Set, not promise that ScriptShelf can create a brand-new set. Creating a set remains a research item unless MecSoft exposes another runtime API.

The report also flags an open question: verify whether `GetMOpCount(setup)` enumerates nested MOp Set members, and verify exact Move overloads against the loaded runtime assembly.

## Integration architecture

Do not statically reference or load the protected `MecSoftCAMNet.dll` from disk based only on the supplied examples.

The supplied report says the on-disk assembly is protected/metadata-obfuscated, while the actual assembly loaded by RhinoCAM inside Rhino can be found through:

```csharp
AppDomain.CurrentDomain.GetAssemblies()
```

and filtered by assembly name `MecSoftCAMNet`. The report recommends reflecting over that already-loaded assembly to inspect live type and method names. This finding comes from the supplied report; it has not yet been independently verified against a DLL in this archive because the DLL itself is not included.

For C# integration:

- Add a Rhino 9-only `RhinoCamApiAdapter` behind the `net10.0` build.
- Discover the already-loaded MecSoft assembly; do not call `Assembly.LoadFile` on the protected file.
- Validate API version and required type/method presence before enabling CAM actions.
- Serialize API calls on Rhino's UI/document thread; do not call the API concurrently.
- Pair every successful Initialize with Uninitialize in a `finally` block.
- Preserve and restore Rhino's current selection around `PopulateMOpWithSelectedGeometry`, because the documented/example workflow consumes the current Rhino selection.
- Keep layer-to-object mapping rules in ScriptShelf JSON; do not assume `.vkb` stores nested Rhino layer paths.

## Read-only runtime diagnostic module

The plug-in now includes a Rhino 9-only command: `ScriptShelfRhinoCamDiagnose`.

Implementation:
- `Services/RhinoCamApiDiagnostics.cs`
- `Commands/ScriptShelfRhinoCamDiagnoseCommand.cs`
- Button in the RhinoCAM tab of the `net10.0` build.

The diagnostic:
- lists already-loaded .NET assemblies whose names or paths contain CAM/MecSoft/RhinoCAM;
- scans already-loaded assembly metadata for types in the `MecSoftCAM` namespace, even when the assembly filename is different;
- lists CAM/MecSoft/RhinoCAM native modules loaded into the current Rhino process and records the .NET AssemblyLoadContext;
- distinguishes exact `MecSoftCAMNet` presence from alternate CAM module evidence;
- does not load the protected DLL from disk;
- does not call `MecSoftCAM.API.Initialize()` or `Uninitialize()`;
- does not invoke manager getters, constructors, CAM API methods, regeneration, or postprocessing;
- reflects types, constructors, properties, fields, method overloads, parameter names/types, access modifiers and static/instance status;
- reports missing or partially loadable type metadata and includes a dedicated MOp Set method search;
- writes a UTF-8 report to `%LOCALAPPDATA%\ScriptShelfRhino8\Diagnostics`.

Run it only after starting RhinoCAM 2026 in Rhino 9 and opening a Machining Job. If no CAM runtime evidence is found, the report says that this does not prove the RhinoCAM UI is absent and explains how to retry. If a native RhinoCAM plug-in module or an alternate CAM assembly is found, it will be listed separately. The command is read-only and safe to run against an existing CAM job.

## Validation status

- Build targets: Rhino 8 `net7.0` / `net8.0`; Rhino 9 `net10.0`.
- API methods and limitations above are documented from the supplied report and examples, not checked against the installed RhinoCAM runtime in this environment.
- Before enabling automatic CAM mutation, run a small read-only runtime probe in Rhino 9 with RhinoCAM loaded and verify exact method overloads, nested MOp enumeration, and the behavior of moving an operation into an existing MOp Set.
- Do not automatically invoke a postprocessor.
