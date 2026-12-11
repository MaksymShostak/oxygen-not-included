# Supercooled pickup conflicts and the Moono workaround

**12 December 2026 · Issue #18 · R2 · Replacement acceptance criteria**

This decision supersedes the automatic-fallback plan, including the former AC-01 through AC-06, all four proposed slices and the publisher decision.
The maintainer withdrew the release estimate and the promise that players could leave **Fetch checks by pile** enabled.
The copied-save trial passed for the development build below.
The issue stays open through release preparation.
[Issue update](https://github.com/MaksymShostak/oxygen-not-included/issues/18#issuecomment-7636892684) · [Retired decision](2026-12-11-moono-publication-evidence-key-design-decision.md)

## What players should do

**If the conflict warning appears, delivery temperature limits are inactive.**
Protect the original colony save.
Saving over it while the mod is disabled can erase building limits.
Use a copy, turn off **Fetch checks by pile** (`fetch-by-cell`) in **Moono Tweaks**, keep Supercooled enabled and restart ONI.
Check the saved limits on the copy before continuing.
This workaround passed the copied-save trial on ONI `766861` with Moono `v2026.12.09.02` using the corrected development build described below.
A reproducible failure after a restart with the switch off warrants investigation.
[Saved bounds](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimit.cs) · [Prefab attachment](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimitedDeliveryTargetPrefabConfigurator.cs)

## Scope and evidence

The report came from ONI `U60-764961-SCRPAN` with Moono `v2026.12.01.01` and Grip Now Included 1.2.0.
The log shows a conflict with `FetchByCell.GroupPre` on the inner `FetchablesByPrefabId.UpdatePickups` at line 4006, disabled enforcement at line 4021 and an error dialog requesting exit at lines 6623–6626.
The reporter's log predates this correction.
[Original Player.log](https://github.com/user-attachments/files/35686923/Player.log)

Use `4cbd27ce04b6d706af670d13d4081032c7f680f6` as the behavioral reference for startup containment, retained warnings, the exact Grip veto and ordinary authority.
The cumulative review starts at `87994c42088058c842ccc0b6197b91e0b3193c8f`, the last plan checkpoint before the fallback implementation.
The intervening commits contain documentation only.
The corrective change starts from signed `4d6ae175de2f353de45db43fb0a74eefa2c57838` and the pending review corrections, and preserves their Git ancestry.
[Behavioral reference](https://github.com/MaksymShostak/oxygen-not-included/commit/4cbd27ce04b6d706af670d13d4081032c7f680f6)

One corrective slice covers the installer, its authority and rollback checks, the hosted regressions, and the two probes.
Use the existing failure reporting and save format.
Keep the hosted Windows controls, the pinned private ONI references, and the exact-method rollback protections on the ordinary installation path.
The mod must never change Moono's setting or remove the conflicting mod's patches.

## Acceptance contract

| Check                            | Required result                                                                                                                                                                                                                                                                        |
| -------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| AC-01 · Conflict during startup  | A registered prefix that can skip Klei's grouping fails the existing authority check before the selected patches are applied. The game stays usable. An actionable warning explains that limits are off and the original save needs protection. A declined presentation stays pending. |
| AC-02 · Ordinary startup         | A fresh process with the conflicting hook absent follows the ordinary Klei or already-supported FastTrack path. The exact Grip veto still blocks its own items. A separately introduced conflict still fails.                                                                          |
| AC-03 · Failed installation      | A partial batch removes only registrations it can attribute to that attempt. Earlier batches, foreign registrations and ambiguous replacements survive. Uncertain cleanup reports the affected binding and requires a restart.                                                         |
| AC-04 · Later load               | A new game rechecks the selected prefix authorities. A conflict at this boundary withholds the session and warns only that game. The existing per-game cache does not suppress recovery on a distinct game.                                                                            |
| AC-05 · Workaround in the player | After a restart with the tweak off, a duplicant bypasses nearer out-of-range material and delivers the eligible material on a copy. Identical saved bounds govern a second delivery after reload.                                                                                      |

### Reviewer stopping rule

Review the complete correction against AC-01 through AC-05.
A crash, silent loss of enforcement, damaged saved bounds, or a foreign patch removed on a supported path **blocks release**.
Identify the supported setup, trigger, affected behavior and evidence for each finding.
A failed required check or missing player evidence keeps its gate open.
A clean managed run alone cannot establish AC-05 or visible warning delivery.
Once the supported paths and checks pass, stop.
Repeated evidence without a new cause goes to the maintainer.
Another Moono internal, an additional host or mod combination, and expanded callback coverage each require a separate maintainer decision.

Automatic fallback may reopen only when **both** conditions hold.

1. A released Moono version documents how to leave Klei's pickup routine in control before Supercooled starts.
2. A tester can qualify that exact pair in game.

This release retires admission for an already-yielded hook, cold-start admission, successor recognition, the publisher contract and launch-helper work.
An active conflicting registration is sufficient to refuse.
There is no dependency on Moono's internal decision or its first fetch.

## Verification

### Local Steam trial and the ordinary startup correction

The maintainer authorized temporary installation and copied-save verification in the licensed local Steam player, with the three automated checks still restricted to hosted Windows.
Use Moono's `--run-home` to give the trials private mod, save and preference roots.
Use the existing in-game testing pipeline and its QA companion for an opt-in compatibility scenario.
Keep this evidence separate from the formal seven-check release bundle.

On ONI `766861` with Moono `v2026.12.09.02`, the hosted DLL from `5f072bcd` disabled gameplay in `OnLoad` with the switch both on and off.
The live player had one Harmony 2.4.2 processor and the expected non-null objects.
Its four registry fields lacked the static readonly flag.
Moono documents this metadata rewrite for managed assemblies.
[Player runtime behavior](https://github.com/tigin-backwards/oni-moono/blob/v2026.12.09.02/docs/ARCHITECTURE.md#L360)

1. Keep the existing Harmony version, field layout, ownership and mutation checks.
   Verify that the captured monitor and registry objects are still current under the locks, including before cleanup.
   A replaced registry must prevent an unsafe removal.
2. Observe the actual conflict through startup and a visible, dismissible warning.
   Require the pickup conflict to explain the warning.
   A startup refusal for another reason fails the trial.
3. Use the existing storage-bin observations for a real delivery and for a new process loading its private checkpoint.
   Confirm the saved bounds before making any changes after reload.
   Match the worker's route costs to the native deposit, and retain the original save digest and the exact binary identities.
4. Close the trial processes, remove temporary installations, and reconcile the original profile.
   Keep the ordinary acceptance and review stopping rules above.

The [in-game pipeline](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md#check-moono-pickup-compatibility-in-a-private-steam-player) passed the warning, delivery and reload stages on 12 December.
The corrected local DLL's SHA-256 was `2b52157f1af11011db36aaea71964f37ca3b90e3e68d28b3d3e9db9b31438147`.
With the switch on, the log identified the registered `GroupPre` conflict, the visible dialog warned that limits were off and the menu responded after dismissal.
With the switch off, an assigned Duplicant selected 253.16 K ceramic at path cost 130 over 336.64 K ceramic at cost 110.
The native decision accepted the nearer pile before Supercooled rejected it.
A measured 840 kg delivery reached the bin from the eligible pile.
The native checkpoint and the new player's initial inventory both recorded 250 K inclusive and 295 K exclusive on bin `9294904`.
A second eligible delivery was observed after reload with the same closer hot pile available.
This evidence covers Supercooled and the QA companion under the named pair.

### Hosted Windows

After the corrective commit, review the cumulative diff with native Codex using GPT-6.3 Astra at Max effort.
Check that the reviewer read the exact diff and gave an explicit verdict.
After publication on `main`, dispatch the following workflow and match the run's head SHA to the signed candidate.

```powershell
gh workflow run oni-checks.yml -R MaksymShostak/oxygen-not-included --ref main -f supercooled_tests=true
```

Check the required ONI checks and the **Supercooled regression suite and compatibility probes** job.
Confirm that the full suite, stock Harmony rollback probe and Moono registry probe each ran and passed.
Keep every invocation and retry of those checks on GitHub-hosted Windows, including indirect invocations.
The registry probe exercises the released registration, ordinary authority without that registration and the managed warning path.
Record the tested inputs and distinguish the managed evidence from live gameplay.
[Repository policy](../../AGENTS.md) · [Workflow](../../.github/workflows/oni-checks.yml) · [Rollback probe](../../tests/fixtures/HarmonyRollbackProbe.cs) · [Moono probe](../../tests/fixtures/MoonoRegistryProbe.cs)

### Player qualification and recovery

Target ONI `766861` with Moono `v2026.12.09.02` for both trials.
Use a disposable, licensed environment and a private copy of the colony.
Retain the original and its SHA-256, the candidate SHA and DLL digest, the loaded mod path, game and host build identities, effective switch setting, active mod list and post-shutdown logs.
Use the same candidate bytes for both runs.
The tracked delivery fixture is a source for a copy.
Its producer build is `764961`.
The separate seven-check retail procedure still requires a genuine same-build current save for `766861`.
[Fixture manifest](../../tests/fixtures/retail-player/manifest.json) · [Player procedure](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md)

1. **Switch on.**
   Start a fresh process with the tweak enabled.
   Confirm the conflicting registration, capture the visible inactive-limits warning and save guidance, dismiss it and verify that the menu remains responsive and the process stays open.
   Check that the conflict left the foreign patch installed.
   Exit normally without saving over the original.
2. **Switch off.**
   Disable the tweak, restart and open the copy.
   Record the bin, its actual minimum and maximum, and two reachable piles of the same material, tags and priority.
   For a maximum of 30 °C and a minimum below 20 °C, put an 80 °C pile strictly closer by path cost than a 20 °C pile.
   Keep both available.
   Witness the duplicant skip the closer hot pile and deposit the eligible material.
   Record the source identities, path costs, temperatures, deposited mass and destination.
3. **Reload.**
   Save to a new disposable slot, reload that copy, verify both saved bounds before any edits, and repeat with fresh material.
   Check the original save's digest again.
   A tie, an idle duplicant, an unavailable near pile, or missing deposit evidence makes the trial inconclusive.

If a warning appears or the bounds are missing, stop using that copy for qualification and preserve the log and original.
Investigate a reproducible switch-off failure on the named pair.
Require both player trials on any newly claimed pair.
Track release acceptance separately from this compatibility trial.

## Prior review dispositions

Each row identifies the finding numbers in the original verdict and the code removal or surviving check that disposes of them.
Where one finding touches both, ordinary rollback and conflict handling still need to pass.
The signed history retains the rejected implementation for comparison.

- **Admission** removes `VerifiedYieldingPrefix`, the skipping-prefix exception, `MoonoFetchByCellCompatibility` and `MoonoInactivePickupPath`.
  The registered hook always conflicts.
- **Dispatch** removes `ReadDispatcherTranspilers`, `RequireOrdinaryMoonoPickupRoute` and the dispatcher baseline.
  The worker, helper, emitter, profiler and wrapper replay checks were already removed by `fba1c17`.
- **Publication** removes `MoonoPickupPublicationReceipts`, `HarmonyRegistrySnapshot` and all receipt-dependent branches at startup, mutation, readback and game load.
- **Fixture** removes `MoonoPublicationReceiptFixture`, its simulated host, forced decision states and fallback-only assertions.
  The hosted probe now uses the released hook for rejection.

| Reviewed tip | Retired finding and removed code                                                                                                                                              | Surviving proof                                                                                                          |
| ------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------ |
| `b2eaac2`    | 1–3 removal, in-flight load and pre-batch admission → Publication. 5 void observers → Admission.                                                                              | 4 distinguish forwarded and duplicate Harmony processors.                                                                |
| `0d94997`    | 1 result writers, 4 module identity and 7 callback IL → Admission. 2 worker → Dispatch. 3 wrapper pairing → Publication.                                                      | 5–6 changed detour and exact patch kind during rollback. 7 keep preflight read-only.                                     |
| `bd3493c`    | 1 offset fingerprint, 3–5 worker, runner and emitted dispatcher, 8 timing → Dispatch. 2 detour pairing → Publication. 9 identity after removal → Admission.                   | 6–7 rollback readiness and unique binding modules.                                                                       |
| `23861da`    | 1 proof bodies → Admission. 3–4 locked load and installed callbacks → Publication. 5–8 runner, observers, preview and timing format → Dispatch.                               | 2 ambiguous modules before mutation.                                                                                     |
| `c317fd3`    | 2–9 work collection, tail marker, preview, helpers, writers, handoff, overload and restored transpiler → Dispatch. 10 terminal state → Admission.                             | 1 confirm rollback against the executing registration.                                                                   |
| `4e393f9`    | 1 rowless copies and 3 snapshot depth → Publication. 2 emitter and 5–10 job dispatch, aliases, comparer writers, sort, key resolver and recovery → Dispatch.                  | 4 preserve same-kind reentrant replacements.                                                                             |
| `681018e`    | 1 decision writers → Admission. 2–6 enqueue, emitter, native dispatcher, writable arguments and cache → Dispatch. 7 full registry scan → Publication.                         | Ordinary prefix collection.                                                                                              |
| `c4d39de`    | 1 and 3–8 emitter hooks, job inputs, pickup collection, result writers, isolation, recovery and finalizers → Dispatch. 2 prior detour proof → Publication.                    | 2 incomplete registration guard. 9 rollback binding and cause.                                                           |
| `fba1c17`    | 1 dispatcher after removal → Dispatch. 2 class-unpatch admission → Publication. 4–5 postfix factory and harmless NOPs → Admission.                                            | 3 preserve indistinguishable registrations. 6 hash the game input.                                                       |
| `a1000ca`    | 1 comparer → Publication. 3 scratch local → Admission. 5 game load after removal → Fixture.                                                                                   | 2 preserve identical replacements. 4 verify the DLLs tested.                                                             |
| `17c9c15`    | 1–3 inner, comparer and pre-install pairing → Publication.                                                                                                                    | 3–4 incomplete publication and rollback ownership. 5–6 loaded paths and hosted status.                                   |
| `298b575`    | 1–2 inner and dispatcher detours → Publication. 3–4 resolver and candidate isolation for positive fallback → Fixture.                                                         | 3–4 keep isolated probes and validate loaded assemblies.                                                                 |
| `bf41c89`    | 1 and 3 inner and callback detours → Publication.                                                                                                                             | 2 restore and digest-check the package before changing a shared pin.                                                     |
| `ca86186`    | 1–3 dispatcher, altered transpiler history and pre-existing wrappers → Publication. 4 decision helpers → Admission.                                                           | 5 conservative generic prefix handling. 6 retain the hosted TRX.                                                         |
| `c174470`    | 3 absent prefix, 5 early copies and 6 rollback receipts → Publication. 8–9 closed proof methods and off-target decisions → Admission.                                         | 1–2 catalog and single mutation gate. 4 same-build save. 6 ordinary rollback. 7 generic factories.                       |
| `5a7e3ef`    | 1 and 3–6 early, FastTrack, absent-hook, Grip and off-target receipts, 9 registry evidence → Publication. 10 signatures → Admission. 11–12 copy and host discovery → Fixture. | 2 and 7 required bindings and module uniqueness. 8 read-only IL. 9 scoped refusal.                                       |
| `f8dbaeb`    | 2–4 absence, Grip and metadata receipts → Publication. 6–7 intentional copies and test-host isolation → Fixture. 8 dispatcher signature → Dispatch.                           | 1 and 5 final batch and survivor checks. 4 scoped refusal. 7 shared test reader.                                         |
| `1eac38b`    | 1 absent-hook dispatcher → Dispatch. 5 extended metadata → Publication.                                                                                                       | 2 and 4 uncertain unpatch and null return. 3 and 6 preflight and generic factory guard. 5 ordinary prefix errors.        |
| `f82343c`    | 1 synthetic dependency layout → Fixture. 2–4 V2 reentrancy, absent bindings and receipt-backed removal → Publication. 5 dispatcher readback → Dispatch.                       | 2 and 4 preserve foreign registrations and verify exact cleanup.                                                         |
| `9731b5b`    | 1–3 and 7 republished inner, comparer, direct pickup and absent bindings → Publication. 8–9 V2-only cleanup branch → Publication.                                             | 4–6 guard registration and original IL reads. 8–9 protect surviving callbacks during rollback.                           |
| `81be51f`    | 2 direct postfix expansion, 4 receipt-backed rebuild and 7 placement detours → Publication. 3 dispatcher set → Dispatch.                                                      | 1 and 5 guarded preflight and source assertions. 4 and 6 preserve inner registrations and refuse modified removal paths. |
| `4d6ae17`    | 1–2 startup baseline and generic rewrites → Dispatch. 3 continuation and 6 success diagnostic → Admission. 4–5 receipt-only removal and game-load discovery → Publication.    | 4 guard ordinary cleanup against modified Harmony filters. 5 scoped game-load refusal.                                   |

The pending requests to fingerprint `FastOffsetTables` at startup and extend V2 to `IsFetchablePickupPostfix` end with the removal of Dispatch and Publication.
A real loss of delivery enforcement on the supported ordinary path still blocks release.
