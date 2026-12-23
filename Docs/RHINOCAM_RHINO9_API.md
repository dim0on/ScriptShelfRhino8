# RhinoCAM API target: Rhino 9

This note records findings from the supplied `SDK.zip` (2026-12-23).

## Contents reviewed

The archive contains:

- `Doc/RhinoCAM API User doc.pdf`
- Python API examples, including initialization, geometry selection, Knowledge Base loading, MOp creation/selection, Setup creation, tool parameters, stock, Work Zero, and postprocessor examples
- a .NET Rhino plug-in example
- `rhinocam_api_report.md`, which summarizes documentation and runtime-reflection findings for RhinoCAM 2025/2026

The supplied archive did **not** contain `MecSoftCAMNet.dll`; the user later confirmed that the installed RhinoCAM 2026 folder contains `MecSoftCAMNet.dll` (146,136 bytes) alongside the RhinoCAM `.rhp`. The .NET example is an older Rhino 6 / .NET Framework 4.5 project and must not be copied as the target framework for the Rhino 9 plug-in.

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

Do not add a compile-time reference to `MecSoftCAMNet.dll`: the CI build does not have the user local RhinoCAM installation, and Rhino 8 builds must remain independent of RhinoCAM 2026.

The current Rhino 9 implementation discovers the path of the loaded RhinoCAM `.rhp` from the process module list, locates adjacent `MecSoftCAMNet.dll`, reads its managed assembly identity with `AssemblyName.GetAssemblyName`, and loads it through `AssemblyLoadContext.Default.LoadFromAssemblyPath`. It registers a constrained `AssemblyLoadContext.Default.Resolving` callback that probes the same RhinoCAM directory for non-framework managed dependencies. It deliberately avoids `Assembly.LoadFile`, which would isolate the DLL in a separate load context and complicate type identity.

For C# integration:

- Keep the loader Rhino 9-only behind the `net10.0` build.
- Load from the exact directory of the RhinoCAM `.rhp` already present in the current Rhino process; do not use a hard-coded install path.
- Reuse an assembly already loaded by RhinoCAM rather than loading a duplicate.
- Validate `MecSoftCAM.API`, `Initialize/Uninitialize/SetActiveModule`, `MOpManager` and expected factory methods before enabling CAM actions.
- Serialize API calls on Rhino's UI/document thread; do not call the API concurrently.
- Pair every successful Initialize with Uninitialize in a `finally` block.
- Preserve and restore Rhino's current selection around `PopulateMOpWithSelectedGeometry`, because the documented/example workflow consumes the current Rhino selection.
- Keep layer-to-object mapping rules in ScriptShelf JSON; do not assume `.vkb` stores nested Rhino layer paths.

## RhinoCAM managed assembly loader and API diagnostics

The plug-in now includes a Rhino 9-only command: `ScriptShelfRhinoCamDiagnose`.

Implementation:
- `Services/RhinoCamApiDiagnostics.cs`
- `Commands/ScriptShelfRhinoCamDiagnoseCommand.cs`
- `Services/RhinoCamApiLifecycleProbe.cs`
- `Commands/ScriptShelfRhinoCamApiLifecycleTestCommand.cs`
- Buttons for assembly loading and explicit lifecycle testing in the RhinoCAM tab of the `net10.0` build.

The diagnostic:
- discovers the loaded RhinoCAM `.rhp` path and attempts to load adjacent `MecSoftCAMNet.dll` into the default Rhino load context;
- probes dependencies in the RhinoCAM installation directory without overriding .NET, RhinoCommon or Eto framework assemblies;
- reports API surface checks for `MecSoftCAM.API`, `Initialize/Uninitialize/SetActiveModule`, `MOpManager`, and `Create3AxParallelFinishingMOp`;
- lists .NET assemblies whose names or paths contain CAM/MecSoft/RhinoCAM;
- scans already-loaded assembly metadata for types in the `MecSoftCAM` namespace, even when the assembly filename is different;
- lists CAM/MecSoft/RhinoCAM native modules loaded into the current Rhino process and records the .NET AssemblyLoadContext;
- distinguishes successful loading of the managed API DLL from native-only CAM module evidence;
- loads the managed `MecSoftCAMNet.dll` when found; this is a runtime assembly-load action, not a CAM operation;
- does not call `MecSoftCAM.API.Initialize()` or `Uninitialize()`;
- does not invoke manager getters, constructors, CAM API methods, regeneration, or postprocessing;
- reflects types, constructors, properties, fields, method overloads, parameter names/types, access modifiers and static/instance status;
- reports missing or partially loadable type metadata and includes a dedicated MOp Set method search;
- writes a UTF-8 report to `%LOCALAPPDATA%\ScriptShelfRhino8\Diagnostics`.

Run the assembly loader after starting RhinoCAM 2026 in Rhino 9. It loads the managed API assembly if needed and reflects its metadata, but deliberately does not call `Initialize/Uninitialize`, invoke CAM manager methods, create operations, regenerate toolpaths, change selections, or postprocess. If loading fails, use `LOAD ERROR` and `Dependency resolver notes` in the report to identify an incompatible image or missing dependency. Assembly loading itself changes the current Rhino process load state, but it does not mutate the active CAM job.

A separate button, `Тест Initialize / Uninitialize`, runs `ScriptShelfRhinoCamApiLifecycleTest`. This explicit smoke test checks the API lifecycle by invoking only `MecSoftCAM.API.Initialize()` and, if it completes successfully, `MecSoftCAM.API.Uninitialize()` in a `finally` block. It writes `RhinoCAM_API_Lifecycle_*.txt` to the same Diagnostics folder. Run this only after the DLL-load report confirms that both methods are present and a Machining Job is open. It does not create MOp objects, change selections, regenerate toolpaths, or postprocess.

## Validation status

- Build targets: Rhino 8 `net7.0` / `net8.0`; Rhino 9 `net10.0`.
- API signatures and limitations above are documented from the supplied SDK report and examples. The new loader has compiled in CI, but its runtime behavior has not yet been tested in the user installation.
- The explicit lifecycle command has been implemented and compiled, but it has not yet been executed in the user Rhino 9 session. After it succeeds, verify exact method overloads, nested MOp enumeration, and moving an operation into an existing MOp Set on a copy of a CAM job.
- Do not automatically invoke a postprocessor.
