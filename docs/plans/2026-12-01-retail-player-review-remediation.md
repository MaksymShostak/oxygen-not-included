# Remediate the retail player automation review

**Implementation baseline, 1 December 2026.**
The maintainer requested all twelve fixes from the Brooks review of `c11df36`, a plan-only baseline commit, then signed implementation slices.
This is an R2 change.
A QA run can write player history, control a running game, or mislead a release decision.
The intended result is a protected fixture and evidence another maintainer can independently evaluate.

The controlling gameplay contract is the [retail automation plan](2026-11-30-oni-retail-player-automation.md).
The review covered twelve concerns.
The mapping below reproduces them so implementation does not depend on the local, ignored review report.
Project configuration needed for these slices has explicit maintainer approval.
The existing per-case shared-profile permissions, disposable saves and human release gates apply.
The branch and checkout are the existing ones.

Use the sibling HISEW planning and implementation procedures at `e4056abe5906ff9fd0bd2ddfb527b4d02a58c2c4`, including engineering principles, architecture and performance, verification routes, and plan and slice commits.
The installed skill catalog has no active HISEW launcher for this checkout.
Git provides the durable baseline and evidence references.
[Planning procedure](https://github.com/Hadden-Industries/software-engineering-workflow/blob/e4056abe5906ff9fd0bd2ddfb527b4d02a58c2c4/skills/hadden-industries-plan-software-change/SKILL.md) · [Engineering principles](https://github.com/Hadden-Industries/software-engineering-workflow/blob/e4056abe5906ff9fd0bd2ddfb527b4d02a58c2c4/method/engineering-principles.md)

## Decisions and acceptance

| Decision                        | Owner and invariant                                                                                                                                                                                                                                                                                                                          |
| ------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| DEC-1 · Player custody          | The companion owns a particular private colony and its verified native history routes. The host owns the authenticated process handle. Only a terminal acknowledgement of that specific fixture during actual teardown authorizes isolated-process shutdown recovery. Losing contact or changing scene leaves recovery with the operator.    |
| DEC-2 · Evidence                | The host owns terminal policy for live and retained records. Native callbacks and fixture observations remain independent of the product eligibility rule. Preserve the recorded assessment and version when reporting newer conclusions. Missing proof is inconclusive, a measured contradiction is failed or invalid input as appropriate. |
| DEC-3 · Product reporting       | The installed game owns runtime metadata. The final bounded report document owns both its local JSON and its issue summary. Consent belongs to the dialog. URLs and synthetic log content remain inside private test storage.                                                                                                                |
| DEC-4 · Verification deployment | The public CLI, separate QA companion and shipped mod retain their current deployment boundaries. Use the existing locked dependencies, signed candidate reader, support writer, known-path redactor, reference acquisition and test frameworks. The Windows probes use the existing trusted C# selection and pinned private package.        |
| DEC-5 · Release identity        | The support fixes change the shipped assembly. Use the project's date-version convention and set the next working mod version to `2026.12.1`. Preserve the existing `2026.11.30` candidate, receipts and observations. A prepared successor requires fresh qualification and human acceptance.                                               |

The old support attempt `44b0546ee4724dadb5cb47518cab6413` recorded build 764961 independently of four JSON files identifying 764025.
The retained legacy delivery assessment `2de6f18d96f74e9387b6e1af32104338` proves both restored targets.
The current-build attempt `595c729b8d29461b8a0995f5f7e53bc0` proves persistence and lacks a qualifying delivery.
These are comparison inputs with known limitations.
The six historical logs without shutdown digests keep their original binding status.

## Implementation slices

### SLICE-001 · Protect history whenever the shared simulation advances

**Finding 1 · REQ-01 · AC-01 · DEC-1.**
Install the existing verified retirement-summary and timelapse redirection before admitting the first private fixture in every shared-profile scenario.
Retain the save/reload protection in the isolated account.
Bind new requests to a compatible companion and require evidence that protection remained installed at teardown.
A transformation or signature mismatch must stop fixture loading.
Keep unrelated colonies on the native history path.
Distinguish an explicit foreign filename from a temporarily empty filename during owned scene teardown.

The installed build's ordinary autosave calls `SaveColonySummaryData` before its autosave-specific handling.
The normal history destination is independent of the working save's directory.
Exercise the compiled protection against the actual writer instructions and test admission for a shared non-save case, incompatible companion, foreign scene and teardown.
A disposable-profile cycle-boundary trial must leave a pre-existing control summary and history files byte-identical while the private output receives the write.
Never use irreplaceable history as the adverse control.
[History owner](../../tools/oni-player-tests/PrivateSaveHistory.cs) · [Companion lifecycle](../../tools/oni-player-tests/RetailSmoke.cs)

### SLICE-002 · End recovery authority when the owned scene is uncertain

**Finding 2 · REQ-02 · AC-02 · DEC-1.**
Retain normal authenticated quit for the active private scene.
Guard any host close or force-stop of an isolated peer with a verified teardown acknowledgement.
Initial ticks, a successful handshake, or an earlier permission to load provide insufficient current authority after EOF.
Record the pending recovery and prior attempt ID for an operator who confirms the process ended.
A shared player always retains operator control on disconnection.

Use the existing host recovery boundary and its substitutable stop action.
Drive successful handshake and ticks followed by a scene change, a pipe loss, a watchdog before teardown, and a matched isolated teardown.
Only the last case may invoke owned-process recovery.
A process started by Steam and an operator-started process both use these rules.
[Host runner](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailSmokeRunner.cs)

### SLICE-003 · Reconcile terminal evidence and bound log failure

**Findings 4 and 5 · REQ-03 · AC-03a/b · DEC-2.**
Share one terminal decision between execution, normal readback and offline reassessment.
Zero exit, an unchanged working copy, confirmed observer detachment, terminal acknowledgement and the correct fixture identity are prerequisites for a pass.
A fatal product or companion diagnostic attributed to the same process overrides successful gameplay and tick markers in windowed and batch modes.
Preserve the separate assessment of historical logs missing their full interval.

Use the existing terminal reconciliation and session-log classifier.
Version the new evidence requirement explicitly.
Existing full records remain replayable by their recorded evaluation rules.
For a historic smoke pass with missing terminal proof, expose the original status and an incomplete current conclusion.
An explicit contradiction cannot qualify for a new comparison.
Verify every absent or false terminal field, a paired tick sequence with `DTL-UI-DISABLED`, a mixed or unbound log, and normal positive closure through the CLI.
Keep case-specific control verdicts available when process reconciliation fails.
[External reader](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SmokeResultReader.cs) · [Log classifier](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SessionLogReview.cs)

### SLICE-004 · Qualify the exact current fixture producer

**Finding 6 · REQ-04 · AC-04 · DEC-2.**
Compare the producer build read from the hashed save with the actual handshake before authorizing a current-build load and again during evidence evaluation.
Continue accepting verified pre-November fixtures for migration.
A different post-update producer receives an explicit mismatch and cannot qualify the current-build control.
Preserve the identities and original recorded status of historical runs.

Test exact equality, 764025 versus 764961, and the 679336 legacy input.
Qualify an actual current-build checkpoint using a fresh private Proto copy, the distinct Blueprints sentinel and the authorized grounded-capsule supply preparation.
Require independently attributed, in-range deposits at the restored bin and tile.
Record a missing opportunity as inconclusive.
The prior legacy evidence remains separately attributable.
[Save evaluation](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SaveReloadEvidence.cs)

### SLICE-005 · Observe both bins during fallback

**Finding 7 · REQ-05 · AC-05 · DEC-2.**
Register both native storage identities during the bounded copy-and-sweep phase, including the default two-pile route.
The rejected and accepting destinations depend on sweep orientation.
Select the stream for the successful sweep explicitly and evaluate physical deposits on the original bin against its independent bounds.
Keep event capture confined to the marked pair and the existing observation budget.
An explicit empty alternate stream and a missing stream carry different meanings.

Version new fallback coverage and preserve historical recorded verdicts.
Use an attributable forbidden deposit at the original after a valid rejection, an empty alternate stream with a real receiver success, a missing stream, wrong mass or identity, the intermediate route and a post-deadline event.
Also check the bounded-only verdict before reversal so a known failure cannot be hidden behind a stalled second phase.
[Native delivery observer](../../tools/oni-player-tests/StorageDeliveryTrial.cs) · [Fallback evaluator](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/StorageBinFallback.cs)

### SLICE-006 · Require an achievable combined side-screen sequence

**Finding 8 · REQ-06 · AC-06 · DEC-2.**
Retain independent editing, keyboard and delivery verdicts.
The combined verdict must also establish the order emitted by the actual game-side iterator.
Anchor the closed-camera interval before panel opening, the open control before the high-first edit, focus and release between the bounded and invalid edits, and delivery after Clear.
Adjacent observations may share one frame or simulation time.
Use the recorded trial envelope where available.
Update the generated positive fixture to match the native order.

Exercise the old overlapping fixture as a negative control and retain valid equal boundaries.
Preserve exact v1/v2 readback and replay the recorded Blueprints observations with the new rule.
Outcome and timestamps must identify the same bin, world and attempt.
[Side-screen evidence](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SideScreenEvidence.cs)

### SLICE-007 · Report and verify the loaded game build

**Finding 3 · REQ-07 · AC-07 · DEC-3/5.**
The product support collector must obtain runtime build and branch through loaded game metadata.
Both were compiled as literals in the reference assembly.
Preserve the existing unavailable-fact representation for unsupported metadata.
The controller must independently compare the JSON build and the rendered summary build with the authenticated player build.
Keep the final file digest, consent and handoff controls.
Persist measured build facts for new evidence and identify missing measurements in older evidence.

Use independently different reference and runtime builds and a wrong or missing JSON/summary build.
Run repository product tests on the merged shipping assembly and the support inspector tests.
Reinspect the retained mismatched files with the new checks.
The new production version is independently identifiable.
[Product collector](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/KleiSupportReportSnapshotReader.cs) · [Support inspector](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SupportDialogEvidence.cs)

### SLICE-008 · Agree on the final capped issue handoff and private metadata

**Findings 10 and 11 · REQ-08 · AC-08a/b · DEC-3.**
Use the existing bounded serializer, summary renderer, issue URL builder and immutable generation flag.
The final written report for a requested handoff must agree with the URL derived from its final contents, including when percent encoding triggers the 1,800-character limit.
Pass the handoff intent through the product's report creation boundary.
Only successful publication of fresh local bytes can authorize the final browser callback.
A local-only action and a failed creation issue zero callbacks.
Preserve the strict 12 MiB limit after any flag or log change.

Apply the known-path redactor to free-text active-mod facts before they enter the serialized report, retaining ordering, availability, collection limits and legitimate text.
Use synthetic metadata with a known user path and an ordinary mod name.
Boundaries include an uncapped link, a deliberately capped synthetic summary through the actual writer and captured handoff, the zero-callback paths, and standard JSON without a `playerLog` property.
A shortened log excerpt alone does not establish a shortened URL.
Never submit the URL or read a personal log to qualify these cases.
[Support reporting](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting) · [Live report controls](../../tools/oni-player-tests/SupportDialogTrial.cs)

### SLICE-009 · Carry bounded diagnostic locations into multi-process reports

**Finding 12 · REQ-09 · AC-09 · DEC-2.**
Project the classifier's existing bounded line/category entries into each process row alongside its total count, marker positions and binding status.
Keep the distinction between historical inspection and capture at exit, preserve construction pairing, and identify the new output shape.
Do one pass over the already bounded evidence.
Exercise a nonzero diagnostic in a historical log, a bound failure, and a clean log.
The multi-process output must contain no raw diagnostic text, paths or private log excerpts.
[Process report](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/GameplayLogSet.cs)

### SLICE-010 · Execute compiled Windows probes in the maintained checks

**Finding 9 · REQ-10 · AC-10 · DEC-4.**
Reuse the trusted C# selection, the existing pinned private Managed reference acquisition and the current SDK.
Run sampling, pipe, session/permit, saved-mod notice, private history and support-boundary probes with the actual compiled companion and merged product.
The Windows job needs only checkout read and private-package read.
Validate event trust and the selected revision before acquiring references.
Use separate PowerShell processes, fresh scratch where required, and propagate every exit failure to the maintained completion gate.
Keep private reference and product binaries in runner-local storage.

Verify the job is required on a relevant trusted selection, excludes an untrusted fork, fails on an unsuccessful probe, and adds no private-package privilege to the ordinary worker.
Exercise the local Windows invocation against the pinned references.
Hosted verification requires a GitHub run.
Reuse existing action pins.
[C# workflow](../../.github/workflows/codeql-csharp.yml) · [Check selection](../../tools/ci/checks.py)

## Integration, verification and release

Implement custody before any new shared-profile simulation.
The lead owns the host and companion handshake, terminal status, evidence versions, product integration and final assessment.
After this plan commit the gameplay observer, product reporting and trusted CI slices can be developed on disjoint files.
Keep test-first red/green evidence with each change or identify the characterization/retained-fixture route.
Sign each coherent slice using a detailed per-file message.
Preserve prior reports and candidates.

Run focused TUnit cases through the repository's `dotnet test --project` entry, compiled PowerShell probes, Python selector/gate tests and `markdown-quality` on changed Markdown.
Run the full pipeline suite and the mod's provenance-bound test command on the frozen implementation.
Inspect the final source and security-sensitive lifecycle independently.
Include actual commands, test counts, live attempt IDs, scope and unexecuted environment-dependent checks in the handoff.
[Development test procedure](../../tools/oni-mod-pipeline/manual/building-testing-and-installing-mods.md) · [Release procedure](../../tools/oni-mod-pipeline/manual/preparing-releases.md)

Use the current-build and legacy receipts as versioned inputs.
A wrong build, missing guard, unknown evidence version, wrong world, or unexplained diagnostic cannot be promoted by retrying.
Abort live work on unexpected external writes, a changed source save, a lost fixture or an unavailable native boundary.
Preserve the attempt, inspect the last acknowledgement, and leave an ambiguous player under operator control.
Revert a defective source slice through a reviewed change and make a fresh build.
A Git revert cannot restore player data or change an existing release receipt.
Only the account holder can perform human acceptance and publication.

## Implementation and verification record

The plan-only commit is `1d56725`.
Candidate `2026.12.1` was prepared from signed revision `ed5649d` in the existing checkout and installed to the managed Local target.
Its run is `20261201T004651.8883330Z-4698f8f68d206ee2` and its content digest is `22e7a069f182472029f21664b2d0b8800df8e0a3ad0a6e5fbdb8d9e270e35109`.
The Local product DLL matched the candidate SHA-256 `4ff646437a91289d3a78d2f059f18b8b5ea6f369d69344f2a3002c76ddf93552`.
The previous candidate retained its original product digest.

| Slice   | Measured result                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| ------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 001–002 | The Windows probes verified the two native history writers, the compiled guard and foreign-scene decisions. Compiled retail metadata connects the periodic scheduler to the summary writer before the native autosave branch. The runtime-admission and recovery tests rejected an incompatible shared companion and an isolated disconnect without authentic teardown. Both authorized live trials confirmed private history through quit. The maintainer selected compiled autosave verification because a disposable licensed profile was unavailable. |
| 003–004 | Public CLI cases exercise incomplete historic smoke evidence, failed shutdown facts, attributed faults and mixed logs. Current Proto `b145d94852ef4fe1a3f16c5c84c10ec6` passed during execution and on offline readback. Its producer and player were both build 764961. The original, sentinel and exact reloaded checkpoint had product session generations 1, 2 and 3.                                                                                                                                                                                 |
| 005–006 | Two-pile negative controls catch an out-of-range original-bin deposit and an unobserved alternate stream. The retained intermediate-pile fallback pass reproduced. One early inconclusive two-pile record predates capture of the ordinary filter snapshots. Its raw record supplies no positive qualification. UI replay of `789f07cb4cb84886b1f61b9380d2244a` passed the ordered v3 sequence and retained the original v1 failure. These were focused and offline checks.                                                                               |
| 007–008 | The new Local product and companion ran all six Options cases in `be38321eec2a4b3ebfa128bd806a06b3`. All five published reports and summaries identified build 764961. The uncapped handoff measured 1,159 characters and the deliberately capped handoff measured 1,799 with its shortening flag set. Default creation opened zero log streams and the failed writer made zero browser callbacks. Raw-file reassessment of the old candidate independently detected its 764025/764961 mismatch.                                                          |
| 009–010 | The schema 2 report reproduced all twelve historical process rows, including the six with exit-bound digests. Tests covered 30 diagnostics with 24 retained locations, a bound fatal event and a clean log. All six compiled Windows probes passed using the same invocation now required by the trusted C# workflow. Hosted execution remains an independent observation.                                                                                                                                                                                |

In the current-build trial the restored bin accepted `[247, 317) K` and the restored rocket tile accepted `[283, 323) K`.
Duplicants supplied 100, 400 and 1,500 kg of Sandstone to the bin.
Duplicant 6971698 boarded the grounded rocket and ONI assigned Duplicant 7018978 to deposit 1,000 kg of Glass at 309.14 K in world 9.
Deliveries at both targets were reconciled using native errand, storage, worker-world and mass evidence.
The two retained live logs passed review with zero unresolved diagnostics.
The original fixtures and the normal Proto retirement summary retained their recorded digests.
ONI exited and the private lease returned to idle.

Preparation passed all 1,041 mod tests, including the five exact merged-writer cases with separate compile and runtime references.
Four independent post-preparation package tests passed, including the named candidate row.
The listing check bound the passing TRX to this candidate digest and validated 7,847 rendered change-note bytes, 7,659 description bytes and the preview.
All 866 pipeline tests passed on the final readback implementation, including current and early terminal-v2 CLI records.
The Python suite ran 116 tests with three skips.
The hosted CI outcome awaits a GitHub run.
Release verification reports `awaiting-acceptance`.
The account holder owns the eight human checks and publication.

Local test outputs, witness records, exact package TRX and listing verification are retained under `artifacts/review-remediation` and `artifacts/player-qa-verification`.
Candidate-specific automated test evidence is indexed inside the immutable candidate.
Reader-only follow-ups through `2a364c1` distinguish complete current records from an early producer that did not retain fixture identity and frame evidence.
Missing historical measurements yield an explicitly incomplete assessment while preserving genuine failure and the original reason.
The final reader reproduced both new live passes from the same fixed files.
