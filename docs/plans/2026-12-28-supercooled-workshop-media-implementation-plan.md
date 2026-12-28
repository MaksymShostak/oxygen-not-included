# Supercooled Workshop screenshots and gameplay video

**HISEW implementation plan · 28 December 2026 · Round 1 decisions incorporated · Proposed R2**

A player should see **where to set a delivery limit, what it prevents, and what happens when they clear it**.
Show a Duplicant carrying cold Dirt into a Storage Bin while an accessible hot pile stays outside.
Then clear the limits on camera and follow the same hot pile into the same bin.
The last delivery explains the difference more convincingly than a warning icon.

**First delivery.**
Use the maintainer's normal Windows account and licensed Steam installation.
The retail companion stages the views and ONI performs the errands on fresh copies of the chosen saves.
Deliver five clean PNG masters, one uninterrupted silent recording and event times for the editor.
The five masters cover the square preview source and four gameplay images in the [agreed order](../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md#recommendation).
The settings image is an optional extra.
A take is complete only after [restoration of the shared profile](#dec-005--protect-and-restore-the-shared-profile) has been verified.

The editor can later make a square cover, four JPEGs and a roughly 15-second film.
The first version needs no automatic cropping, typography, captions, video cutting or Workshop export.

**Start with [SLICE-001](#slice-001--prove-one-real-frame).**
Prove that the selected ONI window can yield two different, correct full-interface frames on demand.
Use the existing Ceramic save for this experiment.
Verify the recovery path before the first profile change, then prove capture before composing the full set.
A PNG on disk proves very little if it shows the preceding frame.

This request covers planning and decision rounds.
It grants no authority to implement, provision accounts, change settings, run trials, install, commit, push or upload.
No runtime result in this plan claims that the proposed capture path has worked.

## Maintainer decisions

The maintainer answered all four questions on 28 December 2026.
These decisions replace the first-round recommendations wherever they differ.
The [delivery sequence](#delivery-sequence) applies them to the proposed work.

| ID  | Owner decision                                                                     | Consequence for the first delivery                                                                                                                           |
| --- | ---------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Q1  | Finished exports are unnecessary for the first delivery.                           | SLICE-006 and SLICE-007 end with verified original captures and timing notes. An editor can finish them without another game run.                            |
| Q2  | The composed saves may be public.                                                  | Prepare purpose-built checkpoints that can be shared after review. Keep working copies and personal data private. Distribution is optional and separate.     |
| Q3  | Use the maintainer's existing Windows account, as in previous trials.              | All shoots use the shared profile, checked working copies and verified restoration. No second account, disposable VM or separate Steam identity is required. |
| Q4  | Allow visible cuts through idle time in the approximately 15-second demonstration. | Preserve the complete performance and mark its events. A later edit may shorten waits while retaining each pickup, delivery and Clear at normal speed.       |

These answers settle scope and presentation.
Confirmation of the revised handoff remains separate from permission to execute it.
Neither capture nor publication has started.

### Engineering defaults and existing requirements

- Use the stock bin, Dirt, a real grounded rocket interior and the pre-placement Insulated Tile material panel.
  Keep Ceramic for early feasibility and existing qualification.
  Provide the optional settings view only on request, after the four gameplay images.
- Use English and Celsius for the reference shoot, as in the brief.
  Keep the raw frames free of added text.
  Use the actual labels, including **At least** and **Below**.
  The upper bound is exclusive.
- Use the current gameplay build and its own UI.
  Keep proofs of feasibility on older builds distinct from public candidates.
  Preserve the shipped mod, accepted release checks, their data and their performance when capture is off.
- Operate locally with explicit inputs.
  Produce no audio track, desktop capture, automatic posts or in-place replacement of live or tracked media.
  Treat release acceptance, selecting artwork and publishing it as separate decisions.

## Basis and scope

The starting checkout was `MaksymShostak/oxygen-not-included` on `main` at `b98902590eb7528ead5c7ea30a9272a10a585181` with a clean index and worktree.
The [production brief](../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md) supplies the composition and example temperatures.
The maintainer's request adds automated staging and the delivery film.
Where old copy or old qualification instructions differ, use the [current controls](#what-the-game-actually-means) and the [shot contract](#shot-contract).
Keep the historical observations intact.

This is a methodology-only handoff.
It uses the sibling [planning skill](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/skills/hadden-industries-plan-software-change/SKILL.md), [planning guidance](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/skills/hadden-industries-plan-software-change/references/implementation-plan-guidance.md), [engineering principles](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/engineering-principles.md) and [workflow progression](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/workflow-progression.md) at `ca26d2918b3c0f1fd949043f731da4206be160f0`.
The sibling's unrelated plan edit did not affect those files.
At implementation start compare the real base, diff, actual loaded builds and supplied saves with this record.
Reopen only a conclusion whose inputs, meaning or consumer changed.

### Purpose and evidence

The maintainer owns the desired outcome and acceptable exposure.
The implementer owns integration across the command, companion and media tools.
An independent reviewer checks the final bytes and adverse cases.
The prior trials support the Ceramic mechanics.
Dirt, visual quality, timing and repeatability still need direct evidence.

| Driver and outcome                                                                        | Baseline and hypothesis                                                                                                       | Measure at first review and next refresh                                                                                                                                                                   | Disconfirming evidence                                                                                                                     |
| ----------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| MOT-001 → OUT-001 · A prospective subscriber can recognize cause and effect.              | The manual brief describes a before and after pair. A loose pile alone could simply be waiting for a worker.                  | Review the clean pair and uncut take without narration. The reviewer can identify the controls, which pile moved and what changed after Clear. Assess thumbnail readability at the later editorial review. | The reviewer infers a full bin, access restriction or mere color difference. Revise composition or pacing even if the trial passed.        |
| MOT-002 → OUT-002 · The maintainer can refresh the listing without rebuilding the colony. | Today a person stages and times every capture. A checkpoint and game events should reduce repeat work.                        | Repeat from a fresh copy. Compare setup steps, manual corrections, failed takes and elapsed time with the manual recipe. Recheck after the next UI or game change.                                         | Different worker timing is fine. Rebuilding the room, guessing when to pause or repeatedly repairing the same framing defeats the benefit. |
| MOT-003 → OUT-003 · Players and maintainers retain trustworthy builds and private data.   | The test companion sees saves, preferences and game state. Showing or changing the wrong one would have lasting consequences. | Compare inputs, restored profile and original save inventory after every run, including cancellation. Check what the editor or a recipient of a public save would actually receive.                        | A personal identifier, extra mod, altered source, unexpected profile write or capture result accepted for release blocks that handoff.     |

Keeping the manual process costs no new tooling and remains a usable recovery route.
It leaves camera matching, timing and repeated staging to the maintainer.
If a repeat still requires the same manual work, keep the checkpoints and drop the unhelpful automation.
Do not infer subscriber growth from successful captures.

### Route and authority

The [risk route](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/risk-routes.md) is R2 for the planned implementation.
This crosses a licensed player, process authorization, persistent profile state and a separate recorder.
A private scene could inadvertently become public.
Capturing the wrong UI is easy to miss in a batch.
A private rejected take is replaceable.
Published personal material or an overwritten colony may be unrecoverable.
No safety-critical function or organizational separation mandate is in scope.

Before implementation record the exact approved plan and requirements with the actual decision reference.
Carry any changed acceptance decision forward explicitly.
Follow [repository guidance](../../CONTRIBUTING.md) for issue linkage before substantial work, using existing records where applicable.
No external message is implied.
Use focused checks during development and independent final verification on the same candidate.
Apply the [security and review rules](#verification-and-independent-review) to the changed boundaries.

The implementer can choose private helper names, layout details and equivalent native calls within these outcomes.
There is no approved compatibility shim, new production patch, machine-wide setup or change to a license.
Follow [AGENTS.md](../../AGENTS.md) for configuration changes.
Obtain explicit approval for the exact file and setting before changing it.
Explain the behavioral and pipeline impact and propose the smallest edit.
The same applies to game options and indirect writes by staging or setup.
Persistent User or Machine environment edits require separate exact approval.
Use child-process arguments for temporary settings.

## What the game actually means

The following observations come from the inspected source, local assembly metadata and recorded runs.
They establish where to intervene.
They leave visible rendering and the final look unverified.

- **Bounds.**
  The [current strings](../../mods/delivery-temperature-limit-supercooled/Source/DeliveryTemperatureLimitStrings.cs), [presenter](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitUserInterface/TemperatureLimitPresenter.cs) and [target](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/TemperatureLimit.cs) define a lower-inclusive, upper-exclusive interval after whole-Kelvin conversion.
  Expect `[223, 278) K` for inputs −50 and 5 °C and `[223, 293) K` for −50 and 20 °C.
  Check the committed bounds, the displayed numbers and the units independently.
  In particular, 278 K fails the first interval.
  A field with an uncommitted draft, validation message or blank upper bound does not establish that range.
  Clear removes both limits.
- **Options.**
  The [options dialog](../../mods/delivery-temperature-limit-supercooled/Source/Options/DeliveryTemperatureOptionsDialog.cs) uses **Limit construction material temperatures** and **Default range for new construction**.
  The second toggle reads **Warn when temperature limits block delivery**.
  The old option names in the brief are stale.
  The [options store](../../mods/delivery-temperature-limit-supercooled/Source/Options/DeliveryTemperatureOptionsStore.cs) uses the profile's PLib path.
  Options apply across colonies after restart.
  A copied save alone cannot isolate them.
  Compare the saved values and active startup snapshot, including any pending restart.
- **Delivery.**
  The [recorded one-bin trial](2026-11-30-oni-retail-player-automation.md#storage-bin-results-on-retail-build-764961) observed a 336.64 K refusal and 1,000 kg of cold Ceramic deposited.
  Clearing the limit allowed a 200 kg deposit from the same hot source.
  That was a different build and material.
  [StorageDeliveryTrial](../../tools/oni-player-tests/StorageDeliveryTrial.cs) observes native eligibility before and after the product decision, actual pickup, splits, worker, chore and storage.
  Its `CanReport` can also mean timeout, lost observation or forbidden delivery.
  Its `Relax` can disable the limit directly.
  Neither operation alone is a valid trigger for filming the UI action.
- **Warnings.** [Resource availability](../../mods/delivery-temperature-limit-supercooled/Source/WorldResourceTemperatureAmounts/TemperatureStatusAvailabilityDecision.cs) can preserve ordinary availability when the temperature inventory is incomplete.
  A warning is supporting context only.
  Missing or additional warnings cannot decide the delivery verdict.
- **Build and scenes.**
  The inspected Steam installation reported build ID `27244950` and `KleiVersion.ChangeList` 766861, also the [mod's minimum build](../../mods/delivery-temperature-limit-supercooled/mod_info.yaml) at inspection.
  The [fixture manifest](../../tests/fixtures/retail-player/manifest.json) names the 764961 Blueprints delivery save and the 766861 Proto-current persistence save.
  Actual game, DLC, candidate and visible UI must be rechecked for each campaign.
  A local DLL, a save's producer build and a minimum build number cannot identify the live Workshop payload.
- **Publication.**
  The [profile](../../mods/delivery-temperature-limit-supercooled/oni-mod-pipeline.toml) selects `Preview.png` for item `3759075866` and pins the retail fixture manifest.
  The four runtime package entries cover mod metadata, the product DLL and translations.
  Keep carousel images, film, capture logic and new saves out of the package and the seven acceptance checks.

## Shot contract

### Reusable scenes

**Cold room.**
Stage once on a disposable Spaced Out!
sandbox colony.
Use a compact, well-lit floor, a standard Storage Bin and a short visible Sleet Wheat growing area.
Keep farm errands, other Dirt sources, sweepers, other consumers and unrelated storage out of the measured path.
Check actual access and demand, including any farm use of Dirt.
Keep unrelated alerts, tutorials, sandbox tools, overlays, the Printing Pod and development controls out of frame.
Set the bin to priority 9 and capacity 1,000 kg.
Keep it empty with limits disabled and its filter closed to Dirt until setup.
Place two distinct reachable 200 kg Dirt piles initially at −20 °C and 95 °C.
Space them so the native hover card can identify one pile without obscuring the right-hand panel.
Prefer a shorter path to the hot pile if the scene permits.
Preserve the pause before anyone can haul either pile.

**Rocket cabin.**
Use a grounded Spacefarer Module with a stock Storage Tile and ordinary furnishings.
Leave room for the visible cabin boundary and controls.
A launch and a delivery inside the rocket add nothing to this still.
Inspect the Proto fixture as a possible rehearsal.
Use a clean independent cabin if a full colony exposes private names, alerts, awkward geometry or unrelated mod content.

**Checkpoints.**
Keep an unworked master and a ready-to-load pre-haul checkpoint.
Reuse the latter for construction if a valid Insulated Tile material is available.
Otherwise keep a separate pre-placement checkpoint.
The cabin can be another world in the same colony or a separate save.
For each source record the save digest, build, DLC set, world, intended objects, roles and positions.
Include the ordinary filters, starting masses and temperatures, plus the framing reference.
Use native save and load.
After reload verify the mapping against observed objects before changing anything.
Reject ambiguous, missing or already-reserved roles.
A recorded cell alone is insufficient.
Never overwrite a source during a take.

The [manual setup](../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md#fast-repeatable-game-setup) supplies the initial construction recipe.
Prefer one carefully composed checkpoint and repeatable resets to a colony generator.
On the first shoot the implementer prepares and validates the checkpoints and updates the recipe.
A future operator selects the same inputs once per batch.
A missing or incompatible save calls for a new copy built from that recipe, recorded under a new digest.
Keep the older source until its last dependent take is settled.
Never edit the four released QA inputs to make a photograph work.

**Sharing a checkpoint under Q2.**
Compose the public candidate from a purpose-built sandbox colony with neutral names and no personal history.
Keep private rehearsals and the original QA suite independent.
Do not promote a normal colony, a copy of the maintainer's save or an attempt directory by renaming it.
Prefer a new clean save to editing serialized bytes to remove personal data.
Before sharing, examine the saved metadata and the loaded colony for names, paths, identifiers and mod information.
Check third-party content and redistribution rights, reload a separate copy and confirm the scene roles.
If a relevant field cannot be assessed, keep that copy private while capture continues.
Record the origin, compatible build, DLC, digest and recreation steps for each approved save.

A repository location such as `tests/fixtures/workshop-media/` is a proposal for a separate, authorized addition.
Do not change the pinned retail manifest, add configuration or include a save in the mod package.
A public save carries no personal profile backup, log, receipt, recorder file or player-history directory.

### Views and required evidence

Use an actual 16:9 client area at 1920 × 1080 or higher with readable UI.
Start near the brief's 100–110% UI scale.
Treat the scale as a composition aid, with the final decoded pixels deciding legibility.
Use the normal game colors.
Keep Screenshot Mode off for UI views.
Read the pile temperature on the item itself, since the ambient overlay cannot establish it.

| Output in viewing order           | What to stage and wait for                                                                                                                                                                                                  | What disqualifies the frame                                                                                                            |
| --------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| Cover source                      | While both piles are present, hold a clean view of the bin between them. Preserve an unannotated full-size PNG with space for a square crop and a short title.                                                              | The bin or a pile falls outside the intended crop, a badge covers it or the two sources cannot be distinguished.                       |
| 01 · Set a safe range             | Pause, select the stock bin, enter the high value then the low value, commit and release focus. Enable Dirt only before resuming. Show the complete controls, both values and enough of the cold room to explain the use.   | The wrong target, a caret or validation overlay, a clipped bound, a Smart Storage Bin or a second enabled material.                    |
| 02 · Cold delivered, hot excluded | Keep the same view as 01. Show the bin holding the cold Dirt with spare capacity, both limits still applied and the remaining reachable hot pile identified by its own readable native hover card.                          | The pile was never considered, the bin is full, the cursor changes selection, the label describes a cell, or text covers the evidence. |
| 03 · Rocket Storage Tile          | Confirm the active interior belongs to the intended craft. Select the stock tile with a simple supported filter and a visible nonempty range. Include the cabin boundary, furnishings, actual tile and controls together.   | A colony tile, an exterior view, an in-progress world transition, masked tile or controls still bound to the bin.                      |
| 04 · Construction                 | After an enabled startup, open Build → Base → Insulated Tile. Show Igneous Rock if available, or another valid ordinary material. In the actual material selector display At least −50 °C and Below 20 °C before placement. | Existing site, material replacement screen, disabled option, wrong material, a normal side screen or an already placed blueprint.      |
| 05 · Settings, optional           | Open the running mod's real Options dialog with the construction section expanded and current labels readable. Close without saving.                                                                                        | Old labels, pending restart, a report page, a personal path or a settings change caused by capture.                                    |

For a pile that has drifted thermally, follow the value the game shows at the relevant event.
Use an exact number in a caption only if the corresponding frame and measurement support it.
Repeat the take or use a truthful qualitative caption if needed.
Never paint a value into a tooltip, adjust a live pile during the shot or artificially hold its temperature.
Color alone must never distinguish the two outcomes.

### Delivery film

The times below guide the later edit under Q4.
The first delivery preserves the whole take, including waits.
Use observed events to mark the recording.
The target edit length never sets a gameplay deadline.
Start recording before the first visible edit and keep one uncut source.
Record each milestone against the simulation and capture clocks.

| Approximate edit | What a viewer sees                                                            | What must have happened                                                                                                                                                         |
| ---------------- | ----------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 0–3 s            | One empty bin, cold and hot Dirt and their positions.                         | Both sources identified, unreserved and accessible. Preserve native temperature close-ups if both numbers cannot be read together.                                              |
| 3–6 s            | The player sets **Below 5 °C** and **At least −50 °C**.                       | The actual editor commits both fields. The bin admits Dirt only and the two piles are still outside. Take 01 here.                                                              |
| 6–10 s           | A Duplicant carries cold Dirt to the bin.                                     | Let ordinary errands run. Observe the source, worker, pickup and matching deposit. Observe rejection of the hot pile while the limit applies, in either event order.            |
| 10–12 s          | The hot pile remains despite free capacity.                                   | Pause only when both events are established. Hold the bin selection, hover the hot pile and take 02. Preserve this state before any clearing action.                            |
| 12–15 s          | The player presses **Clear** and the formerly rejected material is delivered. | Remove the hover, show the real button action and disabled state, then resume. Observe that same source reaching the same bin while still hot. Keep the final deposit readable. |

The editor may shorten idle spans using visible cuts.
Preserve continuous evidence across each pickup, transfer and button action.
Never combine takes into one claimed experiment, reverse events or accelerate the action to fit a time slot.
Keep the link between the button press and the final delivery visible.
If clarity requires longer, prefer a longer legible clip.
Retain the complete recording at its original speed even after a shorter edit is made.

## Software selection and technical decisions

This is new tooling.
The selection below follows [software selection](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/software-selection.md) and REU-01, VER-01, LIC-01, DRY-01, VAL-01 and NSH-01.
On 28 December 2026 the assessment covered the callers, installed assemblies and released Windows tools.
It compared window selection, GPU readback, export formats, license terms and Workshop consumers.
Refresh supplier identity and restrictions before adoption or a new campaign.
Local capabilities and documentation establish candidates for use.
They cannot establish pixel fidelity or performance on this player.

### DEC-001 · Let the companion stage the scene

Use the maintained [retail host](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/) and [companion](../../tools/oni-player-tests/) as the owners of the player session and game-thread interactions.
Keep their current runtime split.
The SDK selected by [global.json](../../global.json) builds the pipeline, and the companion targets `netstandard2.1` against ONI's own managed assemblies.
No new code belongs in `DeliveryTemperatureLimit.dll`.
The earlier [qualification plan](2026-11-30-oni-retail-player-automation.md) scoped screenshots out of qualification.
This proposal adds a sibling operation and leaves that boundary in force.

Today's tests pan the camera, exercise invalid values, clear limits directly or place a blueprint during setup.
Recording them unchanged would miss the intended moments.
The Moono warning runner photographs fixed frames in a different loadout at 1440 × 900.
Its private home also provisions mod settings.
Borrow the principle of recording a visible state.
Do not require Moono or import its configuration, camera assumptions or timed frame numbers.

### DEC-002 · Capture the authenticated game window from the host

**First choice to qualify.**
Use the installed Windows FFmpeg command-line tools as independent local processes.
[FFmpeg releases](https://ffmpeg.org/download.html) and the [Windows build publisher](https://www.gyan.dev/ffmpeg/builds/) listed stable 9.1 at inspection.
Local `ffmpeg` and `ffprobe` identified themselves as `9.1-full_build-www.gyan.dev`.
The package README identifies source `74e4393595`.
These SHA-256 values identify the inspected files.
Verify provenance separately.

| Tool          | Inspected SHA-256                                                  |
| ------------- | ------------------------------------------------------------------ |
| `ffmpeg.exe`  | `3ab4a9c404504ebff6662d6a48661db952f88ee7fb7d5949a711cad7a763b2cf` |
| `ffprobe.exe` | `ff181a5b52664aae7a9f673c3a718440706b33511e8a3e38064ff4f21f1a7bed` |

Resolve the installed launch links to the intended binaries before execution.
Check their identity against the trusted installation, record the pair used and freeze them for a take.
Use absolute executables, structured argument lists, controlled local input files, fixed filter choices and no shell.
Allow no network source, arbitrary graph, remote control endpoint or operator-supplied command string.
A tool, feature or identity mismatch stops only affected work.
Do not download, change PATH or silently substitute another build.

- Local help and the [gfxcapture contract](https://ffmpeg.org/ffmpeg-filters.html#gfxcapture) describe window selection by explicit `hwnd`.
  The filter also exposes cursor, border and frame-rate settings.
  Request only the authenticated game client, with cursor and window decorations excluded.
  Keep the OS capture indicator policy intact.
  Use native dimensions, exclude audio inputs and map only the selected video.
  Reject a zero handle or selection by title, regular expression, desktop or monitor.
- Match the active process, its start time, session, visible top-level window and client rectangle.
  Check before capture, during the hold and before accepting output.
  Use [GetWindowThreadProcessId](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getwindowthreadprocessid) and the verified peer identity.
  [Windows can reuse handles](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-iswindow).
  A repeated numeric value cannot guarantee continuity.
  Keep the shared desktop uncluttered.
  Invalidate the take on ambiguity or loss and withhold disputed bytes.
  Prove the actual selector behavior on closure and replacement before relying on it.
- The filter emits D3D11 frames.
  Prove the device, output format, `hwdownload` and software pixel format on this GPU with a full-size test.
  Use one lossless PNG per still.
  For motion first qualify a silent, uncut FFV1 recording in Matroska.
  The installed encoder inventory includes PNG and FFV1.
  Throughput and full decode on the actual player remain to be verified.
  The first delivery needs no second video encoding.
- Use [FFmpeg progress](https://ffmpeg.org/ffmpeg.html#Advanced-options) to detect encoder activity and settlement.
  Use [ffprobe](https://ffmpeg.org/ffprobe.html) to read streams, dimensions, timestamps and duration, plus a complete decode to expose truncation.
  Validate all streams before treating a file as silent.
  A selected-stream query alone would hide an extra audio stream.
  A successful encoder exit alone cannot demonstrate that the correct action is visible.

**Compared alternatives.**
The installed `UnityEngine.ScreenCaptureModule` contains `CaptureScreenshot` and `CaptureScreenshotAsTexture`.
Unity's [end-of-frame guidance](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/WaitForEndOfFrame.html) makes it a plausible still-image route.
The [companion project](../../tools/oni-player-tests/OniPlayerTests.csproj) has no direct ScreenCaptureModule or ImageConversionModule reference.
Prefer the common host recorder if it passes.
If only stills fail, check whether a direct module reference needs exact configuration approval.
After satisfying that prerequisite, try one native end-of-frame PNG.
Never add a reflection fallback to evade a missing reference.
A screenshot call must still produce a fully written file with the UI included.

[OBS Studio Window Capture](https://obsproject.com/kb/window-capture-sources) is a credible external recorder.
[Steam Game Recording](https://store.steampowered.com/gamerecording) offers a manual clip and MP4 export path.
They require a separately qualified recording setup or operator interaction and supply no ONI delivery trigger.
The existing F12 procedure remains useful for manual comparison.
Direct [Windows Graphics Capture](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createforwindow) would leave frame pooling, device loss, color conversion and encoding to the project.
Do not implement that stack while the packaged route suffices.
If window selection or throughput fails, preserve valid stills and revisit the affected recorder choice.
Do not quietly widen capture to the display.

### DEC-003 · Keep production and distribution separate

Only capture, validation and the editor's handoff belong to the first delivery.
The following choices apply to later finishing work.
The installed [FFmpeg filters](https://ffmpeg.org/ffmpeg-filters.html) support crop, scale, text, trims and concatenation.
MJPEG and libvpx-vp9 were present.
[YouTube lists WebM](https://support.google.com/youtube/troubleshooter/2888402?hl=en) as an accepted input.
Use a local font with raster-output rights if adding a title.
Check the installed Segoe UI Bold on the licensed Windows host against [Microsoft's font guidance](https://learn.microsoft.com/en-us/typography/fonts/font-faq).
Verify the actual glyphs for minus and degree, use text and shape as well as color, and embed no font file.
Reuse whichever clean view best explains the cover.
Reserve enough breathing room around the controls when positioning a caption.
Keep post-production off the game thread.

The repository is [MIT licensed](../../LICENSE).
The installed build's LICENSE, README and `-L` identify GPLv3 terms.
Section 2 permits running the unmodified program.
Use the separately installed tools locally.
No linking, copying their source, shipping executables, embedding fonts or distributing game assemblies is proposed.
Reassess the exact build, bundled components, codec terms and any new use before changing distribution.
[FFmpeg's licensing notes](https://ffmpeg.org/legal.html) explain why a build's optional components matter.
An unresolved right blocks that particular use.
No other recorder, package, account or service is adopted by this plan.

Use only own gameplay, own staging and authorized artwork.
Keep the work visibly identified as the maintainer's mod.
Check [Klei's player creation guidance](https://support.klei.com/hc/en-us/articles/360029880791-Player-Creation-Guidelines) and [mod and UGC guidance](https://support.klei.com/hc/en-us/articles/27787028069012-General-Mod-and-UGC-Guidelines) against the actual exports, including any required credit or permission link.
Keep soundtrack, notifications, third-party art and unrelated mods out.
Q2 permits sharing eligible saves.
Check rights on the exact candidate before any redistribution.
Third-party materials, new account access and uploads remain outside scope.

[Valve's preview file interface](https://partner.steamgames.com/doc/api/isteamugc#AddItemPreviewFile) documents additional images under 1 MB.
Apply the brief's conservative **less than 1,000,000 bytes** target to each image derivative, including the cover.
Keep lossless masters independent of this limit.
[Valve's video preview interface](https://partner.steamgames.com/doc/api/isteamugc#AddItemPreviewVideo) takes a YouTube video ID.
A local movie is an editorial deliverable.
It cannot serve as that ID or establish that a video is visible on the item.
No credentials, upload API or publication automation belong in this tool.

## Integration contract

### DEC-004 · One explicit capture operation

Proposed operator surface, subject to normal naming review, is `oni-mod-pipeline capture-workshop-media`.
It is a new top-level peer of `test-in-game`.
The operator selects the candidate, release-content digest, game, companion bundle and independent DLL digest.
Supply the scene saves and digests, explicit shared-profile selection, requested shots and a fresh private destination.
Default to the cover source, four gameplay masters and the uncut performance with event times.
Allow one scene to be repeated without rerunning unrelated ones.
Combine 01, 02 and the Clear control in one take for a proof request.
Permit a standalone 01 retake for layout work, labelled as such.
Do not mix that frame into an earlier matched pair without re-establishing the same inputs and framing.

**Choose sources → check and back up the profile → capture → restore and verify → inspect local masters.**
Derive repeated values from the verified inputs.
Avoid manual cell lookup, timed F12 presses, a new rules file or any editing of a qualification result.
Show phase, requested scene, concrete failure and safe next action.
No new repository configuration format is needed.
Resolve the canonical locations below against the actual base before editing.
They predict seams, leaving private decomposition open.

| Shared decision               | Current owner and consumers                                                                                                                                                                                                                                                                                                                                  | Proposed use and first distinguishing check                                                                                                                                                                                                                                                                                                                                                                                                                       |
| ----------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Command and identity          | [CliApplication](../../tools/oni-mod-pipeline/src/OniModPipeline/Cli/CliApplication.cs), [RetailPlayerCommand](../../tools/oni-mod-pipeline/src/OniModPipeline/Cli/RetailPlayerCommand.cs) and [RetailPlayerInputs](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailPlayerInputs.cs)                                                      | Reuse `ReadAsync` and the indexed-provenance candidate reader. Pass the original paths and SHA-256 expectations through. An empty or misnamed save, wrong digest or unindexed candidate fails before launch. The public qualification fixture manifest has no new role.                                                                                                                                                                                           |
| Runtime and authority         | [SmokeWorkspace](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SmokeWorkspace.cs), [RetailSmokeRunner](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailSmokeRunner.cs), [SmokeRuntimeIdentity](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SmokeRuntimeIdentity.cs)                                       | Reuse the attempt lease, Steam registration, pending-startup check, closed-player check, staged-copy verification, log binding, peer and module verification, and exit reconciliation. Keep stronger restrictions specific to capture. An unrelated enabled UI mod may pass general loadout checks. Capture must refuse it.                                                                                                                                       |
| Command authority in the game | [RunPermit](../../tools/oni-player-tests/RunPermit.cs), [PlayerTestMod](../../tools/oni-player-tests/PlayerTestMod.cs), [SmokePipe](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/SmokePipe.cs) and [SmokeConnection](../../tools/oni-player-tests/SmokeConnection.cs)                                                                        | Add an explicit media scenario on both ends with a matching mode, scope and finite set of actions. No default mapping to a bin permission. An ordinary launch stays inert. A capture permit cannot issue test, save, report, arbitrary path or settings commands.                                                                                                                                                                                                 |
| Native selection and input    | [SideScreenTrial](../../tools/oni-player-tests/SideScreenTrial.cs), [ConstructionFixture](../../tools/oni-player-tests/ConstructionFixture.cs), [RocketSupplyFixture](../../tools/oni-player-tests/RocketSupplyFixture.cs) and [SupportDialogTrial](../../tools/oni-player-tests/SupportDialogTrial.cs)                                                      | Reuse only common selection, binding, editing, world identity and dialog-opening operations. Keep invalid-edit, camera-pan, supply, placement and report actions owned by their original trials. Reject a matching widget still bound to the previous selection.                                                                                                                                                                                                  |
| Evidence of delivery          | [StorageBinFixture](../../tools/oni-player-tests/StorageBinFixture.cs), [FixtureCeramicPile](../../tools/oni-player-tests/FixtureCeramicPile.cs), [StorageDeliverySetup](../../tools/oni-player-tests/StorageDeliverySetup.cs), [StorageBinDelivery](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/StorageBinDelivery.cs) and the trial above | Share neutral observation and identity tracking where the contracts agree. Keep the existing Ceramic selection and verdicts strict. Supply Dirt through a typed media-specific selection. The same Dirt event must satisfy the film's proof and fail as Ceramic release evidence.                                                                                                                                                                                 |
| Recording and delivery        | [ExternalProcessRunner](../../tools/oni-mod-pipeline/src/OniModPipeline/Processes/ExternalProcessRunner.cs), [PreviewImageInspector](../../tools/oni-mod-pipeline/src/OniModPipeline/WorkshopListing/PreviewImageInspector.cs) and [RetailAcceptanceEvidence](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailAcceptanceEvidence.cs)      | Reuse finite process execution for stills and probes. A PNG signature check alone cannot verify a decoded master. Leave listing validation to the existing publication path. A live recorder needs observed start, progress and an orderly finish request during gameplay. Share process plumbing without turning cancellation into a successful stop. A correct signature on a truncated file and a renamed media result must each fail at their final consumer. |

Keep validation expectations independent from observations.
The product decides eligibility and the companion observes it.
The host assesses the sequence and the reviewer inspects the pixels.
Do not derive expected results from the candidate's output or patch the decision being demonstrated.
When a rule changes, update its owning operation and all active callers in the same slice.
Keep shared protocol examples as cross-runtime tests covering both valid and refused messages.
Avoid a second general-purpose test runner, schema parser, rules engine or production compatibility layer.

### DEC-005 · Protect and restore the shared profile

Use the existing Windows account, Steam session and windowed retail player.
Keep the [shared-profile smoke controls](2026-11-30-oni-retail-player-automation.md#shared-profile-smoke-amendment) and [retail launch and recovery procedures](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md).
A fresh save protects the source colony.
Restoring the account also requires a record of what existed before staging and what changed during the run.

**Basis in previous runs.**
The first [native save trial](2026-11-30-oni-retail-player-automation.md#slice-005-round-trip-saved-settings-and-reject-stale-colony-state) refreshed a real Proto retirement summary even though the trial used a copy.
The [remediation record](2026-12-01-retail-player-review-remediation.md#implementation-and-verification-record) documents the two protected history writers and live checks through quit.
It distinguishes compiled autosave-path checks from an observed periodic autosave.
The December 12 release trial used a temporary Local product and companion on this account.
Its private record confirms restoration of the mod registry, options, game and Unity preferences and both logs.
It also records the original save inventory and absence of the temporary Local mods.
The exact managed installation was parked for release.
That was an observed recovery procedure around the run.
The smoke runner alone does not provide complete account restoration.

**Planning observation on 28 December.**
The Local product and companion directories were absent.
Dev and Steam product directories existed, which does not establish which copy was enabled.
The shared options file existed with schema 1, Kelvin values 223 and 318 and `UnderConstructionLimit` false.
Reinspect at execution time.
Never rely on the previous backup, assume an empty account or move a parked release installation for a shoot.

#### Before changing anything

1. Use [RetailAttemptLease](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/RetailAttemptLease.cs) and [WindowsPlayerInventory](../../tools/oni-mod-pipeline/src/OniModPipeline/RetailPlayer/WindowsPlayerInventory.cs).
   Check for ONI across the account's Windows sessions and for a prior recovery record.
   Verify Steam registration, pending startup actions, active session and the exact game, candidate and companion.
   Record whether Steam was already running.
   Never take over an open game, auto-resume a personal save or close an unrelated process.
2. Present a single preflight inventory of the real paths, current state, proposed effects and reversal for this shoot.
   Reuse applicable exact approvals.
   An old test opt-in cannot enable capture.
   For each required configuration change follow [the existing approval rules](../../AGENTS.md).
   Include temporary files, changes made through the UI and restoration in the scope.
   A scope choice in this plan makes no change to the account.
3. Before any profile mutation, retain recoverable private copies of the affected files and preference values.
   Record presence or absence, paths, types, ownership and digests.
   Verify that the backups are readable and agree with the originals.
   Inventory the original saves and history.
   Recheck that the baseline has not changed before staging.
   No personal state enters a shareable checkpoint, media index or Git.
4. Keep exclusive ownership across preparation, verified player runs and restoration.
   Coordinate with the existing profile lock without acquiring it recursively.
   Tie the private pre-run inventory to the attempt before the first change.
   Keep the recovery obligation visible during any gap between launches and after a host restart.
   An interruption before the player starts can still leave a changed profile.

#### Allowed effects and restoration proof

| Surface                      | Normal setup and use                                                                                                                                                                                                                                                                                | Evidence after the last writer has exited                                                                                                                                                                                                                            |
| ---------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Mod registry and Local trees | Preserve `mods/mods.json`, active DLC selections and existing installations. Reuse an exact verified Local product and companion if present. Otherwise stage the approved temporary pair under their own Local identities. Keep competing copies inactive without editing their DLLs.               | Verify original registry bytes and activation choices. Preserve pre-existing trees. Remove only the two creations proven to belong to the run, or park an approved managed installation as its receipt requires. Check original absence or exact inventory for both. |
| Mod options                  | Resolve the PLib path, normally `mods/config/DeliveryTemperatureLimit/config.json` beneath the Klei root. Use the already active option when possible. If it is off, the smallest change for 04 is `UnderConstructionLimit` from false to true for one restart. Set the example range in the panel. | Verify the original bytes at the original path, or verified absence if initially absent. Compare unrelated settings as well. A changed or replaced file is a conflict.                                                                                               |
| Preferences and logs         | Protect `kplayerprefs.yaml`, relevant per-user Unity display preferences, `Player.log` and `Player-prev.log`, including missing values. Prefer windowed launch arguments and the attempt log. Account for log rotation and the active-save pointer.                                                 | Check file digests, preference value kinds and data, original absence and normal save selection. Keep the trial log separately. Neither automatic resume nor a stale pointer may select a deleted working copy.                                                      |
| Saves and history            | Use only the digest-verified attempt copy. Keep the active save there while the scene can still write. Prove the private destinations of autosaves, previews, summaries and timelapses.                                                                                                             | Rehash every source and compare the original save and history inventory, including additions, replacements and removals. Check that the ordinary colony's history was never used.                                                                                    |
| Steam, game and recorder     | Launch only after the loadout is verified. Record exact process and window identity, startup state and observed shutdown. Never change Steam Cloud policy automatically.                                                                                                                            | Confirm owned processes are finished, preserve a previously open Steam session and report unrelated Steam updates separately. Never undo someone else's update to make the comparison pass.                                                                          |

The [qualification driver](../../tools/oni-player-tests/Invoke-ReleaseQualification.ps1) guards temporary construction options when the file is **initially absent**.
It checks file identity, expected bytes, the absence of a player and ownership of an empty directory.
Do not invoke the suite for capture.
Do not apply its absent-file cleanup to the existing file.
Preserve the existing file's exact bytes and unrelated settings.
Restore it only if the expected temporary file still matches the approved change.
Do not reset defaults, delete a pre-existing options directory or silently merge a concurrent change.
If no temporary edit is authorized, leave 04 and any affected optional view pending and continue the other scenes.

#### Load, observe and close

- Add an explicit media scope such as `shared-profile-workshop-media` in the host, permit reader and companion.
  Reject a missing scope, a bin-test fallback, a stale attempt, an incompatible companion and an isolated-mode claim.
  Leave existing non-media scopes unchanged.
  The host must verify its Local product before shared-mode loading.
  `SmokeWorkspace.PrepareAsync` can stage a missing companion.
  Account for that effect before calling it, including its YAML and ownership.
  Reject pre-existing mismatches and verify exactly the selected product and companion are active.
- Install [PrivateSaveHistory](../../tools/oni-player-tests/PrivateSaveHistory.cs) before loading a scene.
  Verify both summary and timelapse protection through teardown, including a temporarily empty save name.
  Foreign scenes retain their own paths.
  Check autosave destinations and pruning separately from those two writers.
  Exercise the real compiled route and representative disposable controls without risking a personal colony.
  If ownership or destination cannot be established, stop before the affected load or write.
- Leave unexpected dialogs for the operator.
  Only use an existing verified acknowledgement for a matching non-actionable saved-mod notice.
  The earlier Remote Desktop session sometimes produced black frames and inaccessible pointer input.
  Verify actual frames in the intended visible session.
  A blank, locked or disconnected view invalidates the take.
  No desktop-wide input or screen capture fallback is permitted.
- Request normal authenticated quit for the owned scene.
  A timeout, pipe failure or lost acknowledgement cannot authorize killing a shared player.
  Preserve the recovery record, backups and temporary setup until all profile writers are known to have stopped.
  Check every session before reconciling the exact prior attempt ID.
  The historical Unity shutdown exception was specific to that release.
  It grants no media success.
- After actual exit, retain the take and its log, reverse approved changes and verify every row above.
  Compare current state with both the baseline and the expected run-owned after-state.
  Skip already restored items, restore attributable changes and preserve unfamiliar or changed items for review.
  Preserve unexpected persistent changes and ask before restoring them.
  A collision blocks only dependent recovery.
  Finish independent checks and report what remains.
  Clearing an old player lease does not count as profile recovery.
  Do not admit another shoot or mark the batch complete until restoration is verified.
  Retain private recovery evidence until then and let the operator return to normal play through **Load**.

Use private output outside the checkout, game, installation trees, source saves, candidate and release evidence.
Keep it outside personal save locations and synchronized folders.
Check canonical local paths and physical parents at selection and again before creation or finalization.
Reject redirected components, a hard-linked existing destination, overlaps in either direction and name collisions.
Use fresh attempt-owned directories, fixed output names and create-new semantics.
A file chosen as an input can never double as an output.
Preserve existing native refusals rather than normalizing an invalid path into an accepted one.

### DEC-006 · Order events around the rendered frame

Use small messages within the existing 64 KiB local pipe limit.
Exchange identifiers and observations only.
The recorder and all media bytes remain on the host.
Bind each exchange to the authorized peer, attempt, nonce, scenario, scene, live colony session and increasing step.
Put private tokens only on the authorized channel and in the existing protected permit mechanism.
Keep protocol vocabulary finite.
An unknown, stale, out-of-order or contradictory transition stops the attempt without advancing the simulation.
Both readers must reject an incompatible protocol before a load.
New and old clients must continue to agree on existing scenarios.

| Phase          | Companion on Unity's main thread                                                                                                                             | Host observation and next effect                                                                                                                                                                                                          |
| -------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Admit          | Stay inert without a live permit. Identify the loaded game, window mode, mods and DLC to the authenticated host.                                             | Reconcile the process, input bytes, profile, deadline and loadout. Permit only the private copy to load.                                                                                                                                  |
| Hold the scene | Verify the actual loaded colony, target roles, available sources and pause owner. Do not release someone else's pause.                                       | Evaluate the inventory before gameplay can consume a source. The smoke runner's normal advance by two ticks is inappropriate for this first view. If required for load, keep the target closed to Dirt and recheck all sources afterward. |
| Frame          | Resolve the intended active world, frame the target, select it, commit edits and let UI layout and camera motion settle.                                     | Require stable observations across a completed render, including target, bounds, client size, zoom, modal state and visible panel rectangle. Use a distinct shot identifier.                                                              |
| Record         | Hold the scene while rendering continues. Report the same relevant facts again after capture.                                                                | For a still, finish writing a fresh PNG during this hold. For a film, require actual first-frame progress before authorizing the action. Record clock samples and the event order.                                                        |
| Observe        | Resume only the owned pause. Let ONI assign chores. Stop for the proof, hover and hold. After acknowledgement, operate Clear and observe the final delivery. | Reject a stale acknowledgement. Do not allow Clear until 02 is preserved and its state agrees before and after. Keep the movie recording through the last visible deposit.                                                                |
| Settle         | Release hover, subscriptions, temporary observation hooks and owned pauses. Confirm detachment and request normal authenticated exit for this scene.         | Close the recorder, observe actual exit, decode and rehash. After the last take reconcile all shared-profile effects under DEC-005 before completing the batch.                                                                           |

Use [the existing pause ownership logic](../../tools/oni-player-tests/SmokeSamplingStart.cs).
Keep async I/O and waits off the Unity update thread.
A paused simulation must continue rendering.
Freeze the view by holding game state, never by blocking the frame loop.
Reacquire references after a world or session change.
Do not retain a stale widget, craft, worker or callback into the next take.

**Scene mechanics.**
Resolve the intended target with saved identity, prefab, world and position.
The installed metadata provides `GameUtil.FocusCameraOnWorld`, `CameraController.SetTargetPos` and `OrthographicSize`.
Check actual behavior during discovery.
After a select-induced camera movement, restore the requested framing through the native camera.
Use `SelectTool.Instance.Select` and `DetailsScreen.SelectSideScreenTab` where supported, then wait for the active widget bound to that target.
Use real TMP editing and end-of-frame focus release.
For the hot pile exercise native world hover, including the `SelectToolHoverTextCard` path.
A field's `ToolTip` and the temperature help popover are different UI.
If pointer placement cannot be automated through a supported in-game route, report the exact missing operation.
Use a supervised hover while paused for discovery only.
No desktop input injection or fabricated tooltip qualifies as unattended delivery.

For the cabin establish `CraftModuleInterface.GetInteriorWorld()`, the actual active world, interior ownership, completed transition and correct tile selection.
Avoid the boarding and staging side effects of the supply trial.
For construction reuse the normal plan screen operation `CopyBuildingOrder` for the Insulated Tile definition.
Wait for `ProductInfoScreen.materialSelectionPanel` and the product's [supported panel](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureLimitedDeliveryTargets/ConstructionMaterialTemperatureLimit.cs).
Read the selected material and committed widget after layout.
Stop before `TryPlace`.
The current construction test expects 223 and 318 K and places a 400 kg Ceramic blueprint.
Preserve those requirements in its own scope.

**Evidence of cause.**
Isolate ordinary Dirt hauling and prove the same bin has both access and demand.
Prefer ordinary filter-driven errands without sweep badges.
If observation requires a standard sweep designation, qualify the actual visible result and retain the selection method.
Track the original unreserved sources through decisions, splits, merges, assignments and pickups.
Match the resulting deposits to measured increases at the intended bin.
Demand a native eligible hot candidate that the mod changes to rejected and that stays rejected in the bounded phase.
Verify the range at decision and deposit, the accounted cold mass and absence of any hot contribution.
Check that the hot pile remains reachable and there is room for it.
Allow several trips and different workers.
When provenance is ambiguous, mark the take inconclusive.
A positive hot deposit while bounded is a failed demonstration and a gameplay finding.

After the hold, use the actual Clear control.
Verify the disabled stored state and the visual change.
Follow the previously rejected source or its proven split through deposit.
Keep access, material filters, priority and available workers unchanged.
It must still be outside the prior range.
If it cooled into range, merged indistinguishably or was replaced, discard the causal claim and restage.
Avoid importing the rocket trial's thermal hold, 5 kg parcels or forced worker movement.

### DEC-007 · Save reusable masters and recover interrupted attempts

Keep an attempt directory with original captures and a small versioned media record.
Give the editor a selection of verified masters and event times, separate from the private recovery evidence.
The record connects pixels to game states and shows whether a failed attempt is safe to repeat.
Keep one record per take.
Use the host's existing JSON facilities.
No database, game-save schema change, notification service or per-frame trace archive is necessary.

| Proposed record section | Producer and allowed contents                                                                                                                                                                               | Consumer and refusal                                                                                                                                                                |
| ----------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Identity                | Host records schema version, media purpose, attempt, input digests, game build, companion, recorder, profile mode, DLC, language, unit and client dimensions.                                               | Local review and handoff require the supported version and exact matching inputs. Reject a release record, unknown required semantics or conflicting fields.                        |
| Scene observations      | Companion supplies session, world, target, material, source lineage, limits, events, observed masses, temperatures, frame and simulation time. Host adds monotonic receipt times and recording time bounds. | Match the required sequence. Preserve uncertainty when frame timing cannot be correlated precisely. Never turn a missing transition into a default success.                         |
| Outputs                 | Host lists fixed relative names, roles, sizes, digests, decode results, observed event intervals and source linkage. Record actual failure, cancellation and settlement separately.                         | Reopen only named ordinary files inside this take. Refuse mismatched bytes, paths outside the take, duplicate roles, an unclosed recording or a partial group. Inspect real pixels. |
| Disposition             | Host distinguishes complete, incomplete, failed, cancelled and recovery needed. Track profile restoration independently from asset validity.                                                                | Only settled, verified groups are eligible for handoff. No status can mint a retail verdict, publish a file or attest to Steam acceptance.                                          |

Keep any evolving partial record private.
Close the streams and verify the files.
Write the completed inventory last, after profile verification, in a fresh name on the same volume.
The final inventory is the local completion boundary.
Readers ignore partial work and verify the referenced bytes.
A lost reply after completion means inspect that same inventory before any retry.
Preserve existing successes and use a different attempt for a new shoot.
Do not resume mid-errand.
An editor can work from an intact verified master without launching ONI.
No migration or backfill is required.
Older results remain historical, and unsupported records cannot be promoted by renaming.

**Recovery cases**

| Failure                                                                                            | Containment and observation                                                                                                                                          | Recovery and affected scope                                                                                                                                                             |
| -------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Wrong candidate, unauthorized profile, auto-resume, stale lease or occupied result name            | Refuse before the corresponding write, load or recorder start. Name the offending prerequisite.                                                                      | Correct the input or reconcile the original lease. Leave existing files and players alone.                                                                                              |
| Pause ownership is unclear, window changes, Steam overlay appears or unrelated UI covers a subject | Stop advancing, invalidate the affected take and keep suspect material private.                                                                                      | Resolve the display or session condition. Repeat the affected scene from its clean source. Never widen to monitor capture.                                                              |
| No matching refusal, missing tooltip, worker timeout or thermal drift                              | Record which evidence is absent. A timeout is inconclusive. An actual forbidden transfer fails the scenario.                                                         | Diagnose pathing, stock, other errands or a product defect separately. Retry only after resolving the cause. Preserve valid independent images.                                         |
| Recorder fails, disk fills, cancellation arrives or the pipe closes                                | Stop new actions. Stop the owned recorder, await drain and exit, verify detachment and request normal player exit where authorized. Never accept a truncated stream. | Preserve attributable logs and salvageable masters privately. Recover verified masters without replaying the game when the source is complete.                                          |
| Player or encoder liveness is unknown, or cleanup fails after a good frame                         | Retain recovery state, residual paths, backups and process identities. A stop request cannot establish exit.                                                         | Verify actual exit across sessions before restoring. Reconcile the exact attempt and outstanding effects before retry. Never force-quit the shared game, Steam or an unrelated encoder. |
| Unexpected profile drift, accidental disclosure or incorrect listing copy                          | Withhold affected media and preserve conflicting files. Record the change without copying personal data to the repository.                                           | Reverse previously authorized changes only on a verified match. Report unexpected changes and obtain approval for any new restoration. Public correction cannot recall cached copies.   |

Use the [resource governance rules](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/resource-governance.md).
One interactive player owns the scene.
Use at most one sustained recorder for that window.
When a still coincides with the film, prefer extracting a verified lossless frame during its stable hold.
If the interval cannot be identified, preserve the uncut recording and withhold that still until it can be verified.
No full-resolution frame arrays travel over the control pipe.

At 1920 × 1080 a four-byte surface occupies 8,294,400 bytes.
At an illustrative 30 frames per second, 15 seconds of uncompressed surfaces total about 3.73 GB.
The real take may be much longer.
This is a work estimate, not the measured file size or a memory allowance.
Stream to disk and size the frame buffers for the measured in-flight needs of the recorder.
Keep detailed events only for the selected objects.
Inventory the world once per load and rebind on a real scene change.
Avoid per-frame map walks, whole-log rereads, full-resolution queues and retention of every packet.
Drain process output while recording and bound diagnostics separately from the required proof.

Measure startup, time to first frame, actual frame intervals, visible hitches and dropped events.
Record peak memory, disk rate and remaining free space on the intended account and GPU.
Use the measured worst relevant case and the requested take budget to preflight storage and preserve host headroom.
Honor the attempt's existing wall-clock deadline, including paused waits, independently of simulation progress.
Reserve time to close and verify the output.
Cancel on deadline, resource pressure or owner request, then observe settlement.
Never truncate the delivery or conceal dropped motion to make a budget.
If recording disturbs the demonstration, compare an otherwise identical run without recording.
Reduce unnecessary processing and qualify any replacement encoding separately.

## Acceptance and quality

All requirements are proposed for this change.
The owner accepts the visible result and exposure.
The implementer captures the observations and the independent reviewer challenges the interpretation.
The references in the last column make the acceptance criteria usable as focused check IDs.

| Requirement                                  | Acceptance criterion at the consumer                                                                                                                                                                                          | Outcome and decision                  | Checks                                            |
| -------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------- | ------------------------------------------------- |
| REQ-001 · Controlled session                 | AC-001 · Only an authorized matching process can load a working copy and capture the window. An ordinary game start has zero capture activity. The shared account matches the verified baseline after cleanup.                | OUT-003 · DEC-001, 002, 004, 005, 007 | QA-001, QA-006, QA-008 · CHECK-01                 |
| REQ-002 · Cover and controls                 | AC-002 · A second run reproduces the composed bin, reachable sources, exact Dirt filter, spacing, values and full controls. The separate cover master contains a readable square crop area.                                   | OUT-001, 002 · DEC-003, 006           | QA-002 · CHECK-02                                 |
| REQ-003 · Demonstrable filtering             | AC-003 · The linked 01 and 02 views and the independent event evidence prove cold delivery, hot refusal with capacity and delivery after visible Clear.                                                                       | OUT-001 · DEC-004, 006                | QA-003 · CHECK-03                                 |
| REQ-004 · Rocket                             | AC-004 · A viewer recognizes the cabin and selected tile. The observed world, craft and widget binding agree.                                                                                                                 | OUT-001 · DEC-001, 006                | QA-002, QA-004 · CHECK-04                         |
| REQ-005 · Construction and optional settings | AC-005 · New construction displays the required bounds in the active pre-placement panel with valid material and zero created sites. Optional settings reflect the actual session without writing.                            | OUT-001, 003 · DEC-005, 006           | QA-004 · CHECK-05                                 |
| REQ-006 · Film                               | AC-006 · An uncut silent master decodes fully. The editor can locate the UI changes, both deliveries, the hot pile and Clear from the event times and choose idle spans to trim. No finished edit is required.                | OUT-001, 002 · DEC-002, 003, 007      | QA-003, QA-005 · CHECK-06                         |
| REQ-007 · Repeatable handoff                 | AC-007 · An editor can verify the five original PNGs, uncut footage and event times without the profile backup. A failed scene can be repeated after recovery. No media result enters gameplay acceptance or release content. | OUT-002, 003 · DEC-003, 004, 005, 007 | QA-001, QA-005, QA-006, QA-007, QA-008 · CHECK-07 |

### Quality scenarios

Each row names the observation to retain in the private run or review.
P0 protects truth, ownership or already accepted behavior.
P1 is required for the corresponding media deliverable.
The optimization in QA-005 is a design target.
It creates no unsupported runtime guarantee.

| ID and priority | Source, stimulus and affected system                                                                                                                                       | Required response and measure                                                                                                                                        | Verification, field signal and reason                                                                                                                                                                                              |
| --------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| QA-001 · P0     | A stale process, changed digest, wrong profile or conflicting run approaches the host or companion during startup.                                                         | Zero unauthorized loads, captures or replacements. Close or preserve only owned resources.                                                                           | Challenge both ends with a stale request and a valid neighbor. Inspect effects and refusal phase. A wrong window can expose other applications.                                                                                    |
| QA-002 · P1     | The UI lays out slowly or the camera recenters after selection on a repeated windowed run.                                                                                 | Capture the correct visible target and all required controls, with no clipping or change in framing between 01 and 02.                                               | Compare actual decoded frames, stationary landmarks and widget observations at full and reduced size. A hidden panel defeats the tutorial.                                                                                         |
| QA-003 · P0     | A Duplicant splits the pile, another worker takes over or the hot source becomes unreachable or cools.                                                                     | Allow verified splits and worker changes. Reject an unproven cause, an out-of-range bounded deposit or a misleading edit.                                            | Compare source lineage and measured deposits with the uncut take. Record the missing or violated predicate. An idle pile alone is ambiguous.                                                                                       |
| QA-004 · P1     | A scene transition leaves another tile selected or saved options differ from startup.                                                                                      | Zero credit for a stale target, wrong material panel or inactive feature. Preserve valid independent scenes.                                                         | Observe world, target, active option and rendered panel against the requested shot. Scene-specific failures should be diagnosable without another full shoot.                                                                      |
| QA-005 · P1     | The recorder competes with the running game or stalls during an actual transfer.                                                                                           | Keep every defining event visible in order and the full recording decodable. Aim for smooth 1080p motion at 30 fps.                                                  | Compare timestamps, resource samples, visual playback and an unrecorded control. Reject missed actions even at a good average rate.                                                                                                |
| QA-006 · P0     | The operator cancels during loading, a hold, recording, finalization or cleanup.                                                                                           | No partial set reported complete, no orphan activity treated as settled and no overwrite on retry.                                                                   | Inject each interruption and lost completion reply. Inspect file inventory, process exit, lease, originals and next-start behavior.                                                                                                |
| QA-007 · P0     | An editor substitutes a renamed take, a damaged capture or an authentic capture record for retail evidence.                                                                | Zero acceptance of changed bytes or media evidence as release proof. A valid existing qualification must still work.                                                 | Replay through the real review and qualification readers. Compare release content and destination selection before and after the operation.                                                                                        |
| QA-008 · P0     | A shared-account run encounters an existing options file, an already populated Local folder, a write to colony history, a concurrent change or a crash before restoration. | Preserve all originals. Verify the complete recovery inventory, including prior absence. Never restore over a foreign change or report an unresolved batch complete. | Test absent, matching and mismatched starting states in disposable controls. Interrupt after staging and during restoration. Compare the actual live run with its own baseline. Retain the distinct media and restoration results. |

## Delivery sequence

Each slice ends in an observable use of the tool.
The maintainer is the integration owner.
Check the trace below against the actual edited seams.
The IDs are local to this document.
CHECK-01 through CHECK-07 name proposed evidence groups, not existing command-line switches.

| Slice     | Requirements and criteria | Decisions and quality                                    | Prerequisite and result                                                                                                |
| --------- | ------------------------- | -------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| SLICE-001 | REQ-001 · AC-001          | DEC-001, 002, 004, 005, 006, 007 · QA-001, 002, 006, 008 | After authorization and recovery preflight, prove two real PNGs and verified shared-profile restoration.               |
| SLICE-002 | REQ-002 · AC-002          | DEC-001, 005, 006, 007 · QA-001, 002                     | After 001, produce a repeatable cover source and still 01. Assess the purpose-built checkpoint separately for sharing. |
| SLICE-003 | REQ-003 · AC-003          | DEC-004, 006, 007 · QA-002, 003, 006                     | After 002, preserve the matched pair, the post-Clear control and event times.                                          |
| SLICE-004 | REQ-004 · AC-004          | DEC-001, 005, 006 · QA-002, 004                          | After 001, independently produce 03. Apply the same sharing review to the cabin.                                       |
| SLICE-005 | REQ-005 · AC-005          | DEC-001, 005, 006 · QA-002, 004, 008                     | After 001 with the enabled option active, produce 04 and optional 05. Verify the original configuration afterward.     |
| SLICE-006 | REQ-006 · AC-006          | DEC-002, 003, 006, 007 · QA-001, 003, 005, 006           | Probe motion after 001. Finish after 003 with the uncut performance and verified event times.                          |
| SLICE-007 | REQ-007 · AC-007          | DEC-003, 004, 005, 007 · QA-001, 002, 005, 006, 007, 008 | After the required source scenes, demonstrate local handoff, selective recapture and restored account state.           |

Independent scene preparation and rights checks can overlap.
Settle the shared permit, recording and pause behavior first.
The cabin and construction work can then proceed independently of the delivery proof.
Serialize changes to shared contracts and all use of one interactive player.
A failed motion experiment must leave still processing available.

### SLICE-001 · Prove one real frame

**CHECK-01.**
Begin with the owner's Windows account, the exact candidate and the verified Blueprints working copy.
Check the DEC-005 recovery procedure against disposable test data first.
Include the present-file case, initial absence, a changed existing tree and restart after interrupted staging.
Verify the private backup and effects inventory before the first authorized change on the real profile.
Locate the stock bin at the expected cell 137495 and verify its identity.
Capture a windowed frame with controls open.
Commit a distinct valid range through the same live controls, wait for layout and capture again.
Read back both files from the actual output location.
A reviewer must see the intended scene and different values with full UI, correct proportions and ordinary color.
Reject frames with a visible desktop or window border.
Observe normal exit, compare protected saves and verify every restoration row in DEC-005.
Test the failure path with the player still running.
No restoration may start while it can write.
On recovery require the exact attempt ID, actual exit and confirmed restoration before another shoot.

The shallow success is two files with good headers that show the same old frame.
The independent check compares pixels at the edited fields, observed values and the requested transition.
A different valid camera position is acceptable if the subject and whole panel are readable.
Challenge a benign unrelated window with a similar title, a closed window and an intervening modal.
Also try cancellation during a hold, an invalid save and an unrelated enabled mod.
Do not start a recorder on the wrong window even for a test.
Use a harmless isolated test window for handle lifetime exercises.

**Branch.**
A good frame and clean shutdown unlock the scene work.
An otherwise correct frame with poor composition calls for reframing.
Black output, incorrect UI inclusion or stale pixels call for the native still experiment under DEC-002.
Loss of window identity or inability to protect the profile blocks live use of that route.
If both pixel paths fail, retain the scene-hold findings and revisit capture before delivery.
Do not build the remaining film path on inferred success.

### SLICE-002 · Repeat the cover and control view

**CHECK-02.**
Stage the cold room, verify the roles on reload and reproduce the first still twice from independent copies.
Use the normal visual filter and widget state.
Capture the cover source before the haul, restore the reference pose and take 01.
Compare actual target, camera, filter, values and full panels between runs.
Vary the starting camera and selection to catch assumptions about the loaded save.
A previous take's image, an extra filter, a hidden field or another bin fails.
Worker appearance and harmless animation variation may differ.

Verify restoration from the retained master using only the recipe and selected identities.
For a public candidate, independently load a sanitized copy and establish redistribution rights.
Keep it outside the qualification manifest and package.
If clearance is incomplete, retain a private master and record that sharing remains pending.
The first capture can still pass.
Rollback means discarding only verified working copies and selecting an earlier compatible checkpoint.

### SLICE-003 · Demonstrate rejection and reversal

**CHECK-03.**
Run the same-bin sequence through the real host, observing before and after the product decision.
Challenge a full destination, an inaccessible hot pile, a second Dirt consumer, an ambiguous merge and a timeout.
Also demonstrate an accepted split and a harmless change of worker.
The adverse cases must never yield a successful matched pair by elapsed time alone.
Use a deliberately mislabeled Ceramic observation to guard both directions of the material contract.

Compare the hot-pile hover text with the source at capture.
Preserve 02 before Clear, then prove the ordinary post-Clear delivery.
Keep enough native evidence for an independent reviewer to reconstruct the causal order.
If automation cannot hold the native hover while keeping selection, deliver the verified control view independently.
Do not call shot 02 complete.
Return to the pre-haul checkpoint for a retry.

### SLICE-004 · Show the rocket interior

**CHECK-04.**
Start outside the craft and reach the verified interior by the supported game path.
Wait for the camera and correct world before selecting the tile.
Repeat with a misleading ordinary tile at a similar location and a deliberately stale selection.
The wrong world or widget fails even if the labels match.
Inspect the clean master without a caption.
A reviewer must identify both the cabin and tile.
Reframe or recompose a copy if the cabin is unrecognizable.
Exit without boarding a Duplicant, requesting launch or saving over the source.

### SLICE-005 · Stop before placing the blueprint

**CHECK-05.**
Use a cold-room checkpoint with the option active after restart.
Compare the displayed selectors and lower and upper values with the actual pre-placement panel.
Record the site inventory before and after and show that no construction site was added.
Exercise an inactive-startup or pending-restart case, the wrong material selector and a previous panel selection.
Refuse the misleading image and name the missing condition.
Exercise adverse setup and restoration with controlled records or disposable files.
Use the actual shared account only for the authorized live path.
Verify the previously present options file byte for byte, including the original disabled value when applicable.

If requested, photograph only the Options view on an appropriate menu.
Close without saving and verify the options bytes are unchanged.
Avoid the support trial's report generation, browser callbacks and simulated failures.
If this optional view fails, retain the cover source, four gameplay images and uncut recording.

### SLICE-006 · Record the complete demonstration

**CHECK-06.**
First qualify a short motion interval with a visible field change and motion in the world.
Verify unique frames, colors, timing and correct shutdown after a real stop request.
Use the first and last visible changes to align event times and recorded timestamps.
Encoder progress can lag the scene.
Verify the observed event times against the decoded footage, including the start and end of both deliveries.
An early start or extra tail is valid.
Omitting the beginning, actual Clear or last deposit is a failed recording.

Film SLICE-003 from a new copy.
Compare simultaneous captures with the observed game states.
Exercise window minimization, a stalled encoder, interruption at the proof hold and a valid recording with slow hauling.
Where timing is uncertain, preserve the source and verify the markers against actual frames.
Give the editor elapsed media times for setup, cold pickup, deposit, proof hold, Clear, hot pickup and final delivery.
Distinguish a refusal observed in the game from the later frame where its effect becomes clear.
Do not require a calculated cut list, a fixed source duration or a shortened movie for acceptance.

### SLICE-007 · Hand off the masters and repeat one scene

**CHECK-07.**
The default first delivery consists of the following files or equivalent explicitly identified roles.
The names illustrate an editor's local folder, independent of the production release layout.

| Material                                  | Acceptance check                                                                                                                           |
| ----------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------ |
| `cover-source.png`                        | Both piles and bin fit the intended square crop. Keep the original framing and omit typography.                                            |
| `01-controls.png` and `02-delivery.png`   | Matched views from the same controlled sequence, with the complete range and native pile tooltip where required.                           |
| `03-rocket.png` and `04-construction.png` | Verified cabin and tile, then the active material selector before placement.                                                               |
| `delivery-uncut.mkv`                      | One continuous, silent, fully decoded take including visible Clear and the hot deposit.                                                    |
| Event times and source identities         | Match each event to this recording, including gaps or uncertainty. The editor can find the events without a game session or personal data. |

The optional settings PNG is outside default completeness.
Keep logs, profile backups and personal metadata out of the editor's handoff.
Review the original frames and replay the recorded proof with no crop, title, caption or encoding step.
Handoff must work without the fonts or export filters used only for later finishing.
Try a truncated PNG with the right signature, a changed master, a mixed-build pair and a mismatched timeline.
Also try an extra audio stream and a renamed media record.
Reject each at the relevant consumer.
Then repeat only 03 and show which earlier files retain valid inputs and why.
Check that the release reader accepts a valid supported qualification and refuses a media record.
Keep the previous set unchanged until its replacement has passed review and recovery checks.

#### Later editorial work

These are targets for the editor after the first handoff.
They do not require new automation or delay acceptance of SLICE-007.
Aim for a 512 × 512 square crop with a short title such as **Temperature-safe deliveries** and distinct shapes.
Check legibility at about 200 pixels.
Use the following eventual filenames and [the approved edit](#delivery-film).

| Local derivative                                     | Review contract                                                                                               |
| ---------------------------------------------------- | ------------------------------------------------------------------------------------------------------------- |
| `Preview.png`                                        | Square crop, one short title and legible accept and reject cues. Inspect at full size and about 200 pixels.   |
| `steam-workshop-01-temperature-range-controls.jpg`   | Range legible without annotation.                                                                             |
| `steam-workshop-02-temperature-filtering-proof.jpg`  | Matched framing and a truthful short caption if needed. No invented measurements.                             |
| `steam-workshop-03-rocket-storage-tile-support.jpg`  | Interior, tile and controls visible together.                                                                 |
| `steam-workshop-04-construction-material-limits.jpg` | Valid material and full range visible before placement.                                                       |
| `steam-workshop-05-mod-options.jpg`                  | Optional and excluded from default completeness.                                                              |
| `steam-workshop-delivery-demonstration.webm`         | Silent, playable from beginning to end, correct chronology, no unmarked omitted motion or unintended streams. |

Use the [brief's export rules](../../mods/delivery-temperature-limit-supercooled/workshop-image-production-brief.md#capture-and-export-rules).
Aim for the visual quality of a high-quality JPEG, approximately 85–90% on a percentage-based encoder.
Do not pass those numbers directly to a codec with a different scale.
Validate actual byte length, aspect, decode, annotations and legibility.
Use at most one short caption and one restrained cue on a gameplay image.
Keep originals private and unchanged.
Exclude paths, logs, receipts, save data, personal metadata and intermediate files from the review set.

Keep edited versions separate so a changed title or cut needs no new game run.

## Verification and independent review

Derive expectations from the shot contract, current labels, independent measurements and actual game objects.
Use the [architecture and performance method](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/architecture-and-performance.md) and [verification procedure](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/verification-procedures.md).
Start each slice with the first distinguishing adverse case and its valid neighbor.
Keep the following evidence separate.

1. **Static and host checks.**
   Inspect command registration, ownership of each side effect and unchanged release inputs and configuration.
   Verify the product has no recorder references.
   Add focused TUnit cases in the existing [pipeline tests](../../tools/oni-mod-pipeline/tests/OniModPipeline.Tests/) near `Cli`, `RetailPlayer`, `Processes`, `WorkshopListing` and `ReleaseCandidates` as applicable.
   Retain coverage of smoke, lease, startup, pipe, shutdown, Ceramic, UI, construction and reload.
   Include the support, Moono evidence, preview and acceptance recording consumers.
   Test doubles can control process failure, clock progression and external OS or pipe responses.
   Use actual serializers, readers, file validation, decode and independent expected data.
   Mock gameplay cannot prove a frame or delivery.
2. **Maintained invocation.**
   [package.json](../../package.json) defines `npm run test:pipeline` using `dotnet test --project tools/oni-mod-pipeline/tests/OniModPipeline.Tests/OniModPipeline.Tests.csproj --no-restore`.
   Verify the selected SDK, locked dependencies, tests reached and any indirect work before scheduling.
   Use the [documented companion build](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md#select-inputs-and-build-the-qa-companion) with the matching managed directory and independently checked bundle.
   The existing `oni-mod-pipeline test-in-game inspect-inputs` accepts `--candidate`, `--candidate-digest`, `--fixture` and `--fixture-sha256` for preflight only.
   These are inspected entry points, not passing results.
3. **Local testing hold.**
   Run all full or filtered Supercooled regressions only on GitHub-hosted Windows.
   This also covers `tests/test_harmony_rollback.ps1` and `tests/test_moono_registry.ps1`.
   Include indirect, delegated and retry paths.
   Keep local work to implementation and static checks under the hold.
   A separately authorized windowed retail capture must have no transitive path to those workloads.
   For an authorized published `main` revision use the repository's [ONI checks workflow](../../.github/workflows/oni-checks.yml) with `gh workflow run oni-checks.yml -R MaksymShostak/oxygen-not-included --ref main -f supercooled_tests=true`.
   Verify the run SHA, requested input and **Supercooled regression suite and compatibility probes** job.
   Check the reports for the intended commit, actual execution, failures and skips.
   Keep unavailable validation pending.
   Hosted managed checks cannot establish the appearance of the licensed desktop.
4. **Live verification.**
   On the authorized shared account, complete CHECK-01 including restoration before dependent live work.
   Compare clean and adverse runs.
   Recheck normal game start with no media permit and the same original fixture identities afterward.
   Preserve human observations, versions, raw proof and failures privately.
   Use the same candidate for the relevant comparisons.
   Verify shared-profile containment in the actual run.
   Keep isolated-mode claims separate.
5. **Independent assurance.**
   Freeze the exact changed files including new ones.
   Obtain independent review of window and profile boundaries, consent and cleanup after failure.
   Verify that qualification behavior is unchanged.
   Review the cover source, four PNGs and uncut footage with the event times independently of the host verdict.
   Under SEC-01 the implementation's process, path and authorization changes trigger the [host security procedure](https://github.com/Hadden-Industries/software-engineering-workflow/blob/ca26d2918b3c0f1fd949043f731da4206be160f0/method/security-and-host-controls.md).
   Use the approved native provider on the frozen target.
   Record coverage and unresolved gaps.
   Limit review to those changes.
   A document-only draft starts no scan.

## Rollout, recovery and readiness

Keep this an explicit maintainer operation with no changes to normal startup, CI selection or Workshop packaging.
Use an internal rehearsal first, then repeat against the exact product intended for the listing.
When authorized, update operator guidance and stale examples in the production brief during implementation.
Keep any such documentation change separate from changing game settings.
A release build used for rehearsal remains identified as such until reconciled with the actual released product.

The maintainer checks the five masters, reads the units and labels and watches the uncut performance.
Record the selected source and output digests, event times and verification of account restoration.
Thumbnail, finished video and public listing review belong to the subsequent editorial and publishing steps.
Regenerate affected shots on changes to controls, wording, thermal behavior, fixtures or recording conditions.
Reuse an unaffected shot only after showing that its claims and the visible released UI still match.
Do not expire assets on an arbitrary timetable.

**Distribution is separate.**
A future authorized preview replacement goes through the [listing assembler](../../tools/oni-mod-pipeline/src/OniModPipeline/WorkshopListing/WorkshopListingAssembler.cs) and normal candidate checks.
Changing the preview may change the candidate identity.
Reconcile the filmed runtime and regenerate affected release evidence without modifying the original candidate.
Carousel order and a separately hosted video require owner action through the appropriate Workshop controls.
At that time check the rendered public item, order, thumbnail, readability and actual video playback.
Keep previous selected assets and ordering until the replacement is verified.
No Steam or video-host operation is part of capture.

**Abort and replan.**
Stop if profile protection fails, a shot misrepresents the game or recording alters the demonstrated behavior.
Also stop if a release reader admits media evidence or source rights are unresolved.
Retain the prior reviewed set.
Keep intact scenes available for local review.
Remove only attributable disposable material after settlement and applicable retention or cleanup authority.
Retain verified sources, the uncut take for the selected edit, the prior accepted set and unresolved failure evidence.
Do not retain redundant working copies as a substitute for one restorable master.
Use the manual brief for any urgent recapture.
There is no production migration to reverse.
If a user-facing defect is found, open a separate product decision and do not compensate for it in the recording.

| Readiness dimension | Current position                                                                                                                                                                             | Next evidence                                                                                                                            |
| ------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------- |
| Technical           | The shared-account procedure and first experiment are specified. The intended player, protection of personal state, rendered frames, world hover and recording performance still need proof. | Recheck the live setup, exercise recovery on disposable controls and verify CHECK-01 on the authorized account.                          |
| Document            | This is a draft. The exact-file formatting, selection, lint and link results belong with the digest in the planning handoff.                                                                 | Repeat those checks after any owner amendment.                                                                                           |
| Authority           | Q1–Q4 are resolved. This is a revised draft for scope confirmation. It grants no implementation, setup, publication or configuration authority.                                              | Confirm shared understanding and record exact R2 acceptance before implementation. Obtain approval for the specific effects when needed. |
| Delivery            | The earlier restoration record, current source and setup observations informed the plan. No new game trial, captured asset, release evidence or publication exists.                          | Retain actual observations against each CHECK ID. Report live capture, recovery, save sharing and editorial work separately.             |
