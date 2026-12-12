# Preparing ONI mod releases

Prepare one immutable candidate from reviewed, committed source.
Keep the same run ID and release-content digest through installation, acceptance and the manual ONI Uploader handoff.

| Where you are in the release | Continue here                                                                                                                                                           |
| ---------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Starting from source         | [Review inputs](#review-every-release-input), check the release scope and run current tests before preparing the candidate.                                             |
| Candidate prepared           | [Inspect the candidate](#inspect-the-candidate-before-installation) before installing it.                                                                               |
| Candidate installed          | Collect the evidence declared in the plan and [record acceptance once](#record-acceptance-exactly-once).                                                                |
| Acceptance recorded          | [Verify upload readiness](#verify-upload-readiness-deterministically). Only `ready-for-upload` proceeds to the [manual handoff](#complete-the-manual-uploader-handoff). |

[Workflow overview](development-and-release-workflow.md) · [Getting started](setting-up-a-checkout.md) · [Developing ONI mods](building-testing-and-installing-mods.md) · [Profile reference](profile-reference.md) · [Troubleshooting](troubleshooting.md)

> [!WARNING]
> A release candidate is not a mutable staging folder.
> Never edit its content, repair its hashes, replace its evidence, reinstall it after a receipt exists, or reuse its run ID.
> Correct tracked source or workflow defects and prepare a new candidate.

## Review every release input

Release preparation begins with source review, not with `prepare-release`.
Deliberately inspect and commit every input that contributes to runtime content, Workshop listing content, automated evidence, acceptance evidence, or provenance.

For Delivery Temperature Limit, complete this checklist:

- [ ] Set the intended release version in `mod_info.yaml`.
- [ ] Confirm the title and static ID in `mod.yaml`.
- [ ] Confirm `supportedContent`, `minimumSupportedBuild`, and `APIVersion` in `mod_info.yaml`.
- [ ] Review the stable listing text in `STEAM_DESCRIPTION.bbcode`.
- [ ] For profiles with `[readme]`, run `oni-mod-pipeline sync-readme --mod <mod-root>`, inspect the generated block and conversion diagnostics, then run it again with `--check` before committing.
- [ ] Replace `STEAM_CHANGE_NOTES.bbcode` with the reviewed notes for this update.
- [ ] Review `Preview.png`, Workshop item `3759075866`, mod types, and DLC compatibility declared by `oni-mod-pipeline.toml`.
- [ ] Review the package allowlist and the expected runtime inventory.
- [ ] Review every required test and the evidence source for each acceptance check.
- [ ] Confirm all project and package lock files represent the intended dependency closure.
- [ ] Commit every contributing source change.

The metadata and listing source files remain authoritative.
ONI Mod Pipeline validates, renders, hashes, and records them, but it never derives or increments a version and never rewrites tracked Workshop text.

Tracked BBCode uses BOM-free UTF-8 with LF line endings for stable review.
Candidate preparation creates separate CRLF files for direct use with the Windows Uploader.

## Prove the release scope is clean

Inspect the repository before preparation:

```text
git status --short
oni-mod-pipeline validate --mod mods/delivery-temperature-limit-supercooled --for-release
```

Release validation requires every contributing path to be:

- beneath the intended mod or contributing in-worktree pipeline scope;
- tracked by Git;
- present in the selected commit; and
- clean in both the index and working tree.

Contributing paths include the profile, metadata, declared package sources, build entry point, relevant project and lock files, declared tests, Workshop sources, preview, and in-worktree ONI Mod Pipeline source used to prepare the candidate.
For Supercooled's retail plan, they also include the pinned manifest and its four selected fixtures.
Its package must use the same `mod.yaml` and `mod_info.yaml` sources checked for the mod identity and minimum ONI build.
Both release validation and preparation check their reviewed bytes before building.
The current Proto save must have the selected game build and distinct stored limits on the uniquely identified bin and tile used by the qualification suite.
A disabled bin selected as a control also needs a unique saved identity.
The legacy Proto save's native header must agree with the manifest and identify a build earlier than 764025.
Retail acceptance later checks the actual player and the original observations.
SDK source and resource files can enter the build even inside a Git-ignored directory, so release validation checks those files on disk.
For a solution entry point, the pipeline reads the project members named in the solution.
It inspects ordinary SDK defaults and statically declared source paths as data, including the F# project’s explicit file list.
MSBuild evaluates targets, imports and property expressions in the separate build step.
Removing a tracked member of a declared package directory or a linked source wildcard makes that input dirty until its deletion is committed, even after the directory itself has been removed.
A literal backslash in a POSIX filename cannot be represented unambiguously in portable release evidence.
Rename a contributing file or directory with such a name before preparing the release.

Unrelated changes outside that contributing set do not alter the candidate's source identity, but they remain user-owned work and should still be understood.
Never discard unrelated changes merely to obtain a clean release scope.

## Run current automated tests

Run the declared test suite before candidate preparation:

```text
oni-mod-pipeline test --mod mods/delivery-temperature-limit-supercooled
```

This gives developers a direct failure path before the all-or-nothing preparation operation.
`prepare-release` runs the required locked build and automated tests again and captures its own exact evidence; it does not import an arbitrary earlier development results directory.
The candidate records the exact SDK version used to build it.
After an SDK upgrade, prepare a fresh candidate and collect acceptance evidence for its own run and content digest.

## Prepare one immutable candidate

Run:

```text
oni-mod-pipeline prepare-release --mod mods/delivery-temperature-limit-supercooled
```

Preparation performs one all-or-nothing operation:

1. reload and validate the strict profile and ONI metadata;
2. resolve and validate the environment;
3. require clean, committed contributing source;
4. perform locked restore and an isolated Release build;
5. run every declared test project and require successful TRX evidence;
6. assemble only the package allowlist into Workshop runtime content;
7. render the description and change notes into Uploader-compatible CRLF artifacts;
8. copy and validate the declared preview;
9. calculate file hashes and one canonical release-content digest;
10. record build, source, SDK, game-reference, listing, test, and acceptance-plan provenance;
11. render the initial `awaiting-acceptance` summary, checklist, and readiness report; and
12. atomically promote the candidate only after every stage succeeds.

A successful command prints the exact candidate directory, content digest, and state.
The directory is created beneath:

```text
<artifacts>/release-candidates/<static-id>/<version>/<run-id>/
```

There is no dirty bypass, skip-test option, candidate reuse option, overwrite option, or publish option.

## Inspect the candidate before installation

The candidate separates uploadable content from lifecycle evidence:

```text
<candidate>/
  workshop-content/
    <only runtime files declared by package-files>
  workshop-listing/
    description.bbcode
    change-notes.bbcode
    preview.<ext>
  release-evidence/
    acceptance-test-plan.json
    automated-test-results/
    build-provenance.json
    release-content-manifest.json
    release-readiness-report.json
    release-summary.md
    uploader-checklist.md
```

Before installing, open these generated files:

- `release-evidence/release-summary.md` for the version, commit, digest, build, tests, tags, DLC compatibility, and paths relative to the run directory;
- `release-evidence/release-content-manifest.json` for every content path, byte length, SHA-256, role, and canonical digest;
- `release-evidence/acceptance-test-plan.json` for the immutable checks and their evidence sources; and
- `release-evidence/uploader-checklist.md` for the current lifecycle state and form mappings.

Confirm that the candidate identifies the intended commit and version, contains only the intended runtime and listing files, reports every required automated test as passed, and remains in `awaiting-acceptance` before installation.

For Delivery Temperature Limit, also run the package-boundary tests once against the completed candidate.
Set `DELIVERY_TEMPERATURE_LIMIT_RELEASE_CANDIDATE_DIRECTORY` for that test process to the exact absolute candidate path printed by preparation.
Use the same committed checkout and artifact root.
For builds outside the checkout, supply its absolute path in `ONI_MOD_PIPELINE_REPOSITORY_ROOT` for that process.
If preparation used a custom artifact root, also supply `ONI_MOD_PIPELINE_ARTIFACTS_DIRECTORY`.
The independent reader compares the runtime catalogs, metadata, listing bytes and roles with committed Git inputs and checks the DLL against build provenance.

```text
dotnet test --project mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureLimit.Tests.csproj --configuration Release --no-restore -- --treenode-filter "/*/*/DeliveryTemperaturePackageBoundaryContractTests/*" --report-trx --report-trx-filename exact-candidate.trx --results-directory <external-results-directory>
```

Retain the TRX outside the candidate under its run ID and content digest.
Require a passing `ExactReleaseCandidate` package row whose captured output identifies that run ID, source commit and content digest.
The preparation TRX describes the earlier build and remains part of the original evidence.

### Inspect a transferred candidate

Extract the full `release-candidates/<static-id>/<version>/<run-id>` hierarchy under the receiving artifact root.
Keep the original exact-package TRX separately outside the candidate.
Set `$candidate` to the absolute path of the extracted run directory.
The preparation command's absolute path belongs to the machine that created the run.
Resolve both documents' relative paths from `$candidate`, one level above `release-evidence`.
Disregard absolute paths in older copies and leave the indexed documents untouched.

Before any lifecycle write, compare the run ID, source commit, manifest and content digest with the retained record.
Check the full inventory for missing or extra files and verify every indexed file's length and SHA-256 against `release-readiness-report.json`.
For Delivery Temperature Limit, use the retained content digest and external TRX hash to [recheck the downloaded pair](testing-in-the-retail-player.md#recheck-listing-and-log-evidence-offline).
Stop if the original report is missing or any comparison fails.
The package check leaves the candidate in its existing state and grants no upload permission.

## Map candidate areas to the Uploader correctly

| Candidate object                       | Uploader destination     | Rule                                                                     |
| -------------------------------------- | ------------------------ | ------------------------------------------------------------------------ |
| `workshop-content/`                    | **Update Data**          | Select this exact directory. It contains only the runtime package.       |
| `workshop-listing/description.bbcode`  | **Description**          | Open the generated file in current Windows Notepad and copy it directly. |
| `workshop-listing/change-notes.bbcode` | **Change Notes**         | Copy the generated CRLF artifact, not the tracked LF source.             |
| `workshop-listing/preview.<ext>`       | **Update Preview Image** | Follow the preview instruction in the generated checklist.               |
| `release-evidence/`                    | Nowhere                  | Never upload lifecycle evidence as mod data or listing content.          |

Never use a mutable `mods/Dev` or `mods/Local` installation as **Update Data**.
The candidate's `workshop-content` is the digest-bound upload input.

When the candidate identifies a published Workshop item, `prepare-release` and `verify-release` each fetch its public original preview and compare its SHA-256 with the candidate preview's hash.
Use the checklist from the latest verification.

| Comparison                                     | Action in the Uploader                                                                       |
| ---------------------------------------------- | -------------------------------------------------------------------------------------------- |
| The hashes match                               | Leave **Update Preview Image** unchecked. The checklist omits the preview task.              |
| The hashes differ                              | Check **Update Preview Image** and choose the candidate preview named in the checklist.      |
| Steam's original preview could not be verified | Compare the published image with the candidate preview before deciding whether to update it. |
| The candidate has no published item ID         | Follow the existing checklist instruction to select the candidate preview.                   |

## Prepare ONI for unambiguous acceptance

Before candidate installation:

1. Exit ONI.
2. Identify every subscribed, Dev, or Local copy with the same static ID.
3. In ONI, disable the subscribed Workshop copy and any competing local copy so the candidate will be the only enabled implementation under test.
4. If the intended Local directory already exists and is unowned or hand-maintained, move it aside manually rather than asking the pipeline to adopt or erase it.

ONI Mod Pipeline can detect duplicate subscribed copies and report `ONIP2005`, but it never changes Steam subscriptions, Workshop directories, or ONI's enabled-mod state.

## Install the exact candidate once

Pass the absolute path of the inspected run directory on this machine:

```text
oni-mod-pipeline install --candidate <exact-candidate-directory> --target local
```

Candidate installation:

- re-verifies the candidate layout, content manifest, and canonical digest;
- stages only `workshop-content` beneath the profile's managed directory name;
- applies the same ownership guard used by development installation;
- verifies the staged and live installed inventories and hashes;
- writes `.oni-mod-pipeline-owner.json` into the managed installation; and
- creates `release-evidence/installation-receipt.json` with create-new semantics.

The receipt records the candidate identity, content digest, target, absolute destination, installation time, and successful installed-file verification.
A candidate may receive only one installation receipt.
If a receipt already exists, installation fails before changing the destination.
Moving the candidate leaves the recorded installation fixed.
If the verifier cannot check that exact installation, stop the handoff.
Never retarget the receipt or substitute a different Local or Dev installation.

## Collect retail gameplay evidence

New Delivery Temperature Limit candidates declare seven acceptance checks, all measured in the licensed player.
Use the four [committed fixtures](../../../tests/fixtures/retail-player/manifest.json) and the [retail qualification procedure](testing-in-the-retail-player.md).
Collect the ordinary bin, the combined editing and keyboard case, the two matched construction starts, and both the current and legacy save/reload runs.
Each save run must witness an in-range delivery and a product-attributed out-of-range refusal at the restored bin and rocket-interior tile.
Review each contributing process's ordered, shutdown-bound log.

Create the external qualification bundle from the exact selected results and corresponding private logs.

```powershell
oni-mod-pipeline test-in-game qualify-release --candidate $candidate --candidate-digest $digest --fixture-manifest tests/fixtures/retail-player/manifest.json --result @results --log @logs --private-output $privateBundle
```

Keep the successful bundle available for acceptance recording and final verification.
A stale candidate run, changed file, failed control or incomplete process prevents qualification.
The generated manifest pins the actual result and log bytes used for each role.

For the original Supercooled 2026.12.12 package only, follow the [Unity shutdown exception](testing-in-the-retail-player.md#supercooled-20261212-shutdown-exception).
Run qualification and acceptance recording on the player machine while the matching Windows events are available.
Keep the failed process records intact.
All six gameplay roles and their original logs remain mandatory.

For a retail-only plan, verifying a completed bundle before recording it reports `awaiting-acceptance` (exit 6) with `retail-acceptance-record-pending`.
Record the bundle against the installed candidate to complete this step.

## Perform every human acceptance check

Use the immutable plan at:

```text
<candidate>/release-evidence/acceptance-test-plan.json
```

For an existing candidate, the plan prepared with it determines which checks still require a person.
If a check declares human evidence, perform its recorded action, compare the result with its stated expectation and retain a factual note.
Earlier mixed Delivery Temperature Limit plans include the authenticated Windows Uploader rehearsal below.
For a human-only plan, perform each original check, including the gameplay, save/load and log observations it specifies.
For the seven-check retail-only plan, proceed directly to [record acceptance](#record-acceptance-exactly-once).

## Verify the Windows Uploader text representation

Candidate description and change-note artifacts are BOM-free UTF-8 with CRLF line endings and exactly one final CRLF.
Their logical and artifact hashes are recorded in build provenance.

If the candidate's plan requires a human Uploader text check, rehearse it before recording acceptance.

1. Open `<candidate>/workshop-listing/description.bbcode` in current Windows Notepad.
2. Open the authenticated ONI Uploader's **Edit Mod** form.
3. Leave every update checkbox disabled.
4. Select all text in Notepad and copy it directly into **Description**.
5. Confirm that paragraphs, blank lines, `---`, headings, and `[list]` blocks remain on separate lines.
6. Record the Notepad and Uploader versions in the acceptance note.
7. Cancel the form without selecting **Publish**.

Do not copy the tracked LF source, pass generated text through another editor or formatter, or save changes into the candidate.
Use the same direct-copy rule for generated change notes during the final handoff.

## Record acceptance exactly once

For the seven-check Delivery Temperature Limit plan, supply the installed candidate and complete retail bundle.

```powershell
oni-mod-pipeline record-acceptance --candidate $candidate --retail-evidence $privateBundle
```

Omit `--tester`.
The recorder replays all seven checks, requires no interactive input and accepts redirected stdin.
The result contains `recordingSource: "retail-player"`, `tester: null`, all seven checks and their replayed evidence.

For a historical mixed plan, run the same command in an interactive terminal and supply the tester's display name at the prompt or with `--tester <display-name>`.
The recorder imports the verified retail checks and prompts for each human observation.
For the Uploader check, record the Notepad and Uploader versions, the observed line structure and cancellation without publishing.
For a human-only candidate, omit `--retail-evidence` and answer each check in an interactive terminal.
Cancellation or a rejected bundle leaves the write-once result available for a later valid recording.
The recorder checks the following before recording and again before publishing the result.

- candidate content still matches the manifest and canonical digest;
- the acceptance plan still matches its provenance hash;
- the installation receipt belongs to this candidate;
- the live ownership marker identifies the same static ID and digest;
- the installed directory contains exactly the declared runtime inventory plus the ownership marker; and
- every installed runtime file matches the candidate by length and SHA-256.

For a retail-only or mixed plan, the recorder atomically publishes `release-evidence/recorded-acceptance/` with `acceptance-test-results.json` and its seal, `acceptance-test-results.sha256`.
The verifier checks the seal and replays the original bundle against the recorded results.
Human-only candidates retain the original `release-evidence/acceptance-test-results.json` path.
It never overwrites an existing result.

<details>

<summary>Understand which candidate files can change during the lifecycle</summary>

- Preparation creates immutable content and foundational evidence, plus initial derived readiness documents.
- Candidate installation creates `installation-receipt.json` exactly once.
- Acceptance recording publishes the declared result exactly once, including its seal for plans with retail evidence.
- Verification may atomically regenerate only `release-summary.md`, `uploader-checklist.md`, and `release-readiness-report.json` from revalidated inputs.
- No lifecycle command edits `workshop-content`, `workshop-listing`, build provenance, the content manifest, automated TRX results, or the acceptance plan.

</details>

If an answer was entered incorrectly or any check failed, preserve the result.
Correct the tracked source, documentation, test setup, or workflow as appropriate, commit the correction, and prepare a new candidate.
Never edit or delete acceptance evidence to make an old candidate pass.

## Verify upload readiness deterministically

After recording acceptance, pass the same original bundle to final verification.

```powershell
oni-mod-pipeline verify-release --candidate $candidate --retail-evidence $privateBundle
```

For a human-only plan, omit `--retail-evidence`.
Verification rechecks the candidate layout, content manifest and digest, build provenance, source-cleanliness evidence, required TRX results, generated listing bytes, preview, installation receipt, ownership marker, live installed inventory and hashes, acceptance-plan hash, and recorded results.

It derives one lifecycle state:

| State                 | Meaning                                                                                  | Next action                                                                                                   |
| --------------------- | ---------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------- |
| `awaiting-acceptance` | Installation or acceptance evidence is not complete.                                     | Complete the missing lifecycle step for this exact candidate if its write-once preconditions still permit it. |
| `acceptance-failed`   | At least one required acceptance check was recorded as failed.                           | Preserve the candidate, fix the cause in tracked source or process, and prepare a new candidate.              |
| `ready-for-upload`    | All immutable content, evidence, installed bytes, and required acceptance checks verify. | Inspect the generated handoff documents and perform the deliberate human Uploader review.                     |
| `verification-failed` | Evidence or content is missing, inconsistent, unsafe, or tampered.                       | Preserve the candidate and diagnose the exact failure. An irreversible invalidation cannot be rehabilitated.  |

Only `ready-for-upload` exits successfully.
The verifier checks the prior evidence index before refreshing the following files in order.

- `release-evidence/release-summary.md`;
- `release-evidence/uploader-checklist.md`; and
- `release-evidence/release-readiness-report.json`.

The three replacements are separate operations.
If verification fails or stops midway, disregard any visible ready checklist.
Check the recorded state and index before retrying and preserve any mismatch for diagnosis.
Never repair the index in place or retry an irreversibly invalidated run.

Run verification immediately before the final Uploader handoff.
The candidate digest identifies the same immutable bytes across runs.
A change to Steam's preview or its availability can change the preview instruction and the resulting checklist hash.
Concurrent verifications of the same preview-enabled candidate use a lock beside the candidate directory so that its checklist and readiness report describe the same comparison.
If another verification holds the lock, retry after it finishes.

## Complete the manual Uploader handoff

Use only the checklist and summary from a successful `ready-for-upload` verification at the current location.
Both documents now provide absolute paths on the verifying machine.
After any move, repeat the transfer checks and verify again before using those paths.
Open the freshly verified `release-evidence/uploader-checklist.md` and check each item against the visible authenticated form:

- [ ] Candidate state is `ready-for-upload`.
- [ ] **Update Data** points exactly to the candidate's `workshop-content` directory.
- [ ] The displayed data path is not a mutable Dev/Local installation.
- [ ] **Description** comes from the candidate's generated `description.bbcode`.
- [ ] Paragraphs, blank lines, `---`, headings, and `[list]` blocks remain separate after paste.
- [ ] **Change Notes** comes from the candidate's generated `change-notes.bbcode`.
- [ ] The **Update Preview Image** selection follows the current checklist.
      When an update is needed, it points to the exact candidate preview.
- [ ] Title, mod types, tags, and DLC compatibility match `release-summary.md`.
- [ ] The complete form is reviewed immediately before publication.

For Delivery Temperature Limit, match the visible Workshop item to `3759075866`.
Keep the completed handoff note outside the candidate, in the operator's existing private release records.
Record the candidate run ID, digest, item ID, content directory and selected listing assets.
The generated checklist inside the candidate is indexed evidence.
Leave its bytes intact.
For an actual publication, the account holder records the item and publication time separately.

> [!IMPORTANT]
> **Publish** is a deliberate authenticated human action.
> ONI Mod Pipeline does not open, populate, submit, automate, simulate, or record publication.
> A rehearsal ends by cancelling the form.
> An actual release ends only when the authenticated account holder independently decides to select **Publish**.

## Recover without corrupting evidence

| Failure point          | Preserve                                             | Correct response                                                                                                                         |
| ---------------------- | ---------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------- |
| Release validation     | Working tree and diagnostics                         | Review the exact contributing dirty or untracked path, make an intentional source decision, and commit before preparing.                 |
| Candidate preparation  | Failed run artifacts, when present                   | Fix the tracked build, test, profile, listing, or environment issue and rerun preparation. No partial final candidate is reusable.       |
| Candidate inspection   | Entire candidate                                     | Correct tracked source and prepare a new candidate. Do not edit candidate content.                                                       |
| Candidate installation | Candidate, destination, and diagnostic               | Resolve ownership or environment safely. If a receipt already exists, use a new candidate rather than reinstalling.                      |
| Human acceptance       | Candidate, installation receipt, and recorded result | Fix the underlying issue and prepare a new candidate. Do not overwrite the write-once result.                                            |
| Verification           | Candidate and readiness report                       | Diagnose the named inconsistency. Preserve irreversible invalidation and create a new candidate after fixing tracked source or workflow. |
| Uploader review        | Candidate and generated handoff documents            | Cancel without publishing, correct tracked source, and prepare a new candidate if any candidate input is wrong.                          |

For diagnostic IDs, exit codes, and evidence locations, continue to [Troubleshooting ONI Mod Pipeline](troubleshooting.md).
