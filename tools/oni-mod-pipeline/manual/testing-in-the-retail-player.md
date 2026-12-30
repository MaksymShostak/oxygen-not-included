# Test the mod in the retail player

The windowed smoke test loads a working copy of one named colony and observes two native simulation ticks.
It is suitable for a newly started disposable QA colony.
A midgame economy, a rocket and a prepared delivery errand are unnecessary for this check.
The separate Storage Bin scenario in the implementation plan needs a reachable Duplicant, a bin and two stacks of the same material at different temperatures.
A smoke result establishes loading and simulation progress only.
[Gameplay qualification plan](../../../docs/plans/2026-11-30-oni-retail-player-automation.md) · [Release acceptance procedure](preparing-releases.md#record-acceptance-exactly-once) · [Private Workshop captures](#capture-private-workshop-media)

## Check Moono pickup compatibility in a private Steam player

Use `test-in-game moono-pickups` for issue #18 development checks on Windows with Steam ONI `766861` and the official [Moono v2026.12.09.02 Windows archive](https://github.com/tigin-backwards/oni-moono/releases/tag/v2026.12.09.02).
This opt-in trial uses a [development build receipt](building-testing-and-installing-mods.md#create-an-isolated-development-build) and produces a separate compatibility report.
The seven retail release checks still use a prepared candidate.

1. Sign in to Steam with the game and the fixture's DLC available, and close ONI.
   Build the QA companion as described below.
   Set `$game` to the Steam game folder, `$archive` to the downloaded ZIP, `$receipt` to the exact `build-result.json`, and `$results` to a private directory outside the game, profile, build and source trees.
2. From the repository root run the following command using the companion bundle and its independently computed hash.

   ```powershell
   oni-mod-pipeline test-in-game moono-pickups --game-directory $game --moono-archive $archive --build-result $receipt --mod mods/delivery-temperature-limit-supercooled --companion-directory $bundle --companion-sha256 $qaDigest --fixture 'tests/fixtures/retail-player/Blueprints - DTL fixture.sav' --fixture-sha256 ea9ab313f735b85a0f48825a7385a5cbf84d673d7c998c068b958d52e60f0059 --results-directory $results
   ```

3. Keep the game window available.
   Review any installation or saved-mod notices before dismissing them.
   Leave the inactive-limits dialog to the runner so it can observe and dismiss the warning.
   The runner waits for the main menu to become responsive again.
4. Inspect `warning/warning-1800.png` and the three stage reports under the printed evidence directory.
   The same foreground dialog must remain visible across the capture frame.
   The runner uses Moono's `--run-home` to stage the two Local mods, toggle only `fetch-by-cell` and load private copies.
   It checks that the nearer hot ceramic still has unreserved mass at assignment and that both pickups have matching priorities and tag hashes.
   Supercooled must reject the hot pile by the time the Duplicant takes the errand.
   The runner matches that worker's actual route costs to the eligible deposit into the bin at cell `137495`.
   A fresh player loads the native checkpoint.
   The bin must already have the same limits of 250 K inclusive and 295 K exclusive before a second delivery.
   The runner removes its private home after the players exit and rechecks the original fixture digest.

Use `--stop-after warning` or `--stop-after delivery` for a partial observation.
Only a completed `reload` result and a readable warning capture qualify the pair.
An `inconclusive` result means the observations were insufficient, for example when the route costs tie or the worker never delivers.
Both `inconclusive` and `failed` block qualification and return a nonzero exit code.
An out-of-range delivery, changed saved bounds or incomplete cleanup fails the run.
This command runs the licensed player directly.
Keep the Supercooled regression suite and both managed compatibility probes on GitHub-hosted Windows under the [testing policy](../../../AGENTS.md).

## Select inputs and build the QA companion

Obtain the candidate directory and release-content digest from the release preparation you intend to test.
For the four public QA saves, select the file and expected SHA-256 from the [retail fixture manifest](../../../tests/fixtures/retail-player/manifest.json).
Pass the repository copy as `--fixture` and its recorded digest as `--fixture-sha256` so the runner can stage a fresh working copy.
The following read-only command checks both hashes and the complete candidate inventory, including its listing files.
It also verifies the build provenance bytes against the preparation evidence index.

```powershell
oni-mod-pipeline test-in-game inspect-inputs --candidate $candidate --candidate-digest $releaseDigest --fixture $qaSave --fixture-sha256 $saveDigest
```

From the repository root, set `$game` to the licensed Windows game directory and `$bundle` to a fresh external directory for this build.
Build the companion against the same installed assemblies as the candidate.
The bundle's three deployment files belong to the separate Local mod `MaksymShostak.OniPlayerTests`.

```powershell
$project = 'tools/oni-player-tests/OniPlayerTests.csproj'
$managed = Join-Path $game 'OxygenNotIncluded_Data/Managed'
dotnet restore $project --locked-mode
dotnet build $project --configuration Release --no-restore "-p:OniManagedAssemblyDirectory=$managed" --output $bundle
Copy-Item -LiteralPath 'tools/oni-player-tests/mod.yaml','tools/oni-player-tests/mod_info.yaml' -Destination $bundle
$qaDigest = (Get-FileHash -LiteralPath (Join-Path $bundle 'OniPlayerTests.dll') -Algorithm SHA256).Hash
```

Retain the digest from this trusted build when transporting the bundle.
Provision both product and companion as Local mods enabled for the fixture's active DLC.
The runner can stage missing mod directories in a disposable profile.
In a shared profile it verifies the existing managed product installation.
For first-time discovery, place the three companion files under a new `mods/Local/OniPlayerTests` directory, then enable the companion and exact Local product through ONI's Mods screen.
Disable any competing Delivery Temperature Limit implementation and leave Fast Track disabled for the standalone test.
Close ONI before arming the runner.
The runner checks ONI's preferences and game settings for automatic resume, scripted save loading and automatic world generation before launch.
Resolve a pending startup operation in ONI before retrying.
The QA companion stays idle when there is no local runner waiting at startup.
ONI may show **Mod Differences** when a fixture was saved before the QA companion was enabled.
During an authorized load the companion can acknowledge that notice when the single change is the newly enabled Local QA mod and the original one-button dialog still has no configured actions.
Other differences and dialogs require separate operator review.
Hidden screens can remain in ONI's screen stack after a load.
The smoke checks the same active-screen predicate used for keyboard input and leaves unrelated visible screens and pause owners under game control.

## Capture private Workshop media

Use `capture-workshop-media` for the [Supercooled production brief](../../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md).
The default editor set takes three launches.
Capture the film and matching stills together, then the rocket cabin and the construction picker separately.
Repeat just the affected take after recovery.
These rehearsals use the active Windows account and produce private evidence only.
They cannot satisfy retail acceptance or publish a Workshop update.

### Prepare the shared account

The Blueprints dry run checks the common setup and describes the extra changes for construction.
For 04, the profile's `mods/config/DeliveryTemperatureLimit` directory must already exist.
Its `config.json` can be absent or use schema 1 with Kelvin units.
The construction take temporarily sets `UnderConstructionLimit=true`.
It writes `MinConstructionTemperature=223` and `MaxConstructionTemperature=318` in Kelvin.
After verified exit, the runner restores the original options file or its absence.

**Check Unity's separate display settings before approving a take.**
Prefer a profile already running windowed at 1920 × 1080.
Record the previous settings before any owner-approved manual change in ONI's graphics menu.
Close ONI again after applying the change.
The runner backs up the values in effect after this preparation.

Unchanged dimensions need no restoration.
The runner can reverse only a width change from 3840 to 1920 or a height change from 2160 to 1080.
A change from 2560 × 1440 to 1920 × 1080 or a new window position can block recovery and prevent `result.json`.
`--confirm-1080p-session-changes` cannot override that restriction.

1. Get the account owner's agreement to the temporary changes below, including any construction settings above.
   Use an unlocked Windows x64 desktop, the registered Steam client and ONI build `766861`.
   Every take, including the Proto rocket, requires active `EXPANSION1_ID`, `DLC2_ID`, `DLC3_ID`, `DLC4_ID` and `DLC5_ID`.
   Only `COSMETIC1_ID` and `COSMETIC2_ID` may also be active.
   The examples use `--windowed-1080p`, which requires `ints.FullScreen` to be `0` in `kplayerprefs.yaml`.
   Both `ints.ResolutionWidth` and `ints.ResolutionHeight` must already be positive.
   Use English and Celsius, close ONI in every session and leave Steam and Cloud settings unchanged.
2. From the repository root, use the [pipeline from this checkout](setting-up-a-checkout.md#choose-an-invocation-form).
   Follow [the input and companion build steps](#select-inputs-and-build-the-qa-companion) through computing `$qaDigest`.
   Keep `$candidate`, `$releaseDigest`, `$game`, `$bundle` and `$qaDigest` for the selected build.
   Skip the smoke-specific provisioning and launch steps.
3. Identify the **existing** Local product and companion registered in ONI.
   Set `$priorCandidate` and `$priorDigest` from the original candidate with its verified Local installation receipt.
   Set `$priorBundle` and `$priorQaDigest` from an independent copy of the original companion bundle and its DLL digest.
   The installed folders cannot serve as their own evidence.
   Preserve an unknown installation and stop if its originals cannot be verified.
4. Set `$recorder` to the physical directory containing both `ffmpeg.exe` and `ffprobe.exe` from `9.1-full_build-www.gyan.dev`.
   Compare both SHA-256 values with the [recorder's pinned hashes](../src/OniModPipeline/RetailPlayer/WorkshopStillRecorder.cs).
   Even stills require the exact pair.
   For film, allow at least 11 GiB free before launch and after loading.
   The recorder reserves 8 GiB and limits the movie to at most 12 GiB.
5. Set `$mediaParent` to an existing private, unsynchronized directory.
   Keep it outside Git, the game, profile, candidates, recorder and input trees.
   Use absolute local Windows paths with backslashes.
   If the cloud save folder is a symbolic link, verify its physical target independently.
   Set `$cloudStore` to that directory for read-only save checks.
   Otherwise set `$cloudStore = $null`.

### Select and inspect one take

Run these blocks in the same PowerShell session.
Choose `film` for the complete delivery sequence, `haul` for the same proof without a movie or `cover` for just the cover and controls.
Choose `rocket` for 03 or `construction` for 04.
The [fixture manifest](../../../tests/fixtures/retail-player/manifest.json) must match the candidate.

```powershell
$take = 'film'
$scene = switch ($take) {
    'film'         { '--cold-room', '--haul', '--film' }
    'haul'         { '--cold-room', '--haul' }
    'cover'        { '--cold-room' }
    'rocket'       { '--rocket' }
    'construction' { '--construction' }
    default        { throw 'Select one named take.' }
}
$scene = @($scene)
$fixtureId = 'blueprints-delivery'
$inspect = @()
if ($take -eq 'rocket') {
    $fixtureId = 'proto-current'
    $inspect = @('--rocket')
}
$manifest = (Resolve-Path -LiteralPath 'tests/fixtures/retail-player/manifest.json').Path
$fixtures = (Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).fixtures
$fixture = $fixtures | Where-Object id -eq $fixtureId
$source = @(
    '--candidate', $candidate, '--candidate-digest', $releaseDigest,
    '--release-fixture-manifest', $manifest,
    '--fixture', (Join-Path (Split-Path $manifest) $fixture.file), '--fixture-sha256', $fixture.sha256,
    '--game-directory', $game, '--companion-directory', $bundle, '--companion-sha256', $qaDigest
)
oni-mod-pipeline capture-workshop-media inspect-inputs @source @inspect
if ($LASTEXITCODE -ne 0) { throw 'Check the candidate, game, fixture and companion.' }
```

Check the printed fixture ID and digests before continuing.
For Blueprints, `oni-mod-pipeline capture-workshop-media inspect-profile @source --shared-profile-workshop-media` gives a separate, private inventory against the selected build.
An older installed pair can differ from that build.
The rehearsal checks the installed files against the **prior** sources before proposing any replacements.

```powershell
$results = Join-Path $mediaParent ("$take-" + [guid]::NewGuid().ToString('N'))
$rehearsal = @(
    '--shared-profile-workshop-media',
    '--prior-candidate', $priorCandidate, '--prior-candidate-digest', $priorDigest,
    '--prior-companion-directory', $priorBundle, '--prior-companion-sha256', $priorQaDigest,
    '--recorder-directory', $recorder, '--results-directory', $results
)
if ($cloudStore) { $rehearsal += @('--cloud-save-store', $cloudStore) }
if ($take -ne 'rocket') {
    oni-mod-pipeline capture-workshop-media rehearse-blueprints @source @rehearsal
    if ($LASTEXITCODE -ne 0) { throw 'Resolve the preflight failure before capture.' }
}
```

The Blueprints preflight scans saves and history and reports proposed changes without staging, backing up or launching.
Allow several minutes and keep its output private.
For the rocket, use only the separate input check above.
Its full profile checks run inside the live command before staging.

### Start the selected capture

Review the proposed changes with the owner before running this block.
The runner backs up the affected files and temporarily updates the verified Local pair in place.
It enables only that pair for Spaced Out and points the active save preference at a private copy.
The command requests a windowed 1920 × 1080 session for every take.
Rocket and film require `--windowed-1080p`.
Film also requires an exact 1920 × 1080 client area.
For construction, the companion sets the picker to **At least −50 °C** and **Below 20 °C**.
Leave the new results directory absent for the runner to create.
Keep the console output available so you can record the printed attempt ID before ONI launches or after it exits.
For `haul` and `film`, keep ONI in the foreground with input focus throughout the take.
The hot pile's tooltip needs focus until **Clear**.
Do not switch to the console to copy the ID while ONI is running.

```powershell
oni-mod-pipeline capture-workshop-media rehearse-blueprints @source @rehearsal @scene --capture --proof-of-concept --windowed-1080p
if ($LASTEXITCODE -ne 0) { throw 'Keep the attempt ID and check the recovery message.' }
```

Keep the game visible and the desktop unlocked, and let the companion control the camera, edits, pauses and quit.
Stop for unexpected dialogs or profile changes.
The delivery take rebuilds the room in memory on a fresh Blueprints copy while paused.
There is no standalone pre-haul save to resume.
The rocket uses Proto and construction uses a separate Blueprints copy.

### Verify the take and select originals

Require a successful command and a fresh `result.json` in `$results`.
Match `result.attemptId`, the source digests and `kind` to this take.
Require `profileReconciled` to be true and inspect `result.colony.exitCode` and `shutdownFault`.
Retain any recognized Unity shutdown exception with the private proof.
Never infer success from a PNG or a partial movie alone.

| Take                | Files in the results directory | Names for copies in the editor folder                       |
| ------------------- | ------------------------------ | ----------------------------------------------------------- |
| Cover, haul or film | `scene.png`, `after.png`       | `cover-source.png`, `01-controls.png`                       |
| Haul or film        | `02-delivery.png`              | Keep this name and the matching 01 from this take.          |
| Film                | `delivery-uncut.mkv`           | Keep the original name and the three stills from this take. |
| Rocket              | `after.png`                    | `03-rocket.png`                                             |
| Construction        | `after.png`                    | `04-construction.png`                                       |

Use `result.colony.imageRoles` to distinguish the files.
`before.png` shows an intermediate edit.
For 03 and 04, `scene.png` provides context only.
Check the original pixels against the [shot requirements](../../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md#asset-briefs).
Compare each copy's size and SHA-256 with the corresponding `result.stills` entry's `size` and `stamp.sha256`.
For film, compare `result.colony.hauls` with the fully decoded recording.
Record [presentation times](../../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md#delivery-film) for the edits, pickups, deposits, hot tooltip and Clear, including visible gaps.
The internal rejection decision and the later visible tooltip are separate observations.

Prepare the editor folder separately with the selected originals, source identities, digests and event notes.
Keep private logs, receipts, backups, paths and saves out of it.
Retain the previous set until the replacement passes review and recovery.
For a retake, repeat selection and preflight with a fresh destination.

### Recover an interrupted Workshop attempt

The runner normally restores the account after ONI exits.
If it reports incomplete reconciliation, preserve backups, saves and both installations.
Wait for all ONI sessions to close normally, confirm Steam has no pending launch and confirm recording has ended.
Use the registered Steam client under the original account.
Set `$attemptId` to the exact printed 32-character lowercase ID.

```powershell
oni-mod-pipeline capture-workshop-media reconcile-blueprints --shared-profile-workshop-media --reconcile-attempt $attemptId --confirm-no-pending-steam-launch-and-recorder-finished
```

This command restores one registered attempt without launching ONI.
Use additional flags only for a verified condition identified during recovery.

- If the Windows logon changed, add `--confirm-prior-logon-ended` only after confirming the old session signed out.
  Disconnecting or locking it is insufficient.
- For deferred 1080p session changes, use `--confirm-1080p-session-changes` only after verifying ownership of every change being restored.
  Preserve unfamiliar edits and follow the reported recovery state.
- The owner may accept a changed `ints.NextUniqueID` as the only preference difference after a 1080p take.
  In that case, pass `--confirm-1080p-session-changes` and `--accept-current-next-unique-id` together.
  Supply the exact positive decimal counter value without leading zeros.
  This verifies the counter without rewriting the preferences.
- If Steam changed the mod list, preserve unrelated updates.
  An authorized manual merge must update `mods.json` in place, keeping the original file object.
  If the file was replaced or its identity is uncertain, stop and keep the backups.
  Restore the previous DLC choices for matching mods and leave new registrations disabled.
  Pass the verified SHA-256 of the merged file to `--restored-registry-sha256` only after confirming the choices match.
  A digest cannot recover the original file identity.

Confirm the matching reconciliation message.
Check the Local pair, activation choices, options, preferences, display, logs and protected saves before another take.
Recovery alone produces no capture receipt.

## Run the smoke

Supply the two independently recorded input digests, the QA build digest and an external directory for results.
Choose a wall-clock deadline appropriate to the host.
The example allows five minutes for startup, loading and shutdown.
By default the game assembly must match the candidate's build reference.
For a separate compatibility trial on another retail build, supply its independently identified `Assembly-CSharp.dll` digest with `--runtime-assembly-sha256`.
The result records both hashes and the changelist read from the running game.

```powershell
$smoke = @(
    'test-in-game', 'smoke',
    '--candidate', $candidate, '--candidate-digest', $releaseDigest,
    '--fixture', $qaSave, '--fixture-sha256', $saveDigest,
    '--game-directory', $game, '--companion-directory', $bundle,
    '--companion-sha256', $qaDigest, '--results-directory', $results,
    '--timeout-seconds', '300'
)
oni-mod-pipeline @smoke --isolated-profile $provisioningRecord
```

For an isolated attempt, the operator supplies a private UTF-8 JSON provisioning record for a licensed disposable Windows account or VM.
Set `schemaVersion` to `1`, `qaAccountSid` to the disposable account's SID, and `normalPlayerSid` to the ordinary player's distinct SID.
Set `userProfile` and `documents` to the absolute Windows known-folder paths for that QA account.
Set `steamCloudDisabledForOni` to `true` after disabling Steam Cloud for ONI in that environment.
The host checks the active identity and folders before launching.
The companion also reports the effective roots and Steam Cloud state before the host authorizes loading.
Startup requires a live authorization in the account's private QA directory and a matching local pipe peer.

The maintainer separately approved a shared-profile smoke for the current account.
This run can change ONI's normal preferences, mod status and player log.
It reads the managed Local product, loads a run-owned copy of the named QA save and records `shared-profile-smoke` in its result.
Every shared-profile trial requires a companion that protects ONI's retirement summary and timelapse outputs before loading the private colony.
The result verifies that protection through shutdown, including when ordinary autosaves are enabled.
Run it with explicit consent for the account being used.

```powershell
oni-mod-pipeline @smoke --shared-profile-smoke
```

If Steam needs a person to open the game, finish the first attempt and close the player before retrying.
For an unattended Steam installation the runner asks its registered Steam client to start ONI and authenticates the new game process using an attempt-specific log destination.
If the game reports fullscreen, open **Options → Graphics**, clear **Fullscreen**, select **Apply**, and quit before retrying.
Both launch modes require Steam's unique app registration and matching installation manifest before staging or launch.
Copied executables and other storefronts need separately qualified launch procedures.
Add `--launch-mode operator-started` to the applicable command and open the windowed retail player when the runner announces readiness.
Fixture selection and observation remain automatic.
The report records the launch mode separately from the profile used.

## Read the result

### Recreate the current-build ceramic fixture

1. On the disposable profile, start a sandbox colony on retail build 764961 with Spaced Out and the DLC2 through DLC5 content enabled.
   Choose the sandstone cluster `expansion1::clusters/VanillaSandstoneCluster`, seed `1462017780`, and three starting Duplicants.
2. In the starting world, make a reachable floor with room for a standard Storage Bin and an adjacent tile or blueprint.
   The supplied checkpoint uses cell 137495 for the bin and 137496 for the empty building cell.
   Use disabled temperature limits, leave the bin empty and keep unrelated storage outside the route.
3. In the sandbox place three separate 1,000 kg piles of Ceramic, roughly 253 K, 300 K and 337 K, with walkable access from the bin.
   The supplied cold, middle and hot cells are 137487, 137491 and 137489 respectively.
   Pause and write a new disposable save before a Duplicant removes any material.
4. Calculate the new save's SHA-256, keep that original outside the attempt tree and run the fixture inventory on a private copy.
   Take the target and pile IDs, actual temperatures, available mass and proposed placement cell from that inventory.
   Use the new digest and roles for the recreated colony.
   The published observations in the plan belong to the supplied checkpoint.

### Inspect a Storage Bin fixture

Use `test-in-game inspect-bin-fixture` with the same explicit candidate, save, game, companion and results arguments.
Select `--isolated-profile` or, with explicit Storage Bin authorization, `--shared-profile-storage-bin`.
The command records the active world, living Duplicants, bins with ceramic enabled and free capacity, and the masses, temperatures and identities of loose ceramic at the two temperature extremes.
It takes one inventory before releasing the QA load pause, then checks again after the native simulation advances.
The terminal inventory uses ONI's building definition and includes cross-world counts to distinguish a missing role from a different starting world.
If a prerequisite is missing, its result names it.
A successful inventory qualifies the fixture for a delivery trial.
Use `--scenario storage-bin-fixture` and the corresponding profile scope for inventory readback.

### Run the Storage Bin delivery trial

Use `test-in-game storage-bin` with the same identity and launch arguments.
Supply `--inventory-result`, `--bin-cell`, `--minimum-kelvin`, `--below-kelvin` and `--phase-seconds`.
Choose a range that admits the inventory's coolest loose ceramic and excludes its hottest.
The host fixes the source identities and thresholds before launching.
If Ceramic is excluded by the ordinary filter, `--enable-ceramic-in-copy` authorizes adding just that tag to the selected test bin.
The companion applies the range before enabling the tag and uses ordinary sweep designations on the two source stacks.
It observes ONI's natural fetch decisions, Duplicant assignments, stack splits and target storage changes.
After the bounded phase it clears the upper limit and watches for the previously excluded source reaching the same bin.
The host checks transfer temperature, worker, errand and measured mass increase.
The bounded hot control requires an actual native pickup evaluation that entered the product's postfix as eligible, left it ineligible and remained rejected.
The game must supply the exact item returned by the native delivery's pickup operation.
Phase evidence and final process, save, log and observer checks are recorded separately.
The simulation budget limits each observation phase; elapsed time alone cannot establish exclusion.
Observations after a phase's simulation deadline are kept as diagnostics outside its verdict.
Read back the result with `--scenario storage-bin-temperature-filter`.

For an authorized two-bin fixture, use `storage-bin-fallback` with the same inventory and limits and its separate `--shared-profile-storage-bin-fallback` opt-in or an isolated profile.
ONI places one new standard bin on a validated empty site and uses its normal Copy Settings action for both a bounded range and a cleared range.
Both native placement and build checks must accept the non-replacing site.
The runner records the ordinary material tags before and after each copy and refuses a prospective change beyond Ceramic.
The original bin changes range after each copy so the receiver's stored limits can be checked independently.
If ONI tries the new bin first and the fixture has a third ceramic pile, add `--sweep-intermediate-pile`.
Select an inventory that measured that pile between the copied upper bound and the hot control.
The new bin then rejects the intermediate pile, while the original bin admits it.
The cold and hot delivery controls still run at the new bin.
A fallback pass requires the same native sweep to reject the first destination, append a successful context for the second, and lead to that Duplicant's attributed deposit there.
The selected search generation, concrete pickup, worker and chore must agree with the stored item and its tracked splits.
The native selection must be unique in the candidate list, and the driver's preparation of the selected fetch must be observed.
Read back the result with `--scenario storage-bin-fallback-copy`.
Current fallback evidence records deposits at both the original and copied bin for either sweep orientation.
An explicit empty original-bin stream means the observer was active and saw no deposit.

### Test an ordinary Storage Tile

Use the same measured ceramic sources and simulation budget as the one-bin trial.
The fixture inventory lists existing tiles and their material state.
If the world has no tile it also reports a nearby cell accepted by both native placement checks.
Supply that exact cell and opt in to placement to create one tile in a new QA copy.

```powershell
oni-mod-pipeline test-in-game storage-tile --candidate $candidate --candidate-digest $releaseDigest --fixture $qaSave --fixture-sha256 $saveDigest --game-directory $game --companion-directory $bundle --companion-sha256 $qaDigest --results-directory $results --timeout-seconds 300 --shared-profile-storage-tile --inventory-result $inventoryResult --tile-cell $tileCell --minimum-kelvin 250 --below-kelvin 295 --phase-seconds 90 --enable-ceramic-in-copy --place-if-missing
```

For an existing tile, choose its measured cell and omit `--place-if-missing`.
When the cold pile would fill the tile, `--cold-control-kg 200` reduces that measured loose ceramic pile to 200 kg in the private working colony before ONI can assign the measured deliveries.
The runner records the original and prepared masses, source identity and available tile capacity.
Omit the option for a fixture that already has room for both controls.
The companion invokes the material selector used by ONI's tile side screen.
It waits for the ordinary filter to accept Ceramic and the pending switch to finish before measuring errands.
The same tile must receive the cold source, refuse the otherwise eligible hot source and then receive that hot source with the upper limit cleared.
The result records the tile's identity, cell, world and effective material in both phases.
Use `--scenario storage-tile-temperature-filter` and the trial's profile scope for readback.
For retail-backed release acceptance, the rocket check uses the post-reload filter trial in a verified capsule interior.

### Compare construction with the option on and off

Use an inventory with exactly three loose 1,000 kg ceramic sources and a measured empty one-cell site on a reachable floor.
Two sources must be in the default construction interval of 223 K inclusive and 318 K exclusive, and the third must be hotter.
Each arm prepares 100 kg from each in-range pile in its own working copy and places one 400 kg Ceramic Insulated Tile blueprint.
This leaves real demand for the hot control.
ONI chooses the errands.
The observer correlates the Duplicant, source stack or split, and store mass increase at that construction site.
ONI can merge carried ceramic from several piles.
The observer keeps the set of possible source piles when it sees the native pickup and merge operations and can reconcile their masses.
For example, a 200 kg hot delivery traced entirely to the middle and hot piles must contain some hot-source ceramic because the middle pile held only 100 kg.
Overlapping deposits, an unknown source or insufficient measured mass cannot establish that conclusion.

```powershell
$comparison = [Guid]::NewGuid().ToString('N')
$common = @('--candidate', $candidate, '--candidate-digest', $releaseDigest, '--fixture', $qaSave, '--fixture-sha256', $saveDigest,
    '--game-directory', $game, '--companion-directory', $bundle, '--companion-sha256', $qaDigest, '--results-directory', $results,
    '--inventory-result', $inventoryResult, '--site-cell', $siteCell, '--comparison-id', $comparison, '--phase-seconds', '45', '--timeout-seconds', '300')
oni-mod-pipeline test-in-game construction @common --isolated-profile $provisioningRecord --arm disabled
# With ONI closed, provision the enabled option in the QA profile before the second start.
oni-mod-pipeline test-in-game construction @common --isolated-profile $provisioningRecord --arm enabled
oni-mod-pipeline test-in-game compare-construction --enabled-result $enabledResult --disabled-result $disabledResult --candidate-digest $releaseDigest --fixture-sha256 $saveDigest --launch-mode unattended --profile-scope isolated
```

The runner reads the loaded startup snapshot and the saved settings and leaves option changes to the operator.
For explicitly authorized private copies on a shared account, use `--shared-profile-construction` and read back with `--profile-scope shared-profile-construction`.
Use the same runtime selection and bundle for both arms.
The comparison replays both external records, including process reconciliation, before checking their shared fixture and loadout.
Changes to result reporting can be checked against those records without starting another player.
The comparison output shows the original arm verdict and the current assessment for each process.
A physical deposit with unknown pile origin can count toward the native recipe mass, while a positive control requires a deposit from the designated source.

### Compare batch mode with the windowed player

Enable the candidate and QA companion as the only two mods for this standalone comparison.
On the disposable account, first obtain a passing windowed `smoke` or `storage-bin` result with a complete session log.
Repeat that command with the same candidate, game, companion, fixture and role selection, adding `--windowed-baseline <result.json>`.
The runner launches Steam with `-batchmode` and verifies the native batch flag, build, DLC and ordered loadout before it opens the private fixture.
Add `--no-graphics` for a separate experiment that also requires the null graphics device and its own complete process log.
Use the same windowed baseline and the expected `--player-mode batch` or `--player-mode batch-nographics` with `inspect-result` and `review-log`.
Each verdict applies to its named simulation and exact artifacts.
UI and keyboard coverage comes from the windowed runs.

### Run the combined side-screen checks

Run `test-in-game side-screen` with the smoke inputs, `--inventory-result`, the existing standard `--bin-cell`, and `--phase-seconds` for the post-clear delivery.
The bin must start with disabled limits.
On the authorized shared account choose `--shared-profile-ui`.
Use `--enable-ceramic-in-copy` when the selected bin needs Ceramic enabled for its ordinary delivery control.
The companion uses the real widget, TMP editing, the Clear button and matched Klei camera press/release events.
One player start produces separate editing, keyboard and delivery verdicts.
Use `inspect-result --scenario temperature-side-screen --profile-scope shared-profile-ui` with the exact result, hashes and launch mode to read the original record.
Add `--reassess` to apply current evaluator rules to that record without another game start.
Side-screen evaluation version 3 also checks the camera and edit sequence across the same timeline, including adjacent samples sharing a frame.

### Test the support-report dialog

Run `test-in-game support-report` with the smoke inputs and the approved profile scope.
Use `--isolated-profile` for a disposable account or `--shared-profile-support` for a separately authorized shared account.
The companion opens the real Options dialog and uses its report controls.
Standard creation, opt-in content, missing and shortened log streams, a capped issue summary and a failed write share one game start.
The capped case uses synthetic metadata and the verified local browser capture.
Each report and its private handoff receipt belongs to one case under the attempt's `support-qa` directory.
The host checks the report bytes, observed consent, redaction, visible status and the captured issue URL after the player exits.
The published result contains file digests and comparison facts.
If the final browser call cannot be captured, the companion exercises local creation and records the handoff as unavailable.
Use `inspect-result --scenario live-support-report` to read back local, extended, handoff and runtime-build evidence.
To reassess an earlier support result, add `--reassess`.
Add `--private-support-files` on the account that ran the test to check its retained JSON and summaries against the authenticated ONI build.
The command prints the assessment and keeps report contents private.

### Inspect a private save before a round trip

```powershell
oni-mod-pipeline test-in-game inspect-save-fixture --fixture $qaSave --fixture-sha256 $saveDigest
```

The read-only inspector supports native save formats 7.36, 7.38 and 7.39.
It checks the SHA-256, reads the producer's serialization schemas and reports stored bin and tile identities, positions and temperature bounds.
Two files with the same colony identity hash are checkpoints of the same colony.
Missing or indistinguishable bin and tile limits leave the persistence fixture unavailable.
An older save with known bin limits and a tile that predates tile-limit serialization can separately establish preservation of the bin and disabled initialization of the tile.
The live save/reload case must still establish the designated world, session change and subsequent deliveries.

Use `test-in-game save-reload` with the smoke inputs, `--fixture-kind legacy` or `current`, a producer-marked `--bin-id`, `--intervening-save`, `--intervening-sha256` and a post-reload `--phase-seconds` budget.
The intervening save must represent a different colony.
Allow enough wall-clock time for loading the source, visiting both main menus and loading two more scenes.
The native checkpoint is `checkpoint.sav` in the private attempt folder.
The runner independently reads its serialized bounds, then separately reports first load, round trip and actual deliveries.
For explicitly authorized shared use, select `--shared-profile-save-reload`.
The QA process protects retirement summaries and timelapses for owned worlds and leaves native save previews in the private output.
For a prepared post-reload delivery control, add `--prepare-rocket-supply --tile-id <saved-id>`.
Choose an existing grounded capsule and a tile with loose in-range material in its world.
After the actual reload, the companion assigns a single reachable Duplicant, requests ordinary boarding and enables an existing material on each target.
The result records the connected worlds, crew member, entry time and selected materials alongside the native delivery evidence.
ONI chooses the worker for each delivery.
Save evaluation version 3 requires the producer of a current-build input to match the actual player build.
It also reports which worker supplied the tile, preserving the worker-at-destination proof introduced in version 2.
Use `inspect-result --scenario save-load-temperature-limits --reassess` to reproduce the original verdict and apply this assessment to a retained result.
The optional `--acknowledge-saved-mod-notice` applies only to original non-actionable saved-mod differences captured from the verified private load.

### Recheck listing and log evidence offline

Use `test-in-game inspect-listing --candidate $candidate --candidate-digest $releaseDigest --exact-candidate-trx $trx --trx-sha256 $trxHash`.
This verifies the actual UTF-8/CRLF listing and BBCode, blank lines, preview and external passing `ExactReleaseCandidate` row against this run, commit and digest.
An earlier candidate that declares an authenticated Uploader paste-and-cancel check requires the account holder's observation.

Use `test-in-game review-log-set --candidate-digest $releaseDigest --result @resultFiles --log @logFiles` for the maintained multi-process review.
Supply the private logs in the same order as their result files.
Include the bin, tile, both construction starts, side screen and save/reload.
The schema 2 output identifies distinct processes and reports marker lines, digest, diagnostic count, missing roles and whether the log was captured at exit.
Each process includes up to 24 redacted line numbers and diagnostic categories.
A historical process without its terminal log evidence can still contribute its measured file facts.
The result describes each process independently.

Use `test-in-game review-log` with the exact `--result`, `--log`, `--scenario`, candidate/save hashes, profile scope and launch mode.
The result contains the input digest, line positions and bounded diagnostic categories.
A new fully marked process can qualify after its log matches the digest captured at exit.
Older records without a shutdown digest can still be inspected for diagnostic content.
They cannot establish a process-bound clean interval retrospectively.

### Inspect the smoke record

The runner prints the path to `<results>/<candidate-digest>/<attempt-id>/result.json`.
Check the source candidate, fixture and companion identities, the observed process and build, the launch and profile modes, both simulation times and the two log markers.
Use the expected fixture and scope to read back the recorded outcome on a machine without the game.

```powershell
oni-mod-pipeline test-in-game inspect-result --result $resultFile --candidate-digest $releaseDigest --fixture-sha256 $saveDigest --launch-mode unattended --profile-scope shared-profile-smoke
```

An invalid record produces an input error.
A valid nonpassing attempt prints its recorded status and returns exit code 4.
This check verifies the record's consistency and cannot attest observations on another person's behalf.
Each retry creates a fresh attempt and working copy.
An interrupted attempt can retain partial evidence.
A success requires the selected loader graph, increasing simulation time in the same world, normal player exit, a verified original save and a reconciled candidate.

The per-attempt save, private observations and any redirected Unity log are under `%LOCALAPPDATA%/MaksymShostak/OniPlayerTests/attempts/<attempt-id>`.
The operator owns those files and may remove the specific attempt after verification and diagnosis.
A failure before staging can return an input or environment error before an attempt result exists.
If the runner reports a surviving game process, end that QA session before retrying.
An unconfirmed Steam or operator launch retains its attempt ID in the private profile lease.
After verifying that ONI has finished across the account's Windows sessions, add `--reconcile-attempt <prior-attempt-id>` to the retry.
An interrupted mod copy remains outside the loader in `<Klei root>/OniPlayerTestStaging/<attempt-id>-<mod-directory>` for diagnosis.
Disconnects before the authenticated teardown of the exact fixture and world leave recovery to the operator.
An isolated player can be stopped automatically after that acknowledgement.
Shared-profile recovery leaves shutdown under the operator's control.
ONI keeps the QA working copy as the active save while its world can still save or autosave.
Use the Load menu to return to a regular colony after a shared smoke.
Review the external result before sharing it.
The release pipeline owns the candidate installation receipt and write-once acceptance result.
A plan that declares `retail-player` checks imports the verified external qualification bundle at recording time.

### Prove post-reload refusal and supply

Add `--verify-reloaded-filter` to `save-reload --prepare-rocket-supply --tile-id <id>`.
The private colony must offer each restored target an ordinary eligible source and an out-of-range source of the same selected material.
The host needs the actual native eligibility outcome before and after the product decision, and a real in-range deposit at each target.
If explicitly authorized, `--prepare-refusal-piles` can prepare a small excluded split in the private working colony and records its starting, remaining and final mass and temperature.
For the committed Proto saves, add `--stage-refusal-piles` to that command to place two 5 kg controls on different reachable floor cells near each restored target.
The companion waits for ONI to register both locations before offering the material.
This keeps a newly split pile from immediately merging back into its donor.
The release suite also supplies `--hold-refusal-temperature` to keep the excluded 5 kg parcel hot while it remains loose, guarded and unreserved on its verified floor cell.
The companion stops adjusting temperature when it observes a decision or loses custody.
Only the later native pickup refusal and physical in-range delivery earn credit.
When the delivered stack combines the included parcel with its in-range donor, the trace must account for the native splits, merge and final deposit.
Use both `proto-current` and `proto-legacy` with `blueprints-intervening` as the different colony.
Earlier positive-only save records remain readable under their original contract.

### Run the release qualification suite

Use the [Windows suite driver](../../../tools/oni-player-tests/Invoke-ReleaseQualification.ps1) with the signed candidate and verified companion.
Build the pipeline CLI from the same checkout as the driver so they use the same release save targets.
Supply the licensed game directory, game and companion hashes, a fresh external results directory, and the authorized profile.
The driver runs the two distinct save fixtures, inventories the Blueprints colony, exercises its normal bin and combined UI case, and compares construction across two separate process starts.
The enabled construction arm requires an explicit temporary options-file opt-in.

From the repository root, use the candidate digest from preparation, the verified runtime assembly hash and the separately built QA companion hash.
For an approved shared-profile run, set the paths and hashes for that candidate and invoke the driver once.

```powershell
$suite = @{
    PipelinePath = $pipelineExe
    Candidate = $candidate
    CandidateDigest = $digest
    GameDirectory = $gameDirectory
    RuntimeAssemblySha256 = $assemblyCSharpSha256
    CompanionDirectory = $companionDirectory
    CompanionSha256 = $companionSha256
    ResultsDirectory = $resultsDirectory
    PrivateOutput = $privateBundle
    SharedProfile = $true
    AllowTemporaryConstructionOptions = $true
}
& ./tools/oni-player-tests/Invoke-ReleaseQualification.ps1 @suite
```

If a player exits cleanly with an inconclusive observation, the driver continues independent cases and prints the paths of qualified results.
To retry, pass those paths in `-ResumeResults`, keyed by the role names printed by the driver.
Include the matching `inventory` whenever reusing a bin, side-screen or construction result.
The driver checks the candidate, companion, fixture, original process log and role controls again before reusing a result.
Uncertain player shutdown or profile state stops the run for recovery.

Use `-OnlyRoles 'construction-disabled','construction-enabled'` to investigate construction with one shared comparison ID.
The driver includes the inventory prerequisite and returns result and log paths.
Omit `-OnlyRoles` to build the complete release bundle.

The driver collects the contributing records and their own process logs into a private bundle.
Keep the bundle with the operator's release evidence.
For a new Delivery Temperature Limit candidate, pass the same bundle to `record-acceptance` and then `verify-release`.
The account holder reviews the Uploader at handoff.
[Release procedure](preparing-releases.md#record-acceptance-exactly-once)

### Supercooled 2026.12.12 shutdown exception

Only the [original hosted package](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48990572819) on Windows ONI `766861` qualifies.
Unity `6000.3.17f1` can crash while destroying its accessibility manager after the verified quit marker.
The same fault occurred with no mods or save loaded.
See [Unity's UUM-146676 fix](https://unity.com/releases/editor/whats-new/6000.3.21f1).
The original result remains `failed` with exit `0xC0000005` and ordinary inspection still returns 4.

The driver calls `review-log --for-release` on the original machine.
It checks the pinned candidate, game and companion, replays the observations, and requires verified cleanup and the original diagnostic-free log through quit.
Shared profiles and all save round trips require protected history through quit.
Reusing an inventory after this fault also requires the same preparation run, provenance and QA companion.
Windows must supply a single Application Error event 1000 for that process ID and exact creation time.
The executable and UnityPlayer build, exception and module offset `0xB1B0A1` must match the diagnosed fault within the run interval.
A missing event, another crash, a failed or inconclusive gameplay control, or a recovery request still blocks the role.
An observed inventory marked `unavailable` can only supply measurements for the existing fixture preparation step.

Keep the original results, logs and Windows events available through `record-acceptance`.
Qualification stores the Windows report digest in the private manifest.
Recording checks that digest against the local event and binds each exception to its process and result and log hashes.
Verification checks the recorded report against that same private digest.
Final verification replays the private bundle against that receipt even after Windows rotates its event log.
The release summary lists the affected roles and failed exits.
