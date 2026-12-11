# Supercooled automatic fallback for Moono’s Fetch checks by pile

**Implementation plan for review · 9 December 2026 · Revised 10 December 2026 · Issue #18.**
The maintainer selected automatic fallback.
A player should be able to leave **Fetch checks by pile** enabled, launch ONI, load a colony and use Delivery Temperature Limit (Supercooled).
Moono should yield pickup grouping for the session, and Supercooled should enforce saved limits through Klei’s original pickup routine.
[Issue #18](https://github.com/MaksymShostak/oxygen-not-included/issues/18)

The proposed route under HISEW dev.48 is **R2**.
A mistaken admission can hide eligible deliveries.
A mistaken refusal can leave a colony running without temperature enforcement.
On 10 December the maintainer approved the current stable pair as the release target, member-anchored behavioral recognition of later Moono builds without a hard-coded runtime ONI build allowlist, Moono-scoped five-binding readback, `DiagnosticBuffer`-only reporting (`SchemaVersion = 2`), colony-notification deferral on `--load-save` if reproduced, operator-run Moono qualification outside `tools/oni-mod-pipeline`, and updating `minimumSupportedBuild` plus the Workshop listing and `README.md` during release preparation.
Paired gameplay qualification and release acceptance remain outstanding.

**Implementation base.**
Start from the contracts at `4cbd27ce04b6d706af670d13d4081032c7f680f6`.
Commit `97d08ea` added Grip support and contained startup failures.
Commit `ed98336` added checks for patches on the veto itself and warnings for refused game loads.
Commit `4cbd27c` retained warnings until ONI accepted them.
The Grip review recorded 221 passing targeted tests and a successful installed Harmony probe at that revision.
These establish the regression baseline.
Moono’s first-update ordering, combined delivery behavior and live warning presentation still need direct evidence.

## What happened and what changes

The reporter ran ONI `U60-764961-SCRPAN` with Moono `v2026.12.01.01`.
Line 10 of the attached log shows the tweak enabled.
Lines 3297–3305 identify the loaded Workshop copy of Grip Now Included (`3664750796`, `ItemDropPrevention`, version `1.2.0`).
Line 4006 identifies Moono’s `FetchByCell.GroupPre` on `FetchManager.FetchablesByPrefabId.UpdatePickups`.
Supercooled rejected this prefix in `OnAllModsLoaded`, before installing its pickup patches.
Line 4021 records enforcement being disabled.
Lines 6623–6626 show the error dialog requesting exit in that launch.
The log identifies the Supercooled Workshop item but leaves the exact installed DLL version unresolved.
With the current failure handling, the same refusal can leave the menu usable and enforcement off.
Check the diagnostic codes, the authorized session and what the duplicant actually delivers.
[Original Player.log](https://github.com/user-attachments/files/35686923/Player.log)

Moono checks for other mods’ patches on its **first outer** `FetchManager.UpdatePickups` call.
Supercooled installs five patches for `klei-pickup-temperature-grouping`: `UpdatePickupsPrefix`, `UpdatePickupsTranspiler`, `UpdatePickupsPostfix` and `UpdatePickupsFinalizer` on the **inner** `FetchablesByPrefabId.UpdatePickups`, plus `PickupComparerTranspiler` on `FetchManager.PickupComparerIncludingPriority.Compare`.
Moono’s `ForeignPatches.Find` checks `Finalizers`, `Prefixes`, `Transpilers`, `InnerPrefixes`, `InnerPostfixes` and `Postfixes` in that order, so on the reviewed builds it matches `UpdatePickupsFinalizer` first.
If it sees any qualifying patch on a watched target, Moono selects `Off` for pickup grouping for the rest of the process.
Its prefix stays registered and lets Klei run.
The reporter also has Waste Not, Want Not and No Manual Delivery on watched methods (log lines 6687–6691).
Either is an independent reason for Moono to yield.
Those overlap listings predict a decision.
They do not record a completed fetch update.
[Moono’s compatibility notes](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/docs/tweaks/fetch-by-cell.md#L30-L45) · [Decision and prefix](https://github.com/tigin-backwards/oni-moono/blob/e8c970b7c358d1ce63da0d32f48b8f66547d61f5/src/OniMoono.GameTweaks/FetchByCell.cs#L248-L362)

Fix the collision in Supercooled.
Moono owns its switch and the decision to yield.
Klei runs its pickup update with Supercooled’s temperature grouping.
Grip independently retains its direct-delivery veto.
The scope excludes active Moono pile acceleration, changes to either external product, a new warning system and certification of the entire mod list.

## Acceptance contract

| Requirement                   | Observable acceptance                                                                                                                                                                                                                                                              |
| ----------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| REQ-01 · Startup              | AC-01. In a qualified game/Moono pair, the enabled tweak and Supercooled reach a usable menu and colony with enforcement active. The first actual fetch update takes the Klei path. The player’s tweak selection remains enabled.                                                  |
| REQ-02 · Authority            | AC-02. Only a recognized Moono prefix whose original-path behavior is proved can pass. An already-active replacement, unreadable evidence or an additional unapproved skipping prefix retains the existing rejection. The solo and tweak-disabled controls take the ordinary path. |
| REQ-03 · Gameplay             | AC-03. A bounded destination receives the eligible item while an otherwise comparable out-of-range item is available. The same saved bounds govern a fresh delivery after reload.                                                                                                  |
| REQ-04 · Failure and recovery | AC-04. A refusal leaves enforcement off for the correct scope, preserves foreign registrations and warns the affected player without triggering ONI’s crash dialog. Test against copies and retain the untouched original save.                                                    |
| REQ-05 · Grip coexistence     | AC-05. With Grip 1.2.0 present, a Grip-blocked item stays blocked. An ordinary eligible item reaches the destination and an out-of-range item fails Supercooled’s check. An unsafe prefix on either target causes refusal even when the other check passes.                        |
| REQ-06 · Later Moono builds   | AC-06. On a qualified ONI build, a rebuilt Moono assembly with unchanged, verifiable fallback behavior and startup ordering passes the same live authority checks. A build with changed decision timing or unreadable evidence is refused.                                         |

Use independently measured temperatures, configured bounds, item identities, veto state and native deposit events as the oracle.
For example, stage an out-of-range 80 °C piece of copper ore strictly closer (lower `PathCost`) to the duplicant than a separate, insulated 20 °C piece with the same material, tags and priority under a 30 °C maximum.
Because unpatched Klei grouping or an active `FetchByCell` suppresses the farther piece behind the closer hot piece, only yielded Moono with Supercooled temperature grouping preserves and delivers the cooler piece.
A same-cell tie, a menu screenshot, a lack of exceptions or an idle bin proves little about candidate grouping.
[Temperature grouping semantics](../specs/2026-08-29-delivery-temperature-limit-performance-rewrite-design.md#144-comparator-and-suppression-semantics)

**Purpose anchor (`OUT-01`).**
Players running ONI under Moono with **Fetch checks by pile** enabled (alone or with Grip 1.2.0) should keep active temperature-limited deliveries without manual tweak toggling.
The guardrail is strict fail-closed authority: never trade delivery correctness, foreign-patch preservation or refusal safety for startup convenience.

| Quality scenario                 | Stimulus and observable response                                                                                                                                                                                                                               |
| -------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| QA-01 · Startup ordering         | Cold launch with Moono’s tweak enabled and Supercooled installed registers Supercooled’s five pickup-grouping patches while Moono remains `Unchecked` and `active == false`, before any outer `FetchManager.UpdatePickups` runs.                               |
| QA-02 · Exact refusal            | An unproved, mutated, patched, duplicate or `On`/`active == true` Moono state, or an extra unapproved skipping prefix on either target, fails closed at the owning boundary (launch or single `Game`) and reports the failing target.                          |
| QA-03 · Interrupted installation | An exception after a Harmony registry side effect or a failed post-install readback compensates only positively identified attempt-owned entries with per-entry isolation, preserves foreign and ambiguous pre-existing registrations, and withholds the plan. |
| QA-04 · Player outcome           | In a disposable colony with a strictly closer hot out-of-range item and a farther cold in-range item, the duplicant delivers the cold item, preserves saved bounds across reload and incurs no hot-path Moono reflection or logging.                           |

## Design and ownership

### DEC-01 · Recognize the host through the live patch

Keep the Klei pickup implementation selected.
Start from Harmony’s registration on `FetchManager.FetchablesByPrefabId.UpdatePickups(Navigator, int)`.
Match the owner `OniMoono.Host.GameTweaks.fetch-by-cell` and the static Boolean method `OniMoono.GameTweaks.FetchByCell.GroupPre`.
The reviewed prefix takes the group instance, navigator, worker index and Harmony’s Boolean `__runOriginal`.
`GroupPre` gates on `private static bool active` (`if (!active || !__runOriginal) return true;`) and never reads `state` directly.
`ManagerPre` clears `active`, calls `Check()` when `state == State.Unchecked`, returns early unless `state == State.On`, and sets `active = true` only at the end.
Use the loaded module and method identities to locate the effective implementation, including its outer `ManagerPre` and `ManagerPost`, one-time `Check`, `state`, `active` and inactive path.
Record the release artifact digest, version and module ID strictly for provenance and diagnostics.
Always run behavioral inspection of the loaded implementation unconditionally regardless of version, digest or module ID, never as a catalog fast-path that skips inspection.
Verify the effective code wherever a runtime transformation could change the decision.
Moono is the host (`OniMoono.Host`), loading `OniMoono.GameTweaks.dll` from its own folder while rewriting `Assembly-CSharp.dll` via `AssemblyPolicy` and mod assemblies via `ModAccess`.
Resolve Moono from the live registration, and tolerate non-skipping sibling Moono patches on `FetchManager.UpdatePickups` and `FetchablesByPrefabId.UpdatePickups` (`FastOffsetTables`, `ManagerPost`, `GroupPost` and `ONI_FETCH_STATS=1`’s `StatsMainPre`/`StatsItemPre`).
Reserve the existing active `KMod.Mod` lookup for installed mods such as Grip and FastTrack.
Record priority for diagnosis and establish ordering from the lifecycle.
Harmony’s registry detects Harmony patches on proof methods, while static IL inspection of `OniMoono.GameTweaks` cannot observe non-Harmony native or MonoMod detours or reflection calls from `OniMoono.Host`.
Startup ordering therefore rests on ONI’s build lifecycle (`OnAllModsLoaded` before any `FetchManager.UpdatePickups`), `Check()` having `ManagerPre` as its sole caller in `FetchByCell`, and `state == Unchecked` with `active == false` surviving both preflight and post-install readback.
A priority value, type name or launcher version alone cannot establish that ordering.
[Moono registration](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/src/OniMoono.GameTweaks/FetchByCell.cs#L201-L224) · [Supercooled installer](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs)

**Qualification matrix as of 10 December.**
Each row identifies an upstream target.
Qualification requires measuring the actual managed code and game build in the same process.

| ONI build | Moono release                                                                                                                     | Purpose                                                                                                                                                                                              |
| --------- | --------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `766861`  | [v2026.12.09.02](https://github.com/tigin-backwards/oni-moono/releases/tag/v2026.12.09.02)                                        | Required stable pair, both without Grip and with Grip 1.2.0, at revision [04e9833](https://github.com/tigin-backwards/oni-moono/blob/04e9833c7e3f2345bd7a710706ee905c7d96ada8/ci/game-content.json). |
| `766087`  | [v2026.12.08.03](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/ci/game-content.json) | Historical comparison with the build used for Grip testing. Run when available.                                                                                                                      |
| `764961`  | [v2026.12.01.01](https://github.com/tigin-backwards/oni-moono/blob/e8c970b7c358d1ce63da0d32f48b8f66547d61f5/ci/game-content.json) | Historical regression target for #18. Run when available and retain the original failure log.                                                                                                        |

Release `v2026.12.09.02` (published 10 December) extends game fingerprints in the pickup code.
The one-time stand-down decision still applies.
Freeze the stable ONI/Moono pair and the Supercooled candidate for the qualification runs.
Record the exact pair and Grip status for every in-game result.
[Upstream change comparison](https://github.com/tigin-backwards/oni-moono/compare/v2026.12.08.03...v2026.12.09.02) · [Current pickup behavior](https://github.com/tigin-backwards/oni-moono/blob/04e9833c7e3f2345bd7a710706ee905c7d96ada8/src/OniMoono.GameTweaks/FetchByCell.cs#L248-L362)

**Release coverage.**
The current stable pair must pass SLICE-004 with the tweak enabled in two profiles, first with Supercooled alone and then with Grip 1.2.0 added.
Keep the existing retail release checks.
Unavailable December 1 or December 8 combinations leave their individual claims open and do not delay an otherwise qualified current release.

**Recognition across updates.**
At runtime, do not hard-code an ONI build-number allowlist in C#; admit Moono (`Off` or `Unchecked`) whenever Supercooled’s Klei signature/IL contracts and Moono’s live behavioral proof both pass, and treat “qualified ONI build” as the release and support-claim boundary (backed by setting `minimumSupportedBuild` in `mod_info.yaml` to the latest normal public ONI release tested against during release preparation).
Include behavioral recognition of later Moono builds in the first implementation as a **member-anchored structural proof** pinned to Moono’s current member roles (`FetchByCell`, `GroupPre`/`ManagerPre`/`ManagerPost`, `state`/`active`, `Check`, `ForeignPatches`, `ProbeRepairPolicy`, `ModOverlapsCore`) rather than name-independent semantic discovery.
Tolerate recompilation, version/digest/MVID drift, harmless IL/local-slot differences and iterator-vs-collection-builder layout on watched targets, while failing closed on renamed helpers or architectural rewrites (such as migrating `FetchByCell` to `ModStandDown`).
Split the behavioral proof into two concrete tiers:

1. **`Off` proof (required for both `Off` and `Unchecked`).**
   Verify `state` and `active` are `private static` on `FetchByCell`.
   Scan every method, static constructor and nested type in `FetchByCell` for `stsfld` and `ldsflda` targeting `state` or `active`.
   Prove `GroupPre` returns `true` whenever `!active`, and prove no method in `FetchByCell` can transition `state` out of `Off` or write `active = true` while `state` is not `On`.
   Verify live `active == false` and verify `GroupPre`, `ManagerPre` and `ManagerPost` have no live Harmony patches via `Harmony.GetPatchInfo`.
2. **`Unchecked` proof (additionally required for `Unchecked`).**
   Verify `Check()` is `private static` and called only from `ManagerPre` (attached to `FetchManager.UpdatePickups`).
   Traverse `Check()`’s transitive call graph across `FetchByCell`’s compiler-generated iterator state machines (`GuardedUpdate` and `GuardedCell` `MoveNext`) or collection builders, `FetchByCell.Foreign`, `ForeignPatches.Find` (both overloads) and `First`, `ProbeRepairPolicy.Counts`, and `ModOverlapsCore.IsForeign` (both overloads) and `IsOurs`.
   Prove that at least one target Supercooled patches (`FetchablesByPrefabId.UpdatePickups` or `PickupComparerIncludingPriority.Compare`) is inspected with a `GuardedKinds` that counts Supercooled’s verified registered patch kind(s).
   Prove that `ModOverlapsCore.IsForeign` counts `MaksymShostak.DeliveryTemperatureLimit` against the live `ignored` set, that finding a foreign patch writes `State.Off` without setting `active = true`, and that no method in that transitive proof chain has a live Harmony patch.

A preserved `GroupPre` body alone cannot establish when another method calls `Check`, whether another method writes `active`, or whether `GuardedUpdate`/`GuardedCell` still include Supercooled’s targets.
Evaluate a new host in a fresh process.
On save reload, revalidate the live identity, state, `active` and registrations against the plan installed at startup.
A changed ONI build needs its own lifecycle qualification.
If the behavior or ordering is ambiguous, retain the refusal and warning in DEC-04.
Describe a successor admitted by these checks as recognized at runtime.
Name a specific pairing as tested in-game only when its own recorded run passed.

Reuse Harmony’s active registrations and Moono’s documented stand-down behavior.
Moono’s `ForeignPatches.Find` observes patches and `ModOverlapsCore.IsForeign` determines which owners count.
Neither requests a state transition.
For the pending path, verify that Moono counts Supercooled’s actual owner, `MaksymShostak.DeliveryTemperatureLimit`, including its effective ignore list.
Read observations only from an identified implementation.
Leave the first decision to Moono.
This design needs no new package, compile-time Moono reference, state write or copy of Moono code.
Moono reserves rights to its source.
Use independently authored fixtures and keep installed binaries out of the repository and Workshop package.
[Foreign patch inspection](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/src/OniMoono.GameTweaks/ForeignPatches.cs#L12-L46) · [Owner policy](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/src/OniMoono.GameTweaks/ModOverlapsCore.cs#L62-L93) · [Upstream terms](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/README.md#license)

### DEC-02 · Admit one prefix under a specific condition

| Live observation on the selected Klei pickup target                                                                                                               | Decision                                                                                                                                                                            |
| ----------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Moono prefix absent, including an ordinary launch or a disabled tweak                                                                                             | Run the full existing authority check. Any other conflict still counts.                                                                                                             |
| Exact qualified prefix, full tweak latched `Off` and `active == false`, passing the `Off` proof                                                                   | Permit that registration alone. Klei runs while Moono keeps its prefix installed. The reason for `Off` may be another mod.                                                          |
| Exact qualified prefix, full tweak `Unchecked` and `active == false`, passing the `Unchecked` proof                                                               | Provisionally admit only when startup ordering is proved and Supercooled’s own watched patches will be visible to Moono before its first decision. Complete the readback in DEC-03. |
| Full tweak latched `On`, or `active == true`                                                                                                                      | Refuse. A later transpiler cannot make Moono repeat its one-time decision, and `active == true` means `GroupPre` can replace grouping.                                              |
| Fallback behavior or startup ordering unproved, conflicting registration duplicated (even identically) or ambiguous, or `state`/`active` unreadable or unexpected | Refuse that prefix through the ordinary authority check. A new Moono version with proved equivalence follows the `Off` or `Unchecked` row above.                                    |

Require **both** `state` (`Off` or `Unchecked`) and `active == false` — neither alone suffices.
Moono’s separate `worldState` controls unreachable-world pruning.
A single call that allows the original, an unset per-call `active` flag without `state`, `state == Off` with `active == true`, or an overlap report is insufficient to infer session-wide stand-down.
Preserve the full authority input.
In particular, if the exact Moono prefix and another Boolean replacement — or a second identical `GroupPre` registration — target `UpdatePickups`, the duplicate or extra registration must still fail, even under the same owner string.
[Authority requirement](../../mods/delivery-temperature-limit-supercooled/Source/GameplayActivation/Core/ExternalModIntegration/RuntimeAuthorityRequirement.cs) · [Authority verifier](../../mods/delivery-temperature-limit-supercooled/Source/HarmonyTranspilerInfrastructure/HarmonyPatchContractVerifier.cs)

**Use the shared verifier for two distinct decisions.**
`GripNowIncludedFetchCompatibility.FindVerifiedVeto` checks the active mod and assembly, exact target, owner, signature, original instructions and absence of patches on Grip’s own prefix.
On `FetchManager.IsFetchablePickup`, Grip may skip the original only to set the result to false.
The temperature postfix respects that refusal and checks pickups the game accepts.
Moono’s prefix can instead replace grouping.
Its admission requires proof that the original runs.
Keep `RuntimeAuthorityRequirement.VerifiedVeto` specific to vetoes.
`DeliveryTemperatureLimit.Tests.csproj` compiles `RuntimeAuthorityRequirement`, `ActiveHarmonyPrefixDescriptor`, `HarmonyPatchContractVerifier` and `DeliveryTemperatureRuntimePatchPlan` as pure BCL without `0Harmony.dll`, `Assembly-CSharp.dll` or `UnityEngine`.
Carry the Moono condition only on the Klei pickup requirement through a pure-BCL seam: an optional verified-yielding-prefix descriptor plus a pure-BCL live-revalidation delegate supplied by the Harmony-capable Moono inspector in `KleiImplementationAdapters`, with an explicit pre-install vs post-install verification mode on `DeliveryTemperatureRuntimePatchPlan`.
Share exact target, method and ordinal owner matching with `FindUnpermittedSkippingPrefix`, but enforce exact single-match counting (`matchCount > 1` rejects duplicate identical `GroupPre` descriptors rather than admitting both as per-element matching would).
Keep the full descriptor list available to the verifier.
[Grip inspector](../../mods/delivery-temperature-limit-supercooled/Source/KleiImplementationAdapters/GripNowIncludedFetchCompatibility.cs) · [Direct delivery](../../mods/delivery-temperature-limit-supercooled/Source/KleiImplementationAdapters/KleiDirectDeliveryEligibilityPatches.cs) · [Selected plan verifier](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchPlan.cs) · [Pure-BCL test project](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureLimit.Tests.csproj)

At startup, post-install readback and each new game-load decision, require a single matching Moono registration when claiming this exception.
Use the fresh `ActiveHarmonyPrefixDescriptor.IsPrefixMethodPatched` observation for `GroupPre`, and inspect `Harmony.GetPatchInfo` across all patch lists and owners for `GroupPre`, `ManagerPre`, `ManagerPost` and (for `Unchecked`) every method in `Check()`’s transitive proof chain.
Read the original callback IL directly and verify the terminal `Off` publication.
Require a unique loaded instance of the verified callback module, because Harmony resolves patch methods by MVID and metadata token.
Reject a patch on any proof method even when its original instructions and owner still match.
A missing Moono registration returns to the ordinary check.
Keep Grip’s veto proof and FastTrack selection independent; an active FastTrack replacement with enabled Moono `fetch-by-cell` remains intentionally refused by `VerifyExactOwnedReplacementAuthority` (fail-closed and out of scope until separately qualified).
[Prefix descriptor](../../mods/delivery-temperature-limit-supercooled/Source/GameplayActivation/Core/ExternalModIntegration/ActiveHarmonyPrefixDescriptor.cs) · [Klei grouping adapter](../../mods/delivery-temperature-limit-supercooled/Source/KleiImplementationAdapters/KleiPickupTemperatureGroupingPatches.cs)

### DEC-03 · Establish the installation and game-load boundaries

1. **Preflight.**
   Extend the selected Klei pickup requirement in the existing plan.
   One Moono-specific inspection supplies the evidence.
   The plan verifier remains the owner of the admission decision at startup (invoked in pre-install mode before Supercooled’s patches exist) and game load (invoked in post-install mode).
   Preserve the other selected requirements and all existing binding and IL checks.
   Apply the exception only to the exact group update.
   FastTrack’s replacement path keeps its existing exact-owner check and therefore intentionally refuses an enabled Moono `fetch-by-cell` prefix until separately qualified.
2. **Install and observe.**
   Use the current batch of Supercooled-owned patches.
   When Moono’s yielding prefix is observed/admitted at startup, before publishing the installed plan read back all five `klei-pickup-temperature-grouping` bindings (`UpdatePickupsPrefix`, `UpdatePickupsTranspiler`, `UpdatePickupsPostfix` and `UpdatePickupsFinalizer` on `FetchablesByPrefabId.UpdatePickups`, plus `PickupComparerTranspiler` on `PickupComparerIncludingPriority.Compare`) under `HarmonyOwner` from Harmony’s live patch lists, and verify that at least one read-back patch kind is counted by Moono’s verified `GuardedKinds` on a watched target.
   Keep ordinary non-Moono launches strictly unchanged (no five-binding readback when Moono’s yielding prefix was absent at startup).
   The existing prefix snapshot cannot establish this.
   Recheck Moono’s live identity, `active == false`, `state` (`Off` or `Unchecked`, never `On`), live `ignored` set and absence of Harmony patches on all proof methods via the plan verifier’s post-install mode.
   An installation-wide lock owned by Supercooled does not serialize Moono.
   The `Unchecked` path requires evidence that a first check cannot already be in progress or overtake registration.
   A later fetch must see the qualifying patch.
   If that ordering cannot be established, retain rejection for `Unchecked`.
3. **Handle partial failure.**
   Put post-install readback inside the boundary that can compensate this attempt’s registrations.
   Record each attempted addition before calling Harmony.
   In Harmony 2.4.2, `harmony.Unpatch(MethodBase, MethodInfo)` removes every registration on that target sharing `PatchMethod`, ignoring `harmony.Id` and registration multiplicity.
   Pre-existing registrations sharing a target method with distinct `PatchMethod`s are preserved safely by exact `(TargetMethod, PatchMethod)` rollback, whereas a pre-existing registration already sharing the exact `(TargetMethod, PatchMethod)` pair would be removed by `Unpatch`.
   Detect exact pre-existing `(TargetMethod, PatchMethod)` collisions before patching or treat them as ambiguous ownership: never call `Unpatch` on a pre-existing identical pair, report the residual and withhold the installed plan.
   A call that throws can leave a nested actor’s registration even when the publication version advances once.
   Require a returned, executing Harmony replacement before attributing a new publication to the registration call.
   Preserve registrations from a throwing call when ownership is ambiguous and compensate earlier additions that still match an attributed publication.
   Hold Harmony’s mutation, shared registry and detour monitors in order for the known installer path.
   Refuse an unpublished target before registering on it, since the current registry could describe an older wrapper.
   Before compensating a binding, match the exact owner, method, kind and ordering metadata.
   Require the same metadata publication and executing detour last attributed to this batch on the target.
   Advance that ownership evidence across a single verified publication from the batch’s own registration or removal.
   Preserve an identical-looking registration when its publication cannot be attributed to this batch.
   Compare the pre-call detour when metadata for an attempted binding disappears.
   Recognize an unresolved executable change as requiring a restart.
   A class unpatch reads the same registry.
   Holding the shared monitor from preflight through compensation keeps it from copying registrations that exist only during a failed attempt.
   If multiple Harmony copies or an unavailable monitor make exact ownership uncertain, withhold the plan and retain the unresolved registrations for restart.
   Isolate each entry in the rollback loop with its own `try`/`catch` so an unpatch error on one entry never leaks earlier entries or masks the original installation or readback cause; record any residual or rollback error alongside the original cause.
   Keep `FastTrackCoherentActivationContractTests` and `HarmonyRollbackProbe` aligned if `ApplyPreparedPatchesWithExactRollback`’s signature, single-unpatch-site structure or `TryStartAuthorizedGameSession` markers change.
   A process restart clears partial runtime state.
   An upstream decision already latched `Off` also lasts until restart.
   Keep Moono’s patches, state and player preference under Moono’s ownership.
4. **Before each new game session.**
   Use the existing `Game.OnPrefabInit` gate before `EnsureGameSession`.
   Capture one Harmony registry snapshot and run the plan verifier in post-install mode inside `TryStartAuthorizedGameSession`’s `try`/`catch (HarmonyPatchContractViolationException)` boundary so registry and Moono evidence refusals stay scoped to that `Game`.
   Hold the Harmony monitors through the selected Moono authority decision.
   In the Moono-scoped readback, verify publication of the executing inner `FetchablesByPrefabId.UpdatePickups` detour and match the comparer to the attributed installation publication.
   A class unpatch can replace either detour while the snapshot still contains the prior binding metadata.
   Moono’s four callbacks never target the comparer.
   A later comparer publication requires a restart to establish fresh authority.
   Refresh live identity, relevant registrations, `active == false`, `state` and live `ignored`.
   For launches where Moono’s yielding prefix was observed/admitted at startup, accept a previously proved choice with all five Supercooled pickup-grouping bindings still present and either latched `Off` or still awaiting a guaranteed first check (keeping ordinary non-Moono launches on their existing prefix-only check).
   As a lifecycle boundary (matching Klei’s existing `Game.OnPrefabInit` check), Supercooled verifies visibility and owner policy at `Game.OnPrefabInit` and cannot observe foreign unpatching occurring afterward (such as in `Game.OnSpawn`) before the first `FetchManager.UpdatePickups`.
   If Moono’s prefix has gone away, the complete ordinary Klei check and all five Supercooled pickup-grouping readbacks must pass; if that exact startup-verified prefix later reappears on a subsequent distinct `Game`, it must pass the full live `Off` or `Unchecked` proof again.
   A never-verified, changed, patched or extra replacement cannot inherit earlier permission.
   Keep new inspection failures that mean “cannot prove fallback” inside the scoped decision.
   An exception escaping to `GameOnPrefabInitPrefix` disables the whole launch.
   Repeated callbacks for the most recently evaluated `Game` reuse its cached result.
   A distinct game gets a fresh decision.
   [Game-load boundary](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureGameLoadAuthorityPatches.cs) · [Installer](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs)

Patch enumeration already scales with installed Harmony patches at these cold boundaries.
Reuse that snapshot and query the few specific registrations needed for readback.
Keep immutable build facts separate from per-load state.
Pickup workers, sorting, temperature changes and per-item eligibility must acquire no Moono reflection, I/O, locks or diagnostic work.

### DEC-04 · Preserve the player’s warning and recovery path

A successful fallback keeps temperature enforcement active.
Report its disposition in `DiagnosticBuffer` only at information level using stable codes (`DTL-MOONO-FETCH-BY-CELL-YIELDED` when observed `Off`, and `DTL-MOONO-FETCH-BY-CELL-FALLBACK-PREPARED` when provisionally admitted `Unchecked`), keeping `SupportReportLimits.SchemaVersion = 2` and `SupportRuntimeSnapshot.ExternalModIntegrations` unchanged (matching Grip’s lightweight footprint without adding a structured schema v3 host section), register those codes in `SupportReportingSourceBoundaryTests`, and leave the failure presenter idle.
Never include `Assembly.Location` or any Moono installation path in diagnostic or exception strings, because `KleiSupportReportSnapshotReader.CreateKnownPathRedactor` redacts only `<USER_PROFILE>`, `<ONI_DATA>` and `<ONI_INSTALLATION>`.
For a genuine refusal, retain error severity and the exception in the support report and use the existing nonfatal Unity log mirror.
The localized warning tells the player that limits are off and to copy the save before continuing.
Keep technical details in the log.
[Diagnostic mirror](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/DeliveryTemperatureSupportReporter.cs) · [Path redactor](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/KleiSupportReportSnapshotReader.cs) · [Diagnostic boundary tests](../../mods/delivery-temperature-limit-supercooled/Tests/SupportReporting/SupportReportingSourceBoundaryTests.cs) · [Player text](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimitStrings.cs)

| Boundary                                             | Required outcome                                                                                                                                                                                                                         |
| ---------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `OnAllModsLoaded` rejects the installation           | Preserve `DTL-GAMEPLAY-DISABLED` and `DTL-PATCH-TOPOLOGY-DEPENDENT-FAILED`. Disable enforcement for this launch. Offer one warning on the ready menu or carry it to a ready colony if the menu fails. Recovery requires a fresh process. |
| A subsequent game’s authority check refuses the load | Withhold that Supercooled session, record `DTL-GAME-LOAD-AUTHORITY-REJECTED` and queue a warning only for that `Game`. ONI may load the colony. A later distinct game can qualify without restarting.                                    |

Reuse `RuntimeFailureReporting` and `RuntimeFailureNotification` on the Unity thread.
Preserve a pending warning while UI prerequisites are missing or a notifier declines it.
Note that Moono’s launcher `--load-save` (`LoadSaveAtStart`) hooks `MainMenu.OnSpawn` to set `AutoResumeSaveFile` and immediately triggers `LoadingOverlay.Load(SaveLoader.LoadScene)`; because `ShowMenuWarning` currently returns `true` unconditionally, a frame tick during that transition can consume a launch warning on a menu about to unload.
Test `--load-save` failure handoff in SLICE-001 and SLICE-003; if warning loss is reproduced, guard `RuntimeFailureNotification` to skip `ShowMenuWarning` while `LoadingOverlay` is active so the pending launch warning automatically defers to the existing colony notification (`NotificationType.BadMinor`) with zero new `MainMenu` or auto-resume hooks.
A presentation exception suppresses repeat attempts on the failing surface.
Consume the warning only after a successful menu presentation or confirmation that the notification belongs to the intended notifier.
Test that another colony cannot consume a refused game’s warning, a failed menu can hand off a launch warning, and an idle frame allocates no presentation callback.
[Warning lifecycle](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/RuntimeFailureReporting.cs) · [Failure boundary tests](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureAssemblyContracts/RuntimeFailureBoundaryContractTests.cs)

## Implementation slices

**Process, boundaries and implementation discretion.**
The Moono yielding-prefix inspector is a deliberate read-only runtime-compatibility boundary adapter between two independent ongoing products, not an `NSH-01` compatibility shim or alias.
Under `DRY-01`, `DeliveryTemperatureRuntimePatchPlan` and `HarmonyPatchContractVerifier` remain the single authority for prefix admission across startup preflight, post-install readback and `Game.OnPrefabInit`.
Added or updated symbols, files and contract comments must follow `NAM-01` and `DOC-01` coherently across callers.
Linked repository paths are verified existing owners; private helper names, internal IL-scanner decomposition and proposed new test files remain implementation discretion within the pure-BCL and contract envelope.
Slices execute sequentially (`SLICE-001` discovery/characterization → `SLICE-002` `test-first` → `SLICE-003` `test-first` → `SLICE-004` live paired `alternative-verification`), except `SLICE-002` may begin once `SLICE-001` settles `Off` identity and evidence.
For `test-first` slices, observe behavioral RED on the pre-change baseline before implementing GREEN and retain adverse negative controls.
Per-slice commits, pushes and any configuration edits require explicit user authorization.

### SLICE-001 · Qualify the first-update contract

**REQ-01/02/06 · AC-01/02/06 · DEC-01/02 · QA-01, startup ordering.**
Qualify the current stable pair first.
Use the #18 trace as the original control and exercise available historical targets in separate processes.
In an isolated licensed player, record the ONI build, Moono release and actual managed module identity (binding trial provenance to on-disk file SHA-256 and `Assembly.Location` because Moono’s `ModAccess` load-time `Mono.Cecil` rewrites can alter a loaded mod’s in-memory `ModuleVersionId`), Supercooled build identity, live registrations, `active` and `state`.
Verify that all Supercooled Klei transpiler preflights and Grip 1.2.0’s 16-instruction `HasVetoBody` check still pass under Moono’s CoreCLR load-time IL rewrites (`AssemblyPolicy` and `ModAccess`), and confirm default-on sibling tweaks (`FastOffsetTables`) and `ONI_FETCH_STATS=1` do not disturb Supercooled’s anchors or authority checks.
Exercise Moono’s `--load-save` auto-resume path under a startup refusal to verify whether `RuntimeFailureNotification.ShowMenuWarning` preserves or drops the warning across the `MainMenu` to `LoadingOverlay` handoff.
Establish from the host lifecycle and a cold-launch trace the order of `OnAllModsLoaded`, installation, game initialization and the first outer fetch check.
Inspect which code can make that first call, including its thread.
Two successive observations of `Unchecked` alone cannot exclude an in-flight check.

#### Managed artifact findings

The official Moono Windows assemblies for `v2026.12.08.03` and `v2026.12.09.02` expose the same grouping prefix and guard structure under different managed DLL identities.

| Windows release  | `OniMoono.GameTweaks.dll` MVID         | SHA-256                                                            |
| ---------------- | -------------------------------------- | ------------------------------------------------------------------ |
| `v2026.12.08.03` | `849c846e-b945-435b-b3f5-e7178d1003af` | `3653f22a9f824c5fc5e873b752295167fa16429b5546ee497563e5027baca3dd` |
| `v2026.12.09.02` | `c5353c94-63b7-4455-b778-6e62e16b41ec` | `ae4f6cd0cacb8325cbff17471092ca2a019f725c94489377ad2e860c0d2e545c` |

In the newer assembly, the only direct call to `Check` is in `ManagerPre`, and `Check` is the only writer of the full tweak state.
The outer prefix and postfix write the per-call `active` field.
The inner prefix returns to Klei if it is inactive.
Bind the actual outer Harmony registrations as well as the inner prefix.
A new caller could move the first decision even when the inner prefix body is unchanged.
Use resolved instruction operands, control flow and the methods that own the guard to recognize an equivalent rebuilt module.
[Moono standalone grouping](https://github.com/tigin-backwards/oni-moono/blob/04e9833c7e3f2345bd7a710706ee905c7d96ada8/src/OniMoono.GameTweaks/FetchByCell.cs#L201-L362)

In the locally installed ONI `766087` assembly, `Global.Awake` dispatches all mod-load callbacks before colony initialization.
`Game.OnPrefabInit` initializes the fetch manager.
The ordinary outer pickup caller is `PickupableSensor.Update`, which gets that manager from `Game.Instance`.
Moono’s resume command enters through the main menu.
The host installs the tweak before startup.
The live ordering check must account for Moono’s rewritten game assembly and shared Harmony registry on the qualified build.
These observations support the existing startup and game-load boundaries.
A complete cold player trace and both required delivery runs on `766861` are outstanding.
The licensed game available in this checkout is the historical `766087` build.
[Moono loader ordering](https://github.com/tigin-backwards/oni-moono/blob/04e9833c7e3f2345bd7a710706ee905c7d96ada8/src/OniMoono.Host/ModLoaderInlining.cs#L9-L49) · [Menu resume](https://github.com/tigin-backwards/oni-moono/blob/04e9833c7e3f2345bd7a710706ee905c7d96ada8/src/OniMoono.GameTweaks/LoadSaveAtStart.cs#L8-L46)

The earlier run against installed `766087` failed the existing current-build contract with the reference catalog then set to `764025`.
The same check failed on the Grip baseline before the Moono edits.
Update release metadata against the qualified stable pair when that pair is available.

Use the unmodified Grip baseline to reproduce the authority refusal.
Expect the diagnostic and disabled enforcement to identify failure even if the menu opens.
In a separate diagnostic trial, establish how a known foreign patch causes Moono to yield.
Observe passively or at an unguarded location.
An observer attached to a watched method can itself cause stand-down.
Show that Moono’s grouping prefix stays registered and Klei’s original body executes.
Use a minimal Supercooled and Moono profile for the eventual product trial, with observation patches removed and other fallback triggers absent.
Require evidence that Supercooled itself is sufficient to trigger the guard.
Keep native logs and binary evidence private and record only the relevant identities and observations.

**Exit decision.**
A repeatable, ordered transition supplies the reference behavior for the pending path on that ONI build.
Document which effective instructions, called methods and lifecycle guarantees a later host must satisfy to reuse it, and which observations invalidate it.
A proved `Off` contract can advance independently.
If the managed module cannot be identified, Moono can decide early or concurrently, runtime patching changes the decisive methods, or Moono’s CoreCLR load-time IL rewrites (`AssemblyPolicy` or `ModAccess`) break an existing Supercooled Klei transpiler anchor or Grip 1.2.0’s `HasVetoBody` check, stop and withhold the affected case rather than weakening existing Klei or Grip verifiers.
Reassess that boundary with the maintainer.
An upstream change or an active pile adapter would require a separate design.
Evidence from an already-off process alone does not close #18.

### SLICE-002 · Admit a verified, already-yielded runtime

**Depends on SLICE-001’s identity and `Off` evidence · REQ-02/04/05/06 · AC-02/04/05/06 · DEC-01–04 · QA-02, exact refusal.**
Make the already-yielded case work through both the production installer and game-load verifier.
Use the actual method’s declaring assembly and a read-only inspector local to pickup grouping.
Keep the existing Klei worker bindings and original authority error path.
This increment demonstrates the narrow exception independently of startup timing.
The named Moono callback checks cover the inner grouping prefix and its outer dispatcher callbacks.
The released-host probe exercises the default companion tweaks and documented non-skipping siblings alongside that check.

Exercise the `Off`-proof decision matrix against a provenance-bound merged Supercooled assembly.
Use independently authored fixtures for missing, altered and duplicate prefix registrations, including **two identical `GroupPre` descriptors** under the same owner (testing exact single-match counting).
Also exercise two separately built fixture modules with different identities and the same verified fallback behavior.
On the qualified game contract, both must pass without a per-version catalog entry.
As `Off`-path adverse controls, require rejection even when the build presents the expected version string for: `active == true` while `state == Off`, non-private `state` or `active`, an extra `stsfld` or `ldsflda` write site in `FetchByCell` that can reset `state` or set `active = true` while `state` is not `On`, and a Harmony patch on `ManagerPre` or `ManagerPost` (as well as `GroupPre`).
Check the exact accepted prefix alongside a second skipping method of the same owner in either order.
Include ordinary ONI, tweak disabled, `On`, unavailable evidence, and an active FastTrack pickup replacement alongside enabled Moono `fetch-by-cell` (requiring refusal).
Replace the registered prefix with a different method between startup and game load and require a scoped refusal.
Exercise a behaviorally equivalent successor through fresh startup, where it can earn its own admission.
Add a combined case with both verified registrations present.
Independently invalidate Grip’s veto and Moono’s prefix, before startup and between startup and game load.
Include a patch on the prefix method itself, a different method with the same owner, and a change to `ManagerPre` or `ManagerPost`.
Require the correct failing target and DEC-04 scope in each case.
When a transient extra patch is removed, a distinct game can pass the original plan again.
The cached decision for the rejected game stands.
Use the existing installed-assembly fixture pattern for synthetic branches and the installed Harmony probe for live registration changes.
Keep pure-BCL files compiled by `DeliveryTemperatureLimit.Tests.csproj` free of Harmony and Klei references, and update all affected callers and source-contract tests: `FastTrackRuntimeAuthorityIntegrationInspectorTests`, `FastTrackCoherentActivationContractTests`, `InstalledGripFetchCompatibilityTests`, `DeliveryTemperatureRuntimePatchPlanTests`, `SupportReportingSourceBoundaryTests` and `HarmonyRollbackProbe`.
[Authority tests](../../mods/delivery-temperature-limit-supercooled/Tests/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchPlanTests.cs) · [Grip fixture](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledGripFetchCompatibilityTests.cs) · [Collector callers](../../mods/delivery-temperature-limit-supercooled/Tests/FastTrackCompatibility/FastTrackRuntimeAuthorityIntegrationInspectorTests.cs) · [Activation source contracts](../../mods/delivery-temperature-limit-supercooled/Tests/FastTrackCompatibility/FastTrackCoherentActivationContractTests.cs)

#### Review follow-up evidence

- Clean Moono removal leaves the installed pickup bindings eligible at a later boundary.
  The released-host probe uses the retained production plan and verifies the temperature eligibility of a request in the session that the game-load gate actually publishes.
  It exercises a newly registered outer skipping prefix after removal and checks that the gate leaves the admitted session in place and warns only the refused colony.
  [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs) · [Registry probe](../../tests/fixtures/MoonoRegistryProbe.cs)
- The observed-registration fixture supplies an unresolved postfix factory on each watched target.
  The verifier refuses it without invoking the factory.
  The ordinary warning test delivers the resulting warning only to the refused colony.
  [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs)
- The terminal decision tests accept harmless `nop` instructions and address-taking on a scratch local in the `On` path.
  They refuse address-taking on the decision local, a later state write or an incoming jump into the decision sequence.
  [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs)
- The receipt carries the SHA-256 of the candidate, Moono, Harmony and `Assembly-CSharp.dll` from handles held open across both probe lanes.
  The release receipt also binds the archive stream used for extraction and verifies that the extracted `OniMoono.GameTweaks.dll` matches the DLL passed to the stock lane.
  [Receipt script](../../tests/test_moono_registry.ps1)

#### Reproduced Harmony 2.4.2 findings

- **Comparer publication.**
  The native review of `a1000ca` reproduced a class unpatch between executable replacement and `PatchInfo` publication.
  The snapshot still showed all five bindings, but the live comparer skipped temperature classes and `HasPublishedWrapper` returned false.
  The repair makes that observation a scoped refusal while testing a fully published comparer as the positive control.
  The installed-assembly fixture supplies both observations with the same binding metadata after clean Moono removal.
  Confirm the actual paused game-load transition on the required player pair during player qualification.
  General wrapper replay requires a separate design decision.
  [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs)
- **Replacement ownership.**
  The native review of `a1000ca` reproduced removal and re-registration during failing readback with the same method, owner, kind, index and ordering.
  Harmony advanced the target’s `VersionCount` from 1 to 3, and the previous rollback removed the replacement.
  The stock probe reproduces the failure on `a1000ca` and checks that rollback preserves the replacement, reports that a restart is required and compensates an independently owned addition.
  It also checks that rollback compensates two proven additions sharing a target and preserves earlier and foreign registrations.
  [Rollback fixture](../../tests/fixtures/HarmonyRollbackProbe.cs)

#### Disposition of the native review of `17c9c15`

- **Inner pickup authority.**
  A verified, already-yielded Moono session should enforce temperature limits.
  A colony whose executing inner wrapper has no confirmed Harmony publication must receive the scoped warning and must have no session published for it.
  The regression supplies all five exact registration rows, varies each publication observation independently, and exercises the warning.
  The released-host probe retains the clean-removal control through the production game-load gate.
  [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs) · [Registry probe](../../tests/fixtures/MoonoRegistryProbe.cs)
- **Comparer consistency.**
  Harmony’s wrapper-to-original map is insufficient to pair the current serialized metadata with the executing comparer when two class unpatches publish out of order.
  Retain the comparer publication attributed to this install and require its exact metadata and detour at the game-load decision.
  The released-host probe retains the comparer registration while replacing its wrapper and expects a refusal.
  [Registry probe](../../tests/fixtures/MoonoRegistryProbe.cs)
- **Registration precondition.**
  Refuse a target whose executable replacement has yet to reach Harmony’s publication step.
  The rollback fixture attempts installation on an already interrupted target and requires its executable behavior and registry to remain as observed.
  [Rollback fixture](../../tests/fixtures/HarmonyRollbackProbe.cs)
- **Rollback ownership.**
  Require the replacement returned by a successful registration call to match the executing wrapper before recording its publication.
  The rollback fixture supplies a single nested publication before a throw and requires the ambiguous registration to survive with a restart diagnostic, while the verified earlier addition is removed.
  [Rollback fixture](../../tests/fixtures/HarmonyRollbackProbe.cs)
- **Loaded probe inputs.**
  Each managed child verifies the actual locations of the candidate, GameTweaks, game and Harmony assemblies against the pinned paths whose files the parent holds and hashes.
  A release dependency that shadows a pinned game or Harmony DLL causes the probe to fail.
  [Registry probe](../../tests/fixtures/MoonoRegistryProbe.cs) · [Receipt script](../../tests/test_moono_registry.ps1)
- **Hosted validation.** `17c9c15` has no hosted validation verdict.
  Validation is pending until the intended revision includes the workflow on public `main`, the pinned private build references are available to it, and the Supercooled job actually finishes on that SHA.
  [Repository testing policy](../../AGENTS.md)

#### Disposition of the native review of `298b575`

- **Open inner pickup authority decision.**
  Two class unpatches can publish the inner wrapper and registry metadata in different orders.
  The wrapper-to-original map can recognize either wrapper without identifying the matching registry publication.
  The current guard catches a replacement that has yet to be published.
  It cannot pair the active inner wrapper with the verified registrations after both publications complete.
  Clean Moono removal legitimately republishes the inner wrapper, so pinning the installation wrapper there would also refuse that supported case.
  Slice 002 remains open pending maintainer agreement on a narrowly scoped source of publication evidence.
  [Installer](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs)
- **Unpublished dispatcher or decision callback.**
  Capture publication evidence for the exact dispatcher and named callbacks under the same Harmony monitors.
  The dispatcher remains in scope after Moono removal, and the named callbacks are checked while the retained proof relies on them.
  The regression supplies incomplete detour evidence through the observed registry and requires the colony-scoped refusal.
  [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs)
- **Hosted probe startup and fixture isolation.**
  Resolve Harmony in the non-inlined probe path after the assembly resolver is active.
  Give the synthetic authority matrix an independent fixture module to avoid candidate-module collisions with parallel tests.
  The released-host probe continues to inspect the exact five production bindings.
  [Registry probe](../../tests/fixtures/MoonoRegistryProbe.cs) · [Installed tests](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledMoonoFetchCompatibilityTests.cs)
- **Hosted evidence pending.**
  GitHub reached the Supercooled job for `7582b42` and reported that the private reference feed lacked `766861.0.0`.
  This attempt stopped at reference acquisition, leaving runtime verification pending.
  [GitHub Actions attempt](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48766504372/job/149919633877)

#### Targeted publication observer approved after `bf41c89`

The published `bf41c89` checkpoint passed the required C# checks and the hosted Supercooled suite and both probes against the restored `766861.0.0` reference package.
For future package updates, verify that the consumer workflow can restore the private package and validate its digest before advancing the shared pin.
[Hosted Supercooled checks](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48787813282/job/149992786227) · [Required ONI checks](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48787782565/job/149997090480)

Observe Harmony's exact serialized metadata write and the replacement supplied to the same publication call.
Retain the pair only when the call completes and those bytes remain current.
At the game-load gate, compare the retained replacement to the applied detour while holding the registry and detour monitors.
The observer watches the inner pickup method and the five Supercooled callbacks.
A callback with no detour or metadata remains eligible, and verification of all five continues after Moono unregisters.

The released-host probe verifies enforcement through the production gate with Moono already `Off` and after clean removal.
It refuses a pair published out of order and an unpublished Supercooled callback, checks that the warning belongs only to the refused colony, and verifies that a matching replacement can authorize a subsequent game.
Keep `Unchecked` refused while Moono's decision callbacks remain installed.
Slice 002 remains open until the signed repair receives full-range Astra Max review and passes hosted checks on its published SHA.
[Registry probe](../../tests/fixtures/MoonoRegistryProbe.cs)

#### Full-range review of `ca86186`

The observer closes the pairing gap for the inner pickup method when it witnesses the write.
It cannot certify pre-existing inner or dispatcher wrappers.
Two class unpatches can install replacements A and B in that order, then publish B and A in the opposite order.
The executing replacement is B, the current registry bytes describe A, and the wrapper-to-original map contains both replacements.
This is possible on the pinned Harmony 2.4.2 and the current 2.4.3 class-unpatch paths.
[Harmony 2.4.2](https://raw.githubusercontent.com/pardeike/Harmony/v2.4.2.0/Harmony/Public/PatchClassProcessor.cs) · [Harmony 2.4.3](https://raw.githubusercontent.com/pardeike/Harmony/v2.4.3/Harmony/Public/PatchClassProcessor.cs)

The preferred source of authority is a matching receipt from the publisher, available from the first installation.
Moono's host installs its Harmony hooks before the typed tweaks, and `FetchByCell.Install` patches the dispatcher and inner pickup method during that host phase.
Moono also rebuilds dependents outside the regular patch processor, and copies some methods with no registry publication.
An upstream receipt or shared publication boundary must cover those rebuilds as well as regular Harmony class and method patches.
The host must identify an unregistered copy explicitly before the consumer can use it as evidence.
Supercooled should consume completed, matching records and refuse cases whose startup provenance is unavailable.
Requiring a receipt from the current late observer would also refuse healthy already-patched `Off` sessions.
[Moono host startup](https://raw.githubusercontent.com/tigin-backwards/oni-moono/v2026.12.09.02/src/OniMoono.Host/Program.cs) · [FetchByCell installation](https://raw.githubusercontent.com/tigin-backwards/oni-moono/v2026.12.09.02/src/OniMoono.GameTweaks/FetchByCell.cs) · [Moono dependent rebuilds](https://raw.githubusercontent.com/tigin-backwards/oni-moono/v2026.12.09.02/src/OniMoono.Host/PatchDependents.cs)

A separate opt-in launch helper built in this repository could receive CoreCLR's startup callback before Moono's entry point.
It would have to attest the shipping Harmony assembly as it loads, record publications before the first typed tweak, and define explicit evidence for Moono's unregistered copies.
This route needs qualification on the pinned Moono release and changes how players launch it.
A normal mod-only install needs publication evidence from the host or Harmony itself.
[.NET host startup hook](https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md) · [Moono assembly preload](https://raw.githubusercontent.com/tigin-backwards/oni-moono/v2026.12.09.02/src/OniMoono.Host/AssemblyPolicy.cs)

The narrow follow-up refuses a previously detoured Supercooled transpiler until a fresh process, since restoring it does not repair wrappers it already emitted.
It checks every method inspected for Moono state writes and refuses a generic prefix return when its closed type is unresolved.
The hosted job retains the regression TRX when produced on success or failure, with the artifact path limited to the test report.
The startup authority decision, a clean full-range review, and hosted validation of a reviewed repair remain open.

#### Standard-install publisher contract V2

Option A is selected.
Supercooled consumes the host's receipt table and verifies protected targets before any Moono-dependent registration and again through the game-load gate.
The standalone Moono release `v2026.12.09.02` has no such contract and must refuse the recognized grouping exception.
[Key Design Decision](2026-12-11-moono-publication-evidence-key-design-decision.md)

A compatible Moono host should expose these static readonly fields on `OniMoono.Host.PickupPublicationReceiptsV2` in its loaded `OniMoono` assembly, beside `OniMoono.GameTweaks`.

| Field                        | Type                                                                       | Meaning                                                                                                                                   |
| ---------------------------- | -------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------- |
| `RegistryState`              | `Dictionary<MethodBase, byte[]>`                                           | The exact `HarmonySharedState.state` dictionary for the same Harmony runtime. Its monitor guards the receipt table.                       |
| `Completed`                  | `Dictionary<MethodBase, (byte[]? Metadata, MethodInfo Replacement)>`       | Latest evidenced publication by original method. Preserve the exact bytes stored in `RegistryState` and the matching applied replacement. |
| `EffectiveDecisionCallbacks` | `Dictionary<MethodBase, (MethodInfo Replacement, MethodInfo[] Callbacks)>` | Decision callbacks resolved during emission of the applied replacement. An empty array records that the replacement has none.             |

1. Initialize the tables before the first relevant installation.
   Record a publication after the wrapper and registry update complete, while the entry still contains that publication's exact byte array.
2. Cover existing targets Supercooled will rebuild, the dispatcher and inner pickup method, the inspected Moono callbacks, and all five Supercooled callbacks.
   Include subsequent method and class patches, removals and Moono dependent rebuilds.
3. Use a null metadata value only to attest a completed original-code copy with no registry row.
   A missing key supplies no evidence for a detoured method.
4. Record the effective Harmony registration methods for `Check`, `ManagerPre`, `ManagerPost`, `GroupPre`, and `GroupPost` when Harmony emits a replacement.
   Include callbacks returned by factories during normal emission and bind the list to that exact replacement.
   Cover every active Harmony detour while the fallback depends on Moono's decision, including replacements with an empty callback list.
   The contract concerns effective Harmony registrations and does not attest arbitrary managed call graphs.

The consumer compares mutation receipts with the registry and applied detour under Harmony's existing locks.
It checks where the decision callbacks were placed using the current applied replacements, so stale metadata on an unrelated target cannot hide a factory returning `Check`.
The hosted fixture starts a simulated publisher before Moono registers its tweaks.
One process uses the pinned release as the negative publisher control.
A separate process gives the fixture publisher the actual `OniMoono` assembly identity and calls the production topology-dependent installer.
Successful hosted cases qualify consumer behavior with those fixture publishers.
Player compatibility still requires a Moono build that publishes the contract during its normal startup.
[Fixture publisher](../../tests/fixtures/MoonoPublicationReceiptFixture.cs) · [Receipt consumer](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/MoonoPickupPublicationReceipts.cs)

#### Full-range review of c174470

- Register the pinned TRX upload action in the central catalog and keep one topology-dependent patch application call with optional Moono readback.
- When the Moono host is loaded, verify a pre-existing inner pickup publication before treating the absence of `GroupPre` as evidence for ordinary Klei.
  A genuinely unpatched inner target needs no receipt.
  Early installation can use an available publisher to verify an original-code copy with no registry row.
- Require matching receipts before attributing or confirming a rollback publication.
  The hosted probe leaves the nested comparer wrapper executing while the outer unpatch publishes different registry bytes and expects a restart-required residual.
- Check the observed detours of closed generic proof methods.
  Treat generic factory signatures as unresolved after readback and refuse unresolved factories while still depending on Moono's `Off` decision.
  The fixture verifies that clean removal can recover and that the released host without a publisher cannot authorize a game load.
- Keep the retail finding open for Slice 004.
  The `766861.0.0` managed reference package and the `766861` support floor are already published.
  The `proto-current` save was produced by ONI `764961`.
  Collect a genuine `766861` fixture and update its pinned bytes, digest and producer metadata during licensed player qualification.
  The existing retail same-build proof still applies.
  [Retail fixture manifest](../../tests/fixtures/retail-player/manifest.json)

#### Full-range review of 5a7e3ef

- Require a verified publication before rebuilding a pre-patched target even during early installation under Moono.
  Confirm each required registration, including the game-load hook, before publishing the installed plan.
  Refuse ambiguous existing callback modules before rebuilding their targets.
- Verify the inner pickup publication for both Klei and FastTrack when Moono is loaded and `GroupPre` is absent from the registry.
  Recheck that absence at the next colony load.
  Verify the executing Grip veto when using it in a receipt-backed plan.
- Refuse watched transpiler factories before reading original pickup instructions.
  Match Moono's callback parameter types exactly and treat expected unreadable Harmony metadata as a warning for the affected colony.
  A clean-copy fixture receipt must match the replacement still applied when the receipt is recorded.
- **Publisher decision raised by the review.**
  A reversed publication on `IsFetchablePickup` could leave an off-target postfix calling Moono's `Check` after the current metadata no longer lists it.
  A receipt for `Check` verifies the body but cannot establish who calls it.
  The five pickup checks do not establish this absence.
  The maintainer approved the V2 extension to cover effective decision-callback placements.
- **Positive installation proof raised by the review.**
  The pinned Moono release is the negative control.
  The positive managed probe uses a fixture publisher with the released runtime and calls the production game-load gate.
  The separate compatible-identity fixture exercises production discovery and installation when run on GitHub-hosted Windows.
  Delivery remains pending until this probe passes on the exact candidate revision.

#### Full-range review of f8dbaeb

- Match receipt-less final readback to the batch's saved publication.
  The rollback fixture models a later registration leaving different code executing for an earlier callback while the metadata still lists the earlier binding.
- Recheck prefix authority before publishing a plan that depends on `GroupPre` being absent.
  Check the trusted Grip module again when its veto is used, and check surviving callback modules before rebuilding during compensation.
- Keep wrong-type metadata failures scoped to the current colony.
  Use the Harmony instance bound to the code for read-only Klei preflight, while retaining the single-processor requirement for patching and runtime authority.
  Require the exact Klei dispatcher signature.
- Record null-metadata receipts only at an intentional copy site.
  Keep a negative control for an empty replacement that has yet to publish its registry state.
- The off-target placement decision and positive compatible-host installation proof remain open.
  Hosted validation awaits a reviewed revision that clears these gates.

#### Full-range review of 1eac38b and V2 implementation

- Verify the executing dispatcher and its prefix behavior on the Moono-hosted path that relies on `GroupPre` being absent.
  With V2 receipts, also require the effective placement records to confirm that this path has no active decision callback.
- Preserve the earlier publication when a registration returns null without touching the target.
  For an installation without publisher receipts, preserve the registration and report a restart when rollback would run through a modified Harmony removal path or execute an unverified surviving callback factory or transpiler.
- Refuse a modified Supercooled pickup transpiler before preflight calls it.
  Treat null Harmony registration entries as scoped unreadable evidence.
  A single generic parameter cannot fill both distinct slots of Harmony's factory signature.
- Apply the maintainer's approved V2 placement extension and retain a regression for the effective `Check` callback hidden by an out-of-order publication.
  The archived-runtime probe keeps the real host as the publisher-absence control and gives the compatible fixture its own process for production installation.

#### Full-range review of f82343c

- Give the compatible-host process a separate dependency layout.
  Its manifest resolves the fixture `OniMoono.dll` and the digest-verified pinned `OniMoono.GameTweaks.dll` beside it.
  The negative control uses the archived host in its own layout.
- Before rebuilding a receipt-backed target, refuse an unresolved factory or a surviving transpiler whose execution cannot be established.
  Require the exact removal path and compare the surviving registrations after a rollback operation.
- Recheck all selected Klei pickup bindings and their publications on the ordinary path when a compatible Moono host is present.
  Resolve dispatcher prefixes through the guarded Harmony metadata reader so unreadable evidence warns only the affected colony.

#### Full-range review of 9731b5b

- Recheck the inner transpiler set and retain the verified comparer publication for the compatible path that starts without `GroupPre`.
  Complete that path's five-binding readback before publishing the installed plan.
  Verify the Klei direct-pickup target independently of the presence of Grip's veto.
- Refuse factory-provided instructions before each selected original IL read.
  Refuse an altered incoming transpiler before it can fire and reject an unresolved closed generic callback before rebuilding from its registry entry.
- Verify the processor-creation method before unpatching.
  Preserve the affected registration for restart when the target has surviving inner-patch destinations that exact rollback cannot verify.

#### Full-range review of 81be51f

- Verify the same set of dispatcher transpilers observed at installation.
  The known offset-table callback can remain across clean Moono removal.
  A later unverified dispatcher transpiler must refuse only the affected colony.
- Run selected transpiler preflights through the guarded instruction reader and verify the actual callback before invoking it.
  Update both source-contract assertions to name the guarded path.
- Refuse a receipt-backed rebuild when Harmony cannot establish the destinations of surviving inner patches.
  Verify the patch processor constructor before rollback and translate unreadable placement detours into a scoped authority refusal.
- **Open scope decision.**
  A valid V2 receipt for direct pickup can describe a wrapper from which the separate `IsFetchablePickupPostfix` was removed.
  Rechecking that binding requires expanding the five-binding Slice 002 scope.
  Keep publication and hosted validation pending the maintainer's decision and a clear review of the resulting candidate.

### SLICE-003 · Complete automatic fallback on a normal cold start

**Depends on SLICE-002 and SLICE-001’s ordering evidence · REQ-01/02/04/06 · AC-01/02/04/06 · DEC-02–04 · QA-03, interrupted installation.**
The managed `Off` proof leaves this slice open.
Until the ordering obligation can be verified in the player, keep the ordinary refusal for `Unchecked`.
Carry a qualified `Unchecked` launch through preflight, exact registration, five-binding pickup-grouping readback, session publication and Moono’s first actual check.
Reuse the local support reporter in `DiagnosticBuffer` (`DTL-MOONO-FETCH-BY-CELL-FALLBACK-PREPARED` while `Unchecked` and `DTL-MOONO-FETCH-BY-CELL-YIELDED` when observed `Off`), registered in `SupportReportingSourceBoundaryTests`.
Moono’s first-check log or a later cold-boundary observation of `Off` establishes actual stand-down.
Preserve existing error diagnostics for genuine refusals.
As `Unchecked`-path adverse controls, keep `GroupPre`’s body and signature intact while: adding an earlier caller to `Check()` (such as in `Install` or `Game.OnPrefabInit`), dropping `UpdatePickups` from `GuardedUpdate`’s iterator, narrowing `GuardedKinds` so Supercooled’s registered patch kinds no longer count, patching a transitive helper (`Check`, `ForeignPatches.Find`, `ModOverlapsCore.IsForeign`), placing Supercooled’s owner in `ModOverlapsCore.ignored`, or removing any of Supercooled’s five pickup-grouping bindings before readback or game load.
Exercise a successor fixture on the `Unchecked` path through readback and game load, so a change in ordering cannot pass the startup verifier alone.
Keep support output bounded to lifecycle decisions, actual build, target and disposition.
Omit `Assembly.Location`, private paths and full mod lists.

Exercise a registration that throws after its registry side effect, a failed readback after the last registration, per-entry rollback isolation, and a pre-existing identical `(TargetMethod, PatchMethod)` ambiguity (reporting the residual without unpatching the pre-existing registration).
Verify remaining exact registrations, failed installation, absence of an authorized session, preservation of foreign and earlier independent patches, and a clean retry after process restart.
Cover any missing Supercooled pickup-grouping binding, an owner ignored by Moono, an unexpected `On` or `active == true` transition and a conflicting prefix added before a subsequent game load.
Verify warning scope, a declined notification followed by acceptance, and a new game after recovery.
Exercise the menu failure, Moono `--load-save` transition and colony handoff on a disposable profile.
A solo or tweak-disabled run must select the native path.
An enabled isolated run must show the first actual fetch leaving Moono `Off`, enforcement active and no failure warning or refusal code for this interaction.
[Installer and compensation owner](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs) · [Existing support reporter](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/DeliveryTemperatureSupportReporter.cs)

### SLICE-004 · Demonstrate deliveries and reload on the qualified build

**Depends on SLICE-003 · REQ-01–05 · AC-01–05 · DEC-01–04 · QA-04, player outcome.**
Use an isolated, disposable colony.
Stage an out-of-range hot item strictly closer (lower `PathCost`) to the duplicant than an in-range cold item in separate insulated cells with the same material, tags and priority, and observe a refusal attributable to Supercooled on the closer hot item.
Record both native pickup IDs, measured temperatures, strictly ordered path costs, destination bounds and a real delivery opportunity.
Witness the farther cold item delivered while the closer hot item remains available (avoiding same-cell ties where auto-merge, thermal equilibration or tie-breaking could yield a 50% false pass if Moono remained active).
Save, reload in the same process, check the restored bounds, then restage the materials and witness a new delivery.
An idle duplicant, same-cell tie, merged fixture items, heat equilibration across the bound or missing attribution makes that trial inconclusive.

Use fresh processes for the following comparisons because Moono keeps its decision across saves.
Bind each to the same merged Supercooled DLL and equivalent disposable fixtures.

1. **Controls.**
   Run standard ONI with Supercooled, then Moono with Supercooled and the tweak disabled.
   Establish the native delivery and reload results.
2. **Automatic fallback.**
   Enable the tweak with Supercooled alone.
   Retain Moono’s first-check message or direct state observation, evidence of native grouping, the attributed delivery and the restored bounds.
3. **Reported combination.**
   Add the actual Grip 1.2.0 mod.
   Repeat the first-fetch observation with the switch still enabled, Moono latched `Off`, `active == false`, Klei grouping active and no refusal for either integration.
   Confirm its loaded prefix still passes `HasVetoBody` under Moono’s CoreCLR `ModAccess` (already preflight-qualified in SLICE-001) and meets the veto contract live.
   Establish that a Grip-blocked, in-range pickup receives a Grip veto.
   Once Grip releases it, verify the temperature check and delivery.
   An unblocked hot pickup must still fail Supercooled’s limit.
   Repeat the cold delivery after reload.
   Record the active Grip module and distinguish its veto from a temperature refusal.
   A synthetic veto proves only the managed contract.
4. **Other triggers.**
   A separate run with Waste Not, Want Not or No Manual Delivery may credit that mod for stand-down.
   Treat the wider profile as supplemental.
   Identify the failing target if another integration prevents a run.

## Verification commands and release handoff

From the repository root, run the development build first and retain its exact `build-result.json` path and merged DLL digest.
Set `DELIVERY_TEMPERATURE_LIMIT_BUILD_RESULT_PATH` to that path for the standalone profile test and direct TUnit child processes.
For direct installed-assembly tests also supply `ONI_MANAGED_ASSEMBLY_DIRECTORY` for the matching game build.
The pipeline sets the Managed directory for its own tests.
Release preparation binds its own fresh build.
Retain the TRX and confirm the expected rows ran against the intended DLL.
Missing bindings, zero selected tests or skipped artifact cases leave the corresponding proof open.
The example TUnit filter is for one class after restore.
Repeat with the affected classes below, including the new Moono cases, or use the bound full profile result when it covers them.
[Development build and test procedure](../../tools/oni-mod-pipeline/manual/building-testing-and-installing-mods.md) · [Exact build binding](../../mods/delivery-temperature-limit-supercooled/Tests/OniModPipelineIntegration/PipelineProvenanceBoundAssemblyLocator.cs) · [Installed assembly loader](../../mods/delivery-temperature-limit-supercooled/Tests/OniModPipelineIntegration/InstalledModAssemblyContext.cs)

```text
npm run pipeline -- build --mod mods/delivery-temperature-limit-supercooled
npm run pipeline -- test --mod mods/delivery-temperature-limit-supercooled
dotnet test --project mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureLimit.Tests.csproj --configuration Release --no-restore -- --treenode-filter "/*/*/DeliveryTemperatureRuntimePatchPlanTests/*" --minimum-expected-tests 1 --report-trx --report-trx-filename authority.trx --results-directory <external-results-directory>
```

Use distinct result names for separate runs.
Verify these claims against the resulting rows.

- `DeliveryTemperatureRuntimePatchPlanTests` and `HarmonyPatchContractVerifierTests` cover selected targets, unknown skipping prefixes and the shared matching rule.
- `InstalledGripFetchCompatibilityTests` exercises the merged product against installed game types and an emitted Grip prefix.
  The proposed Moono cases add the state matrix, simultaneous registrations and rebuilt host fixtures with equivalent and changed behavior.
- `FastTrackRuntimeAuthorityIntegrationInspectorTests` and `FastTrackCoherentActivationContractTests` cover both collector refusals, capability selection and the order of game-load checks.
- `RuntimeFailureBoundaryContractTests` and `SupportReportingSourceBoundaryTests` cover handled logging, warning lifetime, recovery, allocation behavior, the `DTL-MOONO-FETCH-BY-CELL-*` diagnostic codes and path-privacy rules.
  Verify visible warning delivery separately in the player.

Run the ownership probe in a fresh Windows PowerShell 5.1 (Desktop CLR) process against the merged DLL and corresponding installed ONI Managed directory; CoreCLR Harmony behavior under Moono is verified separately in SLICE-001 and SLICE-003.
The existing probe checks preservation of prior registrations and detects a patch applied to a veto method and then removed.
Because a throwing transpiler leaves zero entries in Harmony 2.4.2, witness a throwing call with an observed registry side effect via a fixture post-patch throwing hook (or Harmony postfix on `Harmony.Patch`) or an internal test seam after `PatchInfo` mutation, and add controls for a failed final readback and pre-existing identical `(TargetMethod, PatchMethod)` ambiguity.
Compare the exact registry before and after each attempt.
[Probe fixture](../../tests/fixtures/HarmonyRollbackProbe.cs)

```text
powershell.exe -NoProfile -NonInteractive -File tests/test_harmony_rollback.ps1 -ModAssembly <merged-DLL> -ManagedDirectory <ONI-Managed>
```

Run the installed Moono registry probe in a separate process with the merged Supercooled DLL, actual ONI Managed directory and the official Moono managed DLL.
The probe uses an installed `Microsoft.NETCore.App 8.0` runtime for stock ONI Harmony, exercises the actual registered callbacks and verifies all five Klei bindings after seeding the yielded state.
The seed supplies the managed test’s starting condition.
The cold player trace establishes when Moono reaches that state on its own.

```text
powershell.exe -NoProfile -NonInteractive -File tests/test_moono_registry.ps1 -ModAssembly <merged-DLL> -ManagedDirectory <ONI-Managed> -MoonoAssembly <OniMoono.GameTweaks.dll>
```

Supply `-MoonoReleaseArchive <official-Windows-zip>` to exercise the shipped runtime, the default pickup-related tweaks and the non-skipping sibling callbacks in a separate managed process.

While the repository’s local testing hold is in force, run the Supercooled suite and both probe scripts only on GitHub-hosted Windows runners.
Use the opt-in `ONI checks` workflow against the published revision and bind the result to that revision’s commit and the probe receipts.
[Repository testing policy](../../AGENTS.md)

The retail qualification harness binds the product and QA companion assemblies.
Its standard receipt alone does not attest the Moono host, tweak setting or first-update decision.
Run the paired Moono and mixed Grip trials in SLICE-001 and SLICE-004 as a separate operator-run qualification protocol outside `tools/oni-mod-pipeline`, leaving `tools/oni-mod-pipeline` and the seven-check retail acceptance plan unchanged.
Bind each paired trial separately to the ONI player process running under Moono, its loaded managed module, effective tweak setting, ONI build, on-disk product SHA-256 and `Assembly.Location` (since Moono’s `ModAccess` load-time rewrites can alter in-memory `ModuleVersionId`), disposable fixture and post-shutdown log.
Use the same frozen product bytes when making a release claim.
During release preparation (requesting explicit maintainer approval before modifying `mod_info.yaml`), update `minimumSupportedBuild` in [mod_info.yaml](../../mods/delivery-temperature-limit-supercooled/mod_info.yaml) to the latest normal public ONI release tested against (currently `766861`).
Update [STEAM_DESCRIPTION.bbcode](../../mods/delivery-temperature-limit-supercooled/STEAM_DESCRIPTION.bbcode) and sync [README.md](../../mods/delivery-temperature-limit-supercooled/README.md) (`oni-mod-pipeline sync-readme`) to reflect the updated minimum supported build and add a concise, durable compatibility note for OniMoono’s **Fetch checks by pile** automatic fallback and Grip Now Included coexistence.
Record the exact exercised pair (`766861` + Moono `v2026.12.09.02` + Grip 1.2.0) and runtime recognition policy for later Moono builds in [STEAM_CHANGE_NOTES.bbcode](../../mods/delivery-temperature-limit-supercooled/STEAM_CHANGE_NOTES.bbcode).
For the current seven-check retail plan, prepare and install the immutable candidate, then collect and qualify its retail evidence.
Supply the same candidate and original private bundle to both `record-acceptance` and `verify-release` via `--candidate` and `--retail-evidence`.
The human Uploader handoff follows successful verification.
Keep the Moono and mixed Grip trials as separate compatibility evidence.
[Retail identity verifier](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SmokeRuntimeIdentity.cs) · [Release procedure](../../tools/oni-mod-pipeline/manual/preparing-releases.md)

**Review and rollout.**
An independent reviewer should challenge the successor recognition rule, patch identity, pending-to-off timing, compensation and per-load revalidation using the adverse controls.
Check for passing candidate-bound evidence from both required current-pair profiles and the existing retail route.
Record historical runs independently.
Report the versions exercised and the policy for later behaviorally recognized hosts separately.
Hold the candidate if a required profile loses an eligible pickup, accepts a forbidden delivery, leaves Moono active, or admits a host with unproved fallback behavior.
An inconclusive required trial must be repeated.
An unavailable historical pair carries no in-game verification claim.

**Recovery.**
If limits are off, protect the original colony save.
Use a copy before continuing.
A launch failure can prevent attachment of the components that store bounds, so saving over the original could erase them.
For a Moono conflict, disable **Fetch checks by pile**, restart and verify enforcement and saved bounds from an untouched copy.
For a game-load-only refusal, a distinct load can recover once the conflicting registration is gone.
A maintainer can withdraw the compatibility claim or prepare a corrected candidate through the existing release route.
Test earlier qualified artifacts in a fresh profile with the tweak disabled.
[Prefab component attachment](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimitedDeliveryTargetPrefabConfigurator.cs) · [Saved bounds](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimit.cs)

Saved data needs no migration or backfill.
Detection uses live patch registrations and runtime state.
Verification uses process-local environment inputs.
If implementation or subsequent release preparation needs a configuration edit, identify the exact file, setting and impact for the maintainer’s approval.
