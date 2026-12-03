# SaveMaps AI Handoff

Last updated: 2026-12-03  
Repository: [RimWorldLilly/SaveMaps](https://github.com/RimWorldLilly/SaveMaps)  
Target: RimWorld 1.7  
Package ID: `Mlie.SaveMaps` (RimWorld package IDs are matched case-insensitively)

## Read this first

This file is the working handoff for future AI-assisted maintenance. Before changing code, inspect the current branch and read this file together with the [RimWorldModBase AI work guide](https://github.com/RimWorldLilly/RimWorldModBase/blob/master/README.MD).

The repository URL supplied by the maintainer may use the historical account path `lilly1987/SaveMaps`; GitHub resolves it to the canonical repository above.

## Build environment and path rules

- The active project is `Source/LocationGeneration/LocationGeneration.csproj`.
- Target framework: `.NET 10 (net10.0)`.
- Run `build.bat` from the repository/mod root. It builds the active project and writes the assembly under `1.7/Assemblies/`.
- Keep the existing project/package-reference setup and relative paths. Do not add a PC-specific drive letter or absolute game path.
- For RimWorld 1.7, `Assembly-CSharp.dll` is in the RimWorld game root, not `RimWorldWin64_Data/Managed`.
- Use [RimWorldLib's Assembly-CSharp source](https://github.com/RimWorldLilly/RimWorldLib/tree/main/Assembly-CSharp) to verify internal API behavior. Check the actual project references as well.
- `Source/About.xml` is an old legacy metadata file. The active mod metadata is under `About/About.xml`; do not copy the legacy package ID into active metadata.

## Relevant code map

| File | Responsibility |
|---|---|
| `Source/LocationGeneration/Dialog_SaveMaps.cs` | In-game save/load dialog; calls the blueprint generation routine |
| `Source/LocationGeneration/SettlementGeneration.cs` | Reads blueprint XML with Scribe, clears/rebuilds map content, spawns pawns and things |
| `Source/LocationGeneration/BlueprintUtility.cs` | Serializes map data and generates preview images |
| `Source/LocationGeneration/MapComponentGeneration.cs` | Deferred generation and map-renderer recovery |
| `Source/LocationGeneration/HarmonyPatches/MapGenerator_GenerateMap.cs` | Applies configured presets during map generation |
| `Source/LocationGeneration/HarmonyPatches/SymbolResolver_Settlement_Resolve.cs` | Applies settlement presets during BaseGen |

## Incident notes: Scribe finalization

Observed error:
`Called FinalizeLoading() but current mode is Inactive`

The relevant RimWorld 1.7 implementation is `Verse/ScribeLoader.cs` in RimWorldLib:

- `InitLoading(path)` loads the XML and sets `Scribe.mode = LoadingVars`.
- `FinalizeLoading()` only proceeds when the mode is `LoadingVars`; otherwise it logs the observed error and returns.
- Successful finalization resolves cross-references and runs post-load initialization.
- `Scribe.ForceStop()` clears the loader's XML parent, cross-reference handler and post-load queue, and moves the loader to `Inactive`.

Therefore, the message at `FinalizeLoading()` is a symptom: the global Scribe session was already stopped or changed while one of the previous `Look/ExposeData` calls was running. The exact mod or serialized object that caused that state transition cannot be proven from the two supplied log excerpts alone.

The 1.7.6 implementation checks `Scribe.mode` after each top-level blueprint field (`Pawns`, `Buildings`, `Things`, `Terrains`, etc.) and reports the field where the session stopped. It aborts before calling `FinalizeLoading()` when the mode is no longer `LoadingVars`. The outer error path calls `Scribe.ForceStop()` only when this load successfully started its own session.

Map destruction for overwrite loads is delayed until after Scribe deserialization and finalization succeed. This prevents a failed/invalid blueprint read from clearing the current map first.

## Incident notes: MVCF pawn spawn exception

Observed stack:
`MVCF.VerbManager.RecalcSearchVerb()`  
`MVCF.PatchSets.PatchSet_IndependentVerbs.Postfix_Pawn_SpawnSetup`

The inspected upstream [MVCF VerbManager implementation](https://github.com/Vanilla-Expanded/VanillaExpandedFramework/blob/main/Source/MVCF/VerbManager.cs) dereferences `ManagedVerb.Verb` and `verb.verbProps` in `RecalcSearchVerb()` without null checks. The game-side [VerbTracker implementation](https://github.com/RimWorldLilly/RimWorldLib/blob/main/Assembly-CSharp/Verse/VerbTracker.cs) removes null verbs during `ResolvingCrossRefs`. This suggests a possible connection: when an earlier Scribe load is interrupted, cross-reference resolution may not run, leaving invalid verb references for MVCF. This is a plausible relationship, not a confirmed root cause.

SaveMaps must not add MVCF as a hard dependency or modify MVCF internals. Pawn spawning remains isolated per pawn. If a spawn Harmony postfix throws after the Pawn is registered on the map, the 1.7.6 code makes a best-effort despawn attempt and logs the Pawn ID/Def/position; it then continues loading the rest of the blueprint. Despawn cleanup can itself encounter third-party Harmony errors, so that secondary failure is logged and requires runtime verification.

## Validation checklist

1. Build using `build.bat` on a Windows machine with .NET SDK 10 and the normal RimWorld 1.7 reference packages.
2. Load a blueprint containing terrain/roofs only.
3. Load a blueprint containing buildings/items/plants but no Pawns.
4. Load a blueprint containing colonists and non-player Pawns with MVCF enabled.
5. Repeat with MVCF disabled to distinguish SaveMaps behavior from the external postfix.
6. Exercise overwrite mode with a malformed or incompatible blueprint. Confirm the existing map is preserved when deserialization fails before finalization.
7. Confirm the log names the precise blueprint section when Scribe becomes inactive and no redundant `FinalizeLoading() ... Inactive` warning is produced by SaveMaps.
8. Confirm a Pawn spawn failure does not prevent other Pawns, buildings, items, terrain, and roofs from loading.
9. Confirm the failed Pawn is not left partially spawned; inspect any cleanup failure log.
10. Confirm camera/map mesh recovery still runs after both successful and failed loads.

## Current verification limitation

The commit's source changes were reviewed against RimWorldLib's RimWorld 1.7 Scribe and VerbTracker source and the current MVCF source. The build was not run in the editing environment because the .NET SDK is not installed there. Do not report compilation or in-game validation as successful until a local build and runtime test have been completed.

## Maintenance rules

- Preserve the existing public `DoSettlementGeneration(...)` void method for binary compatibility. The dialog uses `TryDoSettlementGeneration(...)` to receive a success/failure result.
- Do not call `FinalizeLoading()` unless `Scribe.mode == LoadSaveMode.LoadingVars`.
- Do not spawn imported Pawns when blueprint deserialization/finalization has failed.
- Keep per-Pawn exception isolation; one invalid Pawn must not abort the remaining blueprint objects.
- Do not swallow load failure in the UI and display a success notification.
- Increment the 1.7.x patch version by 0.1 for each requested maintenance commit, keeping project, About metadata, manifest and changelog versions aligned.
- Follow `AI_POLICY.md`: AI-generated changes need human review and runtime testing.
