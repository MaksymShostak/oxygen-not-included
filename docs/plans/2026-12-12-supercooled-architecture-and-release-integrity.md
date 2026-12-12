# Supercooled architecture and release integrity

**HISEW implementation plan · 12 December 2026 · R2 · Accepted for local implementation**

## Decision and scope

Address all seven findings from the Brooks architecture audit of [`ff5b2148ade6ec4b6774e33b8b3be8c75831eaee`](https://github.com/MaksymShostak/oxygen-not-included/commit/ff5b2148ade6ec4b6774e33b8b3be8c75831eaee).
The first four have concrete examples of inconsistent decisions or unusable handoff information.
The last three merit smaller changes because they couple unrelated operations, even though no current loss of enforcement, corrupt proof or false reload pass was demonstrated.

**The goal is that the same release inputs lead to the same decision everywhere.**
A maintainer can prepare a candidate, move it between machines and verify its original evidence.
Players get consistent build guidance and the same temperature enforcement, warnings and saved limits.
A QA observer can collect more or less evidence without changing the state under test.

Use the current mod, CLI and companion deployment boundaries.
Move decisions to the component that can establish them and make other components consume the result.
Keep independent checks where the subject changes, such as a staged DLL versus a running assembly or a stored proof versus its original logs.
Do not introduce a new service, shared runtime assembly, general dependency injection framework, new profile version or second evidence format.
No target score, maximum dependency count or elimination of every graph cycle is a completion condition.

**Preserve the prepared release.**
[Windows run 48941073680](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48941073680/job/150525993710) prepared Supercooled `2026.12.12`, run `20261212T062444.0117529Z-2c28c3f79adae41b`, content digest `c9715d53e69461fd5504a85b376390f02ff3bbf2f1e43b26e20076948fdd67e8`.
Its last verified state was `awaiting-acceptance`.
The actual exact-package row passed both checks.
These findings do not invalidate that observation.
Treat the archive as read-only comparison evidence.
Do not edit its documents, replace its receipts, grant it acceptance, or require its recreation to start this work.
A candidate containing later code needs its own source identity, preparation and acceptance.
Keep this work separate from any decision to install, qualify or publish that version.

### Maintainer decisions from the design review

The maintainer settled both operator-facing choices on 12 December 2026.
These decisions govern implementation and its acceptance examples.
They do not approve implementation or change the prepared candidate.

- **Workshop guidance (Q1).**
  Every Supercooled update must state the minimum supported ONI build in both the description and the change notes, even when the minimum is unchanged.
  Players can read either surface independently.
- **Uploader handoff (Q2).**
  Downloadable documents must work after transfer.
  When final verification succeeds with `ready-for-upload`, the latest generated checklist must provide full, copy-ready paths on the verifying machine.
  A move invalidates that handoff until fresh verification succeeds at the new location.

The design has three branches.

1. **Can this revision enter preparation?**
   Check the release inputs and build guidance, then validate the finished package with the same reader used after download.
2. **Can an operator trust this copy?**
   Preserve the proof bytes, verify the extracted layout and distinguish portable instructions from a verified local handoff.
3. **Can observation change the result?**
   Separate reporting from installation state and separate measurement from configuration of the trial.

### Route and authority

This is a methodology-only plan against the inspected checkout.
R2 is proposed because a wrong decision can invalidate retained evidence, affect a public compatibility claim or alter a running game.
Reversal of source is straightforward compared with recovery after a write-once receipt, a public upload or a saved game change.
There is no evidence here of a separate regulated assurance regime.
The maintainer owns acceptance of the exact scope, verification and rollout.
The account holder alone owns Workshop publication.

- Before implementation, compare the actual base, local changes and active consumers with this revision.
  Reopen only affected decisions if a new reader, fixture layout, evidence version or delivery path has appeared.
  Preserve the existing audit history and any unrelated work.
  Freeze the approved plan revision and record the actual base before editing.
- Use the sibling HISEW checkout at `../software-engineering-workflow`, especially `skills/hadden-industries-plan-software-change/SKILL.md`, `method/workflow-progression.md`, `method/engineering-principles.md` and `method/architecture-and-performance.md`.
  The installed planning skill and the sibling planning skill matched at inspection.
  Use the existing implementation process for one independently demonstrable behavior at a time.
  The maintainer authorized local implementation, signed slice commits, and the configuration changes required by this plan.
  This implementation stays local.
  Use the existing approval boundary for any licensed player launch.
- Apply [repository instructions](../../AGENTS.md).
  The two release workflow changes are to retire the inline fixture decision in `SLICE-002` and replace the inline TRX predicate in `SLICE-004`, both in [oni-checks.yml](../../.github/workflows/oni-checks.yml).
  For `SLICE-007`, include the companion check selection and any corresponding step label in the proposed configuration scope.
  The maintainer pre-authorized these planned configuration changes.
  Other configuration changes retain the repository's existing approval requirement.
  Keep both dispatch switches default-off, the trusted main-only Windows job, pinned references, required checks and seven-day release artifact retention.
  No persistent environment, package, lockfile, project, branch or worktree changes are proposed.
- Use the existing ordinary review route.
  Start Codex Security on the final signed revision with GPT-6.3 Astra at Max after the ordinary code reviews have cleared.
  Independent external review is outside this scope.
  Preserve the existing checks for paths, file ownership, input limits, publication and data disclosure.
  Record any additional assurance requirement or remaining gap for the maintainer before the affected release decision.
  No bypass or compatibility shim is authorized.

## Acceptance and traceability

The audit keys below identify individual findings.
The R numbers in this table are Brooks categories, distinct from the HISEW risk class.

| Audit finding                       | Requirement and acceptance criterion                                                                                                           | Decision and implementation | Evidence |
| ----------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------- | -------- |
| F01 · R6 · unusable fixture pin     | REQ-01 · AC-01. Every retail release entry point refuses an incompatible current fixture before spending work on candidate creation.           | DEC-02 · SLICE-002          | QA-02    |
| F02 · R3 · split package check      | REQ-02 · AC-02. CI retains a candidate only if the existing exact-package reader accepts the original external report for that same candidate. | DEC-04 · SLICE-004          | QA-04    |
| F03 · R2 · build guidance drift     | REQ-03 · AC-03. Every update states the validated minimum in both Workshop texts. The README agrees with its source.                           | DEC-03 · SLICE-003          | QA-03    |
| F04 · R2 · runner paths             | REQ-04 · AC-04. Prepared paths survive transfer. Only a successful ready verdict supplies the local absolute Uploader paths.                   | DEC-05 · SLICE-005          | QA-05    |
| F05 · R5 · support and installation | REQ-05 · AC-05. Options reads one status fact. A report still describes one coherent installed state without rescanning Harmony.               | DEC-06 · SLICE-006          | QA-06    |
| F06 · R5 · proof encoding           | REQ-06 · AC-06. A display-only change cannot change the version-one proof digest or the interpretation of retained evidence.                   | DEC-01 · SLICE-001          | QA-01    |
| F07 · R1 · observer controls writes | REQ-07 · AC-07. The caller chooses whether to configure or inspect a bin. Observer presence has no effect on writes or saved bounds.           | DEC-07 · SLICE-007          | QA-07    |

### How the parts fit

```mermaid
flowchart TD
    V["Validate for release"] --> P["Check retail inputs when declared"]
    C["Hosted workflow"] --> B["Prepare release"]
    B --> P
    P --> M["Approved manifest and selected build"]
    P -->|Preparation only, on success| L["Required mod checks and listing claims"]
    L --> D["Candidate and portable documents"]
    D --> T["External package test"]
    T --> Q["Read the original TRX with inspect-listing"]
    Q --> A["Retain the checked package and report"]
    A --> X["Check extracted copy and exact report"]
    X --> G["Install once and run licensed acceptance"]
    G --> R["Record once and replay originals on verification"]
    R --> J["Versioned proof encoding"]
    R --> H["Fixture policy bound to that candidate"]
    R -->|ready-for-upload| U["Local Uploader paths"]
```

The diagram shows the hosted Supercooled route and its shared input decision.
Standalone release validation stops after checking inputs.
The external package test checks completed bytes.
Retail verification independently checks the original six process records and logs behind seven acceptance criteria.
During replay, the manifest comes from the evidence bound to that candidate.
A newer checkout must never change the meaning of an archived decision.

Start with proof compatibility so that the fixture work has an independent regression control.
For each relocated rule, establish parity and remove the superseded check in the same reviewed change.
Do not leave two separately maintained admission rules or a transition in which neither runs.
Close the package and portability work with one hosted rehearsal on the integrated revision.
Options and delivery observation are independently reversible.
They can proceed alongside the release work after their own baseline checks.
Serialize changes to the same workflow, CLI composition point, manual or test fixture builder.
The maintainer integrates the slices on the authorized checkout.
Do not parallelize changes that share those owners.

### What must change together

| Decision owner                     | Consumers to change in the same slice                                           | Independent obligation to retain                                                        |
| ---------------------------------- | ------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------- |
| Retail evidence reader and encoder | Proof creation, stored evidence replay and the callers using bin-owned settings | Compare with previously fixed bytes, including historical records                       |
| Release preparation                | Release-mode validation, tracked source selection and the hosted entry point    | Recheck the actual loaded save, runtime and original logs at qualification              |
| Supercooled metadata               | Both authored build declarations and their required contract test               | Preserve the generated README comparison and installed game reference check             |
| Workshop qualification             | Local inspection and the hosted upload gate                                     | The package test must still derive and attest the actual contents from committed inputs |
| Candidate layout                   | Summary and checklist rendering on preparation and verification                 | Keep the installation destination absolute and tied to the installed bytes              |
| Runtime installation               | Options status read and support snapshot capture                                | Keep scoped failure reporting and exact patch ownership unchanged                       |
| Trial caller                       | Both setup callers and the shared delivery observer                             | Independently assess assignments, rejection, deposit and persistence                    |

## Implementation slices

Paths below name likely edit locations and existing consumers to inspect.
They are relative to the linked directories.
New test cases are proposals even when their containing suites already exist.
Private type names and file splits remain implementation choices.

- [Pipeline source](../../tools/oni-mod-pipeline/src/OniModPipeline) and [pipeline tests](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests)
- [Supercooled source](../../mods/delivery-temperature-limit-supercooled/Source) and [mod tests](../../mods/delivery-temperature-limit-supercooled/Tests)
- [Player companion](../../tools/oni-player-tests), [repository checks](../../tests) and [release manual](../../tools/oni-mod-pipeline/manual/preparing-releases.md)

### SLICE-001 · Make retained proofs independent of display formatting

**DEC-01 · F06 · REQ-06 · AC-06 · No prerequisite**

[StorageBinDelivery](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/StorageBinDelivery.cs) owns the JSON options used at 37 sites in 12 other production files.
[RetailAcceptanceProof.Digest](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailAcceptanceProof.cs) hashes bytes produced with those settings.
The existing round trip creates and reads a new proof with the same options.
It can stay green after a change that invalidates a retained proof.

1. Before moving the encoder, freeze one deterministic, non-private version-one example with explicit candidate fields, six unique roles, fixed IDs and times, log markers, paired construction data, both save records and exact manifest text.
   Preserve the old UTF-8 bytes and independently calculated SHA-256.
   Include a manifest with significant whitespace, escaped characters, nullable fields and a timestamp with an explicit offset.
   Record the baseline revision alongside the vector.
   Inspect the field order, role sorting, escaping, dates, null handling and digest input against the current contract.
   Replace random inputs only in that test vector.
   Never use a self-generated expected digest or customer telemetry.
2. Give the retail evidence contract sole ownership of the version-one hashing representation.
   Keep the exact compact UTF-8 representation currently produced with `JsonSerializerDefaults.Web`.
   Preserve the outer field order `schemaVersion`, `candidate`, `fixtureManifest`, `runs`, `bundleManifestSha256`, and the nested fields in their existing order.
   Creation sorts roles ordinally.
   Validation checks the stored order without sorting it again.
   The manifest is the original string, including its whitespace.
   Keep `evidenceSha256` itself outside the hashed input.
   Keep the strict stored-input checks and exact original text.
   Use separate, reusable serializer settings for existing cross-process JSON and changeable display output.
   Classify each call by its actual reader, including deep comparisons, log reassessment, private records, CLI responses and Moono workspace settings.
   A machine-consumed CLI response counts as a protocol.
3. Move the current consumers together and remove the bin-owned options field.
   Preserve the existing read/write contracts of `RetailAcceptanceEvidence`, `RetailAcceptanceProof`, `SmokeResultReader`, `SessionLogReview`, `RetailSmokeRunner`, `RetailPlayerCommand` and scenario readers.
   Keep the recorder and verifier independently responsible for identity and replay.
   No alternate digest, migration or re-signing of old records.
   Changing JSON options for human output must have no effect on the stored proof, machine-consumed JSON or private bundle.

**QA-01.**
In `RetailAcceptanceEvidenceTests` and `RetailAcceptanceRecordingTests`, prove that a frozen vector reads and re-encodes to its exact digest before and after deliberately changing presentation whitespace.
Changing the proof encoder itself to indent must fail the fixed-byte assertion.
An unordered set of the same valid inputs must still sort to the same proof at creation.
Changing the role order in an already sealed proof, replacing a log, manifest byte, result or candidate, or breaking a construction pair must still refuse credit.
Cover historical human-only and mixed records, per-scenario readback, `SessionLogReviewTests`, `RetailPlayerResultTests` and `MoonoPickupEvidenceTests`.
Compare outputs through the recorder and verifier as well as the encoder.
Run the retained-proof case through [recording](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/AcceptanceRecorder.cs) and [verification](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/ReleaseCandidateVerifier.cs) using disposable copies.
Require both an intact proof and the original matching private evidence for retail re-verification.
A correct embedded digest with a missing bundle must still block readiness.
An unsupported proof schema or a duplicate `fixtures` property inside the embedded manifest must reach the current rejecting reader unchanged.
A differing established digest blocks this slice until its source is explained.
Keep the last compatible reader and all original bytes.

### SLICE-002 · Reject unusable fixture sets at the release boundary

**DEC-02 · F01 · REQ-01 · AC-01 · After SLICE-001 for shared evidence readers**

At [b63edaa](https://github.com/MaksymShostak/oxygen-not-included/blob/b63edaa8430f9ca02032e3fb01d56d35256c08fe/tests/fixtures/retail-player/manifest.json), the pinned current save was produced by build 764961 while the release selected 766861.
The profile hash and release-scope check could both pass.
The workflow's preflight logic rejected those inputs when checked separately.
The hosted run for that revision ran validation with release preparation switched off.
The later proof reader would also have rejected a mismatched player.
A direct [preparer](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/ReleaseCandidatePreparer.cs) still lacks that early check.

**Own the decision once.**
Use a common retail input check from `CliApplication.ValidateAsync` when `--for-release` is set and from actual `ReleaseCandidatePreparer.PrepareAsync` after the clean-source gate, before transient directories, restore, build or candidate tests.
Direct preparation must work without a previous validation invocation.
Keep ordinary validation, development builds, and human-only or content-only profiles without a retail declaration free of that requirement.
A mixed plan declaring retail checks must satisfy it.
Use the declaration to select the check and the existing [retail candidate identity rules](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailAcceptanceCandidate.cs) to decide eligibility.
Reject retail declarations from another product, a content-only profile or a profile without the required compiled DLL mapping before staging.
Apply only facts already knowable at each boundary.
Verify the actual primary output, reference, hashes and lengths when they exist.
Never silently convert an unsupported retail check to a human check.

- Resolve the repository from the existing Git inspection.
  Use [GameReferenceCatalog.ReadSelectedBuildAsync](../../tools/oni-mod-pipeline/src/OniModPipeline/ModProfiles/GameReferenceCatalog.cs) with the embedded reference validator, existing process runner and selected Python.
  Require the selected build to match Supercooled’s metadata floor under its existing synchronization rule.
  Retain the independent installed-assembly check in `CurrentOniRuntimeContractTests`.
  Optional `build.json`, the release date and a parsed package-version prefix are insufficient substitutes.
- Use the existing [manifest](../../tests/fixtures/retail-player/manifest.json) relative to the selected worktree for this product.
  Leave the schema and the existing explicit manifest selection for subsequent qualification intact.
  An external file bearing the expected name cannot substitute for the reviewed source at preparation.
  Share the bounded, strict UTF-8 read and exact-hash logic of [RetailAcceptanceEvidence](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailAcceptanceEvidence.cs) and the four-role checks of `RetailAcceptanceProof.ReadFixturePolicy`.
  Extract the shared input operation below candidate creation so preflight needs no dummy candidate.
  Reject duplicate properties, wrong roles, duplicate save hashes, missing files, non-leaf paths, links, escapes, length or digest drift.
  Verify the SHA-256 over the bounded original bytes before parsing and use that same read for policy selection.
  Do not deserialize and reserialize the manifest to compute its identity.
  Keep filesystem-specific fields out of the historical embedded proof contract.
- Verify the declared four local files as the [qualification driver](../../tools/oni-player-tests/Invoke-ReleaseQualification.ps1) does.
  Use [SaveFixtureInspector.Read](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SaveFixtureInspector.cs) for the current Proto file.
  Require its declared and actual producer to equal the selected build, exact file identity and the existing distinct saved bin and tile bounds result.
  Check all four byte lengths and digests.
  Require `proto-legacy` to predate build 764025.
  Preserve the independent load-time check that `blueprints-intervening` belongs to a different colony from each selected Proto source.
  Two distinct save hashes alone cannot establish that fact.
  Neither Blueprints save needs to match the current build.
  Preserve the current hosted refusal of a renamed `Proto-current.sav` at this product boundary.
  Do not turn a release-specific filename rule into a universal save reader restriction.
- Keep the reference controls already tracked by the source check and include the retail manifest and its four contributing files through [RelevantSourceSet](../../tools/oni-mod-pipeline/src/OniModPipeline/SourceControl/RelevantSourceSet.cs).
  [GitRepositoryInspector](../../tools/oni-mod-pipeline/src/OniModPipeline/SourceControl/GitRepositoryInspector.cs) also serves ordinary commands.
  Limit mandatory fixture intake to release-mode consumers.
  Use the same contained input selection for initial and final release inspection.
  Preserve detection of deleted, renamed, staged and untracked inputs even if a directory scan would omit them.
  Retain final Git identity and cleanliness checks immediately before promotion.
  Bind the same verified manifest hash into `AcceptanceTestPlan.Create`.
  Compare the initial and final commit, contributing paths and cleanliness through `ValidateFinalSourceState`.
  Neither cleanliness nor a matching filename proves that the bytes read earlier match the selected pin.
  Fail before promotion on any changed binding and use the existing owned-directory cleanup path.
  Never replace the pin with whatever hash happens to be on disk.
- Once command parity is demonstrated, remove the ad hoc TOML, JSON, filename and build comparison from the hosted release step.
  Its real `prepare-release` call must enforce the same rule.
  Keep independent runner reference acquisition and the later live-player equality check in `RetailAcceptanceProof.Validate`.
  Preserve candidate-bound `inspect-inputs` and the driver’s pre-launch file checks.

**QA-02.**
Exercise release validation and direct preparation separately.
A valid pin for a 764961 current save with 766861 selected must fail both before the first build invocation.
A changed save header with an internally consistent new hash but a false producer declaration must also fail.
Use the committed good manifest and a private copy for tampering.
Cover malformed and missing pins, missing or linked inputs, duplicate roles, a stale length, catalog failure, wrong saved bounds, a changed source before promotion, and clean human-only and mixed cases.
Use a real temporary Git checkout for a manifest edit, a staged save deletion and a save replaced after initial inspection.
Check the reported contributing paths and the final refusal.
An injected generic dirty result alone cannot show that the extra files enter the scope.
With no fixture directory, confirm ordinary development still works, a non-retail release still works and an unsupported retail declaration fails for the right reason.
Observe no candidate, no partial promotion and no altered fixture on failure.
Retain the product’s independent build and managed-reference checks on Windows.

Focus on `ValidateCommandTests`, `PrepareReleaseCommandTests`, `ReleaseCandidatePreparerTests`, `RelevantSourceSetTests`, `GameReferenceCatalogTests`, `SaveFixtureInspectorTests` and the retail recorder cases.
[CandidateFixture](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/ReleaseCandidates/CandidateFixture.cs) currently creates synthetic retail profiles without native saves.
Keep synthetic recorder tests isolated with a controlled file or process boundary.
Require at least one real manifest and native save through the production preflight.
A fake that always accepts cannot establish this decision.

### SLICE-003 · Keep both Workshop claims consistent with the game floor

**DEC-03 · F03 · REQ-03 · AC-03 · Independent of SLICE-002 except for the shared release rehearsal**

At [7acdf0a](https://github.com/MaksymShostak/oxygen-not-included/blob/7acdf0a923cddcaa72fc664858478eb377137bf7/mods/delivery-temperature-limit-supercooled/STEAM_DESCRIPTION.bbcode) the listing still advertised 764025 after the YAML floor became 766861.
The current files agree.
The [profile reader](../../tools/oni-mod-pipeline/src/OniModPipeline/ModProfiles/OniMetadataReader.cs) already owns YAML interpretation, and the [README check](../../tools/oni-mod-pipeline/src/OniModPipeline/Readme/ReadmeReleaseValidator.cs) already owns description-to-Markdown agreement.

Keep authored prose and enforce the single minimum-build statement in the required Supercooled contract suite, alongside [CurrentOniRuntimeContractTests](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureAssemblyContracts/CurrentOniRuntimeContractTests.cs).
Apply the maintainer's Q1 decision on every release, including a version-only update.
The description and change notes each have their own obligation.
Neither the other file nor a synchronized README can satisfy it.
Use the validated `minimumSupportedBuild` from the existing read-only `sync-build-floor --format json` result.
Consume the two profile-declared Workshop inputs using the existing package inventory or profile reader.
Retain the standard Supercooled line `[b]Requires Oxygen Not Included build 766861 or later.[/b]` with the actual metadata value substituted.
Require exactly one such declaration in each authored input.
Flag absent, duplicated or conflicting build declarations with the file and expected value.
Leave historical build references in explanatory text alone.
The build in the example is an oracle for this revision only.

This keeps product language out of the generic CLI and makes the guard apply to the mandatory test run inside preparation.
The existing release validation still checks metadata, BBCode and generated README consistency.
It does not certify the product-specific sentence until the required mod tests pass.
Keep the measured Fast Track warning, save-protection advice, manual Moono switch and restart guidance.
Do not rewrite the listing from CI or silently change the minimum build.

**QA-03.**
In independent temporary listing pairs, move only the metadata floor and separately change one of the two declaration lines.
With the floor unchanged, omit the declaration in each file in turn.
Reject one correct declaration accompanied by a second, conflicting one.
Accept the current change notes that also mention the build used for the Moono playtest.
The old synchronized README with the old description is a negative case.
A matching pair containing a separate historical reference must pass.
Keep the character, UTF-8, single final LF, 8,000-byte rendered limits, preview and README checks.
Exercise `SyncBuildFloorCommandTests`, `SyncReadmeCommandTests`, `WorkshopListingCharacterContractTests`, `FastTrackSupportedBuildFixtureExpectationTests` and the actual hosted required suite.
A changed marketing sentence requires an intentional contract update, never a general English or BBCode parser.

### SLICE-004 · Use one exact package decision before archival

**DEC-04 · F02 · REQ-02 · AC-02 · Can start first, integrate after SLICE-002 in the shared workflow**

The hosted suffix match accepts `RenamedPackageCheck (ExactReleaseCandidate)` with the right proof line.
[WorkshopQualification.CheckRow](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/WorkshopQualification.cs) requires the full row identity, contract marker and exactly matching run, commit and content digest.
The original 2026.12.12 row met both checks.

Retain the independent package-boundary test against the completed candidate, with its external TRX under the run ID and digest.
After successful test exit, calculate SHA-256 over that exact closed file.
Replace the PowerShell row predicate with [the existing CLI consumer](../../tools/oni-mod-pipeline/src/OniModPipeline/Cli/RetailPlayerCommand.cs).
Pass the exact candidate directory, content digest, original external TRX and its hash to `test-in-game inspect-listing`.
Use the already built CLI.
Propagate failure before writing success outputs, the success summary or starting artifact upload.
Do not filter rows, trim contradictory lines, repair XML, choose a report by timestamp, or convert an empty result to success.
Keep the independent workflow SHA, candidate DLL versus probe DLL, full-suite counts and installed Moono coverage checks.
They bind different subjects.
The workflow owns job selection, command exit handling and retention.
The inspector owns candidate identity, indexed build provenance, contents, listing, preview and the external report.
It does not check every indexed handoff document, prove the private retail observations or grant upload readiness.
Keep those decisions with the transfer checks and final verifier.

**QA-04.**
Extend [WorkshopQualificationTests](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/RetailPlayer/WorkshopQualificationTests.cs) and the workflow contract checks in `tests/test_ci_checks.py`.
Exercise the actual CLI with a copied valid package and an external report.
Change only the row prefix, recompute the supplied file hash, and require rejection.
Also refuse duplicate rows, missing or repeated markers, a correct line on a different row, two contradictory identity lines, failed counters, stale hashes, changed bytes and an internal TRX.
Verify the actual workflow passes the four arguments unchanged and stops on consumer failure.
A successful hosted trial must retain one complete candidate and the separate passing report.
Repeat the inspection on the downloaded pair using the recorded digest and TRX hash.
An archive missing the external report fails the handoff even if its candidate directory is intact.
Test negative cases with disposable evidence and no publication effect.
If the exact reader is unavailable or rejects the report, leave that run unqualified.
The former suffix check cannot serve as a fallback.

### SLICE-005 · Make candidate instructions survive relocation

**DEC-05 · F04 · REQ-04 · AC-04 · Independent renderer work, combined transfer proof after SLICE-004**

The hosted summary pointed to `D:\a\_temp\oni-artifacts` while the verified local copy lived under this checkout.
The prior handoff supplied a separate path map.
The maintainer’s Q2 decision supersedes the earlier proposal to keep every generated document relative throughout its lifecycle.
The operator needs portable instructions during transfer and copy-ready paths at the final authenticated form.

Derive both views from [CandidateLayout](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/CandidateLayout.cs) and the existing state in the release document context.
Share the decision between [ReleaseSummaryRenderer](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/ReleaseSummaryRenderer.cs) and [UploaderChecklistRenderer](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/UploaderChecklistRenderer.cs).
Do not infer readiness from the presence of a directory or add another path-mode setting.

| Point in the lifecycle                                       | Required result                                                                                                                                                                                                                                   |
| ------------------------------------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Preparation or non-ready re-render                           | Identify the run and digest. Use candidate-relative paths in both documents, with the run directory as the explicit base. Keep publication blocked.                                                                                               |
| Transfer or extraction                                       | Preserve the existing `release-candidates/<static-id>/<version>/<run-id>` hierarchy under the receiving artifact root and the external package report separately. Verify bytes before any lifecycle write. Moving just the run folder is invalid. |
| Successful `verify-release` with `ready-for-upload`          | Supply absolute local paths from the verified layout in the checklist and matching summary. Include the exact runtime directory, listing inputs and applicable preview instruction. The operator uses the freshly verified copy on this machine.  |
| Later move, missing original evidence or failed verification | Disregard any earlier ready checklist. Require successful re-verification of the exact candidate at the selected location before publication. Leave the handoff blocked if the recorded installation cannot be verified.                          |

Map staging paths, including candidate-owned automated TRX files, to the final layout first.
For portable output use forward slashes and reject rooted or escaping results.
If Markdown links are used, make the link target relative to the document in `release-evidence`.
For final local output resolve the approved layout paths directly, never by joining strings read from a previous checklist.
Retain the preview match, difference, unavailable and no-item decisions.

Preserve the absolute preparation command result, the external exact-package TRX and the absolute installation destination in the receipt.
Relocation does not authorize retargeting the receipt, reinstalling under a second identity or substituting a mutable Local or Dev mod.
Do not add a path registry, search for the latest candidate or rewrite indexed documents during extraction.
Update the inspection, installation, verification and final handoff sections of the [release manual](../../tools/oni-mod-pipeline/manual/preparing-releases.md) together.

The [verifier](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/ReleaseCandidateVerifier.cs) must check the prior index before refreshing derived documents.
Preserve its existing verification lease and reindex the exact rendered bytes.
The three file replacements are sequential.
A single visible checklist cannot prove the whole update completed.
On interruption or a failed write, stop handoff and reconcile the existing readiness state and index before any retry.
Respect irreversible invalidation.
Do not repair mismatched evidence in place.

**QA-05.**
Prepare a disposable candidate, transfer its unchanged tree between two unrelated roots including a path with spaces, and verify every printed target resolves to the intended file or directory under the second root.
Compare the original and copied manifest, indexed document bytes, external TRX and run identity before any lifecycle write.
Check preview match, difference, unavailable and no-item branches, old documents with absolute paths and missing or extra files.
Use `ReleaseSummaryRendererTests`, `UploaderChecklistRendererTests`, `CandidateLayoutTests`, `ReleaseCandidatePreparerTests`, `ReleaseCandidateVerifierTests` and `ModInstallerTests`.
Split the existing absolute-path assertions by lifecycle state.
Require portable resolution before readiness and exact copy-ready absolute paths afterward.
On a separate disposable candidate exercise ready verification at root B after preparation at root A.
After a second move to root C, require that a successful repeat verification names C with no stale A or B prefix.
Keep the recorded installation fixed for this positive control.
Repeat with the installation missing, an altered indexed checklist and an interrupted derived write as independent negative cases.
None may grant a handoff, even if an old file still says ready.
Preserve the content digest across successful re-renders and verify the updated derived hashes.
Never run a mutating verification against the retained baseline to demonstrate portability.

### SLICE-006 · Separate runtime status from support reporting

**DEC-06 · F05 · REQ-05 · AC-05 · Independent of the release tooling**

[Options](../../mods/delivery-temperature-limit-supercooled/Source/Options/DeliveryTemperatureOptionsDialog.cs) asks [the installer](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs) to build a full report snapshot to answer whether to show the unavailable-resource-warning notice.
The [reporter](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/DeliveryTemperatureSupportReporter.cs) also calls the installer, which in turn sends it diagnostics.
The status is already on the immutable [selected plan](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchPlan.cs).

- The installer owns the publication lock, installation state, plan and failure transitions.
  Give Options a narrow read of the existing status fact under that lock.
  Show the unavailable-resource-warning notice exactly when the published plan has a status compatibility diagnostic.
  A compatible plan, a deliberately disabled status option and an absent plan all suppress that notice.
  An absent plan must still produce an unavailable runtime snapshot for reporting, with the actual installation state.
  Editing an unsaved preference must not reinterpret the installed plan.
  Never infer that all delivery filtering failed from a degraded optional feature.
- Compose the reporting read at [mod startup](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimitMod.cs).
  Remove the reporter’s direct call back to the concrete installer.
  A supplied function returning one coherent view of runtime facts is sufficient.
  Bind it for the existing reporter lifetime at initialization.
  Do not capture a particular game, mutable patch plan or a startup-only value in the binding.
  The runtime side must capture state and the same plan’s group IDs, status and integration outcomes together.
  Use only immutable data after leaving the lock.
  If deep immutability cannot be established, copy just the bounded facts under the lock before translation.
  Release the reporter's snapshot lock before requesting runtime facts, as the current report path does.
  Do not hold the installation lock during formatting, file output, presentation or a call to external code.
  Never expose mutable collections, live game objects, Harmony patch handles or an install operation to the report formatter.
- Put mapping of runtime outcomes to report names, unavailable facts and support data in the reporting boundary.
  Retain the current JSON schema, ordering, limits and redaction.
  Keep the existing diagnostic path and failure containment.
  Removing the direct reporter-to-installer dependency breaks the concrete cycle without a second injection path for every diagnostic.
  Do not add a two-way registry, general event bus or new mutable global callback.
  Keep initialization before risky patch work, loaded-mod publication before selection and the same scoped warning, retry and restart behavior.
  No rescan, additional Harmony hook or UI call from a worker.

**QA-06.**
Start with `DeliveryTemperatureRuntimePatchPlanTests`, `SupportReportingSourceBoundaryTests`, `SupportReportDocumentJsonContractTests`, `BoundSupportReportFileTests`, `OptionsDialogLayoutContractTests` and `RuntimeFailureBoundaryContractTests`.
Replace source assertions tied to an exact method spelling only when the replacement demonstrates the same ordering and ownership.
With a counting or throwing report projection, constructing Options must perform zero report projections and show the correct notice in each state.
A requested report must project once from a coherent state.
Cover absent plan, ready Klei, compatible and degraded FastTrack outcomes, failed startup, game-specific rejection and recovery.
Protect the mod's existing initialization and loaded-mod publication order in [the source contract tests](../../mods/delivery-temperature-limit-supercooled/Tests/SupportReporting/SupportReportingSourceBoundaryTests.cs).
Exercise both the component that supplies the captured facts and the reporter that consumes them.
Moving a full report build behind a renamed status method must fail the zero-projection check.

Exercise a transition between capture and formatting.
The report must contain one complete generation with its original group order or the appropriate unavailable state.
The failure state must still be recorded if reporting fails.
Recheck public report fields, bounded private paths and the existing [Windows support check](../../tests/test_retail_player_support.ps1).
Verify the hosted rollback and Moono probes retain foreign registrations, ordinary bindings and warning behavior.
Run the existing Grip veto cases in the hosted mod suite.
Keep the reflection consumers of the compiled product in scope if a private entry point changes.
Reject a broad rewrite of `DeliveryTemperatureGameLoadAuthorityPatches`, the Harmony installer or delivery selection solely to improve the graph.

### SLICE-007 · Make the reload experiment independent of the observer

**DEC-07 · F07 · REQ-07 · AC-07 · Independent of SLICE-006**

[MoonoPickupTrial](../../tools/oni-player-tests/MoonoPickupTrial.cs) validates the restored bin before [StorageDeliveryTrial.Start](../../tools/oni-player-tests/StorageDeliveryTrial.cs) runs.
Today an optional route observer carries the reload flag that suppresses two setters.
The initial validation protects the existing observed replay, but removing the observer changes what the trial does.

Make setup intent a required, explicit caller decision.
Use separate operations or a named closed choice at the existing boundary.
The normal [RetailSmoke](../../tools/oni-player-tests/RetailSmoke.cs) caller and first Moono delivery select configuration.
The Moono reload selects observation of restored settings.
Remove reload ownership from `PickupRouteObservation`.
Pass only the assignment observation behavior needed by the shared trial.
Keep recording the actual worker, chore, availability, tags, priority, route costs and the hot rejection already seen at assignment.
Keep the assignment-time refusal flag independent of timestamp comparison.
A later rejection in the same game tick still cannot justify an earlier choice.

- On the Moono reload, verify the expected bin, world, filter and saved bounds without mutating settings.
  No calls to either bound setter, no filter additions, no copy, placement or pile-adjustment operation to recreate a missing precondition.
  Reject a request to enable Ceramic, copy settings, add a fallback or set up a storage tile in this mode before applying any setup effects.
  Preserve the authorized private delivery exercise, sweep designations, native assignment, transfer observations and teardown.
- On initial configuration, preserve setter order, filter opt-in and readback.
  Keep the existing bin, tile, fallback, construction, side-screen and separate `StartAfterReload` paths distinct.
  Missing observation can never substitute for a measured pickup choice.
  Keep the existing inconclusive result for missing controls and failure for an out-of-range delivery or incomplete cleanup.

**QA-07.**
Check the four combinations below through the actual caller decision.
Use a private bin with both bounds already correct, so a final-value assertion alone would miss redundant writes.
Count calls before any relaxation step.

| Setup                     | Route observation | Required effect on the selected bin                                                                           |
| ------------------------- | ----------------- | ------------------------------------------------------------------------------------------------------------- |
| Configure                 | Present           | One lower setter, then one upper setter. Add Ceramic only if absent and authorized. Collect assignment facts. |
| Configure                 | Absent            | Identical writes and readback. No route evidence is fabricated.                                               |
| Inspect restored settings | Present           | Zero setters and zero filter writes. Read back the saved state and collect assignment facts.                  |
| Inspect restored settings | Absent            | Zero setters and zero filter writes. Read back the same state. This control cannot qualify a Moono delivery.  |

A wrong lower bound, upper bound or excluded Ceramic filter must fail without repair.
These write counts apply to the bin settings.
They do not prohibit the authorized sweep or the later physical delivery.
Keep the real qualifying path instrumented.
Preserve the required `choices` payload in [the host reader](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/MoonoPickupEvidence.cs).
An observed empty set is insufficient evidence.
A missing required field or a failed teardown must not become a pass.
Retain `MoonoPickupEvidenceTests`, `StorageBinDeliveryTests`, `SaveReloadEvidenceTests` and compiled companion checks.
These host-side readers alone cannot establish the absence of setter calls.

Use the existing [compiled companion route](../../tools/ci/retail_player_probes.py) for a focused check of the actual setup decision and setter effects.
It currently runs six checks.
None establishes this matrix.
Give the delivery setup check its own case in that route.
Keep the existing six, update their explicit inventory in [the wrapper tests](../../tests/test_ci_codeql_references.py) and remove the fixed count from the [hosted step label](../../.github/workflows/codeql-csharp.yml) if adding a seventh script.
Verify that omitting the new case fails the inventory check and that an error in the case fails the Windows job.
Do not count successful compilation or a host-only JSON test as evidence of call counts.
If the concrete Unity target prevents a deterministic check, isolate just the operations that apply and read the settings, keep the production selection path in the check and observe the native effects on a disposable licensed run.
Do not replace game code with a simulated success.
With separate player authorization, repeat the [Moono pickup trial](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md#check-moono-pickup-compatibility-in-a-private-steam-player) on ONI `766861` and Moono `v2026.12.09.02`.
Require the warning with the hook present, a nearer available hot pile passed over after restart, a real eligible deposit and a repeated deposit after reloading the same bounds.
Preserve the half-open interval of 250 K inclusive to 295 K exclusive.
The previous 840 kg delivery is an example, not a required quantity.
Keep automatic fallback retired and leave other mod combinations outside this change.

## Integration, verification and recovery

### Reuse and compatibility decisions

The work reuses the repository’s existing mechanisms under the same deployment and licence boundaries.
It adds no external package, executable, cloud service or redistribution of game code.
The selected implementation is the repository's `global.json` SDK line with its existing patch roll-forward, locked tooling, the existing netstandard2.1 mod and companion, and the pinned GitHub actions.
The inspected candidate used SDK `11.0.101`.
Retain the C# 8 ceiling for production mod code.
Version selection and rights for a new dependency would require a separate HISEW software-selection decision if the existing supplier fails a material check.

| Existing supplier and deployment                                                                                                                                                                                                           | Residual local responsibility and change that would disprove fit                                                                                                                       |
| ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| [System.Text.Json options](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/configure-options) in the CLI and its current [runtime licence](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT)       | Reuse options within each meaning. The runtime supplies JSON, while the repository owns the exact historical bytes. A fixed proof digest mismatch stops adoption of a changed encoder. |
| [Path.GetRelativePath](https://learn.microsoft.com/en-us/dotnet/api/system.io.path.getrelativepath?view=net-11.0) and `CandidateLayout`                                                                                                    | Use the existing path and containment checks. Different roots can return the original path. Reject that result for an internal document reference.                                     |
| [Pinned upload action](https://github.com/actions/upload-artifact/blob/cf430e030ddbb5b0abf93d22962f4752f3646cd9/README.md) and [licence](https://github.com/actions/upload-artifact/blob/cf430e030ddbb5b0abf93d22962f4752f3646cd9/LICENSE) | Multiple inputs share an archive root. Verify the downloaded hierarchy includes the exact run and its external TRX. A flattened or ambiguous archive fails the transfer check.         |
| [Repository pipeline](../../tools/oni-mod-pipeline/manual/development-and-release-workflow.md), [fixture policy](../../tools/oni-mod-pipeline/manual/profile-reference.md#acceptance-check-reference) and test tooling                     | Compose current readers and tested builders. A new validator, evidence database, generic BBCode parser or replacement serialization library would add another authority.               |
| [Game reference controls](../../tools/ci/oni_references.py) and the existing game interfaces                                                                                                                                               | Keep private binaries in the approved environment. Publish neither private assemblies nor personal saves. The game still owns active loadout, save semantics and actual delivery.      |

The producer owns a readable failure and a stable identity.
The final consumer owns acceptance.
A host can compare hashes and run the installed inspector without deciding what a valid TRX means.
The recorder and verifier may both validate evidence because the underlying files can change between uses.
The scripts may enforce profile isolation independently because that is an effect boundary.
These deliberate repeated checks must consume the same facts, preserve original inputs and reject an identical contradictory example.

### Verification routes

These are maintained entry points at the inspected revision and proposed checks for later execution.
No implementation check or hosted run is claimed by this plan.

| Route                        | Selection and proof                                                                                                                                                                                                                                                                                                                                                                           |
| ---------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Local static review          | Compare actual caller paths and approved diff. Check `git diff --check`, targeted Markdown formatting and lint, and the action and runner catalogs when workflow files change. Use `validate --for-release` only with clean committed inputs. A clean-source result alone cannot certify gameplay.                                                                                            |
| Pipeline and CI              | Use the Windows application job in [ONI checks](../../.github/workflows/oni-checks.yml) for the locked pipeline project, `tests/test_release_qualification_driver.ps1` and relevant Python checks. Use `tests/test_ci_checks.py` for workflow selection and `tests/readme.test.mjs` for the public producer contract. Verify the named steps actually ran on the intended SHA.                |
| Supercooled                  | On a separately authorized published main revision dispatch `gh workflow run oni-checks.yml -R MaksymShostak/oxygen-not-included --ref main -f supercooled_tests=true`. Inspect the head SHA, GitHub-hosted Windows runner, full TRX, installed Moono coverage and separate Harmony rollback and Moono registry probe results. A skipped job or unrelated green workflow leaves this pending. |
| Integrated candidate         | When authorized to prepare the next candidate, add `-f supercooled_release=true` to that dispatch. One combined dispatch suffices for that revision. Verify the initial suite and probes, fresh bound suite, separate exact-package row and identity, artifact SHA-256, canonical content digest, fixture pin and all required jobs. Download and recheck from a different root.              |
| Read-only package inspection | Use `oni-mod-pipeline test-in-game inspect-listing --candidate <directory> --candidate-digest <digest> --exact-candidate-trx <external-trx> --trx-sha256 <hash>` on verified original inputs. This reads evidence without rerunning the package tests or changing readiness.                                                                                                                  |
| Licensed observation         | Use only the approved isolated or explicitly authorized profile and copied fixtures. Record game and mod identities, outcomes and cleanup. The optional Moono trial is separate from the [seven-check retail suite](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md#run-the-release-qualification-suite).                                                                 |

**The local hold is mandatory.**
Keep full and filtered Supercooled tests, both named probes, `prepare-release`, the external package test and any transitive invocation or retry exclusively on GitHub-hosted Windows.
The same applies to delegated work.
Use hosted synthetic cases to prove refusal paths without running forbidden checks on this workstation.
A future release exercise needs applicable authority for the outgoing revision, artifact and configuration.
The plan never authorizes a push to obtain evidence.
Keep the original private bundle and logs under the release operator's control for as long as re-verification is needed.
The seven-day retention setting applies to the hosted candidate artifact.
It sets no expiry for the operator's private evidence.

### Integrated acceptance rehearsal

The final demonstration is a single operator journey using a new authorized revision.
Run the failure controls in isolated test directories or on separate synthetic inputs, never inside the candidate retained for handoff.

1. Change the selected build in a controlled input while keeping a valid older fixture pin.
   Verify that release validation and preparation agree on the refusal and that no run directory is promoted.
   Restore matching inputs, then make one Workshop build claim stale and demonstrate the separate product check.
2. With coherent inputs, prepare on hosted Windows and compare the probe DLL with the packaged DLL.
   Keep the hosted exact-package test outside the candidate.
   A renamed-row control must fail the same read-only consumer that later inspects the download.
3. Retain the successful archive and original evidence hashes.
   Extract under a second supported root, verify every indexed entry and the content digest, and use the downloaded report with the same CLI reader.
   Require every displayed internal path to resolve and the state to remain `awaiting-acceptance`.
   On independent disposable evidence, demonstrate the transition to full local paths after successful final verification and the refusal to reuse a stale handoff after a move.
4. On separately authorized disposable inputs exercise the status query and report on the same installed state.
   Verify that observing restored settings issues no writes and that losing observation cannot confer credit.
   Preserve the distinction between those focused demonstrations and the candidate’s full retail acceptance.
5. Recheck the dependency map against the signed implementation.
   The proof encoder must be independent of the bin evaluator, the reporter must have no direct installer query, and settings writes must be independent of route measurement.
   Preserve explicit incoming calls from composition roots and live game callbacks.

### Review, rollout and failure handling

1. **Implementation owner.**
   Reproduce the smallest adverse case for each slice before the change, then demonstrate the accepted case and the adjacent refusal after the change.
   Keep the regression and its independent expected result.
   Use native parsers, real temporary files, real CLI exit behavior and real archived bytes where applicable.
   Substitute process, filesystem failure, clock, network or game boundaries only where the observation requires it.
   Do not mock the decision under test.
2. **Maintainer and independent reviewer.**
   Apply the existing signed per-slice checkpoint workflow when authorized, using the installed committing-to-git skill with detailed per-file notes.
   Verify signatures before ordinary review.
   Run native Codex review with GPT-6.3 Astra at Max on each full signed commit SHA from the repository root.
   For a slice repaired over multiple commits, also review the full slice range from the first commit's parent.
   Require a verdict after reading that diff.
   Keep hosted-only verification pending until the appropriate exact revision has run.
   Preserve issue identities and dispositions.
   Escalate repeated evidence with no new causal hypothesis to the maintainer without expanding scope.
3. **Release operator.**
   Monitor which revision, fixture manifest, game reference, prepared DLL, candidate run and content digest reached each decision.
   Use existing diagnostics, method outcomes, checks and receipts.
   Distinguish invalid input, refused preparation, failed or inconclusive gameplay, interrupted cleanup and missing evidence.
   Restrict hosted outputs to the approved candidate, external package report and existing regression artifact.
   Keep the private reference package out of uploaded artifacts.
   Keep private bundles, save contents, logs, local profile paths and credentials out of additional summaries.
   No new telemetry or public evidence format is required.
4. **Failure and recovery.**
   Before promotion, clean only the owned staging and work directories and report residuals.
   If a timeout makes promotion or upload uncertain, inspect the exact run and receipts before retrying.
   After promotion, quarantine the attempt from handoff if package checking or integrity fails.
   Preserve evidence and use a new run for corrected inputs.
   Never patch an archived hash, silently reuse a failed run or mark an unobserved operation successful.
   If a player trial is interrupted, establish process exit and ownership before cleanup, preserve the original save and reconcile the profile.
   A Git correction cannot restore a player save or unwind a recorded acceptance.
5. **Compatibility and sign-off.**
   Use representative human-only, mixed and retail-only histories.
   No backfill is planned.
   Protect existing evidence version checks, previous evaluation rules, installation receipts and original logs.
   Release only after the actual intended candidate is installed, its declared checks pass, results are recorded once, and normal verification reaches `ready-for-upload` at the final location.
   Check the fresh absolute paths and live Workshop item against the authenticated form immediately before publication.
   Manual publication remains a separate decision.

### Resource and stopping rules

Read each policy once per applicable phase, hash the required files in bounded streams and retain only the facts needed for the decision.
The four save lengths and the expanded current save are separate costs.
Use the existing 65,536-byte fixture-manifest bound, native save reader’s 256 MiB limits and 16 MiB TRX limit.
Revalidate changed subjects at the existing final boundary without reopening every save for each check row.
Keep proof hashing proportional to the encoded evidence, independent of presentation.
Options should read one state fact, while only a requested report pays for the selected groups and integrations.
Record route facts at assignment without an extra scan on every fetch.
Use call counts, file identities and adverse outcomes to prove these boundaries.
No runtime speedup is claimed.

Stop only the affected work if the fixed digest changes, an authorized old plan becomes unreadable, a different supported product needs a fixture location the current contract cannot represent, an immutable state capture cannot be demonstrated, or the compiled companion cannot prove which writes occurred.
First reproduce the discrepancy through the nearest real consumer.
Preserve the working behavior and evidence, bring the specific conflict and viable alternatives to the maintainer, and continue independent slices.
A routine test failure against an established expectation calls for repair and recheck.

Close the architecture work when each AC has its positive and adverse evidence on the relevant revision and no duplicate release decision remains at the moved boundaries.
The independent reader must inspect a transferred candidate without changing indexed bytes.
Separately, final verification must produce the correct local paths and matching evidence index through the authorized derived-document refresh.
Record which paths still await hosted or licensed verification.
Keep release readiness separate from architecture completion.
