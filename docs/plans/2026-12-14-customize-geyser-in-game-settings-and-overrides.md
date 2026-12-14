# Customize Geyser in-game settings and per-geyser overrides

**HISEW implementation plan · 14 December 2026 · R2 proposed · Gameplay decisions confirmed · Implementation pending**

A player should be able to pause a colony, change a setting, see exactly when it will take effect and get back to playing.
They should also be able to change one vent, geyser or volcano without changing its neighbours.
A save, a restart and a return to the Workshop build must each have predictable consequences.

**Current direction.**
Keep the shared version 13 settings file for global changes.
Use [Supercooled's 10,000 K ceiling](#temperature-ceiling-and-workshop-compatibility) and let players use the [full supported timing ranges](#defaults-and-editable-ranges).
The fallback values for new definitions do not constrain explicit edits.
Keep individual overrides on the affected objects in the colony save.
Use one editor with two clearly labelled scopes, separate Apply actions and different durability messages.
After feasibility checks, demonstrate a new Researcher job using the edited duration and a pair of same-type geysers where only one changes, including after reload.

The owner requested a plan for the editor and individual overrides.
This is a methodology-only handoff using HISEW dev.52.
The six gameplay decisions below govern this draft.
The technical design still requires feasibility checks.
No implementation, configuration change, game run, installation, commit, push or publication is authorized by this document.

**How to use this handoff.**
Begin with the [delivery sequence](#delivery-sequence-and-proof) and run only the discovery work whose prerequisites are met.
For the player-facing contract, start with [menu design](#menu-design-and-interaction), [defaults and ranges](#defaults-and-editable-ranges) and the [temperature limit](#temperature-ceiling-and-workshop-compatibility).
Use the [field catalogue](#field-catalogue) for input and activation rules, the [global transaction](#global-transaction) and [individual record](#individual-record) for ownership, and the [simulation adapters](#simulation-adapters) for the actual game effects.
The [failure matrix](#failure-and-recovery-matrix) and [verification procedure](#build-and-verification-procedure) define what to observe before claiming success.

**Evidence boundary.**
Source and managed metadata establish the call paths below.
The proposed adapters, durable record and transitions are design choices to falsify on disposable inputs.
No in-game, storage or compatibility result is implied.
A developer can start discovery after approval.
Delivery of each dependent feature requires its own observations.

## Confirmed gameplay decisions

On 14 December 2026 the owner answered “Yes to all” to the six first-round questions.
These decisions apply to the individual editor and its acceptance checks.

| Decision       | Confirmed behaviour                                                                                                                                           | Proof                                                 |
| -------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------- |
| Q1 · Cost      | Apply and reset immediately without a Researcher. Keep the existing Researcher job for type morphs.                                                           | SLICE-009 · QA-03                                     |
| Q2 · Discovery | Require completed analysis to inspect or edit individual properties. Keep the global catalogue available.                                                     | SLICE-009 · QA-05                                     |
| Q3 · Range     | Show the natural range. Warn and allow values outside it when safe. Reject unsafe values.                                                                     | SLICE-009 and SLICE-011 · QA-03                       |
| Q4 · Geotuners | Set the untuned base for each edited field. Apply active bonuses once to that base. Preserve explicit targets across global edits.                            | SLICE-002, SLICE-009, SLICE-010 and SLICE-012 · QA-03 |
| Q5 · Schedule  | Preview the resulting phase and next transition. Warn about a phase change before confirmation. Recalculate immediately at the unchanged game clock on Apply. | SLICE-003 and SLICE-011 · QA-04                       |
| Q6 · Output    | Keep kg per active cycle fixed during timing edits. Update both the eruption rate and long-term average in the preview.                                       | SLICE-011 · QA-04                                     |

**Decision tree.**
Global edits follow DEC-01 through DEC-04.
For an individual object, analysis unlocks inspection (Q2), validation determines whether to warn or refuse (Q3), and Apply needs no queued job (Q1).
The edited base feeds tuning (Q4) and the schedule preview holds mass constant (Q6).
Confirmation applies the preview now (Q5).
This closes both the additional work-order and deferred-schedule branches.
No further gameplay choices are open.
If a technical check contradicts a confirmed outcome, bring back the affected decision with the evidence.

## Baseline and authority

- **Plan repository** — `oxygen-not-included` at `bbbf216c366a1f113855258e2c74adab72dbe137`.
  This file belongs here.
  The mod, its build and its settings contract belong to the sibling checkout.
  No source import into this repository.
- **Implementation repository** — `../ONI-Modloader-SimpleMods` at `19f390de36f6aeba1624bf343dc4798c6c9f4b04`, with `src/@Shared` at `ed5c9cf1de3745b2a2f240bb43e9504c19878e7e`.
  Paths below are relative to its `src/CustomizeGeyser/` unless qualified.
  Preserve the uncommitted dropdown in `GeyserMorph.cs` and tooltip in `_CustomizeGeyserState.cs` (inspected SHA-256 prefixes `30b663b591dd486f` and `dcc8294ac0993f75`).
  The earlier local build is reference material, not proof of in-game operation.
- **Actual consumer** — Windows ONI release `KleiVersion.ChangeList 766861`, installed `Assembly-CSharp.dll` SHA-256 `cba727d58fbf6deb267bae45fa79f00f1138c24b594902308da1ee90794ef9e5`.
  Local and [Workshop 1861107947](https://steamcommunity.com/workshop/filedetails/?id=1861107947) share `CustomizeGeyser` and version `1.0.36.0`.
  Identify an actual trial by distribution, loaded path and DLL hash, never version alone.
  The local dropdown DLL hash starts with `f89ced602909b4d4`.
  Enable only one copy in a trial.
  The installed binary, older logs and a manifest minimum are different evidence.
- **Meaning of settings** — `FumiKMod.OnLoad` initializes `CustomizeGeyserState.Instance`, registers PLib options, then invokes Harmony.
  The state declares `[RestartRequired]` and `IManualConfig`.
  Its `DefaultPath` and `GetConfigPath` resolve `Util.RootFolder()/mods/CustomizeGeyser.json`, with no space.
  The actual file and class both use version 13.
  Prefer that owner to the older README spelling.
  The Workshop version remains an independent reader and writer.

### HISEW route

**Risk class:** R2 proposed for the implementation under HISEW `risk-routes.md` and `workflow-progression.md`.
This plan is the task record.

**Decision owner:** The player and maintainer owns gameplay, accepted baseline, supported environments and local rollout.

**Reasoning:** File truncation, lost overrides or changing every geyser through a shared type can survive restart.
These are credible failures given the existing writer and object model.
A wrong phase may take several cycles to notice.
No R3 trigger is apparent for personal offline use.

**Potential blast radius:** The JSON affects all colonies and both installations.
A bad save component could block a colony load.
Effects such as emitted mass, heat and spent resources can persist even after a reset.

**Reversibility:** Source changes are local.
Restoring a DLL alone cannot undo a saved simulation or recover a deleted custom type.
Preserve matching pre-change settings, mod and colony copies.

**Principal unknowns:** Native save round trips, time transitions, modifier composition, actual file replacement behaviour and UI lifecycle.
Resolve each through its corresponding discovery slice, SLICE-001 to SLICE-003.

**Required artifacts:** Exact accepted requirements, this decision and proof map, actual source and build identities, focused results, independent verification and restore observations.
Reuse matching evidence.
Record material changes against the accepted baseline.

**Required specialist lenses:** ONI simulation and serialization, data integrity at the local file boundary and compatibility with other mods.
The maintainer owns a scoped input, file-write and resource assessment.
Reassess security tooling if new external input channels, privileges, dependencies or executable content enter scope.
No scan is authorized here.

**Required verification:** First prove one real caller and one real downstream effect.
Final assurance requires the affected checks below, independent review against the accepted criteria and independent observation of the exact candidate through save and recovery.

**Required human approvals:** Q1–Q6 are settled.
Record acceptance of the exact R2 baseline and authority for implementation before editing the mod.
Obtain exact file and setting approval for any required configuration edits.
Keep personal data use, running the game, installing, Git actions and publishing within their actual authority.

**Maximum sensible autonomy:** Now, documentation and read-only research.
After approval, bounded work in the accepted slices with disposable inputs.
Respect the testing hold and separate approvals throughout.

**Next lifecycle step:** At implementation handoff, refresh the inspected bases and settle reuse and execution prerequisites for SLICE-001.
A later execution must record both repositories and the actual starting diff.
Do not silently include the existing dropdown in a plan checkpoint.

## What the player can do

| Requirement                            | Acceptance criterion                                                                                                                                                                                                                                                                                                                  |
| -------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| REQ-01 · Edit during play              | AC-01 · Open **Customize Geyser** from Pause without leaving the colony. Navigate General, Geysers, Randomisation, Morphing and Geotuners. The main-menu options entry still works. Escape or Cancel leaves the file and game unchanged, returns focus and preserves the prior pause state.                                           |
| REQ-02 · Know the result               | AC-02 · See current, proposed and pending values, units, scope and effective time before Apply. No silent loss on tab switch, invalid input, disk conflict or failed save. Restore Defaults, presets and Reload from Disk stage changes for review.                                                                                   |
| REQ-03 · Keep global settings portable | AC-03 · Retain the v13 document and verify recovery. Confirm shared values with the local and Workshop readers. For values outside the older Workshop range, preserve the local value and explain the compatibility limit before saving. No new keys or individual records enter this file.                                           |
| REQ-04 · Change gameplay predictably   | AC-04 · Eligible edits take effect in play or at the stated event. Startup-only changes stay pending. Existing study, morph work, cancel, dropdown selection, random rolls and active tuning survive unrelated edits.                                                                                                                 |
| REQ-05 · Edit one geyser               | AC-05 · After analysis, open **This geyser** and apply or reset individual properties under Q1–Q6. Edit emitted temperature, mass per active cycle, eruption period and share, and active plus dormant period and active share independently. Show inherited, edited and effective values. Leave peers and global settings unchanged. |
| REQ-06 · Retain the right state        | AC-06 · Save, quit, reload, Save As, change worlds, move and morph without leakage, double application or unwanted rerolls. Loading an older save restores its individual choices. Warn about loss when saving through a build that lacks overrides.                                                                                  |
| REQ-07 · Recover safely                | AC-07 · An unreadable file, unknown record, lost target or interrupted Apply produces an actionable outcome. No false success, automatic destructive repair or repeated change on retry. Demonstrate restoration on copies.                                                                                                           |

Preserve the current Researcher skill check and work order for changing type.
Editing individual properties never changes element, footprint, animation, type ID, analysis progress or existing cells.
No additional global profiles, general-purpose JSON editor, background watcher, bulk colony reroll, new progression system, save-file surgery, automatic Workshop switching or publication.
No requirement to make structural edits hot-swappable.

## Design and operational contracts

### Architecture and data flow

Three entry points share presentation and validation.
Only the global editor can replace the settings document.
Only the selected-object editor can change a colony record.

```mermaid
flowchart TD
    A["Pause or Mods screen"] --> B["Global draft"]
    F["Analysed geyser"] --> G["Individual draft"]
    B --> C["Validate and plan activation"]
    G --> C
    C -->|Global| D["Verified version 13 file"]
    D -->|Eligible groups| E["Running settings"]
    C -->|Individual| H["Override on one object"]
    H -->|Normal colony save| I["Saved object record"]
    I -->|Load| H
    E -->|Inherited values| J["Effective geyser values"]
    H -->|Explicit fields| J
```

| Responsibility              | Proposed owner in the sibling mod                                                                                    | Input, result and boundary                                                                                                                                                                           |
| --------------------------- | -------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Bootstrap and menus         | `_FumiKMod.cs`, `_CustomizeGeyserState.cs` and a mod-local screen controller                                         | Establish the settings path and initial state before Harmony installation. Bind the actual loaded mod to its own row. Screen callbacks issue draft commands and hold no writable simulation objects. |
| File and rules              | Mod-local document reader and commit operation, shared by every global entry                                         | Take original bytes, proposed changes and the available catalogue. Return field results, a projected v13 document and a change set with effective times. Only the commit operation writes.           |
| Runtime activation          | A coordinator for `GeyserPatch.cs`, `RandomizePatch.cs`, `GeyserMorph.cs`, `TeleportPatch.cs` and `GeoTunerPatch.cs` | Accept one verified revision. Publish eligible dependency groups to their actual readers. Keep the prior snapshot for recovery. Never use a screen closing as proof of activation.                   |
| Individual intent           | Dedicated component on the geyser, separate from `GeyserMorph` and `GeoTunerSelectMod`                               | Own six optional base values and their type guard. Bind its current configuration object to the calculation path. Never make a tuner or the shared type own the override.                            |
| Simulation and presentation | Narrow adapters at the native base reads, emitter, scheduler and direct UI readers                                   | Use the same values for preview and execution. Preserve ONI's modifiers, clock and state transitions. Scope every lookup to the current object.                                                      |

The file and colony save never form a distributed transaction.
Both paths use the same domain rules where the meaning agrees.
Type ranges describe generation, individual targets describe one untuned object and Geotuner recipes describe contributions.
Their separate representations are intentional.

### DEC-01 · One editor with two destinations

Use the native pause menu and selected-object user menu.
Allow a single modal.
Deduplicate registrations across refreshes.
Release event handlers, pause ownership and target references on close, object loss and scene change.
A selected geyser stays bound to its original object and world.
Invalidate a stale Apply rather than redirecting it.
Use ONI's language, temperature and number conventions, distinguish absolute temperatures from deltas and preserve stored precision on untouched fields.
Support keyboard navigation, scroll, long translated labels, readable focus and text status independent of colour.

The global header says **All colonies · shared with Workshop**.
The individual header identifies the type, world and selected object, with **This geyser · saved with colony**.
Before `Studyable.Studied` is true, explain that analysis is required without showing individual values or projections.
Global previews must also avoid revealing unanalysed properties through counts, warnings or lists.
Once analysed, editing and resetting require no additional work order, even when type morphing is disabled.
Never combine both writes in a single Apply.
Show the effective value and the reason a control is unavailable.
A dirty draft needs a discard choice before reload, reset of unrelated fields or scope change.
Resetting an individual means inheritance from the current effective global rule with its original rolls.
Restoring global defaults leaves overrides intact.

The existing menu and an external text editor cannot explain activation, show the modelled result or identify one object safely.
Reuse an existing entry and the game's own save command.
A player should not have to maintain a second file, restart for a simple edit or acknowledge a warning for every keystroke.

#### Entry points and interaction

- **Pause.**
  On build 766861, `PauseScreen.ConfigureButtonInfos` runs during initialisation and on show.
  Insert one localized action next to Options after the list is rebuilt.
  Copy the fixed collection, deduplicate using a mod-owned identity and preserve order, shortcuts and other mods' entries.
  Follow the existing modal child lifecycle.
  Closing the child returns to Pause without resuming gameplay.
- **Mods.**
  Preserve the options entry for the enabled instance.
  Select one mod-owned launcher on the matching `ModsScreen.BuildDisplay` row in place of this mod's automatic options form.
  Match the loaded mod and distribution, not just `staticID`.
  Rebuild idempotently.
  Keep both Local and Steam rows independently usable.
  Verify the registration and loader interaction in SLICE-001 before removing any working entry.
- **Why change the form.**
  Bundled PLib 4.5 creates fresh manual-config objects.
  Its stock OK and Manual Config actions can both write, the write callback returns no result and Reset can replace the draft.
  A closing callback is too late to prevent that write.
  Do not retain a second writer, patch PLib globally or re-enable the commented IMGUI hook.
  If row integration fails, prove a PLib launcher with no settings writes or restart action before using it.
  Never install both launchers.
- **Selected object.**
  Register an action through `GameHashes.RefreshUserMenu` independently of morph support.
  Recheck `Studyable.Studied`, world and live object at open and Apply.
  Keep the existing morph dropdown and cancel command.
  Pause only if necessary.
  Release only this modal's pause on close.
  A target destroyed or replaced invalidates the draft and explains why Apply is unavailable.
- **Layout.**
  Global tabs share a header showing scope and pending changes.
  Geysers and Geotuners use a filterable list and detail pane.
  Show localized name plus stable ID to disambiguate duplicates.
  Sorting the view never reorders the document.
  Use explicit reorder controls only for ordered rules.
  Keep selection, invalid text, scroll and pending edits across tab switches.
  Without a loaded catalogue, show stored values and block operations that require unresolved game data.
- **Footer.**
  Apply validates across tabs, focuses the first error, and groups the preview by activation time.
  Cancel or Escape discards only after confirming dirty changes.
  Reload from Disk first reads a candidate and shows the differences before replacing a draft.
  Restore Defaults stages the preset.
  The individual footer instead offers Clear field and Reset this geyser.
  No autosave on blur or close.
- **Feedback.**
  Show an inline error with the field, rejected input and valid unit or relation.
  Keep the last valid preview clearly marked stale while input is invalid.
  Warn once per submitted revision about outliers and phase changes.
  A phase warning names the old and new phase and next transition.
  Editing after confirmation invalidates the preview.

#### Menu design and interaction

**Design brief.**
A player adjusting a colony needs to see what the geyser will do before committing the change.
Use ONI's existing window, typography and input conventions.
Keep the scope and the result of the edit in view.
The distinctive element is a **live eruption preview**.
One labelled strip shows the eruption and quiet parts of a period.
A second shows active and dormant time.
Mark the current point and proposed next transition with a text label.
Always show numerical durations alongside the strips.
They are static projections, never the only way to read a result.

**Design review.**
This is a specification for the Unity/PLib implementation.
The following are design risks identified in the draft.
Rendered contrast, focus order and actual fit still require the retail trial.

| Before                                                    | After                                                                                                        | Why                                                                      |
| --------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------ | ------------------------------------------------------------------------ |
| A five-tab form can conceal the destination of a save.    | Keep **All colonies** or **This geyser** beside the title and use a scope-specific primary action.           | Prevent a one-object experiment from changing every colony.              |
| A number beside a minimum field can look like a limit.    | Separate **Allowed**, **Default if omitted** and **Natural range**. Show inherited values as read-only text. | Players can tell why a field is empty and which values are valid.        |
| A long type list can require repeated scrolling.          | Search by localized name or ID, show the current selection on opening and keep a visible scroll track.       | Reach a type by typing or pointing without stepping through all entries. |
| A phase warning in a nested dialog can obscure its cause. | Show the old and new phase in the preview with **Back to editing** and the explicit confirmation action.     | The player sees the outcome and has a safe exit.                         |

**Regular layout.**
Keep the global tabs in a fixed order.
Only Geysers and Geotuners need a list beside a detail editor.
The individual action opens directly on the selected object with no global tabs.
Show the same summary when space forces a single column.
**Global example.**
A player creating a new definition can enter values below the suggested defaults directly.
Keep the selected row visible while editing.
Show the default only as help or a reset action.
Changing one endpoint must never move its partner without permission.

```text
Customize Geyser     All colonies · shared with Workshop
General   [Geysers]   Randomisation   Morphing   Geotuners

[Search types       ]  Test steam vent · New type · Restart required
 Cool Steam Vent       Timing                    Minimum   Maximum
 Steam Vent            Eruption period           [ 60 ] s  [120 ] s
 Test steam vent  <    Erupting share            [  5 ] %  [ 25 ] %
                       Active + dormant period   [  1 ]    [  2 ]  [Cycles]
                       Active share              [ 10 ] %  [ 30 ] %
                       Erupting share must be above 0% and at most 100%.
                       Default if omitted on a new type    50%

Presets     Reload from disk         Cancel      Save global settings
```

**Individual example.**
These two excerpts show the same analysed, untuned vent at lifetime 10 s.
The fixture has 600 kg per active cycle, a 120 s period, 60% activity and a natural erupting range of 10–90%.

```text
This geyser     Cool Steam Vent · Terra                 Unsaved changes
Emission                         Inherited        Override
Mass per active cycle            600 kg           [ ] Override
Eruption period                  120 s            [ ] Override
Erupting share                   25%              [x] Override   [ 50 ] %
Allowed >0 to 100%               Natural range 10% to 90%

Eruption   [==========..........]  30 s -> 60 s erupting per 120 s
Activity   [============........]  60 active / 100 cycles
Erupting   4 -> 2 kg/s           Long-term average   0.6 -> 0.6 kg/s
Phase      Erupting              Next transition    20 s -> 50 s

Reset this geyser                   Cancel           Apply to this geyser
```

**Compact layout.**
Switch when the measured translated labels, inputs, preview and actions no longer fit at the active UI scale.
Use list then detail with **Back to results** restoring the search, selection, scroll and focus.
Reflow the tabs into a labelled section list if necessary.
Stack values without shrinking type or requiring horizontal scrolling.
Retain the same six controls, preview, reset, warnings and exit.
A compact summary can expand in place.

```text
This geyser · Cool Steam Vent
Terra · Unsaved changes
Erupting share
Inherited 25%     [x] Override
Natural range 10% to 90%
[ 50 ] %          Allowed >0 to 100%
Erupting 30 s -> 60 s per 120 s
Erupting rate   4 -> 2 kg/s
Average         0.6 kg/s unchanged
Next transition 20 s -> 50 s
[Show full preview]
[Cancel]   [Apply to this geyser]
```

**Control behaviour.**

- Use a labelled checkbox for staged booleans and **Override** for individual rows.
  Show **Use inherited** as a clear action for an edited field.
  Use direct numeric fields with adjacent units and optional small step buttons.
  For a few mutually exclusive choices use visible options.
  Never require dragging for precision.
- Use the existing `PComboBox` for the morph target where it meets the keyboard and scroll contract.
  Open toward available space, keep the current row visible and distinguish focus from the check beside the committed choice.
  Long lists support filtering by localized name or stable ID, count matches, and offer **Clear search** on an empty result.
  If the bundled control cannot support this, reuse a native search field and scrollable selection list.
  A selection changes the morph target only.
  It never orders work.
- Preserve the five global sections in the stated order.
  Put common settings first and group advanced definition or recipe fields behind named disclosure controls.
  Do not hide a changed or invalid field inside a closed section.
  Keep Reset and presets away from Apply.
  Label the global primary action **Save global settings** and the individual one **Apply to this geyser**.
  When the disk already contains the edit, use **Apply loaded settings**.
  After individual success say **Applied. Save the colony to keep this change.**
- Open on the selected tab or first relevant control.
  Tab and Shift+Tab traverse the active dialog in reading order.
  Arrows move among tabs or list items.
  Enter or Space selects the focused option.
  Enter in a numeric field commits that field only.
  Escape dismisses the innermost open list without changing its selection, then returns from preview, then cancels the editor.
  Restore focus to the invoking control or nearest surviving parent.
  Never let input leak into colony hotkeys.
- Keep the focused row fully visible above the action area.
  Distinguish hover, keyboard focus, selected, pressed and unavailable states through outline, text and a check where appropriate.
  Include labels for icon actions, unit and reason for unavailable controls.
  Preserve pointer use and any supported game navigation bindings.
  Provide text for every audio cue.
  Verify actual assistive technology exposure before claiming support.
- Update projections on complete, valid input without moving focus.
  Preserve a partial decimal, negative sign for a delta and native input composition.
  Format-check touched fields on blur and check dependencies again on submission.
  Keep paste and selection shortcuts.
  Give inline guidance such as **Enter a value above 0% so the eruption has a duration.**
  Show an error count on the relevant section and reveal the first problem on Apply.
  Never silently rewrite the user's text.
- An empty catalogue explains what must load.
  When a search has no matches, offer **Clear search**.
  A dirty reload offers **Keep editing** or **Review disk changes**.
  During a write prevent duplicate activation and show progress if the operation is perceptible.
  After failure keep the draft, state what changed and offer the recovery permitted by DEC-02.
  Do not use a disappearing toast as the sole confirmation.
  Reserve confirmation for discards, outliers, phase changes and other consequential effects.
  Use no decorative animation or transparency behind working text.

**Visual rules for implementation.**
Use the mod's existing PLib controls, game font fallbacks and ONI UI scaling.
Follow the [Supercooled options dialog](../../mods/delivery-temperature-limit-supercooled/Source/Options/DeliveryTemperatureOptionsDialog.cs) for the panel and button hierarchy.
Use `PDialog`, `PPanel`, `PScrollPane`, `PTextField`, `PCheckBox` and `PButton` where their real interaction matches the contract.
Render the title in the game's UI face, body text and numeric data in the text face, with aligned units and stable digit widths.
PLib looks up GRAYSTROKE and Noto Sans.
Preserve localized fallback glyphs.
The nominal PLib size of 14 does not establish a rendered pixel height.
Use 8 game UI units between controls, 12 around groups and 24 between sections as starting spacing.
Start at 32 units for a clickable row, with the whole labelled area interactive.
Expand for text and native control size.
Keep the native button shapes and window frame.
Use a single pink primary action and restrained blue secondary controls.
No extra visual theme or font dependency.

**Contrast targets.**
Use the actual opaque surface where each role appears.
These reference pairs use the bundled `PUITuning.Colors` values rounded to sRGB or a proposed local warning colour.
The contrast figures are calculations on flat pairs, not measurements of rendered game pixels.
The light column covers light controls, not a second theme.

| Role             | Dark surface                                             | Light surface                       |
| ---------------- | -------------------------------------------------------- | ----------------------------------- |
| Content          | White `#FFFFFF` on OptionsBackground `#1F222B` · 15.89:1 | `#1F222B` on white · 15.89:1        |
| Secondary text   | White on DialogDarkBackground `#303443` · 12.37:1        | `#303443` on white · 12.37:1        |
| Primary          | White on resting pink `#874566` · 6.83:1                 | Pink `#874566` on white · 6.83:1    |
| Secondary action | White on resting blue `#3E4357` · 9.79:1                 | Blue `#3E4357` on white · 9.79:1    |
| Selection        | Black `#000000` on `#BDDAFF` · 14.64:1                   | Same opaque selected pair · 14.64:1 |
| Warning text     | `#FFD78B` on `#1F222B` · 11.61:1                         | `#734000` on white · 8.53:1         |

Check all states separately.
For example, white on a light pressed pink near `#CB739F` is only 3.23:1.
Black on that fill gives 6.49:1.
Use a local text-style override or darken the local pressed surface when necessary.
Do not mutate shared PLib colours.
No selection, warning or pending state may depend on colour alone.
Keep frequent updates immediate, honour reduced motion and do not animate the preview continuously.

#### Menu evidence and acceptance

Research checked 14 December 2026.
Apply these interaction principles to ONI's Unity controls.
No Apple-specific window furniture or web markup is required.

- Apple [Menus](https://developer.apple.com/design/human-interface-guidelines/menus) (`menus.md` › In-game menus) advises “Let players navigate in-game menus using the platform’s default interaction method.”
  Apple [Designing for games](https://developer.apple.com/design/human-interface-guidelines/designing-for-games) (`designing-for-games.md` › Look stunning on every display) supports the compact layout.
  [Entering data](https://developer.apple.com/design/human-interface-guidelines/entering-data) (`entering-data.md` › Best practices) informs the choices, units and validation.
- Microsoft [XAG 112](https://docs.xbox.com/build/game-principles/accessibility/xag-deep-dives/xag-112-ui-navigation) and [XAG 113](https://docs.xbox.com/build/game-principles/accessibility/xag-deep-dives/xag-113-ui-focus-handling) inform consistent navigation and persistent visible focus.
  Use the W3C [combobox](https://www.w3.org/WAI/ARIA/apg/patterns/combobox/), [tabs](https://www.w3.org/WAI/ARIA/apg/patterns/tabs/) and [modal dialog](https://www.w3.org/WAI/ARIA/apg/patterns/dialog-modal/) keyboard behaviours as interaction references.
- Use [XAG 101](https://docs.xbox.com/build/game-principles/accessibility/xag-deep-dives/xag-101-text-display) and [XAG 102](https://docs.xbox.com/build/game-principles/accessibility/xag-deep-dives/xag-102-contrast) as PC benchmarks.
  Target at least 18 px measured text body height at 1080p and 36 px at 4K.
  Aim for 24 px section titles and 30 px window titles at 1080p, scaled proportionally.
  Require 4.5:1 for ordinary text including fields, 3:1 for disabled text, and at least 3:1 against adjacent colours for [control boundaries and focus](https://www.w3.org/WAI/WCAG22/Understanding/non-text-contrast.html).
  Keep focus [clear of sticky controls](https://www.w3.org/WAI/WCAG22/Understanding/focus-not-obscured-minimum.html).
- UI Craft's settings coverage, forms, component and state guidance informs the explicit save model, input timing and conflict paths.
  The two-strip preview, spacing and action labels are project design choices.
  Test them with real game controls.
  Keep the preview if it helps a player predict output.
  Remove redundant decoration before reducing readability.

### Field catalogue

These tables cover the 15 v13 root members, 23 definition members, 15 recipe members and six individual targets.
Names in code formatting are the stored keys.
Every optional value has an explicit inherit or default choice.
A blank numeric input in an enabled field is invalid.
Zero never means “unspecified”.
A field marked **event** takes effect at the named consumer.
**Restart** means a fresh game process.
**Live** requires verified support as defined in DEC-03.

**Numeric input.**
Use integers for integer keys and finite single-precision numbers for game floats.
Show unit labels, accept the current locale's decimal separator and reject mixed separators, grouping ambiguity, overflow and non-finite intermediate or derived values.
Use round-trip precision for editing.
Format projections with ONI's display helpers.
Never parse formatted labels back into storage.
Use `GameUtil.GetConvertedTemperature` and `GetTemperatureConvertedToKelvin` for absolute temperatures.
Convert a delta with `GetConvertedTemperatureDelta` and the inverse scale only.
Check that +18 °F means +10 K.
One cycle is 600 seconds.
Convert a percentage to a fraction once, including 1% to 0.01 and 100% to 1.
Preserve a stored legacy fraction of 1 as 100%.

#### Global controls

| Tab and v13 member                                                            | Control and accepted meaning                                                                                                                                                                             | Activation                          |
| ----------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------- |
| General · `Version`                                                           | Read-only schema indicator. The current reader accepts 13 for editing.                                                                                                                                   | Boot                                |
| General · `Enabled`                                                           | Toggle definition processing. Show which catalogue-dependent controls are affected. Never treat it as a master switch.                                                                                   | Restart                             |
| General · `GeyserTeleportEnabled`                                             | Toggle the mod's existing debug teleport handler. Never enable debug mode.                                                                                                                               | Next eligible input                 |
| Geysers · `Geysers`                                                           | Ordered list. Edit an existing rule, add an available base type or define a unique new one. Preview a removed base rule as inheritance. Protect custom identities.                                       | By field below                      |
| Randomisation · `RandomizerEnabled`                                           | Toggle generic prefab replacement. Retain the inactive table.                                                                                                                                            | Restart                             |
| Randomisation · `RNGTable`                                                    | ID and nonnegative integer weight per row. Show effective weight divided by eligible total. Zero excludes. Reject new unknown IDs, repeated IDs and totals outside 1 through Int32.MaxValue when active. | Next eligible generic spawn         |
| Randomisation · `RandomizerRerollsCycleRate`                                  | Toggle replacement of the five parameter rolls. No existing instance is regenerated.                                                                                                                     | Next random instance                |
| Randomisation · `RandomizerUsesMapSeed`                                       | Toggle deterministic parameter rolls when rerolling is enabled. Otherwise retain but disable.                                                                                                            | Next reroll                         |
| Randomisation · `RandomizerPopupGeyserDiscoveryInfo`                          | Toggle discovery message only when a generic replacement occurs.                                                                                                                                         | Next discovery                      |
| Randomisation · `RandomizerHighlanderMode`, `RandomizerHighlanderRetroactive` | Show stored flags read-only as unverified. Keep both intact. Do not connect a dormant destructive path.                                                                                                  | No activation claim                 |
| Morphing · `GeyserMorphEnabled`                                               | Toggle new morph commands. Keep active order cancellation available.                                                                                                                                     | Next menu refresh if support exists |
| Morphing · `GeyserMorphWorktime`                                              | Whole seconds of base work, minimum 3. Show inherited legacy values below 3 with the effective floor.                                                                                                    | Next new job                        |
| Geotuners · `TuningEnabled`                                                   | Toggle custom template support. Preserve recipes while disabled.                                                                                                                                         | Restart                             |
| Geotuners · `Tunings`                                                         | Ordered list of recipes with first-match preview and explicit move, add and edit actions.                                                                                                                | By assignment below                 |

#### Geyser definition controls

For existing types, a missing field inherits the effective unmodified definition.
For new types show the defaults from `GeyserPatch.cs` without filling absent keys merely by opening the editor.
Validate a pair after applying inherited values.
Show errors on both ends if the resulting minimum exceeds the maximum.

| Keys                                         | Input and constraints                                                                                                                                                                                                                         | Effect              |
| -------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------- |
| `id`                                         | Existing ID read-only. New ID required, nonempty, unique under ONI's identifier and prefab lookups. Keep original spelling and reject collisions including localized aliases.                                                                 | New type at restart |
| `element`, `shape`                           | Available element and native shape selectors. A new type requires a real element. Preview the actual gas, molten or liquid default when shape is omitted.                                                                                     | Restart             |
| `anim`, `width`, `height`                    | Available animation and whole cells 1–10. Show DLC substitution. New definitions with a missing dimension currently derive both from animation. Require both or neither for new edits.                                                        | Restart             |
| `Name`, `Description`                        | Text for new types where the string key is free. Existing-type labels come from localization. Preserve ignored stored text read-only. Escape markup in previews.                                                                              | Restart             |
| `Disease`, `DiseaseCount`                    | Disease selector and integer germ count. Require a resolved ID and positive count for new disease output. For existing types distinguish inheriting from disabling with zero. Validate the emitter's rounded count after multiplying by rate. | Restart             |
| `IsGeneric`                                  | Tri-state eligibility. Enable only with active randomisation and a verified consumer. The new-type default is true. Preserve ignored legacy entries.                                                                                          | Restart             |
| `temperature`                                | Absolute emitted temperature from 1 through 10,000 K inclusive. If omitted on a new type, use 373.15 K.                                                                                                                                       | Live group          |
| `minRatePerCycle`, `maxRatePerCycle`         | Any supported nonnegative mass in kg per active cycle.                                                                                                                                                                                        | Live group          |
| `maxPressure`                                | Nonnegative blocking mass in kg as consumed by the emitter. If omitted on a new type, use 500 kg.                                                                                                                                             | Live group          |
| `minIterationLength`, `maxIterationLength`   | Any positive, schedulable number of seconds between eruption starts.                                                                                                                                                                          | Live timing         |
| `minIterationPercent`, `maxIterationPercent` | Erupting share greater than 0% and up to 100% inclusive.                                                                                                                                                                                      | Live timing         |
| `minYearLength`, `maxYearLength`             | Any positive, schedulable duration of the active plus dormant period. Enter cycles or seconds. See the legacy 10 s restriction below.                                                                                                         | Live timing         |
| `minYearPercent`, `maxYearPercent`           | Active share from 0% through 100% inclusive.                                                                                                                                                                                                  | Live timing         |

Require the whole dependent group to pass simulation checks after conversion to game precision.
New or structurally changed types always wait for restart.
Verify that the updated local generation path consumes each value on restart.
A Workshop-only restriction must be visible without disabling a supported local value.

#### Defaults and editable ranges

The timing values in `GeyserPatch.cs` come from the new-definition branch of `GeyserGenericConfig_GenerateConfigs.Postfix`.
It fills a **missing** lower endpoint with a fallback.
It does not impose that fallback on a supplied, valid lower endpoint.
The same distinction applies to output.
Do not initialize a slider's lower bound, numeric validator or increment from these defaults.

| New definition, both endpoints omitted | Default used by generation | Example of a smaller valid range |
| -------------------------------------- | -------------------------- | -------------------------------- |
| Mass per active cycle                  | 3,000 kg                   | 600–900 kg                       |
| Time between eruption starts           | 600 s                      | 60–120 s                         |
| Erupting share                         | 50%                        | 5–25%                            |
| Active plus dormant period             | 75,000 s (125 cycles)      | 600–1,200 s (1–2 cycles)         |
| Active share                           | 60%                        | 10–30%                           |

For a new definition, an omitted maximum follows the resolved minimum.
An existing type inherits each missing endpoint independently.
An individual target is a single value.
Keep omission distinct from an explicitly entered value equal to a default.
Let the player set equal endpoints for a fixed value.
If only the maximum is entered below the implied minimum, show both resolved values and offer **Set both to this value**.
Never silently raise the maximum or force a default into the file.
A pair can be edited in either order.
Preserve temporarily inverted text, explain the relation on validation and block Apply until resolved.

Offer direct entry and paste for the full valid domain, including fractional seconds and percentages.
For long periods provide **Seconds** and **Cycles** views of the same stored value.
Switching units must not round or dirty the draft.
An optional slider or stepper is a convenience.
It must never limit typed values, impose an arbitrary maximum, snap to a whole cycle or exclude values outside a type's natural range.
Use the same rules in global settings, individual controls, presets, external reload and the final simulation consumer.

**Real boundaries.**
The divisor in `GetEmitRate` includes the on-duration.
A zero period or 0% erupting would make the rate undefined.
Reject those combinations and explain why.
Offer zero mass as the way to request no output when safe.
Allow positive finite periods and test the actual scheduling precision.
The existing mod rejects a year shorter than 10 s.
This is a reader restriction, not evidence of an engine minimum.
Prove sub-10-second years in SLICE-003 before admitting them locally.
If supported, adjust both year checks in the local generation path, show the Workshop limitation and accept them in both editors.
Until proven, name the 10 s compatibility boundary explicitly.
Never infer a new cutoff from a default.
Test 100% erupting, 0% active and 100% active for stable zero-length complementary phases.
Refuse only a demonstrated invalid combination or an unverified endpoint with a specific explanation.
Preserve unedited legacy data.

#### Temperature ceiling and Workshop compatibility

**The local ceiling is 10,000 K inclusive.**
Retain Customize Geyser's existing 1 K input floor.
The ceiling applies to both local editors and the final composed emission.
[Supercooled's temperature bounds](../../mods/delivery-temperature-limit-supercooled/Source/TemperatureConstraints/OniStorableTemperatureBounds.cs) declare `MaximumTemperatureKelvin = 10000`.
The [Supercooled contract test](../../mods/delivery-temperature-limit-supercooled/Tests/DeliveryTemperatureAssemblyContracts/OniStorableTemperatureBoundsContractTests.cs) compares it to `Sim.MaxTemperature`.
Static inspection of the installed release 766861 confirms the same constant.
No Supercooled tests were run for this plan.
Use the host constant as the local authority and check the compiled value against the selected game build.
Do not introduce a dependency on the Supercooled mod.
This establishes the permitted upper bound.
Actual emitter behaviour at the endpoint still needs the in-game check below.

- Replace the sibling `GeyserPatch.cs` upper guard along with the editor validation.
  Otherwise a valid hot setting disappears during `GenerateConfigs` after restart.
  Both existing and new types, v13 reload, preset copy, individual `temperatureK` and effective output use the same upper endpoint.
- Compare absolute input in canonical kelvin before narrowing to the game float.
  Show the selected unit and converted limit.
  Check 10,000 K = 9,726.85 °C = 17,540.33 °F.
  Unit conversion or display rounding must neither exclude the exact endpoint nor admit a value above it.
- Treat Geotuner temperature as a signed delta.
  Check the combined emitted temperature with all active contributions before every change or assignment.
  A 9,980 K base plus 20 K passes.
  A 9,990 K base plus 20 K must explain the 10 K excess and leave the previous effect intact.
  Never clamp the result silently or alter existing tuner inventory.
  Revalidate on expiry, reset, reload and changes to other modifiers.
- Keep the shared v13 field and full value.
  The inspected Workshop 1.0.36.0 generation code still rejects a supplied temperature above 8,000 K and can fall back to another value.
  Show **Workshop 1.0.36.0 ignores temperatures above 8,000 K** beside an affected global field and in the Apply summary.
  Allow the local value.
  Do not promise equal output on switching builds.
  Individual overrides remain in the colony save, outside this shared document.
- Test ordinary v13 interchange separately from extended local values.
  In an isolated copy compare 8,000 K, 8,001 K, 10,000 K, the next representable float above 10,000 K and 10,001 K.
  The first three must survive local Apply, cold load and emission without a positive tuner.
  The final two must fail before mutation.
  For the Workshop comparison preserve the source bytes and record the actual fallback.
  Do not lower local limits to make that comparison pass.

#### Geotuner recipe controls

| Keys                                                       | Control and contract                                                                                                                                                                                                                                                     |
| ---------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `geyser`, `id`                                             | Type selector including the existing all-types wildcard and nullable recipe ID. Preserve null and empty representations. Keep referenced identities stable. For a new key, reject indistinguishable hash matches. Preview the first effective row and any shadowed rows. |
| `name`, `originID`                                         | Optional display text or existing localization key. Show origin as advanced read-only metadata because assignment can replace it with a machine-specific identity. Preserve it exactly.                                                                                  |
| `material`, `quantity`, `duration`                         | Resolved material, kg ≥ 0 and seconds ≥ 1. Omitted values default to 50 kg and 600 seconds. Check actual storage requirements. Never silently coerce invalid input to those defaults.                                                                                    |
| `temperatureModifier`                                      | Signed temperature difference in display units, stored as a kelvin difference.                                                                                                                                                                                           |
| `massPerCycleModifier`, `maxPressureModifier`              | Signed changes to mass and blocking threshold, shown as percent and stored as relative contributions.                                                                                                                                                                    |
| `iterationDurationModifier`, `iterationPercentageModifier` | Signed relative changes to eruption period and erupting share. A +20% modifier on a 50% share gives 60%.                                                                                                                                                                 |
| `yearDurationModifier`, `yearPercentageModifier`           | Signed relative changes to the long period and active share. Check the combined durations and fractions.                                                                                                                                                                 |
| `newElement`                                               | Optional element selector. Empty means no element change. Resolve nonempty choices against the game and show conflicts with other active recipes.                                                                                                                        |

Unset numeric contributions default to zero.
Rebuild constructor-derived hashes and validate active and proposed combinations using the same interpreter as the game.
Preserve existing unedited wildcard order and fallback.
Block new ambiguous or unrepresentable effects.
A preview of an individual property cannot edit a recipe.

#### This geyser

Use six rows.
Each row has an independent override checkbox, an inherited base, an editable target, the natural range and an effective result after tuning.
Show an explicit field label such as **Erupting share** instead of the storage name `iterationPercent`.
Enabling a row initializes it from the untuned base.
Disabling restores inheritance.
Changing one field never pins another.
The table in [Individual record](#individual-record) specifies units, storage and validation for each control.
Display eruption duration, active and dormant durations, kg/s during eruption and long-term kg/s as derived values.
Show the actual pressure-blocked or dormant state separately.
The preview excludes hidden individual data until analysis is complete.

### DEC-02 · One global writer, isolated drafts and explicit recovery

#### Global transaction

Today `BaseSettings<T>.Instance = TryLoad()` may write on initialisation, JSON null or a version mismatch.
`TrySave` loses the success flag and `JsonTool.SerializeFile` truncates before serialization.
The live object also loses authored values when `GeyserPatch.cs` normalizes them or `RandomizerTable.FixErrors` removes unknown keys.

**Replace the implicit path for this mod only.**
In `_FumiKMod.cs`, initialize a mod-owned reader before accessing any state derived from `BaseSettings<T>`.
Move the v13 settings data and defaults off that side-effecting base, retaining the actual file path, storage names, converters, missing-field behaviour and localization.
Move all references to `CustomizeGeyserState.Instance`, including Harmony preparation and presets, to the appropriate boot or running view.
Retire this mod's automatic `ReadSettings` and `WriteSettings` route together with its form.
Check for remaining callers and reflection consumers before removal.
Preserve the startup warning surface with a sanitized description.
Leave shared code and other mods untouched.

Keep the following values separate.

| State                   | Owner and lifetime                                                                                                                                                                   |
| ----------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Disk baseline           | Exact bytes and content digest or an explicit absence marker, plus the losslessly retained v13 document at last successful read. Never rebuild it from game objects.                 |
| Draft                   | One editing session's independent changes against that baseline, including invalid input text. Presets and reset touch only this copy.                                               |
| Boot and running values | Boot captures installed hooks and catalogue capability. Running values describe what each consumer currently uses. Supply mutable game generation code with its own working copy.    |
| Activation plan         | Immutable candidate, dependencies, target identities and prior values for a single preview. Invalidate on any relevant state change.                                                 |
| Pending differences     | Compare durable intent with effective values and event consumers. Keep restart changes in the document even when editing unrelated live values. Do not write pending flags into v13. |

```mermaid
stateDiagram-v2
    [*] --> Open
    Open --> Draft : Edit or reload
    Draft --> Open : Discard
    Draft --> Preview : Validate
    Preview --> Draft : Revise or cancel
    Preview --> Conflict : Disk changed
    Conflict --> Draft : Review fresh copy
    Preview --> Verify : Confirm
    Verify --> Draft : Failed before commit
    Verify --> Recovery : Uncertain result
    Verify --> Publish : File verified
    Publish --> Open : Applied or pending
    Publish --> Recovery : Activation failed
    Recovery --> Open : Reconciled
```

| Event                    | Decision and observable result                                                                                                                                                                                                                                                                                                                                                                                        |
| ------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Boot or open             | Read without creating, upgrading or rewriting. An absent file permits an in-memory default and explicit creation. Malformed, null, ambiguous, older unverified or newer content stays intact. At cold boot warn before play and withhold affected activation. Never imply that continuing a custom-type save without its definitions is safe.                                                                         |
| Edit or reload           | Parse a candidate fully before replacing a draft. On reload show disk changes against running values and protect unsaved edits. Retain the prior draft on failure or cancellation. No automatic external file watcher.                                                                                                                                                                                                |
| Validate                 | Read tokens with the bundled Newtonsoft reader, with date coercion and type activation disabled. Reject duplicate properties before conversion, including names colliding under the actual reader. Check required version, shape, IDs, numeric conversions, pair constraints and resolved consumers. Only changed fields and their dependencies acquire stricter edit rules.                                          |
| Prepare                  | Preserve unknown nested properties, order, original IDs, absent versus explicit values and unavailable DLC entries. Modify only intended paths on a retained document. Check the serialized candidate through the runtime reader on a fresh instance and compare untouched values. Reject any input that would be silently rounded, discarded or reinterpreted.                                                       |
| Preview                  | Show live, next-event and restart groups, all affected fields and errors. If one requested change is invalid, reject the submission before any effect. Resolve pending definitions before dependent weights and recipes. An unchanged document with changed runtime values still needs activation.                                                                                                                    |
| Confirm                  | Acquire the single in-process writer. Recheck session, catalogue, disk identity and affected consumers. A stale baseline returns a conflict with the draft intact. If disk and runtime already match, finish without a backup or refresh. For external edits already on disk, verify the same bytes and go directly to publication.                                                                                   |
| Stage and commit         | Write an exclusively created sibling temporary file. Flush, close, reopen and validate its exact bytes. Recheck the destination immediately before replacement. Use a same-volume replacement retaining the displaced original at a fresh backup path. For first creation use a move that fails if the destination now exists. Verify installed bytes and the displaced original against the two expected identities. |
| Publish                  | Treat the verified destination as the durable global commit. At the paused main-thread boundary, revalidate the target set and publish complete compatible groups. Leave restart-dependent groups inactive. Check the actual consumer before showing **Applied**, **Next event** or **Saved · restart required**. Reopening derives differences from the verified document and effective state.                       |
| Interrupted or uncertain | Follow the [failure matrix](#failure-and-recovery-matrix). An unrelated writer can race a replacement despite the last check. Never claim cross-process atomicity or automatically overwrite its result. A new process must inspect the real file and any unresolved recovery files before attempting a new write.                                                                                                    |

**Conflict example.**
Start with 30 seconds on disk.
A player drafts 60, then an external editor saves 45.
Apply must leave 45 on disk, 30 active and 60 visible in the conflicted draft.
After confirmed reload and Apply, a new order uses 45 without writing identical bytes.
A separately saved restart-only type remains pending throughout.

**Recovery files.**
Use the application-owned directory and unique operation-specific names, outside the mod's discovery names.
Retain the last verified previous revision until its successor is verified.
Use the expected old and new content identities to distinguish uncommitted and committed states on recovery.
Encode them in owned scratch names if no durable record exists.
Treat names as hints and verify file contents.
Leave ambiguous, foreign or sole recovery copies untouched.
Never follow a user-supplied path.
Clean up only reconciled files owned by that operation.
Do not log JSON, full paths, save names, colony coordinates or player identifiers.
No network or dynamic type loading.
Check parser depth, collection growth, available storage, denied access and locked files through the actual supported reader.
Derive limits from the real consumer and representative data.
A resource refusal leaves valid data available.

### DEC-03 · Describe when an edit takes effect

These are proposed delivery contracts.
Today several flags gate Harmony `Prepare` and prefab construction.
A control earns an earlier label only when the corresponding running consumer proves it.
A saved change and an active change must remain distinguishable.

| Area and owning path                                                       | Proposed activation                                                                                                                                                                                                            | Required protection                                                                                                                                                                                |
| -------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| General and definitions · `GeyserPatch.cs`, `GeyserStruct.cs`              | `Enabled`, new types, identity, element, footprint, animation, shape, disease and prefab eligibility require restart.                                                                                                          | `Enabled` gates definition processing and catalogue population, not every feature. Prevent unsafe combinations and removal of custom types that existing saves may require. Preserve existing IDs. |
| Numeric type rules · `GenerateConfigs`, instance configuration and emitter | Apply proven numeric changes to matching loaded instances and future instances, using the same stored rolls. Defer a coupled group to restart if native refresh is unsafe or depends on pending definitions.                   | Preview affected counts and phase changes without revealing undiscovered locations. Reconcile all worlds, cold loads and overrides. Never replace objects to refresh values.                       |
| Randomisation · `RandomizePatch.cs`                                        | Discovery alerts at the next applicable event. Weights and roll settings at the next eligible generation when the patch is active and the catalogue is compatible. Enabling or disabling prefab substitution requires restart. | Never reroll existing objects. Defer incompatible or quota-dependent changes. No claim that toggling seed use changes all type choices.                                                            |
| Morphing and teleport · `GeyserMorph.cs`, `TeleportPatch.cs`               | Sample work duration when a new order is created. Gate new commands and the next valid shortcut live once support is installed. Otherwise label restart.                                                                       | Existing work keeps progress, target and cancel access. Maintain skill, debug action, input consumption and valid-cell checks. Do not duplicate components or patch and unpatch on each Apply.     |
| Geotuners · `GeoTunerStruct.cs`, `GeoTunerPatch.cs`                        | Enabling template support requires restart. Apply compatible edits at the next assignment. Refuse changes that would alter a current or pending assignment.                                                                    | Retain current and future IDs, remaining benefit, stored material, tuning sources and pending orders. Never silently drop supplies, charge twice or reset expiry.                                  |

Describe dependencies transitively.
A weight for a new type waits with the definition.
A pending catalogue must not leak into current dropdowns, active rolls or tuning lookups.
Keep unrelated live edits usable.
For a restart-only group, prove its effect on a fresh process with the same save.
If that still cannot work, mark the field unsupported with an explanation and revisit the affected requirement.

#### Activation by consumer

- **Morphing.** `GeyserMorph.OnPrefabInit` currently sets time once.
  `Workable.SetWorkTime` sets both total and remaining time.
  Set the validated duration only when `ToggleChore` creates a genuinely new `WorkChore<GeyserMorph>`.
  Never run it on menu refresh, worker resumption, target change or cancellation.
  Keep instant-build completion separate.
  If disabled while queued, hide new orders but retain the current target and Cancel until the job ends.
  Keep the existing saved tag and dropdown lifecycle.
- **Feature availability.**
  For live command toggles install the required component or input callback once at startup and gate new actions at the consumer.
  Check the effects of attaching a dormant `Workable` to an initially disabled prefab before selecting that strategy.
  If attaching it changes tasks or saves, retain the original installation gate and report a restart for missing support.
  Preserve the existing unconsumed `DebugTeleport` action, geyser or oil-well eligibility and grid test.
  Never consume a rejected key.
- **Catalogue.**
  `GeyserGenericConfig_GenerateConfigs.Prepare` currently skips even catalogue capture when `Enabled` is false.
  Separate unconditional observation of generation from conditional mutations.
  Copy numeric values before mutation, including the nested type object.
  A shallow list copy still aliases shared definitions.
  Rebuild `GeyserInfo.Config` and `IdsBaseGame` once per generation without accumulating old IDs.
  Check the disabled-definition, enabled-randomizer combination against an unmodified control.
  Capture unmodified definitions, base IDs and DLC availability before applying changes, including when definition editing starts disabled.
  Never derive the next baseline by mutating the last effective type.
  Evaluate a configuration change on detached data before updating the registered numeric fields once.
  Structural edits and dependencies remain on the boot view.
  Rebuild available choices only when the effective catalogue changes.
- **Randomisation.**
  The initial generic prefab path currently tests an array for null even though it starts empty.
  Establish an explicit ready revision once the effective catalogue exists and before the first generic spawn.
  Test the first world without relying on a previous load.
  Resolve a detached ordered list from the authored table and current valid prefabs, preserving unavailable keys in the file.
  Build IDs, positive weights, ignored entries and checked sum together, then publish a single revision.
  `Initialize`, `Reinitialize`, `GetRandomGeyserType`, `PrefabInitGenericGeysers` and `CreateRandomInstance` must observe consistent inputs.
  On load and world generation rebuild from the active revision.
  Never reset a consumed quota through a casual edit.
  Where reachable, defer quota-sensitive edits until safe reinitialisation.
- **Geotuners.**
  Project the first matching recipe for each assigned and future target using the actual hash, wildcard and fallback rules.
  Validate `RefreshStorageRequirements`, `DropStorageIfNotMatching`, `ResetExpirationTimer`, `RefreshModification`, `AssignFutureGeyser` and `OnSwitchGeyserChoreCompleted` together.
  An unreferenced compatible revision may serve the next assignment.
  Refuse changes that would alter an in-use or pending recipe, empty stored material, change remaining duration or orphan an ID.
  Explain how to unassign and retry.
  A restart is not a remedy for a saved dangling reference.
  Preserve the active recipe and both IDs on refusal.

#### Preset effects

| Existing action        | Draft result and protection                                                                                                                                                                                                                  |
| ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `ResetToCustomDefault` | Start from the v13 constructor defaults. Show destructive differences and keep unrecognized data. Refuse to orphan a required custom type.                                                                                                   |
| `ResetToAllOff`        | Label the actual reset. Clear definition edits and set base weights to one. Disable randomisation, rerolls, popup, Highlander flags and morphing. Set map-seed use true. Leave `Enabled`, work time, teleport, tuning and recipes unchanged. |
| `PresetNoDormancy`     | Include missing base rows, then set both year fractions to 1 on every draft definition. Preview newly affected timing groups.                                                                                                                |
| `PresetCopy`           | Copy the effective type catalogue into draft definitions, excluding individual values and temporary bonuses. Refuse if any unrepresented entry or unknown metadata would be lost.                                                            |
| `EnableAllGeysers`     | Add missing catalogue IDs and set all draft weights to one. Preserve authored order and report inactive entries. Never enable the randomizer implicitly.                                                                                     |

Require an available catalogue for catalogue-driven presets.
Show the proposed changes before applying any preset.
If an action would remove a saved custom identity and safety cannot be established across colonies, refuse the removal and allow the remaining edits to be prepared separately.

### DEC-04 · Share domain rules through the real consumers

Keep one set of field meanings, validators, default rules and activation classifications within Customize Geyser.
Reuse them at the pause and Mods screens, presets, external reload and activation.
Keep the separately deployed Workshop reader unchanged and check compatible documents against it.
Independent calculations and fixture expectations deliberately stay outside the production validator.

- **Definitions.**
  Resolve actual IDs, elements, animations, diseases and available DLC using the game catalogue and the owners in `GeyserPatch.cs`.
  Distinguish partial edits to existing types from new definitions requiring an element.
  Preserve defaults and missing fields.
  Do not advertise existing-type name or description edits that the consumer ignores.
  Do not rely on `IsGeneric` alone being applied to an existing type without checking its current enclosing condition.
- **Validation examples.**
  Width and height are 1–10 cells.
  Apply the [local temperature ceiling](#temperature-ceiling-and-workshop-compatibility) across entry points, global generation, individual targets and tuner composition.
  Accept 8,001 K and exactly 10,000 K. Refuse 10,001 K through every editor before a conversion or fallback can turn it into a valid value.
  A negative maximum rate must not reset pressure as the current warning path can.
  Reject non-finite values, inverted effective ranges, nonpositive divisors and invalid references.
  Preserve legacy percentage interpretation on read (`1` is full scale, `50` represents half).
  Show explicit percent inputs and encode edits as fractions exactly once.
  Validate timing against the [full supported ranges](#defaults-and-editable-ranges).
  Default endpoints must never become input bounds.
  Validate the composed result, including modifiers, before allowing a change.
  Document stricter edit rules without rewriting unrelated legacy values.
- **Randomisation.**
  Keep authored order for weighted selection.
  Rebuild positive weights and checked total together.
  Refuse enabled empty or overflowing effective tables.
  Preserve inactive entries without using unavailable prefabs.
  The current type draw uses world seed plus position when given a transform.
  The map seed flag also governs the five rerolled parameters under the reroll option.
  `SaveLoader.Load` and `LoadFromWorldGen` reinitialize the table.
  Preserve both Highlander keys.
  The visible registration on `GeyserHighlander` is commented out.
  Verify reachability before claiming quota behaviour and never activate dormant retroactive replacement as an editor side effect.
- **Presets.**
  Follow the [draft effects](#preset-effects) and validate the resulting document like a manual edit.
- **Tuning.**
  Preserve first matching ID and compatible geyser, wildcard order, nullable IDs and native fallback.
  Rebuild immutable ID hashes on edit.
  Validate references, quantity, duration, non-finite modifiers, collisions and consequences for stored `GeoTunerSelectMod.Id` and `FutureId`.
  Check the actual selection, storage, switch, expiry and modification paths.
  Disallow edits that orphan assignments or change meaning silently.

### DEC-05 · A saved override belongs to one object

Use the selected live `Geyser` as the authority for identity.
For each editable field show the natural range from the effective type before tuning, including a fixed value where applicable.
Compare the proposed untuned value against that range, then validate the base and the result with all active modifiers.
A safe outlier gets a warning and keeps its exact value.
An unsafe or unverified combination blocks Apply with a reason.
Never clamp an outlier to the natural range, expand the shared type limits or bypass the game’s simulation limits.
Prefer a dedicated opt-in KSerialization component on eligible geyser prefabs, independent of whether morphing is enabled.
Follow the existing `GeoTunerSelectMod` pattern.
Never use position, display name, shared type, file path or a global dictionary as the durable key.

- Store a version, type guard and only the explicitly set fields in canonical units, including a way to distinguish inherited from zero.
  Keep the original rolls, study, time shift, tuner records and morph target with their existing owners.
  No saved UI objects, callbacks, derived caches, transient modifiers or copied type tables.
- Validate the current object, type, world, analysis eligibility, current effective base and modifier state again on Apply.
  Publish to that one object on the simulation thread with a reversible before-state.
  Reject stale or destroyed targets.
  Report **Applied · save colony to keep** until normal ONI saving has succeeded.
  Do not silently force a colony save.
  A failed save does not make the edit durable.
- A legacy object with no record inherits everything.
  Restore supported records once after native configuration is ready and before the first affected emission.
  Repeated callbacks cannot stack effects.
  Unknown, malformed or incompatible records must not crash loading or get silently overwritten.
  Preserve and suspend them with a warning.
  If the native serializer cannot retain them, protect the original save and block the affected compatibility claim.
  Never invent a migration.
- A move of the same object keeps the override.
  A successful type morph creates a replacement via `ChangeGeyserElement` and deletes the original.
  Warn before scheduling a morph that discards overrides.
  The replacement inherits its new type.
  A canceled or failed morph leaves the original override intact.
  Test both replacement and same-cell reuse.
  Save As follows normal ONI snapshot semantics, with independent edits after branching.
- Recovery means clearing only the owned contribution and re-evaluating the current inherited state.
  It cannot remove heat or mass already emitted.
  Loading a save through another build may discard unknown records on its next save.
  Do not promise lossless round trips through Workshop or an unmodded game.

#### Individual record

**Proposed schema, version 1.**
Put one opt-in serialized string on the mod-owned component, following the component lifetime of `GeoTunerSelectMod`.
Use the host JSON reader and writer for this small payload.
The stable outer field lets an older editor carry an unsupported future payload unchanged when saving.
Prove that property with KSerialization before adoption.
Keep the serialized component and member identities stable once published.
No string or an empty field means full inheritance.
For a nonempty payload, require an object with integer `version` equal to 1, exact `typeId` resolved from the live geyser type and a `values` object containing only explicit untuned targets.
For example, the following record changes two fields and leaves all four timing fields inherited.

```json
{
  "version": 1,
  "typeId": "steam",
  "values": {
    "temperatureK": 400,
    "massPerActiveCycleKg": 900
  }
}
```

| Optional member under `values` | Input and storage                                                                                            | Native base observed on build 766861                 |
| ------------------------------ | ------------------------------------------------------------------------------------------------------------ | ---------------------------------------------------- |
| `temperatureK`                 | Absolute temperature converted to 1–10,000 K inclusive                                                       | `GetTemperature` reads `geyserType.temperature`      |
| `massPerActiveCycleKg`         | Nonnegative kg per active cycle, including explicit zero if safe                                             | `GetMassPerCycle` reads `scaledRate`                 |
| `eruptionPeriodSeconds`        | Positive seconds                                                                                             | `GetIterationLength` reads `scaledIterationLength`   |
| `eruptingFraction`             | Percent displayed, fraction above zero through 1 stored                                                      | `GetIterationPercent` reads `scaledIterationPercent` |
| `activityPeriodSeconds`        | Positive schedulable seconds. Support cycles and seconds under the same verified timing rules as type edits. | `GetYearLength` reads `scaledYearLength`             |
| `activeFraction`               | Percent displayed, fraction from 0 through 1 stored                                                          | `GetYearPercent` reads `scaledYearPercent`           |

Require finite numeric tokens.
Absence means inheritance.
Explicit null, duplicate keys, strings in numeric fields and unknown v1 fields are invalid.
Round-trip the game float without losing precision.
Check effective combinations through DEC-06, including the zero and full-share endpoints.
After clearing the final field remove the payload.
Never materialize the other inherited values.
Parse on load or change only.

```mermaid
stateDiagram-v2
    [*] --> Inherited : No payload
    [*] --> Active : Valid matching payload
    [*] --> Suspended : Unsupported or invalid
    Inherited --> Editing : Analysed
    Active --> Editing : Analysed
    Editing --> Active : Apply explicit fields
    Editing --> Inherited : Confirm final clear
    Editing --> Previous : Cancel or reject
    Previous --> Inherited : Previously empty
    Previous --> Active : Previously set
    Active --> Suspended : Incompatible base
    Suspended --> Active : Revalidated original
    Active --> [*] : Object removed
    Inherited --> [*] : Object removed
```

The diagram tracks effective intent.
The draft stays isolated until publication.
Refusal leaves the prior effect intact and keeps correctable text in the editor.
Save success records the current revision, including the empty state after reset.
Track whether the current edit has reached a successful colony save separately.
Saving while the editor is open sees the previous committed state.
A completed save of an older revision cannot mark a newer edit durable.
An unknown or mismatched payload remains opaque and inactive.
No partial interpretation, silent deletion or automatic rebinding on a type change.
Revalidate on a compatible reload.
If a valid record becomes unsafe because of a new user edit, reject that incoming change before activation.
For an unexpected incompatible host or modifier change, suspend the unsafe contribution, retain its intent and identify the affected object once it is eligible to inspect.

**Lifecycle checks.**
Attach once to real geyser prefabs independently of the morph patch.
Never attach to a generic spawner for the purpose of carrying overrides to its replacement.
For a saved object, bind after configuration selection and before the first effective read in `Geyser.OnSpawn`.
The observed order is configuration selection, emitter application, shift restoration, state-machine start and modifier refresh.
An ordinary postfix alone is too late.
Use the ready deserialized component and the chosen configuration at that boundary, then reconcile once after startup and on genuine modifier changes.
Prove the payload is available in time.
Stop if the first emission cannot be protected.
Remove bindings on cleanup, replacement, configuration change and world teardown.
On object loss discard the stale target reference even if another geyser now occupies that tile.

### DEC-06 · Calculate the same result the game will emit

These are acceptance examples for Q4–Q6.
Verify them against the running game.
The native `GeyserInstanceConfiguration.geyserType` resolves a shared object.
`Init` derives cached values from five rolls.
Never modify that shared object for an individual edit, reroll to approximate a target, overwrite another mod's contributions or persist an already modified value as the new base.

1. Resolve the effective type, its unchanged instance rolls and any explicitly overridden fields.
   Use emitted temperature in kelvin, mass per active cycle in kg, period lengths in seconds and fractional on-times.
   Show user-selected temperature units and cycles where appropriate.
   Keep the geyser body's temperature separate.
2. Compose existing game and Geotuner effects once.
   With a 600 kg/cycle base, a 900 kg/cycle override and one +20% tuner, require **1,080 kg/cycle**.
   Reject **1,020** from stacking +50% and +20% on 600, and **900** from ignoring the tuner.
   If a global edit moves the inherited base to 700, the tuned override still produces 1,080.
   Clearing the override with that tuner active yields **840**.
   Expiry then returns it to **700**.
   Temperature bonuses are additive.
   A 350 K override and a +20 K tuner yield 370 K.
   Recheck effective values on tuner assignment, expiry, global change, reset and reload.

3. For a positive eruption fraction, the unblocked eruption rate is mass per active cycle divided by 600 seconds and the erupting fraction.
   Long-term mean is that mass times the active fraction divided by 600 seconds.
   With 600 kg, 25% erupting and 60% active, display **4 kg/s erupting** and **0.6 kg/s average**.
   Doubling the erupting share to 50% at fixed mass changes the erupting rate to **2 kg/s** and leaves the average at **0.6 kg/s**.
   At 50% erupting, changing the active share to 30% keeps **2 kg/s erupting** and changes the average to **0.3 kg/s**.
   Recalculate both projections for every valid edit.
   Leave the mass field and its inheritance unchanged on a timing-only edit.
   If the player also edits mass, use the newly requested mass for both projections.
   Distinguish theoretical output from overpressure, blockage or dormancy.
   Do not divide by zero or manufacture emission.
4. Keep both rhythms tied to the same lifetime and serialized shift.
   With a 120-second period at 25%, show 30 seconds erupting.
   With a 100-cycle year at 60%, show 60 active cycles.
   Preview the resulting phase and next transition on both rhythms before commit.
   Warn if the current phase would change, including waking a dormant geyser or ending an eruption.
   Cancel leaves both clocks and the emitter untouched.
   On confirmation, recompute at the same game time before resuming.
   If the preview has gone stale, refresh it and require confirmation again.
   Never queue the change until a later phase.
   No duplicate pulse, implicit reset to day one or extra elapsed time.
   The shared clock does not offer two independent offsets.

#### Simulation adapters

```mermaid
flowchart TD
    A["Type and five stored rolls"] --> B["Native Init and Resample"]
    B --> C["Inherited base"]
    D["Explicit object fields"] --> E["Choose base per field"]
    C --> E
    E --> F["Native modifier arithmetic"]
    T["Active tuners"] --> F
    F --> G["Emitter and phase timers"]
    F --> H["Effective display and preview"]
    E -->|Untuned values| H
```

**Base selection.**
Use an identity lookup from the live `GeyserInstanceConfiguration` reference to an immutable validated set of targets.
Bind only the intended instance.
Do not retain a strong reference to discarded worlds.
A lookup miss returns the original value untouched.
Never key by type, prefab or position.
Inspect each of the six getter sites in the record table.
Substitute the chosen base at the individual field read before native `GetModifiedValue`.
Keep native initialization, modifier arithmetic, fraction clamps and other mods' behaviour.
Use one field selector for all paths including preview.
Require a unique match for the expected field, method signature and downstream operation.
If another patch or a new build changes a required site, disable the affected capability before admitting edits and keep the original behaviour.
No broad patch to every type lookup or global arithmetic operation.

**Why this boundary matters.** `GeyserInstanceConfiguration.Init(false)` uses cached values.
Forced initialization recomputes five fields using nonlinear `Resample` from the saved rolls.
The public rolls and caches may participate in serialization.
An individual edit must never bake in a temporary value by changing them.
Native `AddModification` would produce the rejected 1,020 result in the mass example.
Reserve add and remove for their real owners.
The individual override adds no fictitious tuner, changes no `originID` and consumes no slot.
Verify forced reinitialisation and at least two active sources.
With +20% and +10%, 900 becomes 1,170, then 990 when only +10% remains.

**Direct readers.**
On the inspected build, `Geyser.CollectDescriptors` and the native tooltip closure in `GeoTunerSideScreen.SetRow` read base fields directly.
Check untuned rate and temperature, plus the tooltip's iteration length and fraction.
Route those reads through the same base selector in the relevant path without applying a bonus twice.
Identify the closure by its parent and behaviour, never a generated suffix alone.
When custom tuning is enabled, the `GeoTunerSideScreen.RefreshOptions` patch in `GeoTunerPatch.Patch6` builds its own rows.
Preserve its recipe descriptions, limits and unstudied labels.
The old descriptor `Patch9` is disabled.
Verify both paths against actual production, average and temperature text.
Leave prefab creation and `geyserTemperature` for the physical object untouched.

**Update order.**

1. While paused on the game thread, verify world, object, study, active configuration, clock, modifiers and revision.
   Snapshot the prior binding, payload, emitter state and phase deadlines.
   Compute the new projection without running effects.
   Reject stale, non-finite, zero-divisor, unrepresentable or ambiguous cases before publishing.
2. On confirmed Apply replace the binding for that instance.
   Check all native results before exposing the new state.
   For global numeric edits, prepare all affected objects first.
   Publish the compatible type fields once and call `Init(true)` on affected configurations with their original rolls.
   Re-evaluate only inherited bases.
   Revert to the captured unmodified type values when clearing a type rule.
   Never call `CreateRandomInstance` for an existing geyser.
3. Refresh via the existing `Geyser.UpdateModifier` and `ApplyConfigurationEmissionValues` path once.
   It sets pressure, rate, element, emitted temperature, offset and disease output and handles an active simulation component.
   Verify the actual `ElementEmitter.outputElement` and emitted material.
   Do not directly start a dormant or blocked emitter.
   Reconcile timing only when effective timing changes or the initial saved schedule needs it.
4. Commit the individual payload in the same game-thread operation before permitting save or simulation.
   Check phases and direct readers, then refresh visible UI.
   Prevent reentrant activation during modifier feedback.
   An unchanged effective revision does no work.
   A tuner addition, removal, expiry or assignment must observe the current base and trigger any required timing reconciliation.
5. Preflight every target before the first effect.
   Keep pre-change data until postconditions hold.
   If a refresh partially fails, restore the previous binding, type, derived values and timer only when still reversible.
   Events already delivered cannot simply be retracted.
   Follow the failure matrix if the old state cannot be demonstrated.

#### Schedule and clock

**Observed.** `GetCurrentLifeTimeAsDouble` returns the greater of zero and the sum of game time and the existing shift.
The long period determines activity.
The short period divides the remaining non-erupting time into post-eruption (5%), idle (85%) and pre-eruption (10%), in that order following eruption.
Use native `RemainingPhaseTimeFrom2` and `RemainingPhaseTimeFrom4` with the double clock and the native float durations.
At an exact boundary the next interval owns the instant.
Respect `ShouldGoDormant`, the idle entrance check and the native overpressure substates.
A preview must identify both calculated boundaries and the actual next scheduled transition.

| Phase owning the timer             | Native remaining-time query | Scheduled destination                                               |
| ---------------------------------- | --------------------------- | ------------------------------------------------------------------- |
| Dormant                            | `RemainingDormantTime`      | Pre-eruption                                                        |
| Idle                               | `RemainingIdleTime`         | Pre-eruption, subject to the native dormancy check on entry to idle |
| Pre-eruption                       | `RemainingEruptPreTime`     | Erupt                                                               |
| Erupt, including its blocked child | `RemainingEruptPhaseTime`   | Post-eruption                                                       |
| Post-eruption                      | `RemainingEruptPostTime`    | Idle                                                                |

**Proposed adapter to prove in SLICE-003.**
Compute the target at the unchanged clock and shift.
Dormancy takes precedence during a confirmed timing recalculation.
For an active period select the actual short phase, retaining appropriate blocked behaviour.
A transition to a different owner must use native state entry and exit exactly once.
Verify the resulting single deadline.
Do not enter a fake phase to force a refresh.
`AlterTime` alone omits a direct post-eruption target, can clamp the shift and cannot guarantee timer replacement.
`GenericInstance.GoTo` retains common state branches.
An unchanged phase or a change between erupting and overpressure can leave the old parent timer in place.

For a surviving owner, first prove that its live `stateStack` entry's `schedulerGroup` identifies exactly one transition with the same instance's `scheduleGoToCallback` and the expected destination.
`StateMachine.Instance.ScheduleGoTo` discards its returned handle.
The group retains handles.
`SchedulerHandle.IsValid` alone only checks a scheduler reference.
Verify the live callback, owner group, destination and remaining time.
Evaluate replacing only that transition using native scheduling on the same group and clearing only the prior handle.
Verify the old callback is inactive, the new deadline is unique and retained handles remain bounded on repeated edits.
Preserve other scheduled work.
Never clear the group, stop the state machine, change world time or install a second ticking clock.
If the owner cannot be established or replacement is unsafe, refuse before mutation.
Keep Q5 open for technical redesign, never silently delay the edit.

**Fixed-clock experiment.**
Take an active unblocked geyser at lifetime 10 s, period 120 s, erupting share 25%.
Its eruption should end at 30 s.
Edit the share to 50%.
The phase is unchanged but the remaining duration becomes 50 s.
Observe no transition at 30 s and exactly one at 60 s.
Reverse on a fresh copy and check no second transition at 60 s.
At lifetime 32 s on the original schedule the expected phase is post-eruption, ending at 34.5 s.
Changing to 50% should preview an eruption, while Cancel leaves the post-eruption timer untouched.
Repeat with a blocked emitter, a dormant interval, exactly on a boundary and after reload.
Test a zero-duration off phase for repeated callbacks before enabling the endpoint.
Compare native scheduler tick boundaries, not render frames.

### DEC-07 · Reuse, rights and remaining research

Research on 14 December 2026 covered pause-menu mod options, live geyser adjustment, per-object serialization, PLib release and licence, JSON round trips and file replacement.
These are selection findings for the inspected Windows consumer.
No new runtime package or copied external mod is proposed.

| Need         | Evidence and selection boundary                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| ------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| UI and input | Installed `PauseScreen.ConfigureButtonInfos`, `OnShow`, `KScreen`, `GameUtil` conversions and the local dropdown's user-menu hook supply the entry and presentation conventions. Sibling `src/SharedStorage/SharedStorage.cs` uses `POptions.ShowDialog` and reloads. This checkout's `DeliveryTemperatureOptionsDialog.cs` demonstrates a staged PLib dialog. Compare [Lightning and Sun's pause and Mods entry points](https://github.com/jbboehr/lightning-and-sun.oni) as precedent only. None supplies the geyser-specific transaction. Avoid reviving the commented `ConfigGUI.cs` hook and persistent IMGUI singleton.                                                                                                               |
| PLib         | The sibling merges PLibCore, PLibOptions and PLibUI with assembly version 4.5.0.0. Verified `PDialog`, panels, scroll, fields and `POptions` in those binaries. [NuGet](https://www.nuget.org/packages/PLib/4.26.0) and [PLib 4.26 release](https://github.com/peterhaneve/ONIMods/releases/tag/PLib4.26) identify the stable candidate for any new adoption. Compare [PDialog](https://github.com/peterhaneve/ONIMods/blob/PLib4.26/PLibUI/PDialog.cs) and [POptions](https://github.com/peterhaneve/ONIMods/blob/PLib4.26/PLibOptions/POptions.cs). Prefer native ONI controls with established PLib surfaces. Prove single registration, focus and cancellation on the actual merge. Do not assume the two versions are interchangeable. |
| Data         | Reuse the game's Newtonsoft reader, token tree and serializer with `@Shared/General/JsonNewtonsoft.cs` settings. Installed Json.NET 7.0.1 exposes `JsonTextReader` and `JToken` but lacks modern duplicate-name handling. Detect collisions while reading. Use [File.Replace](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace?view=netstandard-2.1) only after proving the actual Windows Unity runtime and volume support the required recovery. No custom parser or in-place fallback.                                                                                                                                                                                                                                |
| Game effects | Prefer ONI native KSerialization, simulation callbacks and existing Harmony integration. [Harmony](https://www.nuget.org/packages/Lib.Harmony/2.4.3) 2.4.3 and [Json.NET](https://www.nuget.org/packages/Newtonsoft.Json/13.0.4) 13.0.4 are the stable registry comparisons. The host supplies Harmony 2.4.2 and Json.NET 7.0.1. A mod cannot independently replace the game's runtime contract. No duplicate host DLLs or alias layer. The residual work is scope, activation, isolation, recovery and the selected gameplay semantics.                                                                                                                                                                                                    |

**Rights and version boundary.**
The sibling [mod licence](https://github.com/MaksymShostak/ONI-Modloader-SimpleMods/blob/19f390de36f6aeba1624bf343dc4798c6c9f4b04/LICENSE) and [shared source licence](https://github.com/Truinto/Shared/blob/ed5c9cf1de3745b2a2f240bb43e9504c19878e7e/LICENSE) are Truinto's MIT NON-AI terms.
Retain the notices, respect the natural-person grant and the restrictions on training, improvement and datasets.
This repository's MIT licence does not replace them.
The [PLib source licence](https://github.com/peterhaneve/ONIMods/blob/PLib4.26/LICENSE) distinguishes MIT code from separately licensed imagery.
Use game-provided UI in place and add no third-party art.
Follow [Klei's mod guidelines](https://support.klei.com/hc/en-us/articles/360029556052-General-Mod-and-UGC-Guidelines).
Keep the use personal and offline.
Do not redistribute game assemblies.

Before the affected adoption or execution, verify exact bundled provenance, notices, transitive terms, intended tooling and any outstanding permission with the maintainer.
Assembly versions alone do not establish provenance.
Refresh the stable comparison before incorporation.
A dependency upgrade affecting sibling mods requires its own impact decision and exact approval.
Unresolved rights block the affected activity.
No waiver, shim, public release clearance or package installation is inferred.

## Delivery sequence and proof

This revision replaces the seven broad draft slices with thirteen independently checkable increments.
Use the IDs below throughout.
The first three are discovery, each with a separate pass or stop result.
Do not merge a disposable prototype into the installed mod.
The mod maintainer owns integration.
All checks are proposed.
File names refer to inspected owners or likely seams.
Each slice must exercise its final consumer.
Keep features without an established safe path unavailable until their proof passes.
A blocked branch cannot count toward full acceptance.

**Which checks to run.**
The identifiers below refer to [verification layers](#verification-layers).
Each row selects the relevant cases within those checks and the adverse case in the slice text.
It is not a request for thirteen full qualification runs.

| Slice     | Focused checks                                   | Observation required to continue                                 |
| --------- | ------------------------------------------------ | ---------------------------------------------------------------- |
| SLICE-001 | CHECK-01, CHECK-02, CHECK-03, CHECK-04           | One mod-owned write path and recoverable original bytes          |
| SLICE-002 | CHECK-03, CHECK-05, CHECK-07                     | One target, correct first emission on load and unchanged peer    |
| SLICE-003 | CHECK-03, CHECK-06, CHECK-08                     | Exactly one correct deadline per timer owner                     |
| SLICE-004 | CHECK-01, CHECK-02, CHECK-04                     | Work-time sampling only on new jobs                              |
| SLICE-005 | CHECK-03, CHECK-04, CHECK-05                     | One working command per action and intact cancellation           |
| SLICE-006 | CHECK-01, CHECK-04, CHECK-07                     | Structural fields read back correctly after restart              |
| SLICE-007 | CHECK-01, CHECK-04, CHECK-08                     | Correct first draw and no change to existing rolls               |
| SLICE-008 | CHECK-01, CHECK-02, CHECK-04, CHECK-07           | Exact preset changes, safe reload and unchanged bytes on Cancel  |
| SLICE-009 | CHECK-01, CHECK-03, CHECK-04, CHECK-05, CHECK-07 | Six gameplay decisions respected wherever the field is enabled   |
| SLICE-010 | CHECK-01, CHECK-05, CHECK-07                     | Matching recipes, material, duration and assignment identities   |
| SLICE-011 | CHECK-01, CHECK-04, CHECK-05, CHECK-06, CHECK-07 | Instant phase update, preserved mass and correct next transition |
| SLICE-012 | CHECK-02, CHECK-05–08                            | Consistent propagation, rollback evidence and bounded work       |
| SLICE-013 | CHECK-01–08                                      | Independent final-candidate evidence and verified restoration    |

### SLICE-001 · Establish a safe global editing path

**Start after baseline and build authority · REQ-01–03, REQ-07 · AC-01–03, AC-07 · DEC-01–04, DEC-07 · QA-01, QA-02, QA-05**

Use the [build procedure](#build-and-verification-procedure) to reproduce an isolated baseline first.
Record the actual command, source inventory, rights disposition, output and loaded identity.
With a disposable user profile, prove both launchers, repeated activation, Cancel and a single v13 write through the running game's file API.
Exercise missing, newer, null and malformed inputs before any editor opens.
Prove a one-field edit preserves a sentinel unknown member and the previous bytes.
Interrupt either side of replacement and reconcile on a fresh process.
If the bootstrap, menu path or file API bypasses the proposed owner, stop writes and retain the failing case.
Instance discovery can continue in isolation with a valid disposable baseline.

### SLICE-002 · Establish one saved base override

**After isolated build from SLICE-001 · REQ-05–07 · AC-05–07 · DEC-05–07 · QA-03, QA-04**

Bind the two-vent fixture to the [individual record](#individual-record) and prove the mass case through the real getter, emitter, tooltips and control peer.
Observe the first emission after a clean restart and a second load, forced reinitialisation, tuner expiry, override reset and an unsupported record round trip.
Open a separate copy through Workshop and observe any loss after saving.
If the getter substitution, direct readers or pre-emission restore fail, block affected overrides.
If unsupported records cannot be carried forward, protect the original save and reopen the version strategy.
Continue global work independently.

### SLICE-003 · Establish immediate rescheduling

**After SLICE-002 base selection proof · REQ-04–07 · AC-04–07 · DEC-05, DEC-06 · QA-03, QA-04, QA-06**

Run the [fixed-clock cases](#schedule-and-clock) for a surviving timer owner, changed phase, blocked substate and reload.
Test scheduling precision below, at and above the 10 s legacy year cutoff, including a 9 s example.
Record the observed restriction and its consumer if a combination fails.
Check 0% and 100% active share and 100% eruption share without a zero-delay loop.
Count transitions, callbacks, active handles and emitted output at both old and new deadlines.
Check repeated edits in the same phase and cleanup after destruction.
Release the scheduling design for implementation only if each state has a single correct timer and untouched peers.
Otherwise isolate the failing owner and replan timing while continuing temperature and mass work.

### SLICE-004 · Change the next Researcher job from Pause

**After SLICE-001 · REQ-01–04, REQ-07 · AC-01–04, AC-07 · DEC-01–04 · QA-01, QA-02, QA-05**

Deliver the real global editor shell, shared writer and work-time field from both menus.
Retire direct preset saves before enabling any new write path.
On an already spawned geyser, change 30 to 60 seconds with a partly completed 30-second job.
Its remaining work must not reset.
A new job samples 60 before Research Speed.
Check a worker interruption, cancellation, the three-second floor, instant build, invalid input, the 30/45/60 conflict and main-menu readback.
A failed trial restores the previous DLL and v13 fixture.

### SLICE-005 · Control morph and teleport availability

**After SLICE-004 · REQ-01, REQ-04 · AC-01, AC-04 · DEC-01, DEC-03 · QA-03, QA-05**

Prove enable, disable and re-enable on an existing geyser, including one created with morphing off.
Check the Researcher skill requirement, localized sorted dropdown, selection persistence, cancellation while disabled and no duplicate menu handlers.
Keep the original teleport restrictions, including consumed input, an invalid cell, oil wells and an unrelated building.
Confirm lack of live support produces the restart label before saving.

### SLICE-006 · Edit one definition and its restart dependencies

**After SLICE-004 · REQ-01–04, REQ-07 · AC-01–04, AC-07 · DEC-02–04 · QA-01, QA-02, QA-05**

Deliver the catalogue and structural fields.
Start with one partial rule and one new definition.
Verify effective defaults, DLC availability and correctly deferred changes after a real restart.
Exercise every [smaller valid range](#defaults-and-editable-ranges) and both omitted endpoints.
A deliberately smaller value must survive the UI, generation and restart.
Check the inclusive local temperature endpoint on an existing and a newly defined type.
Compare a separate Workshop copy for the expected difference.
Reject an invalid element, colliding ID, half-specified new size, unsafe deletion and ignored existing-type change.
Confirm the new type reaches the dropdown only when available.
Numeric fields can use the proven restart path until SLICE-012.
Never remove a type needed by a retained save during reversal.

### SLICE-007 · Change future randomisation only

**After SLICE-006 · REQ-02–04 · AC-02–04 · DEC-02–04 · QA-01, QA-02, QA-06**

Exercise a verified current table and a second table referencing a pending type.
For ordered weights 1, 0, 3 the four accepted integer draws select the first ID once and the third three times.
Verify the actual next eligible generic spawn with a known seed and coordinate.
Check zero eligible total, overflow, disabled gates, inactive DLC, both load hooks and the five parameter rolls.
Switching popup preferences must not consume RNG state.
Existing instances keep their rolls.
Refuse a partial table publication.

### SLICE-008 · Preview presets and recover external edits

**After SLICE-006 and SLICE-007 · REQ-01–04, REQ-07 · AC-01–04, AC-07 · DEC-01–04 · QA-01, QA-02, QA-05**

Exercise all five [preset effects](#preset-effects) on a document with custom definitions, non-unit weights, a pending restart, optional nulls and unknown fields.
Verify exact changed paths before Apply and unchanged bytes on Cancel.
Repeat with a dirty external reload, refused destructive change, missing catalogue and a validated external change requiring no write.
Compare a fresh Workshop reader on copies.

### SLICE-009 · Edit and reset one analysed object

**After SLICE-002 and SLICE-005 · REQ-01, REQ-02, REQ-04–07 · AC-01, AC-02, AC-04–07 · DEC-01, DEC-05, DEC-06 · QA-03–06**

Deliver emitted temperature and mass per active cycle on the selected object.
Prove the individual temperature ceiling with and without tuning, including the first actual emission after reload.
The global document must remain byte-identical.
Verify no pre-analysis disclosure, then edit with morphing off and no new chore.
Prove a safe outlier, unsafe input, blocked emitter, active tuner, expiry, partial clear and full reset.
Repeat on two worlds and a branched save.
Move the same object, then test canceled, failed and successful morphs with an override.
Invalidate the editor on replacement.
Before downgrade demonstrate removal of owned state alone.

### SLICE-010 · Edit recipes without disrupting machinery

**After SLICE-006 and SLICE-009 · REQ-02–07 · AC-02–07 · DEC-03–06 · QA-02–04, QA-06**

Deliver Geotuners through ordered lookup, storage requirements, assignment, expiry and both tooltip paths.
Try a wildcard before a specific row, recomputed hashes, an unassigned recipe change, two tuners, an ID in a pending assignment and a changed material with stocked supplies.
Prove active and future IDs and timer remain intact on refusal, compatible assignment uses the revised recipe once, and reload mid-benefit does not grant extra time.
Do not admit live timing modifiers until SLICE-011 proves their effects.

### SLICE-011 · Deliver immediate schedule edits

**After SLICE-003 and SLICE-009 · REQ-02, REQ-04–07 · AC-02, AC-04–07 · DEC-01, DEC-05, DEC-06 · QA-03–06**

Deliver the four timing fields and phase warnings with the proven timer adapter.
Compare Cancel, stale preview and Apply in both directions.
Verify the 4 to 2 kg/s case for inherited and overridden mass.
Repeat with active-share changes, blocked output, tuner expiry and save reload.
An unproven timing path blocks that feature.
It cannot be relabelled as a next-event edit.

### SLICE-012 · Propagate global numeric rules and integrate tuning

**After SLICE-007–011 · REQ-02–07 · AC-02–07 · DEC-02–06 · QA-02–06**

Change one type across worlds with partially overridden, inherited and tuned instances.
Verify one affected-set scan, unchanged five rolls, the 700/840 reset case, new spawns and fresh-process equivalence.
Inject failure before the first and during a later refresh.
Demonstrate the [recovery matrix](#failure-and-recovery-matrix), including saved-but-inactive status.
Leave only demonstrably restart-capable global groups pending.
Recheck edit-triggered and tuner-triggered timing together.

### SLICE-013 · Qualify and restore the exact candidate

**After all prior slices · REQ-01–07 · AC-01–07 · DEC-01–07 · QA-01–06**

Independently verify the loaded candidate against the affected checks below.
Reuse unchanged eligible results.
Exercise supported base and expansion cases, mixed pending edits, custom types, repeated load, downgrade copy and restore.
Update sibling player guidance for units, scope, effective times and recovery.
No release claim from a compile, screenshot or helper-only test.

Independent fixture work, localization and read-only version research may proceed together.
SLICE-003 can continue alongside planning for SLICE-004.
SLICE-010 and SLICE-011 must agree on modifier refresh ownership before integrating.
Keep one owner for common write and publication paths.
Revert unfinished work through the existing approval process or withhold the candidate.
Never undo user changes or substitute a new configuration flag to hide a partial feature.

## Failure and recovery matrix

These outcomes apply to every entry point.
Keep the primary cause visible and identify whether disk, running state and colony save actually changed.
If an effect is unknown, stop the affected operation and reconcile before retrying.

| Failure or interruption                                          | Required result                                                                                                  | Proof or recovery                                                                                                                                                                                                                                           |
| ---------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Missing file at first boot                                       | Defaults in memory, no implicit write                                                                            | Create only on explicit Apply using exclusive creation. A competing first writer wins and produces a conflict.                                                                                                                                              |
| Null, duplicate, malformed or unsupported document               | No replacement, migration or automatic reset. Disable unsafe activation and warn about unavailable custom types. | Preserve original bytes. Compare a repaired copy through Reload. If no good running state exists, recover before playing the affected save.                                                                                                                 |
| Invalid draft or failed disk reload                              | Keep prior draft, file and runtime. Show the failing field or read error.                                        | Correct the draft or retry reading. Cancel still discards only this session.                                                                                                                                                                                |
| Source changed before commit                                     | Conflict, no overwrite or live activation                                                                        | Retain proposed edits. Show the disk difference and require an explicit reload choice.                                                                                                                                                                      |
| Denied, locked or full volume during staging                     | Original and running values intact                                                                               | Reopen and verify the original. Remove only known incomplete staging once the original is accounted for.                                                                                                                                                    |
| Replacement raced, threw or process stopped                      | No assumption about which version won                                                                            | Compare destination, staged and displaced digests. Old destination means uncommitted. New destination with verified prior backup means saved. A missing destination or unexpected digest requires explicit reconciliation. Preserve every distinct version. |
| File verified but activation failed                              | Show **Saved · inactive** if the old runtime was recovered. Never silently rewrite the durable intent.           | Offer a verified retry without another write or a controlled restart. Reversing the file is a new confirmed operation against the current revision.                                                                                                         |
| Partial simulation, reentrant save or timer failure              | Prevent a second Apply. Never report the whole group active.                                                     | Reverse only provably reversible effects. If an event escaped or a timer is uncertain, keep play paused, warn against saving and reload a matching known-good copy.                                                                                         |
| Stale object, changed study, changed tuner or mismatched preview | No redirected write, no new job, no mutation of the replacement object                                           | Rebuild preview for the original valid target or close it. Check a replacement in the same cell.                                                                                                                                                            |
| Missing, newer or corrupt individual payload                     | Missing inherits. Invalid or unsupported stays inactive with original payload retained.                          | Compare the raw supported envelope before and after a save. If retention fails, do not overwrite the original save or claim compatibility.                                                                                                                  |
| Colony save fails or an older save finishes late                 | Runtime edit remains dirty. File settings unchanged.                                                             | Retry normal saving. Verify the correct revision after a fresh load. Never credit an earlier revision.                                                                                                                                                      |
| Lost definition, unavailable DLC or downgrade                    | Never silently replace a missing type, enable another mod or resave the only copy                                | Restore compatible definitions and DLL first. Compare a disposable copy. If the set is unavailable, preserve evidence and plan forward recovery.                                                                                                            |

**Recovery rehearsal.**
With controlled copies of A (original), B (candidate) and C (external edit), stop after staging B, after installing B and before runtime publication, and after C replaces B.
Record the three actual digests, running values, next permitted action and resulting file for each.
Restart once more to prove reconciliation is idempotent.
A valid B must never be treated as evidence that the interrupted process already activated it.

## Quality scenarios and verification

| Scenario                          | Stimulus and independent expected observation                                                                                                                                                                                                                                                                                                       |
| --------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| QA-01 · No accidental writes      | Hash an isolated v13 fixture with unknown nested data, nulls, optional fields and ordered entries. Browse every tab, preview each preset, enter an invalid value and cancel. Original bytes, pause state, jobs and runtime effects remain unchanged. A valid edit changes only intended meanings.                                                   |
| QA-02 · Interrupted global commit | Inject an external edit, duplicate key, unsupported version, locked destination, full volume, interruption and failed activation separately. Compare the real destination, displaced original and effective consumers. Account for each version, preserve recoverable data, identify pending versus unknown and show no false success on retry.     |
| QA-03 · One object                | Compare twins against their own rolls. Apply and reset without new chores. Check the Q3 warning and refusal cases. Verify DEC-06 mass and temperature through the emitter, descriptors and unblocked output. Add and expire tuners, change defaults and reload twice. No peer change from an individual edit, duplicate bonus or extra tuner count. |
| QA-04 · Time and persistence      | At a known clock, verify Q5 phase warnings, Cancel and immediate application. Compare Q6 rates, mass, phase and next transition with independent calculations before and after reload. Move, replace, switch colonies and load an older copy. No record follows a coordinate or survives on a replacement.                                          |
| QA-05 · Usability                 | Verify the analysis gate and all three entry points. Run the menu acceptance cases at compact and regular widths. No hidden focus, lost input, click-through, duplicate handler, leaked pause or silent draft loss.                                                                                                                                 |
| QA-06 · Work and stability        | Compare cold open, repeated selections, bulk apply, tuner refresh, save/load and idle play with the same unmodified colony. Record frame stalls, allocations, listener counts, touched objects and retained state. No per-frame file polling, extra world scan per field or increasing handler count. Stop on instability.                          |

**Work model.**
Read and validate in proportion to file size and rule count on explicit actions.
Build lookups once per validated revision where repeated joins justify them.
Preserve semantic order and invalidate on DLC, catalogue, world or revision changes.
A single edit should visit that instance and its active modifiers.
For a global change, scan loaded objects at most once to select affected instances, then update those and their contributions.
Avoid a full scan for each rule.
Measure large catalogues and several worlds before choosing batching.
Never expose a half-published batch to simulation or save.
Bound retained state to the active editor, current revisions and actual records.
Release temporary indexes and listeners on teardown.

**Evidence.**
Use synthetic fixtures, actual temporary files, native deserialization, real game calculations and a disposable colony.
Simulate only true external boundaries such as a failure at a file operation, clock input or destroyed target.
Compare with hand-calculated expectations, a control save and the actual Workshop reader.
Keep short redacted observations of build, scope, field, intended timing, prior and resulting states, failure step and restore outcome.
No personal saves or settings in Git, CI or public reports.

## Build and verification procedure

### Execution boundaries

This is a recipe for a later authorized run.
No game, compilation, test workload or hosted run is required to maintain this document.
The current ONI mod pipeline and `oni-checks.yml` in the plan repository do not build this sibling project.
The sibling's empty SDK project inherits `src/Directory.Build.common.default` and `src/@Shared/Directory.Build.props.shared`.
Targets can edit version data, merge assemblies, install into Dev and produce archives.
Do not start a solution build, release script or ordinary install target to discover what it changes.

**Plan-only check.**
From `oxygen-not-included`, the maintained targeted command is `npm run check:markdown -- -- docs/plans/2026-12-14-customize-geyser-in-game-settings-and-overrides.md`.
This checks documentation only.

**Host protection.**
The previous one-worker dropdown compile was scoped to that build.
Re-establish execution authority and a safe host before any new run.
Inspect indirect writes including generated configuration, versioning, profiles and environment changes.
Obtain exact approval for applicable file edits.
No persistent environment changes.
Keep the Supercooled suite and both named compatibility probes on hosted Windows per `AGENTS.md`.
They cannot qualify Customize Geyser.
Avoid parallel compilation, tests or probes on the affected PC.
Inspect available disk, RAM and commit headroom, isolate a single task, stop on pressure or loss of responsiveness, and investigate before retrying.

### Reproduce the baseline

Use the narrow compile and merge route demonstrated by the earlier local dropdown build as the reference.
These are inspected inputs and proposed checks, not a maintained sibling test command.

1. **Identify.**
   Record the two Git revisions and working diffs, submodule identity, input hashes, actual game build and compiler version.
   The inspected game first-pass DLL SHA-256 starts with `1d90137afe1b61ba`.
   Verify both assemblies and the selected supported DLC against the target installation.
   Compare an equivalently built baseline before qualifying changed code.
   No build over the only local mod.
2. **Isolate.**
   Use a fresh, non-synced local scratch directory outside both repositories, Steam, real game data and Google Drive.
   Separate reference, unmerged, final and evidence directories.
   No reuse of an old temporary directory as a trusted input.
   Use process-local `DOTNET_PROCESSOR_COUNT=1`, no compiler server and no parallel repacking.
   A CPU-count hint is not a memory cap.
3. **Compile inputs.**
   The prior path used SDK 11.0.101 Roslyn `csc.exe`, `NETStandard.Library.Ref` 2.1.0 and direct library compilation with `/noconfig /nostdlib /target:library /parallel- /deterministic /optimize+ /unsafe /nullable:enable /langversion:latest`.
   Define `MERGE`, `ErrorToConsole`, `TRACE`, `NETSTANDARD`, `NETSTANDARD2_1` and `NETSTANDARD2_1_OR_GREATER` for the reference build.
   Use the actual source inventory under `src/CustomizeGeyser`, including `Properties/AssemblyInfo.cs`, plus `Common`'s BootDialog, Helpers and TechHelper and `@Shared/General`'s Attributes, JsonNewtonsoft and BaseSettings as currently linked.
   Include new production files, no tests, backups or generated duplicates.
   Reconcile this list against the actual project on each build.
4. **References.**
   Match the project's two publicized compile-only game references.
   The reference compile used Mono.Cecil 0.11.6 on private scratch copies.
   Preserve event backing-field visibility to avoid ambiguous members.
   Check the output metadata against the unmodified host.
   Do not ship the compile-time reference copies.
   Verify target-framework metadata and both access-check attributes.
   Source `0Harmony`, `Newtonsoft.Json`, `FMODUnity`, UnityEngine, CoreModule, UI, UIModule, IMGUIModule and Unity.TextMeshPro from that same installation.
   Compare final references against the original host binaries.
   Never replace or merge them.
5. **Merge.**
   Use the mod assembly first, then `@Shared/UnityMod-net2.1.dll`, `PeterHanLib/PLibOptions.dll`, `PLibCore.dll` and `PLibUI.dll` in that order.
   The earlier isolated build used NuGet-verified ILRepack 2.0.48 with `/union /ndebug` and a separate output directory.
   The inherited MSBuild task declares 2.0.43.
   Do not mix the two paths.
   Recheck tool provenance and rights.
   Resolve libraries against the game, shared and PLib directories.
   Produce one final `CustomizeGeyser.dll` outside the input directory.
6. **Inspect before staging.**
   Check assembly name and intended version, dependency closure, merged component presence, field and patch sites, and the absence of host assemblies and second PLib copies.
   Compare the output hash with a separately staged copy.
   The prior installed local DLL is a reference, never a required hash for changed source.
   Use approved manifests only.
   Stop on an unexpected version, changed dependency, missing body, extra deployment or unapproved write.
7. **Record and remove.**
   Retain the exact expanded command and tool identities privately with exit status, warnings, candidate digest and targeted result.
   Verify repository diffs, user configuration, enabled-mod list and installation paths remain unchanged outside the approved trial.
   Reconcile evidence before cleaning only owned scratch.

### Verification layers

No maintained dedicated Customize Geyser runner was identified.
The proposed focused checks below specify inputs and pass conditions.
Record the approved runner and actual invocation before relying on them.
Place the proposed sibling harness under `tests/CustomizeGeyser/` outside production compile globs.
Use a serial fixture runner for CHECK-01 and CHECK-02.
Its inputs are a selected case ID and a fresh isolated fixture directory.
Refuse an existing player data directory.
Report expected and observed changed paths, identities and outcomes per case.
Require a nonzero exit on a failed assertion, missing fixture or empty selection.
Use a metadata-only inspector for the static portion of CHECK-03.
Run CHECK-04 through CHECK-08 and the loaded portion of CHECK-03 as supervised retail observations.
For each observation record the start condition, one action, expected next state, actual effect and recovery.
No test-only patch may replace the consumer under observation.
Use the production pure rules and reader directly, real temporary files and an independent fixture interpreter.
Never copy production logic into the expected result.
A new project or test configuration needs exact prior approval.
If there is no approved harness, mark that evidence pending.
Do not invent a passing command.

| Check and scenario      | Setup and observation                                                                                                                                                                                                                                                                                                                            | Rejection example                                                                                                                                  |
| ----------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------------------------------------------------------------------------------------------------- |
| CHECK-01 · QA-01, QA-02 | Synthetic v13 A with unknown nested property, omitted member, explicit null, disabled DLC key and ordered recipes. Round-trip a single 30 to 60 edit through the actual reader. Compare all unaffected paths and sequence order independently. Repeat with omitted, below-default, fixed, inverted and endpoint pairs and the temperature cases. | Null root, duplicate key, 10,001 K, integer overflow or unrelated field loss.                                                                      |
| CHECK-02 · QA-01, QA-02 | Temporary directory on the target volume. Use A/B/C from the recovery rehearsal. Stop between writes, race replacement, deny access and simulate a failed flush via the external I/O boundary.                                                                                                                                                   | Success reported from an exception, overwritten C or missing prior revision.                                                                       |
| CHECK-03 · QA-03, QA-04 | Read managed metadata without starting ONI. Match configuration, six getters, direct readers, timer owner and save hooks on the exact build. Check the merged DLL and compare expected patch targets with runtime registration in the trial.                                                                                                     | A missing or ambiguous field read, wrong overload, duplicate callback or changed serialization order.                                              |
| CHECK-04 · QA-01, QA-05 | Exercise the [menu acceptance cases](#menu-acceptance-cases), 30/45/60 conflict, presets, 100 °C = 373.15 K, +18 °F = +10 K, 1%, 50%, locale decimals and the upper temperature limit.                                                                                                                                                           | An unreachable control, a hidden warning, clipped values, silent change on Escape or two commits from one action.                                  |
| CHECK-05 · QA-03, QA-05 | Record each of two same-type geysers against its own unedited control. Include an unanalysed object, an inactive peer in another world, two tuners and a pressure-blocked case. Check DEC-06, all six override checkboxes and temperature at and beyond the ceiling with and without tuning.                                                     | An unwanted chore, hidden data leak, changed roll, extra tuner count or discrepancy between tooltip and emitter.                                   |
| CHECK-06 · QA-03, QA-04 | At a known lifetime run the shortening, lengthening, phase change, blocked and boundary cases. Observe the first simulation update at or after both deadlines and one subsequent transition.                                                                                                                                                     | Stale timer, duplicate pulse, drift in either shift, missed phase warning or timing-only mass override.                                            |
| CHECK-07 · QA-02–04     | Save and reload twice in fresh processes. Branch with Save As, change one branch, teleport, morph, reset, change type defaults, then try a Workshop-only copy. Include a later opaque payload and an older save with no component.                                                                                                               | Unrequested update to another branch or JSON, lost unsupported data in the new reader or unverified recovery.                                      |
| CHECK-08 · QA-05, QA-06 | Compare the unmodified and candidate DLLs on equivalent small and large catalogues with several worlds. Record opening, idle play, repeated Apply and unload. Measure work at the actual consumer.                                                                                                                                               | Increasing subscriptions or live timers, retained world references, per-frame disk reads, repeated whole-world scans or observed host instability. |

**Oracle discipline.**
Use the accepted arithmetic on controlled inputs.
For fixture timing compare the first eligible simulation tick, not wall-clock seconds.
For native floating-point values compare at the game's stored precision and document any conversion tolerance from the actual representation.
For output observe the configured emitter and independently collected unblocked mass over a known interval.
Account for blocked time and emission quantisation.
Keep an unmodified branch for native timing and work progress.
Verify the first actual output after load, not only the eventual tooltip.

#### Menu acceptance cases

Run CHECK-04 through the actual Local mod entry, Pause and selected-object action on Windows.
Do not mark visual quality verified from the design, source constants or a static screenshot alone.

| Scenario             | Action and acceptance                                                                                                                                                                                                                                                                                                                                                                            |
| -------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Find and choose      | With only the keyboard, find a localized type by name and by ID in a list longer than the viewport. Move focus, cancel and reopen. The original choice survives. Commit once and verify no Researcher job starts. Repeat with a pointer.                                                                                                                                                         |
| Change timing        | Enter 60 s and 25% on a new definition, then 600 s and 10% for its long period and active share. Reopen after saving and check the values. Switch between seconds and cycles without changing precision. Repeat the 30-to-60-second eruption preview in the individual editor.                                                                                                                   |
| Validate and recover | Type a partial decimal, paste a valid percentage in the current locale and try an inverted pair across tabs. Verify focus reaches the error. Correct it without losing other edits. Check the warning for 8,001 K, acceptance of 10,000 K and refusal of 10,001 K.                                                                                                                               |
| Navigate and cancel  | Test Tab, Shift+Tab, arrows, Enter, Space and Escape. Restore focus, position and pause on return. No hidden focused row, unintended hotkey, accidental reset or write. Reopen during dirty, conflict and saved-but-inactive states.                                                                                                                                                             |
| Fit and perception   | Exercise compact 1280 × 720, regular 1920 × 1080, a narrow aspect ratio and 4K where supported. Repeat at the largest supported UI scale, with long translations and a decimal-comma locale. Inspect glyph coverage, text heights, overflow and actual colour pairs in normal, hover, pressed, focused, selected, unavailable and error states. Record dimensions, measured ratios and any gaps. |
| Comprehension        | From the preview alone, identify the affected scope, what will change, when it applies and whether a colony save is still needed. After an unsafe action the player can find the cause and return to the correct field.                                                                                                                                                                          |

### Hosted work and retail trial

If hosted execution is needed, propose the smallest exact workflow and dependency changes first.
A manually dispatched Windows job would require accessible, immutable sibling source including the dropdown and shared submodule, verified private game references, minimal read permissions and a way to identify every actual checkout.
A dispatch on the plan repository cannot see an uncommitted sibling diff.
Never push, upload private inputs or change repository access by implication.
Use the existing pinned reference acquisition only if its authorization, SHA and game build match.
Do not dispatch the Supercooled job as a proxy.
Select one focused job, no matrix or dependency cache, short redacted job summaries and no stored artifact by default.
When transfer is necessary, retain only the approved final mod DLL for the shortest permitted period.
Verify SHA, job conclusion and downloaded digest.
No game DLLs, settings, saves, scratch references or unredacted logs in artifacts.

A hosted compile cannot establish in-game behaviour.
Use an isolated, authorized Windows profile with a disposable colony and settings, outside the live player's root.
Confirm `Util.RootFolder()` actually resolves there.
If isolation is unproven, stop before launch.
Exercise the dropdown baseline, then the candidate alone and finally a separate Workshop compatibility copy.
Record the loaded assembly path privately, digest, game build, DLC, enabled copy, fixture, input, expected and actual readings and resulting save status.
Stop on a mismatch.
Do not change the player's enabled-mod list or load the only copy of a colony.
At handoff identify each check as passed, failed, blocked or unrun with its actual scope.
Reuse unchanged evidence and rerun affected checks after the corresponding repair.

## Rollout, abort and reopening decisions

The maintainer observes an isolated local trial first.
Record the exact candidate, mod list, settings revision and save copy.
Use the actual game's Mods screen to distinguish Local from Workshop.
Show the global versus individual persistence warning before first use.
Check one global edit and one individual edit through restart and reload before wider use.
No automatic changes to the enabled-mod list.

Stop on a lost field, changed peer, hidden discovery, inexplicable phase jump, changed roll, doubled bonus, lost supplies, incompatible save, wrong loaded DLL, unbounded resource growth or failed recovery.
Preserve evidence and originals.
Stop writing to the affected colony.
With the game closed, restore a verified matching set of prior DLL, settings and pre-edit save to a separate trial location and confirm load.
A later Workshop save may strip override data.
A custom type missing from the installed definitions can disappear.
If the matching set is unavailable, preserve the affected files and plan a forward repair.
Never promise that disabling the mod reverses gameplay.

Reopen only affected decisions if a new game build changes timing, serialization or available controls, an independent reader rejects supported settings, the default writer cannot be contained, installed rights or dependencies change, or a proposed shortcut cannot preserve the player's chosen result.
A failed check against a sound requirement calls for repair and rechecking.
A change to accepted gameplay, compatibility, loss or recovery needs an owner decision.
Keep unaffected evidence.
Finish when independent observation supports AC-01 through AC-07 for the exact candidate and the player can recover without reconstructing the design from this conversation.
