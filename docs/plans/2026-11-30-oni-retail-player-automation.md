# Automated gameplay qualification in the retail Oxygen Not Included player

**Maintainer-approved implementation baseline, 30 November 2026.**
Run the exact Delivery Temperature Limit (Supercooled) DLL in a disposable colony, let ONI schedule the work, and establish from game state what the Duplicants actually did.
The first useful result is one Storage Bin accepting one stack, refusing another and accepting the formerly excluded stack when its limit is relaxed.
A small test-only companion selects a known save, drives the ordinary game actions and records observations.
A maintainer-side runner identifies the game process and evaluates the evidence.
Screenshots, desktop automation and physical keyboard injection are outside this design.

## Baseline and decisions

### Shared-profile smoke amendment

On 30 November 2026 the maintainer authorized a windowed smoke test on the current Windows account using the normal ONI profile.
ONI may update its usual player log, preferences and mod status for this test.
Use the matching installed Local product, a separate QA companion and a working copy of a named disposable QA colony.
Record this attempt as shared-profile smoke evidence.
It can demonstrate loading the named fixture and advancing the simulation.
Isolation, the rest of the gameplay suite and the release acceptance checks retain their original evidence requirements.

### Implementation checkpoint on 30 November 2026

Commit `5d928731` contains the SLICE-001 host and companion and the external smoke-result reader from SLICE-008.
The signed build compiled all five C# projects against the pinned build 764025 references.
All 559 pipeline tests passed, including rejection of stalled simulation, a different colony or runtime, conflicting Steam installations, and incomplete shutdown evidence.
Static review covered the host, companion, file boundaries and evidence decisions.

Steam updated the local retail player to build 764961.
ONI discovered both Local mod IDs during startup.
The direct discovery launch exited after Steam initialization timed out.
The runner now launches this installation through its registered Steam client and records the selected runtime separately from the candidate's build reference.
On 764961 the mod regression suite recorded 947 passes, 86 skips and one failure in the reference-version assertion.
That assertion passed against the pinned 764025 reference set.

The first shared-profile launches exposed two unsupported retail Mono identity APIs, a fullscreen preference and a save-time mod difference.
The runner and separate QA companion now authenticate the Windows peer using its native session, PID, creation time and token user.
The companion acknowledges only Klei's unmodified one-button notice for its own new Local entry and preserves other pause owners.

On build 764961 the verified candidate and companion at `77edbfc` passed two unattended windowed runs of the Blueprints fixture.
Fresh working copies with SHA-256 `ea9ab313f735b85a0f48825a7385a5cbf84d673d7c998c068b958d52e60f0059` advanced from 60.9998 to 62.1331 and 62.0665 simulation seconds in world 0.
Both runs confirmed the active fixture during shutdown, exited normally and passed external readback.
This qualifies the shared-profile smoke on that build.
SLICE-001's isolated-profile controls and the release acceptance checks remain open.

### Shared-profile Storage Bin amendment

The maintainer authorized the Storage Bin delivery trial on this Windows account using fresh private copies of the same Blueprints save.
The trial can adjust the fixture's building temperature limits or sweep designations.
After native inspection, the maintainer also authorized enabling only Ceramic in the ordinary material filter of the standard bin at cell 137495 in those private copies.
The separate Smart Storage Bin retains its original settings.
For the fallback and Copy Settings case the maintainer also authorized placing one additional standard bin with a Ceramic filter in a fresh private copy.
Use ONI's normal placement checks and target only the existing standard bin and that new receiver.
The one-bin trial on build 764961 observed the product change an eligible hot pickup to ineligible at the original bin.
Duplicants delivered 1,000 kg from the cold source while the range was active and 200 kg from the same formerly excluded hot source after relaxation.
Keep the original save, the managed product and formal release evidence separate from the trial's working data and results.
The scope of this amendment ends at the Storage Bin trial.
The maintainer subsequently approved one ordinary Storage Tile delivery trial in a fresh Blueprints copy on this account.
The trial may place one tile if needed, select Ceramic through the tile's normal material control, adjust its temperature limits and mark the fixture piles for sweep.
Record the actual tile and world.
The separate human release check explicitly covers a rocket-interior tile.
The maintainer subsequently approved two shared-profile construction arms in separate fresh Blueprints copies, as specified under SLICE-004.
The maintainer also authorized combined live editing, keyboard routing and subsequent Ceramic supply on the original standard bin in a fresh private Blueprints copy.
The maintainer authorized native saving on this account using private copies of `Proto 321.sav` and Blueprints and the verified one-button saved-mod advisory.
The maintainer also approved an in-game support dialog using synthetic log streams and a captured browser handoff on this account.
For post-reload delivery in a fresh private Proto copy, the maintainer approved assigning one reachable Duplicant to a grounded capsule, ordinary boarding, selecting existing material on the bin and rocket tile, and freeing capacity or marking loose material as needed.
Batch qualification retains the disposable-profile prerequisite.
[Retail test procedure](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md)

### Storage Bin results on retail build 764961

The Blueprints save is a cycle-zero sandbox colony with three Duplicants on `expansion1::clusters/VanillaSandstoneCluster`, seed `1462017780`.
The saved DLC list includes Spaced Out and DLC2 through DLC5.
The active Local candidate and the other enabled mods are identified in each result.
The supplied fixture's standard bin is in world 0 at cell 137495.
Three loose 1,000 kg ceramic piles were measured at cells 137487, 137491 and 137489, at about 253.16, 300.15 and 336.64 K respectively.
These are measurements of the supplied checkpoint.
Rebuilding a colony from the seed and qualifying an isolated profile remain open.

| Check                                   | External attempt                   | Observed result                                                                                                                                                                                                                                                                           |
| --------------------------------------- | ---------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| One bin, `[250, 295) K`                 | `bd2c08eac38341e692f6cc18e4c70287` | The product rejected an otherwise eligible 336.64 K pickup. Duplicants delivered 1,000 kg from the cold pile, then 200 kg from that hot pile after clearing the limit.                                                                                                                    |
| Whole-Kelvin boundaries, `[253, 336) K` | `f877326e44c24e5299a3df32054bd04d` | A Duplicant deposited ceramic at 253.20 K. The bin rejected the 336.61 K source until relaxation, then received 400 kg from it.                                                                                                                                                           |
| Two bins, sweep and Copy Settings       | `3ab114e18e164d05a12693455aa1e57e` | The new bin at cell 137496 rejected the 300.15 K pile. In that same sweep ONI selected the original bin, where the assigned Duplicant deposited 840 kg. The new bin received 200 kg of cold ceramic under its copied limit and 400 kg of hot ceramic after the disabled limit was copied. |
| Two-bin repeat on a fresh copy          | `29ef2866df2e47ee8a458f5e00480374` | The same ordered sweep produced an 840 kg deposit at the original bin. The new bin received 200 kg from the cold pile and then 200 kg from the formerly excluded hot pile.                                                                                                                |

Both two-bin runs observed the chosen pickup or its split through native errand selection, assignment and storage.
The original bin kept its independent `[295, 336) K` range after each copy.
Both ordinary material filters contained only Ceramic.
Both players exited normally, their observers detached, and the external reader reproduced the verdicts from the stored observations.
All 608 pipeline tests passed at `ef82bb8`.
These shared-profile results qualify the listed cases on the recorded loadout.
The candidate still awaits its eight human acceptance checks.

### Release reference

The inspected ONI repository commit is `f3b5f5531930318f7311573f578cf4a571bdccfc`.
Candidate `2026.11.30`, run `20261130T075326.6271699Z-fc2f4a5ad08d8239`, has content digest `26e619e0f002f5d248c3b0a2e80c6de6568ec2ab61ef02334d4a59c59ca374c9`.
Its required TRX recorded 1,036 passing tests.
The product static ID is `MaksymShostak.DeliveryTemperatureLimit` and the candidate DLL's SHA-256 is `21e79afca878df6a10c978eee2ed74ef461ff30e6b06d97ba8d10793bb008bfc`.
Its readiness is `awaiting-acceptance`.
Its single installation receipt already belongs to the operator's Local installation.
These are reference facts for this plan.
A new run must resolve the candidate explicitly.
Of the eight declared checks, five have observable simulation, persistence or log outcomes, two involve the live UI and one involves the authenticated Uploader.
The live support-report case adds coverage of the behavior changed in this release.
[Acceptance profile](../../mods/delivery-temperature-limit-supercooled/oni-mod-pipeline.toml) · [Existing release procedure](../../tools/oni-mod-pipeline/manual/preparing-releases.md) · [Hardening baseline](2026-11-29-oni-hardening-implementation-plan.md)

| Decision                    | Direction and consequence                                                                                                                                                                                                                                                                                              |
| --------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| DEC-001 · Release authority | Add an explicitly invoked qualification capability. Retain all eight existing human checks, their write-once recorder and the account holder's publication decision. Automated observations may accompany a handoff. Changing which evidence can satisfy readiness requires a separate accepted release-policy change. |
| DEC-002 · Runtime           | Start with the licensed Windows U60 player in windowed mode on a disposable account or VM with a display and the required DLC. Prefer unattended launch after provisioning. If Steam needs a person to open ONI, support and label that run `operator-started`. Qualify headless simulation separately.                |
| DEC-003 · Ownership         | Install the companion under its own static ID, directory and output root in the isolated QA profile. Ship the exact product DLL and its existing runtime inventory. Keep scenario-driving code, fixtures and evidence outside Workshop content.                                                                        |
| DEC-004 · Observation       | Use independent fixture expectations, actual game transfers, restored state, frame progression and external result validation. The companion may set up the scene but cannot perform the delivery it claims a Duplicant made.                                                                                          |
| DEC-005 · Fixtures          | The maintainer supplies a private, rights-cleared, nonpersonal pre-U60 QA save with known provenance and recorded limits. The project owns a reproducible current-build recipe. Identify originals by hash and game/DLC version, keep them private and use fresh copies for each trial.                                |
| DEC-006 · Output            | Bind every attempt to the exact loaded candidate, companion, game, fixture, mode and process. A retry has its own attempt identity. Publish the terminal result outside the candidate only after reconciliation.                                                                                                       |

On 30 November 2026 the maintainer confirmed the launch fallback in DEC-002 and the legacy fixture source in DEC-005.
The ongoing FastTrack policy already permits standalone U60 evidence.
A configuration-specific claim still needs paired observations for that exact DLL and settings.
[Accepted FastTrack policy](2026-11-25-oni-u60-mod-compatibility.md#accepted-fasttrack-release-policy)

## HISEW route and evidence boundary

**R2 implementation route.**
Running code in a licensed game process can write saves and preferences, load another mod, or produce evidence that influences a release.
The important risks are touching player data, confusing a QA copy with the receipted installation, and passing a scenario whose normal path never ran.
The maintainer owns the baseline and the release decision.
An implementer owns the runner and companion.
An independent verifier inspects the frozen change and reruns decisive cases on an authorized QA host.
The planning procedure was read from the sibling HISEW checkout at `ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2`.
The maintainer accepted this plan as the Git baseline on 30 November 2026.
HISEW Store registration remains pending because the launcher was unavailable during planning.
[HISEW planning](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/skills/hadden-industries-plan-software-change/SKILL.md) · [Engineering principles](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/engineering-principles.md) · [Risk routes](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/risk-routes.md) · [Engine invocation](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/engine-invocation.md)

The current `test` command invokes the declared C# test projects.
Existing cases exercise Klei assembly contracts, a real Harmony registry and the bound support writer.
They remain fast sources of failure localization.
Their results establish their own exercised boundaries.
Read-only inspection of installed Windows changelist `764025` found a public `LoadScreen.DoLoad(string)` calling the save selection and scene-load path, a public `GameScheduler.ScheduleNextGameTick`, `ChoreDriver.SetChore`, `Storage.Store`, `Storage.GetMassAvailable`, and `PrimaryElement.Temperature`.
The installed `Assembly-CSharp.dll` SHA-256 was `96b192e45e044aa591e7143bbe1126d685dd1a195db7ba1632fdf4abd8fe3036`.
The player uses Unity `6000.3.17f1`.
Those observations justify the first experiment.
No retail session or gameplay scenario was executed to prepare this plan.
[Pipeline test runner](../../tools/oni-mod-pipeline/src/OniModPipeline/ModTest/AutomatedTestRunner.cs) · [Installed fetch contracts](../../mods/delivery-temperature-limit-supercooled/Tests/HarmonyTranspilerInfrastructure/InstalledKleiFetchPatchTests.cs) · [Bound reporting test](../../mods/delivery-temperature-limit-supercooled/Tests/SupportReporting/BoundSupportReportFileTests.cs)

## What each check must prove

| Requirement and existing check                           | Acceptance criterion                                                                                                                                                                                  | Adverse observation                                                                                                                          | Slice                           |
| -------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------- |
| REQ-001 · Isolated launch and exact candidate            | AC-001 The result records the launch mode. The intended mod loads in the isolated profile, the companion loads the selected colony, and the simulation advances.                                      | QA-001 A wrong root, duplicate mod, stale result or stalled scene prevents a pass. An operator-started run cannot qualify unattended launch. | SLICE-001                       |
| REQ-002 · `storage-bin-temperature-filter`               | AC-002 A Duplicant delivers eligible mass to the marked bin. The excluded material is deliverable after the range is relaxed.                                                                         | QA-002 A forbidden transfer fails. An idle or unreachable control is inconclusive.                                                           | SLICE-002                       |
| REQ-003 · `storage-tile-temperature-filter`              | AC-003 A Duplicant supplies eligible ceramic to the designated ordinary Storage Tile and delivers the formerly refused material after relaxation.                                                     | QA-003 A pending material change, a different tile or a transfer in a different world cannot satisfy the tile result.                        | SLICE-003                       |
| REQ-004 · `construction-temperature-filter`              | AC-004 The real construction site exhibits the expected change across two effective startup configurations.                                                                                           | QA-004 An unsaved option, stale process or unreachable blueprint cannot supply the comparison.                                               | SLICE-004                       |
| REQ-005 · `save-load-temperature-limits`                 | AC-005 On first U60 load, the legacy bin and tile match their producer-recorded limits. Distinct limits and their delivery effects survive native save, colony switching and reload on both fixtures. | QA-005 A stale reference or wrong-generation save invalidates either run. Missing provenance or a mismatched hash prevents a legacy pass.    | SLICE-005                       |
| REQ-006 · `temperature-side-screen-editing`              | AC-006 The live panel commits high-first edits, clears the fields and keeps advancing frames.                                                                                                         | QA-006 Invalid drafts, wrong units, uncommitted values or a stalled UI are visible in the result.                                            | SLICE-006                       |
| REQ-007 · `temperature-side-screen-keyboard`             | AC-007 A real game action reaches the camera outside editing, is consumed while editing, and reaches the camera again after focus release.                                                            | QA-007 A frozen camera, a boundary-clamped camera or a direct handler invocation cannot certify input routing.                               | SLICE-006                       |
| REQ-008 · `delivery-temperature-log-review`              | AC-008 The correct log interval contains initialization, scenario activity and completion, with a disposition for relevant exceptions.                                                                | QA-008 A stale, partial or silent log or a missing completion marker prevents a clean verdict.                                               | SLICE-001, SLICE-007            |
| REQ-009 · Live support reporting                         | AC-009 Local files, visible report status and captured issue-form callback agree across standard and extended requests.                                                                               | QA-009 Implicit log access, stale summaries, double handoff or private content in the URL fails the case.                                    | SLICE-007                       |
| REQ-010 · `workshop-description-uploader-line-structure` | AC-010 Existing file-level checks establish the prepared listing representation. The operator retains the authenticated paste-and-cancel observation.                                                 | QA-010 Passing a byte check never supplies an Uploader observation or publication record.                                                    | SLICE-008                       |
| REQ-011 · Modes, evidence and recovery                   | AC-011 The maintainer can distinguish observed gameplay, partial input coverage, an unavailable mode and a completed human check.                                                                     | QA-011 Interrupted, mismatched or incomplete evidence cannot be promoted by retry or reuse.                                                  | SLICE-001, SLICE-008, SLICE-009 |

## Architecture, reuse and custody

**Host.**
Extend the maintainer CLI with one explicit entry point, provisionally `test-in-game`.
Its proposed inputs are an exact candidate directory, an approved isolated QA profile, an identified fixture or suite, and a fresh external results directory.
The existing `test` command and ordinary hosted jobs keep their current behavior.
Accept fixed, versioned scenario IDs.
A user-supplied command, script or remote control endpoint has no role here.
Use the current `CandidateLayout`, profile and manifest readers, content hashing and diagnostics.
Factor the already-used read-only portion of `ModInstaller.LoadCandidateAsync` if sharing it is necessary.
Exercise its normal installer caller and the new reader with a wrong digest and a linked evidence root.
Both must refuse before staging or launching.
The candidate's `workshop-content` is the authoritative source for the QA copy.
Rehash that copy and record its separate path.
Do not invoke a second candidate installation or write a formal receipt for the QA copy.
A later release using a different formally receipted destination needs its own prepared candidate and first install.
[CLI owner](../../tools/oni-mod-pipeline/src/OniModPipeline/Cli/CliApplication.cs) · [Install and candidate reading](../../tools/oni-mod-pipeline/src/OniModPipeline/ModInstallation/ModInstaller.cs) · [Readiness and inventory](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/ReleaseCandidateVerifier.cs)

**Player.**
Build a separate local QA companion, tentatively under `tools/oni-player-tests/`, outside the production mod's SDK compile tree.
Start with the product's `netstandard2.1` target, its installed game references and the native `KMod.UserMod2` lifecycle.
Use the game's Harmony only where an event or external-boundary observer is needed.
Prefer native events and read-only state.
Limit any test patch to exact verified members and the run's lifetime.
Preserve the game's return values, errand ordering, other mods' hooks and shutdown behavior.
A companion failure terminates its observations.
Keep the production assembly byte-identical to the candidate and off the companion's private dependency list as a second loadable copy.
Compare the staged candidate inventory with the post-prepare `ExactReleaseCandidate` result.
Build, hash and identify the companion separately.
Prove a companion-free run still loads the same product.
Recheck `tools/ci/codeql_build.py`, which enumerates tracked C# projects, and the locked build/test selections when adding a project.
[Mod lifecycle](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimitMod.cs) · [Runtime project](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimit.csproj) · [Dependency ownership](../development-dependencies.md) · [Build enumeration](../../tools/ci/codeql_build.py)

**Selection.**
The repository already uses TUnit `1.86.6` with Microsoft.Testing.Platform for its `net10.0` test projects.
Reuse them for runner contracts, simulated failures and package verification.
Unity Test Framework's command-line workflow takes a Unity project and target platform and can build a test player.
This repository contains a mod and the delivered game has its own startup and simulation.
A new Unity project would test a different player.
The applicable Unity and Harmony versions are those in the selected ONI build.
The residual custom work is the small companion, the host's run lifecycle and scenario-specific observations.
No new third-party test framework is selected.
Use licensed local game content, reference assemblies and DLC.
Public fixture or third-party redistribution would require separately established rights.
[Unity Test Framework command line](https://docs.unity3d.com/Packages/com.unity.test-framework@1.4/manual/reference-command-line.html) · [Unity 6.3 player arguments](https://docs.unity.com/en-us/engine/6000.3/manual/unity-editor/command-line-arguments/player) · [Klei mod guidelines](https://support.klei.com/hc/en-us/articles/27787028069012-General-Mod-and-UGC-Guidelines) · [HISEW software selection](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/software-selection.md)

**Run evidence.**
Give the isolated process a local, bounded request with a new run ID, attempt ID and nonce.
Treat the nonce as a freshness check.
The runner independently measures candidate and fixture bytes and evaluates raw observations against its versioned scenario expectations.
The companion reports actual loaded static ID, module identity and measured DLL location/hash, game build and DLCs, active mod identities and effective options.
Capture the actual profile roots and reject duplicate product implementations.
Reconcile the loaded bytes with the verified QA copy and the immutable source manifest.
When a formal installation receipt exists, record its separate target and digest locally.
A newly prepared candidate can undergo this QA run before its formal installation.
Record how ONI started (`unattended` or `operator-started`) separately from the player mode (windowed or batch).
Use a versioned, test-owned result with per-scenario expectations, controls, measured values and units, world and object roles, tick/frame ranges, completion and reason.
`passed` requires every relevant prerequisite, observation and control.
A wrong observed outcome or relevant runtime exception is `failed`.
A stalled control, lost observation or ambiguous attribution is `inconclusive`.
Unsupported modes and missing fixtures are `unavailable`.
Record cancellation explicitly.
Only a new fully reconciled attempt can pass.
Keep partial output under the owning run.
Publish one create-new terminal result under the external output root, indexed by candidate digest and run ID.
Refuse stale, duplicate, wrong-mode, wrong-fixture, truncated or unknown-version results.
Retries start with fresh input copies and preserve earlier outcomes.
Keep raw QA logs local, and retain bounded redacted facts in the shareable result.
Never attach fixture saves, logs or diagnostics automatically.
[Support privacy contract](../../SUPPORT.md) · [Repository trust boundaries](../../SECURITY.md) · [Candidate evidence contract](../../tools/oni-mod-pipeline/manual/preparing-releases.md#inspect-the-candidate-before-installation)

## Implementation slices

### SLICE-001. Boot a known isolated colony and return one observed result

**REQ-001, REQ-008, REQ-011 · DEC-001–006.**
Start with an operator-provisioned disposable Windows account or VM, licensed ONI and required DLC, and a solitary run lock for that profile.
Before launching, establish that OS Documents, the game's Klei root, local and cloud save destinations, enabled-mod and preference storage, Unity persistent data and log destinations are isolated from the normal player.
Ensure Steam Cloud cannot sync the fixture into a personal or shared account.
The pipeline's `--user-data-directory` selects pipeline paths.
Static game inspection found that ONI resolves Klei data through the Windows Documents known folder and Unity supplies independent persistent-data and console-log paths.
If isolation cannot be established in advance, stop before starting the player.
In the isolated player, check the effective roots again before saving, staging reports or advancing a scenario.
Use one allowed candidate copy and one companion in different mod directories, match actual loaded identities, and refuse an ambiguous subscribed/Dev/Local duplicate.
A local package test does not establish Workshop loader behavior.

First demonstrate a normal windowed boot from a clean profile, an identity handshake, explicit loading of the named copy, a real advancing game tick and a terminal result followed by owned shutdown.
Probe the main-menu load path through `LoadScreen.DoLoad(string)`, observe scene readiness and schedule two readings of `GameClock.GetTimeAsDouble` on separate simulation ticks.
An intervening frame alone cannot establish that the simulation advanced.
A save header or DLC mismatch may open a native dialog.
A menu callback, an exit code or a stale result file alone cannot pass the smoke.
Select only the fixture path bound to the request.
If Steam starts a different process, require verified process, start time and nonce association before granting lifecycle control.
Without that association, leave the unrelated process alone and report the blocker.
Prove a good run twice, a deliberately mismatched fixture hash, a second launcher competing for the same profile, a wrong loaded DLL and a premature process exit.
Demonstrate that the normal player's roots and the release directories receive no QA writes using the isolation boundary and the test process's write destinations.
If Steam needs a person to open ONI, the runner completes isolation checks and prepares an `operator-started` request before the operator opens the game.
From fixture selection through the verdict, the same companion and runner execute the scenario automatically.
If an unattended attempt preceded the fallback, preserve its outcome and use a new attempt ID for the operator-started run.
Prove that the result reader reports each launch mode accurately.
[Pipeline path options](../../tools/oni-mod-pipeline/src/OniModPipeline/Cli/CommandOptions.cs) · [Environment discovery](../../tools/oni-mod-pipeline/src/OniModPipeline/EnvironmentDiscovery/EnvironmentDiscoveryService.cs) · [Existing process runner](../../tools/oni-mod-pipeline/src/OniModPipeline/Processes/ExternalProcessRunner.cs)

### SLICE-002. Prove the Storage Bin rule with an actual Duplicant

**REQ-002, REQ-008 · DEC-003–006.**
Ship the first complete gameplay case before building the remaining scenario machinery.
Use an identified QA colony with a reachable, available Duplicant, a valid destination, ordinary storage filters and priorities, and separate stacks of the same element.
Record source and destination mass, temperature at the decision/transfer, world, configured inclusive lower and exclusive upper bounds, and the started and completed errand.
Use the committed fixture expectation as the independent oracle.
Account for splitting, merging and temperature drift.
The mod truncates to whole Kelvin before comparing, and an upper limit of zero disables filtering.
For example, a bin accepting `[280, 310) K` should accept a stable 295 K stack.
A stable 335 K stack should go elsewhere or stay out while progress is observed.
In an equivalent trial, relax the range and observe the same formerly excluded material delivered to that bin.
A timeout without the working control cannot pass.
Add exact-boundary values once the measured temperatures are stable.
Extend this fixture with a forbidden first destination and a compatible fallback for the same tag, an ordinary sweep designation, and a native Copy Settings action.
Candidate observation points in U60 include `ChoreDriver.SetChore`, `FetchAreaChore.StatesInstance.Delivery.Complete` and storage changes on the designated destination.
Correlate the worker, source stack or split, destination and mass delta across these events.
Use `Clearable.MarkForClear` and `CopyBuildingSettings.ApplyCopy` as candidate game routes for the sweep designation and settings copy.
Check the receiving building's independent range and subsequent errands, then repeat with disabled limits.
Let ONI generate, pick up and transfer the material.
Directly calling `Storage.Store`, forcing a chore or consulting the mod's own eligibility predicate would invalidate the gameplay proof.
[Temperature semantics](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureConstraints/DeliveryTemperatureConstraint.cs) · [Independent reference cases](../../mods/delivery-temperature-limit-supercooled/Tests/ReferenceTemperatureModels/ReferenceTemperatureEligibilityModel.cs) · [Fetch and copy acceptance](2026-11-25-oni-u60-mod-compatibility.md)

### SLICE-003. Verify the ordinary Storage Tile delivery path

**REQ-003 · DEC-004, DEC-005.**
Use one identified Storage Tile, a reachable Duplicant and two ceramic piles in the same world.
Record the tile's prefab, serialized identity and cell.
Storage Tiles have a dedicated prefab registration path and a single-material selector.
The game may create a Duplicant errand to apply a changed selection.
Wait for the native target tag and ordinary filter to agree on Ceramic, with no pending switch.
Hold deliveries during material selection until the errand observers are attached.
Record the effective material and limits at each qualifying refusal and deposit.
Reuse the Storage Bin trial's measured cold deposit, product-attributed hot refusal and subsequent delivery of that hot source after relaxation.
Track the actual Duplicant, item or split, destination and mass increase for both deliveries.
A full tile cannot establish a reversal.
The routine trial can run on the colony floor.
An eventual rocket-specific result also requires observed craft/interior ownership and the transfer's actual world.
The fixed candidate's human rocket and save/load rows retain their listed prerequisites.

In the first Blueprints trial on build 764961, the measured world contained no Storage Tile.
ONI placed one at cell 137496, applied the normal Ceramic selection, and rejected a native-eligible pickup from the 336.63 K pile.
The tile stored 200 kg and 800 kg from the cold pile.
The second deposit was traced to its Duplicant and errand.
The first errand had already started when the observers attached.
The native 1,000 kg capacity was full when the limit was cleared.
Attempt `2bdada0183944960b9540803d4cd737d` therefore records an inconclusive reversal.

For the rerun the maintainer authorized reducing only the measured 1,000 kg cold ceramic pile at cell 137487 to 200 kg in a fresh private Blueprints copy.
Attempt `6f40ecae29be4921824425d7fad4ba8e` passed on retail build 764961 with candidate `2026.11.30`.
The tile at cell 137496 received 200 kg from the cold pile at 253.33 K with `[250, 295) K` active, leaving 800 kg free.
The mod rejected the 336.63 K pile after the native pickup check accepted it.
Once the upper limit was cleared, the same Duplicant delivered 600 kg from that hot source at 336.57 K. The tile's stored mass rose from 200 to 800 kg.

Confirmation `b971765a95ed4f32af7b62ad6ca5f23e` passed on another fresh copy with the QA companion and runner at `72476e6`.
ONI reported no reservation on the cold pile before or after preparation.
Its available mass changed from 1,000 to 200 kg.
A Duplicant delivered 200 kg at 253.31 K. The ordinary tile rejected the 336.63 K source while its actual limits were 250 K inclusive and 295 K exclusive.
After the limit was cleared, another Duplicant delivered 800 kg from that source at 336.57 K, filling the remaining capacity.
External readback at `c131ed2` reproduced both passes and the original full tile's inconclusive verdict.
Both game processes exited normally, and the original save SHA-256 matched the input digest after the runs.
All 647 pipeline tests passed on that reader revision.
[Prefab eligibility](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimitedDeliveryTargetPrefabConfigurator.cs) · [Release acceptance profile](../../mods/delivery-temperature-limit-supercooled/oni-mod-pipeline.toml)

### SLICE-004. Compare construction delivery across two real starts

**REQ-004 · DEC-002, DEC-004, DEC-005.**
For the approved Blueprints comparison, place one 400 kg Ceramic Insulated Tile blueprint at the measured empty cell 137496 in each private copy.
Prepare 100 kg each from the unreserved cold and middle ceramic piles.
The unreserved 1,000 kg hot pile retains its original mass.
Use the existing default bounds of 223 K inclusive and 318 K exclusive in both processes.
The disabled arm uses the original absent options file.
For the enabled start the maintainer approved a temporary version 1 Kelvin options file with only `UnderConstructionLimit` set to true.
Restore the original absence after ONI exits, removing only the authorized file with its expected bytes and the newly created directory if empty.
Start two separate player processes from equivalent copies of the same fixture with construction temperature limits on and off.
Capture effective startup settings from the loaded mod.
Place the blueprint through the ordinary build flow, allow a Duplicant to supply it and observe the material and mass reaching the site.
Probe `BuildingDef.TryPlace` as the placement route and `Constructable.OnFetchListComplete` as a completion signal to correlate with the actual supply transfers.
Construction completion by itself loses the distinction between material sources.
With the option on, prove an accepted material is delivered and the rejected material stays out.
With it off, prove the previously rejected material reaches the equivalent site.
Control for filters, construction priority, reachability, available duplicant and material tag.
A settings edit still pending restart leaves the comparison inconclusive.
Keep both process results under one comparison identity with distinct run IDs.

Comparison `b55eadab0d224242a3f343f229904c2b` passed on retail build 764961 with candidate `2026.11.30`.
Both windowed processes loaded the same QA companion from `bc3bb23` and the same three Duplicants in separate private Blueprints copies.
The enabled arm, `64977f1cef994877a21ba241b0804772`, observed 45 simulation seconds.
Duplicants delivered 100 kg at 300.12 K and 100 kg at 253.44 K. The product changed the native decision for the 336.64 K pile from eligible to ineligible at that same blueprint.
The disabled arm, `b2cc686fd7144e0aa67b1e613a4d37d8`, recorded a 200 kg delivery from the designated hot pile at 336.60 K and a second 200 kg deposit whose original pile could not be identified.
The first evaluator marked that arm inconclusive.
Version 2 verified the hot delivery independently and counted the second deposit only toward the 400 kg site demand.
It reproduced the original arm verdicts before evaluating the pair.
Both processes exited normally, gameplay observers detached, the original save digest matched, and the temporary options path returned to its original absent state.
All 669 pipeline tests passed at `b6d6421`.
[Construction settings](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimitOptions.cs) · [Blueprint and material owner](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/ConstructionMaterialTemperatureLimit.cs) · [Restart contract](../../mods/delivery-temperature-limit-supercooled/Source/Options/OptionsEditSession.cs)

### SLICE-005. Round-trip saved settings and reject stale colony state

**REQ-005 · DEC-004–006.**
The supplied historical `Blueprints 0.sav` has SHA-256 `4b8c75668eea068561b19284b3f77dbe70f700078c9176acf7c871e16200376b`, producer build 744825 and save format 7.38.
The read-only native prefab inventory found 55 prefab groups and no standard bin, Smart Storage Bin or Storage Tile.
Its legacy building-limit migration case is unavailable.
The current 7.39 fixture has 57 groups, one standard bin and one Smart Storage Bin, with disabled temperature limits in both serialized components.
Both files report the same colony identity.
Use `inspect-save-fixture` to check a replacement save's producer-recorded identities and bounds before launching a player.
The maintainer then supplied `Proto 321.sav`, SHA-256 `82b88c189ec2e59b93b772a3f1213ac72b268e195d3d3df33a686965a9d8743b`.
This distinct cycle-320 colony was written by build 679336 in format 7.36.
It contains 99 standard bins, two Smart Storage Bins and 12 Storage Tiles.
The bins have producer-written limit components; the old tiles have no stored limit component.

The first native write on this account also refreshed the existing `RetiredColonies/Proto/Proto.json` through ONI's normal summary writer.
No image in that history showed a creation or modification during the attempt.
The return to the menu raised a native `Game.StopBE` exception.
The run retained a verified private checkpoint but did not complete.
Later runs use the native pause screen and safe-save controls, wait for the private preview writer, and route the summary and timelapse writers to the attempt's private history tree.

| Private input                   | Native attempt                     | Result                                                                                                                                                                                                              |
| ------------------------------- | ---------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Current build 764961 checkpoint | `595c729b8d29461b8a0995f5f7e53bc0` | The bin retained `[247, 317) K` and the rocket tile retained `[281, 325) K` after two real main menus and the intervening Blueprints colony.                                                                        |
| Original legacy build 679336    | `5ad365ebc44040de9f2ca2716042a7d4` | The original bin restored `[0, 303) K` and the previously unconfigured rocket tile initialized disabled. The saved and reloaded checkpoint retained the new bin range `[245, 315) K` and tile range `[283, 323) K`. |

Both runs observed product session generations 1, 2 and 3, rescanned the saved targets by native identity, and verified the independent checkpoint bytes, disabled control, original inputs and normal exit.
The designated tile was in interior world 9 of craft 8180788.
The 45-second post-reload delivery control remained inconclusive.
The selected bin had no accepted material tags, and the full rocket tile had no Duplicant in its world.
The successful legacy retry confirmed private history protection through process quit and its captured log passed independent review.
The normal Proto summary retained the hash measured after the initial native write.

Attempt `6945653a6fed4269a1ee36cfff5e9d6f` selected a second, empty Storage Tile in the same grounded rocket.
The native save recorded and restored its 283–323 K range before the trial prepared either target.
The private copy had no Duplicant in interior world 9 and the capsule crew list was empty.
Duplicant 6971698 boarded from world 0 and delivered 1,000 kg of Glass at 309.16 K to tile 8214294.
The ground bin received two 1,000 kg Regolith deposits with no recorded worker or chore.
Its Duplicant control remained inconclusive.
The original save contains two Auto-Sweepers near the bin.
Attempt `f154507947284190a73eab067aa69eff` detected one with native reach to the destination and excluded five accessible material tags.
Two Duplicants then supplied 100, 400 and 1,500 kg of Sandstone at 296.41, 307.13 and 256.00 K to the bin within the restored 245–315 K range.
The assigned worker entered the rocket using an individual movement order.
The tile received 1,000 kg of Glass in range, but this attempt did not identify its worker.
Each target had an independently attributed delivery across the two runs.

Attempt `2de6f18d96f74e9387b6e1af32104338` traced both targets in the same post-reload session on 1 December 2026.
Duplicant 6971698 entered the grounded rocket before the tile requested Glass.
ONI assigned chore 30362 to Duplicant 7135399 in world 0 and the same worker deposited 1,000 kg of Glass at 309.15 K into tile 8214294 in world 9.
Two Duplicants delivered 2,000 kg of Sandstone to bin 8641761 at temperatures between 255.97 and 307.13 K.
The bin's restored range was `[245, 315) K` and the tile's was `[283, 323) K`.
The original evaluator recorded an inconclusive result because the assigned boarder and scheduled tile hauler differed.
Version 2 replayed that record, passed both game-scheduled delivery controls and kept the two worker identities visible in the separate assessment.
The original save, private checkpoint, terminal session identity and private history protection all reconciled.

Maintain the project's current-build fixture recipe and a description of the maintainer-supplied historical colony.
Record each fixture's producer game and mod versions, input digest, DLCs, world-local cells, building roles, starting limits and expected reachable material.
For the current fixture, record the colony seed, generation settings and the steps from a new game to the first native checkpoint.
Rebuild it on the named game version and verify roles and controls before freezing its bytes for a run.
For the legacy trial, verify the maintainer's private pre-U60 QA save against its recorded SHA-256 before making the run copy.
If the save or its provenance is missing, record the legacy case as `unavailable` and continue with the current-build fixture.
Reject a mismatched hash before launch and preserve the expected and observed digests in the local result.
On its first U60 load, compare the legacy colony's saved limits with values recorded by its producer before assigning any new ones.
Give a bin and a rocket Storage Tile different bounds.
Save through the retail save flow into a run-owned output.
Wait for successful save completion and record its identity.
Return to the main menu, enter a distinguishable second colony and load the exact saved copy.
Resolve buildings afresh by serialized game identity where available, prefab, world and cell.
Verify the serialized `KPrefabID.InstanceID` on U60 and use the independent fixture roles to disambiguate objects across loads.
Unity's transient instance ID cannot establish persistence.
Observe both limits and real subsequent deliveries.
Require evidence of a new session generation and check that old callbacks or values cannot satisfy it.
Include a disabled limit and the native Copy Settings behavior in a relevant fixture.
Run the current and pre-U60 cases separately.
Preserve originals read-only, compare their hashes after the trial, and keep all autosaves and native save previews in the disposable environment.
Stock ONI may create its own timelapse preview during save.
The test uses state and file evidence and never collects or judges images.
[Persisted bounds](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimit.cs) · [Session shutdown](../../mods/delivery-temperature-limit-supercooled/Source/KleiImplementationAdapters/DeliveryTemperatureGameSessionShutdownPatches.cs) · [Legacy and current observation contract](../../tools/oni-mod-pipeline/manual/preparing-releases.md#perform-every-human-acceptance-check)

### SLICE-006. Exercise live side-screen editing and keyboard routing

**REQ-006, REQ-007 · DEC-002, DEC-004.**
Attempt `789f07cb4cb84886b1f61b9380d2244a` exercised editing, keyboard routing and post-clear delivery together on build 764961 with the frozen candidate.
ONI displayed 30 °C when the upper limit was entered first and stored 303 K. Adding a 10 °C lower limit stored 283 K. The invalid 40 °C lower draft left both committed limits intact and produced validation text.
Programmatic Delete events went through the focused TMP editor, and the separate native Clear button also disabled the limit.
The released bin received 200 kg from the hot source at 336.59 K.
The same mapped D action panned the camera with the panel closed, open and released.
With the high field focused its input screen consumed the press and release; the camera X coordinate remained 175.324554.
The original evaluator used U+00B0 for the degree sign. The retail Celsius suffix uses U+00BA.
Version 2 reassesses the recorded field values, camera routing and delivery as passed while preserving the original verdict.
This run recorded validation text and prior committed values; newer observations also record whether the feedback row is active.
Use a windowed QA player.
Start with an eligible building whose limits are disabled, open its live side screen and record the EventSystem selection, TMP field focus, displayed units and values, and persisted limits.
Enter the upper bound first, edit both fields, commit, and exercise the clearing behavior.
Verify both fields and the target's disabled state, subsequent ordinary delivery and continued frame progress.
Exercise an invalid or cancelled draft and verify the prior committed state survives.
Distinguish the live text-edit route, the panel's Clear button and a physical Delete key.
If the retail input stack cannot deliver a programmatic Delete through the real text-edit route, cover the available paths and retain a partial result for the original Delete gesture.
Setting component fields, calling the setters or invoking an isolated listener does not establish the complete UI scenario.

Start with a stationary camera away from its bounds and a mapped game action that visibly changes its numeric position or target outside editing.
Queue that action through Klei's input controller with the field focused and observe event consumption and camera state.
Probe `KInputController.QueueControllerEvent` and normal dispatch for matched press and release events.
End editing, wait for the real end-of-frame capture release and repeat the same action.
Require an open-panel/unfocused control and a closed-panel control.
Log the input layer and actual movement.
Physical keyboard layout, OS focus, visual layout and native IME behavior remain separate human observations where relevant.
[Widget and field callbacks](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitUserInterface/TemperatureLimitWidget.cs) · [Capture and release](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitUserInterface/TemperatureLimitInputScreen.cs) · [Existing UI contracts](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureAssemblyContracts/TemperatureLimitInputScreenContractTests.cs)

### SLICE-007. Correlate logs and test the live support-report dialog

**REQ-008, REQ-009 · DEC-003, DEC-004, DEC-006.**
From the first boot, correlate the actual player's log interval with the run ID, initialization, candidate activation, scenario progress, relevant Harmony/Unity/mod diagnostics and terminal marker.
Detect log rotation, missing intervals, exceptions, disabled gameplay and missing heartbeats.
A previously healthy session, a silent startup or a truncated excerpt cannot prove a clean session.
Tie every interval to its own process.
Link the two separate construction processes through their shared comparison identity.
On 1 December 2026 the maintainer chose a measured report over the separate windowed processes for the bin, tile, both construction starts, editing and save/reload.
Bind each result to its own attempt, PID and start time, and require matching fixture, QA companion and comparison identity for the construction pair.
Retain each log's hash, ordered marker lines and runtime diagnostics.
Identify whether the host captured its digest at shutdown or first inspected it later.
The report leaves stability across all five cases in a single process unverified.
The save case separately checks three successive colony sessions within one process.
The 1 December report reviewed 12 distinct windowed processes for the release candidate and included every required role.
Six process logs had a matching digest captured at exit and all their markers.
The earlier bin, fallback, tile, two construction and side-screen logs contained their gameplay markers but lacked the terminal marker and an exit-time digest.
No relevant diagnostic was detected in the 12 files.
The overall log verdict is inconclusive.
The local report SHA-256 is `43e1f3395e2ba2dee897a2e82a1fe16a8dceda25ccbcfd628e3718cccc03c8b2`.
When enforcement or its UI disables itself, retain the actual `DTL-GAMEPLAY-DISABLED` or `DTL-UI-DISABLED` event and observe the warning count and restart behavior.

The maintainer approved the synthetic support test in a fresh private Blueprints copy on the shared Windows account.
Attempt `e79b2a7ccc274cd3a0815a28ce669807` stopped before the first click because the control had no visible pointer target yet.
After waiting for a native raycast to reach the actual widget, attempt `44b0546ee4724dadb5cb47518cab6413` passed all five cases on build 764961.
Default creation produced a 13,604-byte private report with zero product log opens and zero browser callbacks.
The opted-in case redacted the synthetic path and captured exactly one 1,160-character issue URL inside the game.
The missing stream supplied zero bytes.
The shortened stream supplied 6,291,456 of 6,422,528 synthetic bytes.
The blocked writer showed the failure status with zero issue requests or callbacks.
The normal support-report directory and product options file were absent before and after the run.
The complete process log passed independent review.

Open the real Options dialog in the isolated player.
With the default log choice, activate local report creation and observe zero product log-opener calls and zero browser callbacks.
Parse the created JSON from the actual QA report directory and match its fresh report ID and visible status.
The runner may independently read its own session log.
With explicit log inclusion, use a wholly synthetic QA log marker, the real serializer and the real writer.
Match included/unavailable/shortened status and redaction facts to the saved bytes and rendered UI.
For Continue to GitHub, capture the final game-side browser handoff locally and decode the fixed-form URL.
Assert exactly one callback containing only the new summary, a matching ID and the saved shortening fact when applicable.
A failed creation must never reuse an earlier callback or report.
Exercise a missing log and a bounded shortening fixture separately.
Reuse the current consent and URL owners.
Prove the intercept is limited to the last external browser boundary before exercising Continue.
If that boundary cannot be captured safely, run local creation only and label the live handoff unverified.
Keep the bound desktop test as separate evidence of final serialization trimming.
Do not change the shipping privacy limits or cause a browser, upload, public issue or telemetry request.
[Options dialog](../../mods/delivery-temperature-limit-supercooled/Source/Options/DeliveryTemperatureOptionsDialog.cs) · [Session and handoff](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/Core/SupportReportSession.cs) · [Player presenter](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/SupportReportPlayerPresenter.cs) · [Reporting limits](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/Core/SupportReportLimits.cs)

### SLICE-008. Deliver the maintainer workflow and preserve the Uploader boundary

**REQ-008, REQ-010, REQ-011 · DEC-001, DEC-006.**
Document one candidate-to-result example, rerun of a single scenario and diagnosis of an incomplete run.
Read back the external result and show the candidate digest, fixture identity, launch mode, player mode, controls, skipped or unavailable scenarios and observed outcomes.
The game host and controller must agree on the terminal identity before a pass is printed.
Verify repeated or interrupted invocations cannot overwrite a completed result, an installation receipt, or files owned by the player.
Reuse the existing listing renderer, exact-candidate row and verifier to check encoding, canonical CRLF, blank lines, BBCode structure, preview and link to the candidate digest.
The authenticated Notepad-to-Uploader paste, displayed line structure, cancellation and recorded app versions remain with the operator.
The offline listing check for candidate `26e619e0f002f5d248c3b0a2e80c6de6568ec2ab61ef02334d4a59c59ca374c9` measured 7,199 description bytes with 41 blank lines, 1,068 change-note bytes with four blank lines, and a 427,586-byte PNG preview.
Both text files used BOM-free UTF-8 and canonical CRLF.
The named passing `ExactReleaseCandidate` row was verified in the separately retained TRX with SHA-256 `e5ed007b53b241d87dd1d6369f7ddeb6ccd38a89af64edbfab8bbadb88237504`.
Rehearse with all updates disabled under the existing manual contract.
An external gameplay report never populates `acceptance-test-results.json`, grants `ready-for-upload` or records a publication.
[Listing renderer tests](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/WorkshopListing/ListingTextRendererTests.cs) · [Interactive recorder](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/AcceptanceRecorder.cs) · [Uploader rehearsal](../../tools/oni-mod-pipeline/manual/preparing-releases.md#verify-the-windows-uploader-text-representation)

### SLICE-009. Determine the headless and compatibility coverage actually available

**REQ-011 · DEC-002, DEC-006.**
The runner now accepts an isolated batch experiment for smoke or ordinary Storage Bin delivery with `--windowed-baseline`.
It verifies the independent process, actual game switches, graphics backend, full log, two measured mod packages, DLC and scenario controls.
The available shared-profile runs establish windowed behavior.
A live batch or no-graphics result still requires the disposable licensed account.

After a passing windowed fixture, try the same approved simulation case on the same build, mod and DLC set in a separate isolated batch-mode run.
Check bootstrap, scene readiness, advancing ticks, positive deliveries, logs and graceful shutdown.
If testing `-nographics`, qualify log capture in that mode explicitly.
Keep windowed UI and keyboard observations in their original mode.
A matching simulation result qualifies only the named case and platform.
If Steam, rendering initialization, logging or frame behavior blocks the experiment, retain windowed coverage and record the narrower outcome.
Use the standalone, FastTrack-absent configuration for the initial suite.
A later FastTrack claim reuses the same copied colony for absent/present runs with the exact optional DLL, distinguishable settings and patch owners.
A different DLC combination, platform or game update requires its own scoped observations.
Ordinary CI can continue checking the controller and evidence-contract fixtures without a game installation.
[Unity player modes](https://docs.unity.com/en-us/engine/6000.3/manual/unity-editor/command-line-arguments/player) · [Existing compatibility criteria](2026-11-25-oni-u60-mod-compatibility.md#slice-005-replace-the-fasttrack-fixture-and-qualify-the-released-beta)

## Execution order, resource limits and recovery

The host/companion integrator owns the local request and result contract and the first isolated run.
SLICE-001 precedes live work.
SLICE-002 proves the end-to-end delivery oracle.
The Storage Tile, construction, reload, UI and support cases can then develop against independent fixture copies.
Changes to shared observers or result interpretation go through their single owner.
SLICE-008 integrates the cases for a maintainer.
SLICE-009 depends on a reproducible windowed baseline.
Missing legacy provenance blocks the legacy row only.
Missing browser interception blocks the Continue row only.

Use bounded simulation ticks for opportunity-to-deliver and a separate monotonic wall-clock watchdog for startup, stalled frames, save completion and shutdown.
Choose evidence-based defaults from repeated good runs and a known fault on the slowest supported QA host before using thresholds in verdicts.
Record effective deadlines, time scale, elapsed ticks and last known phase.
Capture only marked objects and relevant transfer/focus events.
A growing colony must not induce a whole-world scan on each frame.
Bound retained event samples and raw log retention independently.
If required evidence is lost, report the loss and invalidate the affected case.
Compare companion presence with a passive or companion-free control to detect changed errand ordering or timing.
[HISEW resource governance](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/resource-governance.md) · [Architecture and performance](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/architecture-and-performance.md)

On cancellation, request graceful shutdown from the identified test session.
After the configured grace period, stop only a process tree whose ownership was proved.
A Steam-mediated process or an operator-started session with uncertain ownership needs operator recovery.
Keep a crash or timeout record with its last heartbeat.
On resume reconcile the prior attempt, release the QA profile lock only after its process has ended, and start the retry from fresh fixture copies.
Remove only run-owned staging, log copies and scenario output subject to the selected retention policy.
A failed containment check prevents further writes or automatic cleanup at the disputed path.
The source fixtures, real Local install and immutable candidate remain independently verifiable.

Use the established development commands for their original purposes, including `npm run test:pipeline`, `python -m unittest discover -s tests -p "test_*.py"` and `oni-mod-pipeline test --mod mods/delivery-temperature-limit-supercooled`.
Add controller tests around process/clock/OS handoffs, companion behavior tests around native boundary events and a separate licensed-host smoke run.
A passing host unit suite or a fabricated JSON fixture cannot replace the real-player result.
At implementation revision `4de120a`, all 777 pipeline tests passed.
The Python suite ran 112 tests with three skips.
That revision reproduced both the 12-process log report and the version 2 post-reload assessment from the retained native observations.
The compiled companion passed its startup, saved-mod notice, permit, pipe, support-handoff and save-history probes on Windows.
An independent static reviewer verified the private ownership checks and the worker-world readback.

At final handoff independently inspect the frozen implementation and evidence, including a known wrong transfer, wrong candidate, bad fixture and a positive control.
Assess filesystem containment, launching authority, log privacy and accidental distribution with the applicable native security reviewer once authorized.
Retain actual scope, results and platform gaps.
[Maintained commands](../../package.json) · [Development testing](../../tools/oni-mod-pipeline/manual/building-testing-and-installing-mods.md) · [HISEW verification](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/verification-procedures.md)

**Rollout and reassessment.**
Start with one local maintainer and one checked fixture.
Enable each additional scenario after a reproducible positive control and an adverse observation.
Stop on unexpected writes, external communication, wrong loaded bytes, unavailable DLC represented as a pass, contradictory delivery observations or a runner that can change release evidence.
Reassess the launch strategy if an OS/account boundary fails, the game changes the save or input path, or a helper would need a new production hook or network authority.
Reassess release policy separately if the maintainer later wants automated results to carry formal acceptance credit.
Rollback consists of ending owned runs and disabling/removing the companion in the QA profile.
Preserve prior reports with their schema/version and scope.
This design requires no game save migration or backfill.

The maintainer approved the QA companion project, its empty dependency lock and its two ONI metadata files.
Further project, lockfile, CI, profile or policy changes require their own configuration proposal.
Obtain the repository's required approval for the exact file and setting, effect and smallest edit before changing them.
No persistent User or Machine environment change or global player setting is part of this plan.
