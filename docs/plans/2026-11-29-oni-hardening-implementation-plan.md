# Player, maintainer and release hardening for Oxygen Not Included

**Implementation plan, 29 November 2026.**

**Accepted amendment, 30 November 2026.**
The maintainer selected Python 3.11 as the minimum for catalog-enabled profiles and the committed-profile release check.
The independent reader uses the standard-library TOML parser.
The repository development interpreter remains Python 3.15.2 or later.
[Runtime setup](../../tools/oni-mod-pipeline/manual/setting-up-a-checkout.md)

The objective is to protect a player's diagnostic data and colony settings, a maintainer's working files and CI credentials, and the identity of the bytes handed to the Steam account holder.
The product is Delivery Temperature Limit (Supercooled) and its ONI Mod Pipeline.
The eleven requirements below reproduce the full scope of the private hardening checklist against commit `8164253b087250a9e228de558d7581a2b7d90775`.
The input checklist's SHA-256 is `c07ca800e2f3c11523f271e5f08bbc2220b94768485259981a71c7832489bc1b`.
The local edit to `mods/delivery-temperature-limit-supercooled/STEAM_CHANGE_NOTES.bbcode` belongs to the maintainer and is a contributing release input.
Preserve that edit throughout planning and development.
[Release source selection](../../tools/oni-mod-pipeline/src/OniModPipeline/SourceControl/RelevantSourceSet.cs)

**Current direction.**
Two repairs have clear source evidence.
The exact-candidate package test rejects the translations that the release profile ships.
The support report presenter receives the log snapshot before the size limiter can trim it for the final file.
The cleanup helper also accepts an empty response or arbitrary text before discarding tracked edits.
The maintainer chose to retire that behavior in DEC-001.
For safeguards already present, close the item with evidence at its real consumer and repair the owning code only if that evidence contradicts the contract.
P1 evidence is due before the affected action.
P2 evidence is due when its inputs, runtime or implementation change.
[Package contract](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureAssemblyContracts/DeliveryTemperaturePackageBoundaryContractTests.cs) · [Support report writer](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/SupportReportJsonFileWriter.cs) · [Cleanup helper](../../clean.py)

## Accepted decision for the cleanup helper

**DEC-001, accepted by the maintainer on 29 November 2026 in response to Q1.**
Keep the existing `clean.py` entry point for Git status and optional export of `HEAD` to `artifacts/release-source.zip`.
Retire the helper's file-discard operations in every checkout.
Git can export the committed tree while staged, unstaged, untracked and ignored work is present.
The release pipeline already reports dirty contributing paths.
[Cleanup regression contracts](../../tests/test_clean_script.py) · [Archive export rules](../../.gitattributes) · [Release preflight](../../tools/oni-mod-pipeline/manual/preparing-releases.md)

## HISEW baseline and authority

The proposed route is **R2**.
The material consequences are irreversible disclosure, loss of uncommitted work, privileged CI execution and distribution of the wrong mod assembly.
The existing account-holder release decision, independent verification and restricted handling of evidence fit the personal project.
Reassess the route if implementation would take custody of publishing credentials, introduce a privileged service, or require organizational separation of duties.
The planning method is the sibling HISEW checkout at `ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2`.
This Codex session exposes no packaged HISEW launcher in the active plugin cache.
Worktree applicability and Store execution status are unverified.
For a formal execution, use the installed launcher to inspect this exact checkout, then bind the prior owner-accepted UTF-8 requirement baseline and the scoped security controls through the normal R2 start.
The cleanup decision is settled.
Formal acceptance and engine admission of the complete R2 requirements baseline remain pending.
[Planning skill](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/skills/hadden-industries-plan-software-change/SKILL.md) · [Risk routes](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/risk-routes.md) · [Engineering principles](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/engineering-principles.md) · [Engine invocation](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/engine-invocation.md)

## Requirements and proof

Each requirement has a positive acceptance criterion and an adverse or recovery scenario.
The identifiers continue into the slices and are suitable for the eventual HISEW evidence record.

| Requirement                         | Priority | Acceptance criterion                                                                                                    | Adverse or recovery scenario                                                                                                | Owner slice |
| ----------------------------------- | -------- | ----------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------- | ----------- |
| REQ-001 · Report consent            | P1       | AC-001 Local creation stays local. Continue opens the fixed form with the new summary.                                  | QA-001 Standard mode never looks up the log. A failed or local request opens no browser.                                    | SLICE-002   |
| REQ-002 · Patch ownership           | P1       | AC-002 Verified hooks preserve standalone U60 behavior and only qualified foreign settings may be admitted.             | QA-002 A failed batch leaves foreign hooks intact. An unsupported required replacement blocks activation.                   | SLICE-003   |
| REQ-003 · Extended diagnostics      | P2       | AC-003 The stored bytes and visible truncation notice agree with the opted-in excerpt and size limits.                  | QA-003 Escaping or final trimming preserves known prefix redaction. Unavailable logs leave an explicit state.               | SLICE-002   |
| REQ-004 · Colony and failure state  | P2       | AC-004 Saved bin and rocket-tile limits survive reload and govern both permitted and refused deliveries.                | QA-004 Stale updates cannot enter the next colony. Gameplay failure queues one warning and retains saved values.            | SLICE-004   |
| REQ-005 · Working files             | P1       | AC-005 Status and optional HEAD export preserve staged, unstaged, ignored and untracked work.                           | QA-005 Refusal, cancellation, failure or an occupied ZIP path preserves the index, working files and any earlier ZIP.       | SLICE-001   |
| REQ-006 · CI privilege and identity | P1       | AC-006 Eligible jobs report success for the planned SHA. The branch-rule observation identifies actual enforcement.     | QA-006 Fork and stale-receipt cases cannot attest trusted work. A legitimate unselected skip remains valid.                 | SLICE-005   |
| REQ-007 · Managed installs          | P2       | AC-007 An owned install has the exact bytes and the expected candidate receipt.                                         | QA-007 A foreign marker or linked boundary preserves other files. A failed replacement restores an identifiable prior copy. | SLICE-007   |
| REQ-008 · Build inputs              | P2       | AC-008 Selected jobs use the locked dependency graphs and action pins and the compiler consumes the approved game DLLs. | QA-008 A changed reference archive, manifest or member is rejected before acquisition publishes its inputs.                 | SLICE-006   |
| REQ-009 · Release bytes             | P1       | AC-009 An independent reader binds paths, roles, sizes and hashes in both candidate areas to the reviewed inputs.       | QA-009 A missing locale, extra runtime file, incorrect listing role or wrong DLL fails the candidate check.                 | SLICE-008   |
| REQ-010 · Installed acceptance      | P1       | AC-010 Required TRX and all eight human checks bind to the same candidate, plan and installed bytes.                    | QA-010 Missing, failed and inconsistent evidence yield the corresponding non-ready outcome.                                 | SLICE-009   |
| REQ-011 · Publication authority     | P1       | AC-011 The account holder matches the item, digest and Uploader selections before any actual release.                   | QA-011 A cancelled rehearsal has no publication claim. External operator notes leave candidate evidence intact.             | SLICE-009   |

## Delivery slices

### SLICE-001. Retire destructive cleanup and preserve status and source export

**REQ-005 · AC-005 · QA-005 · DEC-001.**
The existing `clean.py` displays Git status from the repository root.
The first prompt ignores its return value.
The subsequent steps unstage everything, run interactive cleaning including ignored files other than the excluded virtual environment, and restore tracked paths.
The ZIP prompt happens afterward.
The existing tests mock the commands and prove the sequence.
They cannot establish preservation of real file bytes, index entries or an earlier ZIP.

Remove the unstaging, cleaning and tracked-file restoration operations, together with the prompt that initiates them.
Retain root discovery from a subdirectory, status, the optional export prompt, native `git archive` rules and the established interruption and error outcomes.
Capture the approved commit identity once.
Produce the ZIP from that commit regardless of local edits.
Hold the staged file and selected output directory through create-new publication on the same volume.
Publish the file Git wrote by its open handle or descriptor.
A collision, interruption or failed Git command must preserve existing output and user work.
An unsupported no-replace filesystem operation must fail safely.
An empty or negative answer at the export prompt ends after displaying status.

Use disposable, independently created Git repositories for integration proof.
Compare index entries and staged blob IDs, working bytes, untracked and ignored sentinels, and pre-existing archive bytes before and after cancellation, ordinary refusal and export.
Include a file with different committed, staged and working contents.
Confirm that the ZIP contains the committed bytes and that the staged and working copies keep their respective bytes.
Check the archive inventory against the frozen commit and its export rules.
Test interruption and competing destination creation.
[Current helper](../../clean.py) · [Current tests](../../tests/test_clean_script.py)

### SLICE-002. Give the player an accurate account of the report actually saved

**REQ-001, REQ-003 · AC-001, AC-003 · QA-001, QA-003 · DEC-002.**
Preserve the two player actions.
Local creation writes a report.
Continue to GitHub opens the fixed bug form and sends the fresh summary in the URL at that point.
The player reviews and attaches the full JSON separately.
Security reports use the existing private intake.
Preserve the default-off log choice and the fixed 1,800-character URL limit.
[Support contract](../../SUPPORT.md) · [Private intake](../../SECURITY.md) · [Report selection](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/Core/SupportReportSession.cs)

The Unity log reader gates even the console-log path lookup on extended mode.
The excerpt builder owns the newest 6 MiB of raw input and 10 MiB escaped-content budget.
The writer enforces a strictly smaller than 12 MiB complete UTF-8 JSON file.
Known prefix replacement is best effort.
Today `WriteLocalReport` renders its summary and selects its player-log status before `SupportReportJsonFileWriter.Write` can trim the log further.
The limiter already returns the final document.
Carry that final document or its minimal derived facts and the committed path back from successful file promotion.
Render the local status and outgoing summary from those facts, distinguish shortened, included and unavailable, and retain the actionable privacy wording across the existing localization contract.
Keep the current report schema and reader compatibility.
Avoid re-reading the file or retaining another full log just to update the UI.
[Report orchestration](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/DeliveryTemperatureSupportReporter.cs) · [Size limiter](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/Core/SupportJsonReportSizeLimiter.cs) · [Presenter](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/SupportReportPlayerPresenter.cs)

Exercise the real dialog-to-report path using a dummy profile.
Observe the log path lookup, stream reads, final JSON bytes and browser callback.
If Unity prevents observation at the existing seam, inject only the lazy log opener and the browser callback at the platform boundary.
Use the actual JSON serializer, file writer and ordinary application flow.
Check both kinds of shortening, escaped Unicode, a missing log, an occupied output name and a failed write.
Count bytes at the stream and on disk.
Match the stored report ID, truncation flag and the displayed summary.
A standard report performs zero log lookups, a local or failed request sends zero callbacks, and Continue produces one encoded summary for the new report.
Use dummy path prefixes and preserve only measurements and sanitized outcomes.
File size, raw bytes read and invocation count establish the stated limits.
Peak memory and latency require their own measurements if a performance claim is made.
[Reader boundary](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/KleiSupportReportSnapshotReader.cs) · [Log regression cases](../../mods/delivery-temperature-limit-supercooled/Tests/SupportReporting/SupportLogExcerptBuilderTests.cs) · [Session tests](../../mods/delivery-temperature-limit-supercooled/Tests/SupportReporting/SupportReportSessionTests.cs)

### SLICE-003. Qualify patch ownership and retain the U60 compatibility boundary

**REQ-002 · AC-002 · QA-002 · DEC-003.**
The game build floor is `764025`.
FastTrack `0.18.6.0` is retained as a test fixture.
The distributable admission catalog is empty.
Keep the accepted best-effort policy.
The standalone mod can proceed to its release decision on its own evidence.
A claim for a particular FastTrack configuration needs paired evidence for that configuration.
[Accepted U60 policy](2026-11-25-oni-u60-mod-compatibility.md#accepted-fasttrack-release-policy) · [Runtime catalog](../../mods/delivery-temperature-limit-supercooled/Source/FastTrackCompatibility/FeatureContractVerification/FastTrackSupportedAssemblyBuildCatalog.cs)

Exercise the real installer against installed Harmony in a disposable process.
Observe owner, target and method registrations before and after a partially applied batch, using a benign fixture with a pre-existing foreign hook.
Verify the preflight accepts the supported path and rollback removes each successfully registered method of this attempt while the foreign hook and an earlier independent batch survive.
Observe the game-load owner recheck before session publication.
An incomplete or unobservable cleanup stops the qualification and requires a fresh process.
Exact-method compensation has a narrower guarantee than a transaction across all mods.
[Installer and rollback](../../mods/delivery-temperature-limit-supercooled/Source/RuntimePatchInstallation/DeliveryTemperatureRuntimePatchInstaller.cs) · [Structural tests](../../mods/delivery-temperature-limit-supercooled/Tests/FastTrackCompatibility/FastTrackCoherentActivationContractTests.cs)

For any future admission, record candidate digest, physical FastTrack DLL digest, effective settings, selected owners and matched observations on the same copied U60 colony with and without FastTrack.
Cover load, successive updates, pickup, sweep, inventory and save/load.
An inactive replacement keeps Klei eligible.
An unsupported active optional inventory replacement degrades temperature-aware status.
An unsupported active required replacement blocks gameplay activation.
If no distinguishable configuration qualifies, retain zero admissions and the player-facing limitation.
This slice does not require a dependency upgrade or another compatibility layer.
[Qualification criteria](2026-11-25-oni-u60-mod-compatibility.md#slice-005-replace-the-fasttrack-fixture-and-qualify-the-released-beta)

### SLICE-004. Exercise saved settings and session failure in the installed mod

**REQ-004 · AC-004 · QA-004 · DEC-004.**
Retain the serialized `lowLimit` and `highLimit` field identities and the zero high-limit representation for disabled limits.
Session generations own transient publications.
The first gameplay failure disables enforcement for the process and queues a warning for the Unity thread.
UI-only failure has a separate state.
These boundaries need integration evidence before redesign.
[Stored settings](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimit.cs) · [Session owner](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureGameSessionLifecycle/DeliveryTemperatureGameSessionHost.cs) · [Failure notifications](../../mods/delivery-temperature-limit-supercooled/Source/SupportReporting/KleiIntegration/RuntimeFailureReporting.cs)

Use a copied legacy save and a new disposable colony with different bin and rocket-tile limits.
Record field values and actual in-range and out-of-range delivery decisions after reload.
Cover colony switching, an old callback arriving after shutdown, duplicate failure signals, UI availability and one warning delivered on the Unity thread when available.
Preserve diagnostic `DTL-GAMEPLAY-DISABLED` and the player's saved settings.
Use controlled fixture failures for fault cases.
If the runtime observation disagrees, repair the owning lifecycle or notification boundary and repeat that case.
Existing saves and options require no migration under this design.
[Session regression tests](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureGameSessionLifecycle/DeliveryTemperatureGameSessionTests.cs) · [Failure regression tests](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureGameSessionLifecycle/RuntimeFailureStateTests.cs)

### SLICE-005. Enforce CI eligibility before privileges are granted

**REQ-006 · AC-006 · QA-006 · DEC-005.**
`tools/ci/checks.py` derives checkout identity, validates PR merge parents, makes fork PRs ineligible for CodeQL and excludes every PR from dependency submission.
The CodeQL reusable workflow has a read-only validation job before the language jobs.
The outer caller currently enters CodeQL on a selector output.
The dependency publisher has a native trusted-main event guard.
The aggregate checks planned successes for the tested SHA, but it can accept a successful unselected consumer without inspecting its eligibility.
[Selection and aggregate checks](../../tools/ci/checks.py) · [Reusable analysis](../../.github/workflows/codeql.yml) · [Dependency publisher](../../.github/workflows/dependency-submission.yml)

For the reviewed workflow, enforce the existing event rule at the CodeQL caller as well as inside selection.
Preserve same-repository PRs targeting `main` and eligible `main` push, schedule and manual events.
Keep the language selector, job-local permissions and the pre-submission freshness check.
At the aggregate, reject reported execution of a policy-ineligible privileged job, including a reported success.
Preserve legitimate unselected skips, valid selected completion and the existing policy for ordinary nonprivileged work.
The smallest predicted configuration edit is `.github/workflows/oni-checks.yml`, `jobs.codeql.if`, adding the native event/ref/repository predicate to the existing selection condition.
This prevents dispatch of the reusable analysis for ineligible events and grants no new permission.
Present that exact edit for separate approval before implementation.
[Workflow call and final gate](../../.github/workflows/oni-checks.yml) · [Existing CI requirements](2026-10-06-proportionate-github-actions.md)

Use native event facts as the independent oracle for the declarative guard and Python selector.
Cover fork PR, same-repository PR to main, incorrect merge parents, a trusted-main selection, stale selected SHA, legitimate skip and a simulated completion from an ineligible privileged job.
Regression-test agreement between both enforcement points.
A native predicate in a reviewed workflow cannot establish the hosted repository's effective fork or token policy.
For operational proof use redacted, already authorized fork/main observations and a current owner-provided rules record showing whether `Required ONI checks` blocks merges.
Record inaccessible or unenforced settings as such.
A remote ruleset change would be a separate repository-owner decision after that observation.
[CI contracts](../../tests/test_ci_checks.py)

### SLICE-006. Prove that locked tooling and private game references reach the compiler

**REQ-008 · AC-008 · QA-008 · DEC-006.**
Reuse the six action entries in `tools/ci/action-versions.json`, the npm lock, the four NuGet lock files and the ONI reference catalog.
The named U60 reference package is `MaksymShostak.ONI.GameReferences` at `764025.0.0`.
Existing code verifies archive length/hash, manifest identity, exact members and individual DLL lengths/hashes before writing the managed directory.
The CodeQL build checks the references before and after compilation.
Keep pin updates under their existing owners.
[Dependency ownership](../development-dependencies.md) · [Reference acquisition](../../tools/ci/oni_references.py) · [Compilation consumer](../../tools/ci/codeql_build.py)

Extend acquisition-level fixtures for changed manifest/member bytes to observe the destination as well as the refusal.
A declared valid package must reproduce the independently known fixture bytes.
Use the action-pin checker in check mode, `dotnet restore --locked-mode` and lifecycle-disabled `npm ci` when the respective consumer is selected.
A trusted build record links revision, catalog identity, DLL hashes and compiler invocation.
Keep licensed private binaries and credentials out of public artifacts.
If existing logs and checks already establish a claim, retain them.
A controlled fixture cannot establish the private package's availability in hosted CI.
No package, lockfile, runner or tool upgrade is implied.
[Reference tests](../../tests/test_ci_codeql_references.py) · [Action pin tests](../../tests/test_ci_action_versions.py)

### SLICE-007. Protect existing installations during replacement and recovery

**REQ-007 · AC-007 · QA-007 · DEC-007.**
Use the two existing install entry points and their shared `ModInstaller`.
The operator selects Dev or Local.
A regular managed destination, the marker schema, static ID and directory name establish eligibility for replacement.
The installer stages a sibling, verifies the staged and live inventory, and revalidates ownership before restoring an owned backup.
Only candidate installation creates a candidate receipt.
[Installer](../../tools/oni-mod-pipeline/src/OniModPipeline/ModInstallation/ModInstaller.cs) · [Install contracts](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/ModInstallation/ModInstallerTests.cs)

Extend the normal install-path tests with a wrong directory-name marker and a post-swap verification failure over a previously owned copy.
Compare independently seeded old file hashes, marker and neighbor bytes after rollback.
Verify an allowed replacement and its digest-bound candidate receipt, an unowned sibling left intact, and refusal to overwrite an existing receipt.
On ambiguous ownership retain the named recoverable backup and diagnostic for the operator.
Use `TestDirectoryLink` for a real Windows junction or POSIX directory link in disposable roots.
Record which platform primitive actually ran.
The profile-resolver test can instead simulate a reparse attribute when link creation is unavailable.
Its result alone cannot close the installer boundary.
This plan grants no filesystem privileges or permission to move a real player installation.
[Native link fixture](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/Fixtures/TestDirectoryLink.cs) · [Resolver fallback](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/ModProfiles/ContainedPathResolverTests.cs)

### SLICE-008. Verify every file in a translated, exact release candidate

**REQ-009 · AC-009 · QA-009 · DEC-008.**
The profile maps two YAML files, the freshly built DLL and the translations directory.
The current tree contains 18 distributable `.po` catalogs.
The template is excluded.
The independent candidate reader and its package-boundary assertion still require exactly three runtime files.
A `PublishedBaseline` row describes the historical DLL, an `ExactPipelineBuild` row describes a build result, and only an `ExactReleaseCandidate` row establishes the prepared directory's contents.
Preparation binds its own build to its required automated TRX before the completed candidate directory exists.
[Package mappings](../../mods/delivery-temperature-limit-supercooled/oni-mod-pipeline.toml) · [Candidate reader](../../mods/delivery-temperature-limit-supercooled/Tests/OniModPipelineIntegration/PipelineProvenanceBoundAssemblyLocator.cs) · [Package assertions](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureAssemblyContracts/DeliveryTemperaturePackageBoundaryContractTests.cs)

Fix the candidate-specific assumptions in both consumers.
Derive the expected runtime names independently from the reviewed profile and this mod's committed locale inputs at the candidate commit.
Derive the listing roles from the declared description, change notes and preview.
Compare those expected sets to physically enumerated files, their lengths, SHA-256 and path-derived roles.
For each source-controlled file, compute the manifest and Git object identities from the same open stream.
Preserve the existing comparison between the packaged DLL, `PrimaryOutput` and its unique `BuildOutputs` entry.
Validate the canonical combined digest independently of the production serializer against the specification and the existing two-entry golden vector.
At this revision expect 21 runtime files and three listing files.
A later locale addition or removal changes the expected set through its committed inputs.
A universal `.po` filter on every generic package-directory mapping would break other mods.
Keep the locale expectations with this mod and leave arbitrary, legitimate generic directory mappings supported.
[Manifest byte contract](../specs/2026-08-27-oni-mod-pipeline-design.md) · [Golden vector](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/ContentIntegrity/CanonicalContentManifestSerializerTests.cs) · [Generic assembly cases](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/WorkshopContent/WorkshopContentAssemblerTests.cs)

Use a representative translated fixture and the named candidate row for one actual prepared run.
Missing and extra catalogs, inclusion of the template, unexpected listing roles, portable name collisions and a changed primary DLL must fail even when a manifest agrees with its own serialized fields.
A legitimate locale and the unmodified baseline/build rows must pass.
Preserve consumer refusals for unsafe source paths and source links.
Never repair a digest in a prepared candidate.
For the independent post-preparation check, supply the exact absolute directory through the existing process-local `DELIVERY_TEMPERATURE_LIMIT_RELEASE_CANDIDATE_DIRECTORY` selector.
Retain the named row, tested commit and digest in a separate test result outside the candidate.
A run with zero candidate rows is incomplete.
Run this once per new candidate at the handoff described in the release manual.
Preserve its original preparatory TRX.
[Bound automated runner](../../tools/oni-mod-pipeline/src/OniModPipeline/ModTest/AutomatedTestRunner.cs) · [Candidate verification](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/ReleaseCandidateVerifier.cs)

### SLICE-009. Bind human acceptance and the Steam handoff to one candidate

**REQ-010, REQ-011 · AC-010, AC-011 · QA-010, QA-011 · DEC-009.**
Preserve the eight checks in the release profile, their order, the create-new installation receipt and acceptance results, and the four existing readiness outcomes.
The installed content and marker are checked before and after interactive recording.
A valid candidate awaiting human results stays `awaiting-acceptance`.
A failed required human check yields `acceptance-failed`.
Integrity or required automated evidence failures can yield `verification-failed`.
Only `ready-for-upload` qualifies for the account holder's handoff.
[Acceptance recorder](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/AcceptanceRecorder.cs) · [Verification cases](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/ReleaseCandidates/ReleaseCandidateVerifierTests.cs)

Read the required TRX and installation receipt for this candidate and compare the installed inventory, owner marker and bytes.
Record the observed bin, rocket tile, construction, side-screen edit, keyboard, save/load, log and Uploader text outcomes under the tester, UTC time, content digest and plan hash.
The Uploader formatting rehearsal records application versions and ends by cancelling.
A repeated verifier run should produce identical derived evidence for identical intact inputs.
Use disposable fixtures for missing receipts, failed checks, changed bytes during prompting and write-once retry cases.
Preserve a failed candidate and its records for diagnosis.
[Recorder tests](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/ReleaseCandidates/AcceptanceRecorderTests.cs) · [Release lifecycle](../../tools/oni-mod-pipeline/manual/preparing-releases.md)

The maintainer reconciles the visible Workshop item `3759075866`, digest, candidate `workshop-content` path, generated CRLF listing text, preview, tags and DLC selection.
Keep the completed operator note alongside the run in an existing restricted location **outside the candidate directory**.
Identify it by run and digest.
The generated checklist is indexed evidence and must remain byte-identical.
A separate account-holder record of item and publication time supports a publication claim.
Steam credentials and publication stay with the operator.
Update the release manual's handoff directions where useful.
A new uploader, CI credential, publication state or attestation service would duplicate the account holder's authority.
[Item identity](../../README.md) · [Generated handoff checklist](../../tools/oni-mod-pipeline/src/OniModPipeline/ReleaseCandidates/UploaderChecklistRenderer.cs)

## Integration, verification and recovery

The maintainer owns the baseline and release decision.
The mod maintainer integrates slices 002–004.
The CI maintainer integrates 005–006 and the pipeline maintainer integrates 007–009.
In this personal repository these responsibilities may belong to one person.
An independent verifier assesses the final changed contracts.
Slices 001, 002, 003–004, 005–006 and 007–008 can develop independently once their stated prerequisites are met.
Serialize changes to shared test projects, CI definitions, the installer and the release manual through their owners.
Slice 009 consumes the qualified standalone mod, installation and package results.
Only an expanded FastTrack claim depends on a successful paired run.
Only a hosted-CI claim depends on hosted evidence.

Use focused checks while iterating.
From the repository root, the existing Python runner is `python -m unittest discover -s tests -p "test_*.py"`.
Restrict the filename pattern to the affected module for a focused run.
With locked prerequisites available, `npm run test:pipeline` runs the pipeline TUnit project.
`oni-mod-pipeline test --mod mods/delivery-temperature-limit-supercooled` runs the profile-declared mod suite.
The runner uses Microsoft.Testing.Platform, locked restore, the identified game references and exact TRX output.
Inspect actual row names, counts and results for the claim being made.
These commands were inspected during planning.
Their outcomes belong to a future candidate.
[Repository commands](../../package.json) · [Development runner](../../tools/oni-mod-pipeline/manual/building-testing-and-installing-mods.md)

For release qualification, use the maintained commands in order with the explicitly printed paths.
An authorized run proceeds through `validate --mod <mod-root> --for-release`, `prepare-release --mod <mod-root>`, the external exact-candidate row, `install --candidate <candidate> --target local`, the eight observations, interactive `record-acceptance --candidate <candidate> --tester <name>`, and `verify-release --candidate <candidate> --format json`.
Applicable setup and dependencies must already be available.
Recheck the intended commit and contributing paths before preparation.
Any decision about the local change-note edit belongs to its author.
Record game build, relevant settings, fixture or installation mode, exact commit/digest, commands or observed operation and decisive outcomes.
Put private logs, licensed references and credentials outside shared reports.
[Release manual](../../tools/oni-mod-pipeline/manual/preparing-releases.md) · [Evidence ownership](../../SECURITY.md)

Use the existing production owners and native Git, Unity, Harmony, TUnit, filesystem, checksum and GitHub contracts.
Keep the independently computed release oracle and the native CI dispatch guard deliberately separate from the production implementation they check.
Golden vectors, a paired eligibility truth table and successful consumer observations control drift.
There is no proposed new third-party dependency, schema, public alias, compatibility shim, data migration, or permanent environment setting.
A need for a new supplier or a changed acceptance contract reopens software selection and rights review before adoption.
[Reuse and selection](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/software-selection.md)

Stop the affected delivery for unexplained log disclosure, lost local bytes, surviving unowned patch changes, an unexpected privileged job, ambiguous install ownership, a missing candidate row or disagreement between source, package, installed bytes and handoff.
Preserve original evidence.
Use a fresh game process, recover only verified-owned install backups, or produce a new candidate from corrected source as appropriate.
A completed disclosure, lost uncommitted work or Steam publication has no reliable automatic rollback.
Report what happened and leave recovery or a corrective release to the affected owner.
Use the prior qualified build for a deliberate local rollback only when its identity and save compatibility are established.

Before execution handoff, reconcile every AC and QA against independent evidence for the frozen change.
Scope an authorized Codex Security diff assessment to changed privacy, filesystem, CI privilege and release-integrity boundaries.
Retain the native result, revision, limits and disposition with the ordinary independent review.
Record unverifiable hosted rules, unavailable game/Steam observations or absent native assurance against the specific claim.
Source review and a fixture pass cannot establish an external control.
Changes to release authority, the save schema, FastTrack admission policy, diagnostic size limits or the status-and-export purpose of `clean.py` require a new baseline decision before the affected slice proceeds.
Implementation, configuration edits, persistent environment changes, branches, worktrees, commits, pushes and publication retain their existing authorization boundaries.
[Host security controls](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ae24571dd0bd6bb2cdb80a52c804715ba7a2e0a2/method/security-and-host-controls.md)
