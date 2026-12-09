# Supercooled automatic fallback for Moono’s Fetch checks by pile

**Implementation plan for review · 9 December 2026 · Issue #18.**
The maintainer selected automatic fallback.
A player should be able to leave **Fetch checks by pile** enabled, launch ONI, load a colony and use Delivery Temperature Limit (Supercooled).
Moono should yield pickup grouping for the session, and Supercooled should enforce saved limits through Klei’s original pickup routine.
[Issue #18](https://github.com/MaksymShostak/oxygen-not-included/issues/18)

The proposed route under HISEW dev.48 is **R2**.
A mistaken admission could silently hide eligible deliveries, and a mistaken refusal can prevent the game from starting.
The requirements and proof below are a draft implementation baseline.
The maintainer owns acceptance and release.
Source inspection establishes the proposed mechanism.
Runtime qualification of the game, Moono and Supercooled together is outstanding.

## What happened and what changes

The reporter ran ONI `U60-764961-SCRPAN` with Moono `v2026.12.01.01`.
In the attached log, line 10 shows the tweak enabled.
Line 4006 identifies Moono’s `FetchByCell.GroupPre` on `FetchManager.FetchablesByPrefabId.UpdatePickups`.
Supercooled rejected this prefix in `OnAllModsLoaded`, before installing its pickup patches.
Line 4021 records disabled temperature enforcement and retained limits.
Lines 6623–6626 show the error dialog requesting process exit.
The log identifies the Workshop item but does not establish its exact DLL version.
[Original Player.log](https://github.com/user-attachments/files/35686923/Player.log)

Moono checks for other mods’ patches on its **first outer** `FetchManager.UpdatePickups` call.
Supercooled’s existing transpiler on the **inner** `FetchablesByPrefabId.UpdatePickups` is one of the patches Moono looks for.
If it sees a qualifying patch, Moono selects `Off` for pickup grouping for the rest of the process.
Its prefix stays registered and lets Klei run.
The reporter also has Waste Not, Want Not and No Manual Delivery on watched methods (log lines 6687–6691).
Either is an independent reason for Moono to yield.
Those overlap listings predict a decision.
They do not record a completed fetch update.
[Moono’s compatibility notes](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/docs/tweaks/fetch-by-cell.md#L30-L45) · [Decision and prefix](https://github.com/tigin-backwards/oni-moono/blob/e8c970b7c358d1ce63da0d32f48b8f66547d61f5/src/OniMoono.GameTweaks/FetchByCell.cs#L248-L362)

The change belongs in Supercooled.
Player settings, saved limits, the native temperature classifier, FastTrack selection and other mods’ authority checks keep their existing contracts.
Active Moono pile acceleration, changes to Moono, broad changes to error severity, and compatibility with every mod in the reporter’s profile are outside this fix.
The manual recovery remains turning off **Fetch checks by pile** and restarting.

## Acceptance contract

| Requirement                   | Observable acceptance                                                                                                                                                                                                                                                              |
| ----------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| REQ-01 · Startup              | AC-01. In a qualified game/Moono pair, the enabled tweak and Supercooled reach a usable menu and colony with enforcement active. The first actual fetch update takes the Klei path. The player’s tweak selection remains enabled.                                                  |
| REQ-02 · Authority            | AC-02. Only a recognized Moono prefix whose original-path behavior is proved can pass. An already-active replacement, unreadable evidence or an additional unapproved skipping prefix retains the existing rejection. The solo and tweak-disabled controls take the ordinary path. |
| REQ-03 · Gameplay             | AC-03. A bounded destination receives the eligible item while an otherwise comparable out-of-range item is available. The same saved bounds govern a fresh delivery after reload.                                                                                                  |
| REQ-04 · Failure and recovery | AC-04. Failed installation or revalidation publishes no new authorized game session. Evidence distinguishes prepared fallback, observed stand-down and refusal. A failed attempt preserves foreign patches and saved limits.                                                       |

Use the existing classifying and delivery behavior as the gameplay oracle.
For example, two separately identifiable pieces of copper ore at 20 °C and 80 °C with a 30 °C maximum must leave the cooler piece available to the destination.
A menu screenshot, a lack of exceptions or an idle bin proves little about candidate grouping.
[Temperature grouping semantics](../specs/2026-08-29-delivery-temperature-limit-performance-rewrite-design.md#144-comparator-and-suppression-semantics)

## Design and ownership

### DEC-01 · Recognize the host through the live patch

Keep the Klei pickup implementation selected.
Start from Harmony’s registration on `FetchManager.FetchablesByPrefabId.UpdatePickups(Navigator, int)`.
Match the owner `OniMoono.Host.GameTweaks.fetch-by-cell` and the static Boolean method `OniMoono.GameTweaks.FetchByCell.GroupPre`.
The reviewed prefix takes the group instance, navigator, worker index and Harmony’s Boolean `__runOriginal`.
Bind the live method, priority and declaring module to a qualified managed build and its outer `ManagerPre`, one-time `Check`, full-tweak `state` and inactive path.
Correlate a verified release artifact digest with loaded module and method identity.
Record any runtime transformation that affects the decision.
A launcher version, priority zero, a type-name match, or the presence of a Workshop mod cannot establish it alone.
Moono is the host.
FastTrack’s active `KMod.Mod` lookup serves a different deployment model.
[Moono registration](https://github.com/tigin-backwards/oni-moono/blob/390721d06f350716f556d704059a985f53f1aaeb/src/OniMoono.GameTweaks/FetchByCell.cs#L201-L224) · [Supercooled installer](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs)

The initial qualification targets are the reporter’s [1 December release](https://github.com/tigin-backwards/oni-moono/releases/tag/v2026.12.01.01) at `e8c970b7c358d1ce63da0d32f48b8f66547d61f5` and the [8 December stable release](https://github.com/tigin-backwards/oni-moono/releases/tag/v2026.12.08.03) at `390721d06f350716f556d704059a985f53f1aaeb`.
The latter shares its native Windows launcher with an earlier release.
Bind support to the loaded managed implementation and the game build actually exercised.
Source similarity selects candidates for testing.
Record unsupported or unavailable pairs individually.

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

| Live observation on the selected Klei pickup target                                                       | Decision                                                                                                                                                                          |
| --------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Moono prefix absent, including an ordinary launch or a disabled tweak                                     | Run the full existing authority check. Any other conflict still counts.                                                                                                           |
| Exact qualified prefix, full tweak latched `Off`                                                          | Permit that registration alone. Klei runs while Moono keeps its prefix installed. The reason for `Off` may be another mod.                                                        |
| Exact qualified prefix, full tweak `Unchecked`                                                            | Provisionally admit only when startup ordering is proved and Supercooled’s own watched patch will be visible to Moono before its first decision. Complete the readback in DEC-03. |
| Full tweak latched `On`                                                                                   | Refuse. A later transpiler cannot make Moono repeat its one-time decision.                                                                                                        |
| Unrecognized build, changed behavior, duplicate or ambiguous registration, unreadable or unexpected state | Retain the ordinary authority refusal for a conflicting prefix. Qualify new evidence before extending support.                                                                    |

Use the full tweak state.
Moono’s separate `worldState` controls unreachable-world pruning.
A single call that allows the original, an unset per-call `active` flag, or an overlap report is insufficient to infer session-wide stand-down.
Preserve the full authority input.
In particular, if the exact Moono prefix and another Boolean replacement both target `UpdatePickups`, the latter must still reach the existing validator and fail, even under the same owner string.
[Authority requirement](../../mods/delivery-temperature-limit-supercooled/Source/GameplayActivation/Core/ExternalModIntegration/RuntimeAuthorityRequirement.cs) · [Authority verifier](../../mods/delivery-temperature-limit-supercooled/Source/HarmonyTranspilerInfrastructure/HarmonyPatchContractVerifier.cs)

**Implementation base.**
This plan was inspected at `884c586a8c628cb00a61a0c73d09504a6101e87e` with concurrent working-tree changes for Grip Now Included.
Those changes introduce exact target/method/owner matching for a verified veto on `FetchManager.IsFetchablePickup`.
Apply HISEW’s DRY-01 rule by reusing exact-registration matching if present on the implementation base.
Keep the two proofs distinct.
Grip may legitimately veto a pickup.
Moono must relinquish grouping so that Klei executes.
Preserve that distinction in the requirement names, tests and diagnostics.
Reconcile the current working tree before changing shared code.
[Selected plan verifier](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchPlan.cs) · [Klei grouping adapter](../../mods/delivery-temperature-limit-supercooled/Source/KleiImplementationAdapters/KleiPickupTemperatureGroupingPatches.cs)

Concurrent failure-reporting work retains error severity in the support report, mirrors handled failures to Unity as warnings and can present a frontend notification.
A build containing that change can reach the menu with temperature enforcement disabled.
Record the revision used for the failing control and use the refusal code and physical delivery as evidence regardless of Unity log level.
Preserve the presentation policy of the implementation base.
[Support reporting](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/DeliveryTemperatureSupportReporter.cs)

### DEC-03 · Establish the installation and game-load boundaries

1. **Preflight.**
   Extend the selected Klei pickup requirement in the existing plan.
   One Moono-specific inspection supplies the evidence.
   The plan verifier remains the owner of the admission decision at startup and game load.
   Preserve the other selected requirements and all existing binding and IL checks.
   Apply the exception only to the exact group update.
   FastTrack’s replacement path follows its existing selection.
2. **Install and observe.**
   Use the current batch of Supercooled-owned patches.
   Before publishing the installed plan, read back the exact Supercooled `UpdatePickupsTranspiler`, owner and target from Harmony’s **transpiler** registrations.
   The existing prefix snapshot cannot establish this.
   Recheck Moono’s live state and identity.
   An installation-wide lock owned by Supercooled does not serialize Moono.
   The `Unchecked` path requires evidence that a first check cannot already be in progress or overtake registration.
   A later fetch must see the qualifying patch.
   If that ordering cannot be established, retain rejection for `Unchecked`.
3. **Handle partial failure.**
   Put post-install readback inside the boundary that can compensate this attempt’s registrations.
   Today the installer records each method after Harmony returns.
   For a call that throws after registering, compare the targeted registry entries before and after the call.
   Remove only registrations this attempt can positively identify as its additions, including any from the throwing call.
   Preserve pre-existing registrations even when they share a method.
   If ownership is ambiguous, report the residual and withhold the installed plan.
   A process restart clears partial runtime state.
   An upstream decision already latched `Off` also lasts until restart.
   Keep Moono’s patches, state and player preference under Moono’s ownership.
4. **Before each new game session.**
   Use the existing `Game.OnPrefabInit` gate before `EnsureGameSession`.
   Refresh live identity, relevant registrations and state.
   Accept a previously proved choice with its watched patch still present and either latched `Off` or still awaiting a guaranteed first check.
   In the pending case the watched registration must remain visible in Moono’s Harmony registry and its owner must count through the first actual check, including the interval after the game-load gate.
   If Moono’s prefix has gone away, the complete ordinary Klei check and Supercooled’s own binding readback must pass.
   A newly appearing, changed or extra replacement cannot inherit earlier permission.
   On failure withhold the new session.
   Keep the existing per-game handling of repeated callbacks.
   [Game-load boundary](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureGameLoadAuthorityPatches.cs)

Patch enumeration already scales with installed Harmony patches at these cold boundaries.
Reuse that snapshot and query the few specific registrations needed for readback.
Keep immutable build facts separate from per-load state.
Pickup workers, sorting, temperature changes and per-item eligibility must acquire no Moono reflection, I/O, locks or diagnostic work.

## Implementation slices

### SLICE-001 · Qualify the first-update contract

**REQ-01/02 · AC-01/02 · DEC-01/02 · QA-01, startup ordering.**
Use the reported pair first, then the current candidate pair.
In an isolated licensed player, record the ONI build, Moono release and actual managed module identity, Supercooled build identity, live registrations and full-tweak state.
Establish from the host lifecycle and a cold-launch trace the order of `OnAllModsLoaded`, installation, game initialization and the first outer fetch check.
Inspect which code can make that first call, including its thread.
Two successive observations of `Unchecked` alone cannot exclude an in-flight check.

Capture a failing unmodified baseline where available, then a scoped diagnostic trial with a known foreign patch on the watched method.
Use passive observation or an unguarded observation point.
A probe that itself patches a watched method can manufacture the very fallback being measured.
Show both that the exact grouping prefix remains registered after stand-down and that the original group update executes.
A clean process with only the required actors distinguishes Supercooled’s trigger from the reporter’s other mods.
Keep native logs and binary evidence private and record only the relevant identities and observations.

**Exit decision.**
A repeatable, ordered transition yields a build-specific contract for the pending path.
A proved `Off` contract can advance independently.
If the managed module cannot be identified, Moono can decide early or concurrently, or runtime patching changes the decisive methods, withhold the affected case.
Reassess that boundary with the maintainer.
An upstream change or an active pile adapter would require a separate design.
Evidence from an already-off process alone does not close #18.

### SLICE-002 · Admit a verified, already-yielded runtime

**Depends on SLICE-001’s identity and `Off` evidence · REQ-02/04 · AC-02/04 · DEC-01–03 · QA-02, exact refusal.**
Make the already-yielded case work through both the production installer and game-load verifier.
Use the actual method’s declaring assembly and a read-only inspector local to pickup grouping.
Keep the existing Klei worker bindings and original authority error path.
This increment demonstrates the narrow exception independently of startup timing.

Exercise the decision matrix against a provenance-bound merged Supercooled assembly.
Use locally authored stand-ins for missing, altered and duplicate prefix registrations.
Check the exact accepted prefix alongside a second skipping method of the same owner in either order.
Include ordinary ONI, tweak disabled, `On`, unavailable evidence, and a changed identity at the next game load.
Run the existing Grip direct-delivery and FastTrack authority regressions applicable to the implementation base.
No recognized third-party prefix may grant permission to a sibling target.
[Authority plan tests](../../mods/delivery-temperature-limit-supercooled/Tests/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchPlanTests.cs) · [Installed assembly loader](../../mods/delivery-temperature-limit-supercooled/Tests/OniModPipelineIntegration/InstalledModAssemblyContext.cs)

### SLICE-003 · Complete automatic fallback on a normal cold start

**Depends on SLICE-002 and SLICE-001’s ordering evidence · REQ-01/02/04 · AC-01/02/04 · DEC-02/03 · QA-03, interrupted installation.**
Carry a qualified `Unchecked` launch through preflight, exact registration, readback, session publication and Moono’s first actual check.
Reuse the local support reporter.
While the state is `Unchecked`, an informational entry can say fallback is prepared.
Moono’s first-check log or a later cold-boundary observation of `Off` establishes actual stand-down.
Preserve existing error diagnostics for genuine refusals.
Include a control where Moono’s effective ignore list contains Supercooled’s owner.
Keep support output bounded to lifecycle decisions, build, target and disposition.
Omit private paths and full mod lists.

Exercise a registration that throws after its side effect and a failed readback after the last registration.
Verify remaining exact registrations, failed installation, absence of an authorized session, preservation of foreign and earlier independent patches, and a clean retry after process restart.
Cover a missing Supercooled transpiler, a new unapproved prefix, an unexpected `On` transition and a repeated game-load callback.
A solo or tweak-disabled run must select the native path.
In an isolated Moono run the switch stays enabled, the support report and log contain neither `DTL-PATCH-TOPOLOGY-DEPENDENT-FAILED` nor `DTL-GAMEPLAY-DISABLED` for this conflict, and the first actual fetch leaves the full tweak latched `Off`.
[Installer and compensation owner](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs) · [Existing support reporter](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/DeliveryTemperatureSupportReporter.cs)

### SLICE-004 · Demonstrate deliveries and reload on the qualified build

**Depends on SLICE-003 · REQ-01–04 · AC-01–04 · QA-04, player outcome.**
Use an isolated, disposable colony.
Offer a reachable hot item to an empty bounded destination and observe a refusal attributable to Supercooled.
Add a cold item in the same cell with the same material, tags and priority.
Record both native pickup IDs, measured temperatures, destination bounds and a real delivery opportunity.
Confirm the items remain separate at selection and witness the cold deposit while the hot item is still available.
Save, reload in the same process, check the restored bounds, then restage the materials and witness a new delivery.
An idle duplicant, merged fixture items, heat equilibration across the bound or missing attribution makes that trial inconclusive.

Compare against a fresh process with Supercooled and the tweak disabled, using the same fixture and merged DLL.
In the enabled trial retain the actual Moono first-update stand-down message or equally direct state observation, native pickup execution, the successful deposit and process outcome.
A second trial with an independent foreign guard may credit that guard as the reason for stand-down.
The full reporter profile is supplemental.
Record the specific actor if a separate mod still fails.
Use a fresh process when changing topology because Moono retains its decision across save reloads.

## Verification commands and release handoff

From the repository root, run the development build first and retain its exact `build-result.json` path and merged DLL digest.
For the standalone profile test, pass that path in the child process’s `DELIVERY_TEMPERATURE_LIMIT_BUILD_RESULT_PATH`.
Release preparation supplies its own build binding.
Retain the passing TRX and confirm the artifact rows actually ran against the intended DLL.
The targeted TUnit invocation below is for iteration after restore.
[Development build and test procedure](../../tools/oni-mod-pipeline/manual/building-testing-and-installing-mods.md) · [Exact build binding](../../mods/delivery-temperature-limit-supercooled/Tests/OniModPipelineIntegration/PipelineProvenanceBoundAssemblyLocator.cs)

```text
npm run pipeline -- build --mod mods/delivery-temperature-limit-supercooled
npm run pipeline -- test --mod mods/delivery-temperature-limit-supercooled
dotnet test --project mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureLimit.Tests.csproj --configuration Release --no-restore -- --treenode-filter "/*/*/DeliveryTemperatureRuntimePatchPlanTests/*"
```

For changes to registration or compensation, run the maintained probe in a fresh Windows PowerShell 5.1 process with the merged DLL from that result and its matching installed ONI Managed directory.
Extend the affected proof to cover post-registration readback failure.
A passing managed fixture or registry probe alone establishes neither Moono’s startup scheduling nor physical delivery.

```text
powershell.exe -NoProfile -NonInteractive -File tests/test_harmony_rollback.ps1 -ModAssembly <merged-DLL> -ManagedDirectory <ONI-Managed>
```

The retail qualification harness binds the product and QA companion assemblies.
Its standard receipt alone does not attest the Moono host, tweak setting or first-update decision.
Bind the paired trial separately to the ONI player process running under Moono, its loaded managed module, effective tweak setting, ONI build, product digest, disposable fixture and post-shutdown log.
Use the same frozen product bytes when making a release claim.
For the current seven-check retail plan, qualification leads to `record-acceptance --retail-evidence`, then `verify-release` and the human Uploader handoff.
Keep the Moono trial as separate compatibility evidence.
[Retail identity verifier](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SmokeRuntimeIdentity.cs) · [Release procedure](../../tools/oni-mod-pipeline/manual/preparing-releases.md)

**Review and rollout.**
An independent reviewer should challenge the patch identity, pending-to-off timing, compensation and per-load revalidation using the adverse controls.
The maintainer evaluates the paired gameplay evidence and names only the combinations actually qualified.
Hold the candidate if a forbidden delivery occurs, an eligible pickup disappears, Moono stays active, or source and runtime identity diverge.
Missing opportunity or unavailable historical binaries leaves that claim open.

**Recovery.**
Players can disable the individual tweak and restart while retaining their saved temperature limits.
A maintainer can withdraw the compatibility claim or prepare a corrected candidate through the existing release route.
A previous qualified product artifact can be used in a fresh, matching test profile with the tweak disabled.
The reporter’s pre-fix combination fails with the tweak enabled.
Saved data needs no migration or backfill.
Detection uses live patch registrations and runtime state.
Verification uses process-local environment inputs.
If implementation or subsequent release preparation needs a configuration edit, identify the exact file, setting and impact for the maintainer’s approval.
