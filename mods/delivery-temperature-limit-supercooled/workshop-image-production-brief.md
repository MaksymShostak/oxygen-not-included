# Creating Steam Workshop images and video for Delivery Temperature Limit (Supercooled)

## Recommendation

Show one stock Storage Bin accepting cold Dirt while hot Dirt waits outside.
Then press **Clear** on camera and follow the same hot Dirt into that bin.
Keep five full-size PNG masters and one silent, uncut recording.
Use copies for the square preview, four 16:9 screenshots and a short film.
Use [Capture private Workshop media](../../tools/oni-mod-pipeline/manual/testing-in-the-retail-player.md#capture-private-workshop-media) for commands, evidence checks and recovery.

The PNG names below identify editorial copies.
In the original cold-room take, `scene.png` is the cover and `after.png` is 01.
Each separate rocket or construction take uses its own `after.png` for 03 or 04.
Check the recorded image roles before copying and leave the originals in place.

| Order      | Asset                       | What it must communicate                                                               |
| ---------- | --------------------------- | -------------------------------------------------------------------------------------- |
| Preview    | `Preview.png`               | The mod controls delivery temperature, even when viewed as a small Workshop thumbnail. |
| 1          | Set a safe range            | The controls are native-looking, simple, and attached to a normal Storage Bin.         |
| 2          | Cold delivered, hot outside | The bin has room for the remaining hot Dirt with both limits still visible.            |
| 3          | Rocket Storage Tile         | A stock Storage Tile inside a grounded rocket has temperature controls.                |
| 4          | Construction limit          | The player can set limits in the material picker before placing a blueprint.           |
| Optional 5 | Mod options                 | The two behavior toggles and construction defaults are configurable.                   |

Keep the options image optional and last.
The private rehearsals produced source material only.
Keep saves, recordings, evidence and profile data private and outside the mod package.

## Asset briefs

### Preview: readable at thumbnail size

Capture `cover-source.png` before either haul with the empty bin between two distinct Dirt piles.
Leave room for both piles, the bin and a short title in a square crop.
On a later copy, aim for `512 × 512` and under `1 MB`.
Add a short title such as **TEMPERATURE-SAFE DELIVERIES**.
Distinguish acceptance and rejection with shapes that work without color.
The title and symbols must still be legible when the image is displayed at roughly 200 pixels wide.

Exclude small settings text, version numbers, sandbox tools, notifications and third-party buildings.
Preserve a clean, unannotated master before creating the square crop.

### Screenshot 1: set a safe range

Capture `01-controls.png` while paused beside a small Sleet Wheat growing area or another visibly cold room.

- The empty stock Storage Bin is selected with both piles still outside.
- Only **Dirt** is enabled in its storage filters.
- The mod's temperature controls are open and unobstructed.
- Both committed values read **At least −50 °C** and **Below 5 °C** with no caret or validation message.

**At least** includes the lower bound and **Below** excludes the upper bound.
After whole-Kelvin conversion these inputs admit `[223, 278) K`, excluding 278 K.

Frame the bin, part of the growing area and the complete side screen.
If the controls need emphasis in the final edit, use one small callout.

Suggested caption for 01 · **Set a delivery range on the Storage Bin.**

### Screenshot 2: cold accepted, hot rejected

Match the camera and selected bin from 01 in `02-delivery.png`.
Keep both limits, the stored mass and spare capacity readable.
Hover the remaining reachable Dirt without changing selection so its native item card shows its temperature.
An ambient cell reading, a warning or a pile waiting on the floor cannot establish why delivery stopped.
Verify temperature rejection in the event evidence and keep the filmed comparison after **Clear**.

In the private rehearsal, the first 200 kg deposit measured −19.99 °C.
The remaining pile read 94.9 °C in 02 with 800 kg free.
After **Clear**, that Dirt arrived at 94.86 °C and the bin reached 400 kg.
Use exact numbers only when the corresponding frame and measurement support them.

Suggested caption for 02 · **Cold Dirt stored. Hot Dirt still outside with room to spare.**

### Screenshot 3: rocket Storage Tile

The private `03-rocket.png` used a separate Proto working copy.
It shows a stock Storage Tile filtered to Obsidian in a grounded Spacefarer Module.

- The Storage Tile is selected.
- Its own temperature controls show **At least −50 °C** and **Below 5 °C**.
- Enough of the rocket-interior border and furnishings remain in frame to make the location unmistakable.
- The UI does not cover the Storage Tile itself.

This frame establishes the cabin UI only.
It cannot establish a delivery inside the rocket.

Suggested caption for 03 · **Set limits on a Storage Tile inside a rocket.**

### Screenshot 4: construction-material limit

The private Blueprints frame `04-construction.png` shows **Insulated Tile** with **400 kg Ceramic** in the material-selection panel.
Show **At least −50 °C** and **Below 20 °C** before placement, corresponding to `[223, 293) K`.
Keep the panel open and create no construction site.
This view demonstrates material selection only.

Suggested caption for 04 · **Choose construction limits before placing a blueprint.**

### Optional screenshot 5: current options

Capture this only after the four gameplay images are complete.
Open the running mod's Options dialog with the construction section expanded.
Show the three current labels listed in preflight, with no pending restart or personal paths.
Close without saving.

Do not add a version number to the image.
Recapture whenever labels or layout change.

## Fast, repeatable game setup

The private capture workflow stages a fresh paused cold room on a working copy of the native Blueprints save each time.
There is no saved pre-haul checkpoint to reload.
It captures the cover, 01 and 02 during the same take as `delivery-uncut.mkv`.
Use the following sandbox setup as a manual fallback.

### 1. Preflight at the main menu

1. Set the game to `1920 × 1080` or higher at a 16:9 aspect ratio.
2. Start near `100–110%` interface scale and check that the full side screen is readable.
3. Use English and Celsius.
4. In the Mods menu, enable exactly one copy of **Delivery Temperature Limit (Supercooled)**.
   If both a local-development copy and the subscribed Workshop copy exist, leave one disabled.
5. Disable unrelated UI, storage, capacity, texture, and notification mods for the capture session.
   They can make the screenshots misleading or visually date them.
6. Check the active options in a disposable profile.
   Settings apply across colonies, so a save copy alone cannot isolate changes.
   - Enable **Limit construction material temperatures** for 04.
   - Under **Default range for new construction**, use **At least −50 °C** and **Below 20 °C**.
   - **Warn when temperature limits block delivery** affects the **Lacks Resources** check only.
     Filtering works with either warning setting.
7. Restart after any option changes before recording.

### 2. Create a disposable capture colony

1. Start a new custom **Spaced Out!** game so the same save can produce the rocket-interior screenshot.
2. Choose **No Sweat** mode and enable **Sandbox Mode**.
   The starting asteroid and seed are not important.
3. Enter the colony and pause immediately.
4. Press `Shift+S` when you need to toggle Sandbox Mode.
5. Use the sandbox reveal and dig tools to clear one compact, well-lit staging area.
   Keep the Printing Pod, alerts, rockets, and unrelated machinery outside the frame.

### 3. Build the shared storage test scene

1. While paused in Sandbox Mode, build one stock **Storage Bin** on an accessible floor.
   Set priority 9 and capacity 1,000 kg.
   Start empty with both limits cleared and all storage filters off.
2. For a recognizably cold context, add a short row of Farm Tiles with Sleet Wheat behind or beside it.
   Exclude farm errands, other Dirt consumers and sources, sweepers and competing storage.
3. Leave clear floor space on both sides of the bin for two Dirt piles and make sure a Duplicant can reach everything.
4. Use **Sprinkle** to place two separate 200 kg Dirt piles initially at −20 °C and 95 °C.
   Leave space to hover each without obscuring the side screen.
   Give the hot pile the shorter route if practical.
5. Turn off Sandbox Mode and stay paused.
   For manual retakes only, optionally save a private checkpoint here.

### 4. Capture screenshots 1 and 2

1. Start a silent, continuous recording before the first visible edit.
   Capture the cover and identify both accessible, unreserved piles with native temperature close-ups.
2. Select the bin, enter **Below 5 °C** first, then **At least −50 °C**.
   Commit both fields, release focus, enable Dirt only and capture 01 while paused.
3. Resume ordinary errands at normal speed.
   Track the cold pickup, carrier and matching deposit.
   Confirm the same bin considered and rejected the hot source on temperature grounds while the range applied.
   Either event may happen first.
4. Once both are established, pause with room for the hot pile, hover it and capture 02.
   If a manual take lacks the decision evidence, describe only the visible outcome.
   Waiting longer cannot prove rejection.
5. Move off the pile, visibly press **Clear** and hold the view with both limits disabled.
   Resume and follow that same still-hot Dirt through pickup and deposit into the same bin.
   Hold the final stored mass in frame before stopping.
6. Check event times against the decoded footage from the opening view through both deliveries and **Clear**.
   If access, source identity, capacity or continuity is uncertain, repeat from a fresh setup or manual checkpoint.
   Never adjust the piles during the take.

### 5. Capture the construction screenshot

1. Confirm the construction option was enabled before the last restart.
2. Pause and enable Sandbox Mode again.
3. Open **Build → Base → Insulated Tile** near the cold-room scene.
4. Choose Ceramic or another valid material such as Igneous Rock in the blueprint's material-selection panel.
5. Confirm **At least −50 °C** and **Below 20 °C**.
6. Compose the scene before placing the blueprint, with the full material-selection panel readable.
7. Capture 04, cancel and confirm the construction site count is unchanged.

### 6. Capture the rocket screenshot without launching

1. In Sandbox Mode, reveal and clear the surface of the starting asteroid.
2. Build a Rocket Platform, a compatible engine, and a Spacefarer Module.
   Sandbox construction removes the research and material wait.
3. Select the Spacefarer Module and use **View Interior**.
   A launch is not required.
4. Wait for the camera to settle inside the intended craft.
   Build a stock **Storage Tile** and a few ordinary furnishings.
5. Select the Storage Tile, choose Obsidian as its only material and set **At least −50 °C** and **Below 5 °C**.
6. Check the controls belong to that tile, frame the cabin boundary and furnishings, then capture 03.

If the rocket builder becomes the slowest part of the session, save it as a reusable `Delivery Temperature Limit - Workshop Images - Rocket` checkpoint for future recaptures.

## Delivery film

Use the following timings to find the demonstration in the private 1920 × 1080 reference take on build 766861.
They are presentation timestamps from the first frame of the original silent FFV1 recording.
Measure them again for each retake.

| Elapsed time    | What to keep in view                                                              |
| --------------- | --------------------------------------------------------------------------------- |
| 0.000 s         | Empty bin between the two piles.                                                  |
| 4.705 s         | Both final limits are visible after the intermediate edit.                        |
| 16.434–18.736 s | Cold pickup and deposit. The bin goes from 0 to 200 kg.                           |
| 18.786–22.273 s | The native Dirt card shows 200 kg at 94.9 °C while the bin still has 800 kg free. |
| 22.307 s        | Both fields go blank after **Clear**. The bin still holds 200 kg.                 |
| 24.976–26.878 s | The formerly rejected pile is picked up and the bin reaches 400 kg.               |
| 28.864 s        | Last frame of the uncut source.                                                   |

Use the storage readout for the mass in the bin and the Dirt card for the temperature of the remaining pile.
The game recorded the hot refusal earlier than the hover.
The footage shows its effect and the reversal.
There is a 350 ms gap in the opening transition, so use the frame timestamps when cutting.

## Capture and export rules

- Preserve the original PNGs, complete silent MKV and linked event times unchanged and private.
  Verify full playback and compare the framing, filter and committed controls on an independent repeat.
  Repeat against the intended listing build before preparing public copies.
- On a separate edit, aim for roughly 15 seconds if legible.
  Use visible cuts only during idle waits.
  Preserve each pickup, transfer, deposit and **Clear** continuously at normal speed in order from one take.
  Keep the connection between **Clear** and delivery visible even if the edit runs longer.
- Add at most one short caption and one restrained cue to an image copy.
  Never replace tooltip text or paint in a temperature.
- For manual captures, use `F12` for Steam screenshots when the Steam overlay is active.
  Check the saved image immediately after the first shot before staging the remaining scenes.
- Use Screenshot Mode (`Alt+S`) only for the cover and turn it off for the UI shots.
- Avoid `F3` in the evidence shots.
  Read the debris temperature from the item's own tooltip or selection panel.
- Keep badges, tutorials, sandbox controls, alerts, overlapping tooltips and the cursor clear of the subject.
- Keep all essential text comfortably inside the frame so Steam's responsive page layout cannot crowd it.
- Keep an unannotated 16:9 master for every image.
  Export carousel copies as high-quality JPEGs at approximately `85–90%` quality.
  Keep each derivative, including the square PNG, below 1,000,000 bytes.
- Check every final image at both full size and thumbnail size.
  If the key point is not obvious within two seconds, simplify the crop or caption.
- Do not show third-party buildings, extreme storage capacities, development tools, or stale mod versions.

### Suggested filenames for later exports

```text
Preview.png
steam-workshop-01-temperature-range-controls.jpg
steam-workshop-02-temperature-filtering-proof.jpg
steam-workshop-03-rocket-storage-tile-support.jpg
steam-workshop-04-construction-material-limits.jpg
steam-workshop-05-mod-options.jpg                      # optional
```

The repository's Workshop pipeline uses `Preview.png` as the listing preview.
Carousel images are managed separately through the Workshop item's owner controls.
Private capture authorizes no upload or preview replacement.

## Upload order and final checks

Use this checklist for a separately authorized release.

- [ ] `Preview.png` is square, readable when small, and under `1 MB`.
- [ ] Screenshot 1 teaches where and how to set the range.
- [ ] Screenshot 2 shows the hot pile's own reading, spare capacity and both limits on the same bin as 01.
- [ ] The event evidence confirms rejection and the uncut film shows both deliveries with **Clear** between them.
- [ ] Screenshot 3 unmistakably shows a Storage Tile inside a rocket interior.
- [ ] Screenshot 4 shows the construction range in the material-selection panel before blueprint placement.
- [ ] All featured buildings and UI elements come from the base game, DLC, or this mod only.
- [ ] All labels match the currently released build.
- [ ] All captures are free of sandbox tools, unrelated UI, alerts, oversized captions and stale version numbers.
- [ ] Each carousel file is 16:9, sharp at full size, and under `1 MB`.
- [ ] Order the carousel by controls, delivery, rocket Storage Tile, construction and optional settings.

## Evidence used to keep this guide current

- The configured Workshop preview asset is defined in [`oni-mod-pipeline.toml`](oni-mod-pipeline.toml).
- [English labels](Source/DeliveryTemperatureLimitStrings.cs), [options dialog](Source/Options/DeliveryTemperatureOptionsDialog.cs) and [options](Source/DeliveryTemperatureLimitOptions.cs) describe the settings.
- The [presenter](Source/TemperatureLimitUserInterface/TemperatureLimitPresenter.cs) and [target](Source/TemperatureLimitedDeliveryTargets/TemperatureLimit.cs) define the temperature bounds.
- Storage Tile support is explicit in [`TemperatureLimitedDeliveryTargetPrefabConfigurator.cs`](Source/TemperatureLimitedDeliveryTargets/TemperatureLimitedDeliveryTargetPrefabConfigurator.cs).
- Construction controls are integrated with the material-selection panel in [`ConstructionMaterialTemperatureLimit.cs`](Source/TemperatureLimitedDeliveryTargets/ConstructionMaterialTemperatureLimit.cs).
- Steam's image-preview limits are documented by Valve's [ISteamUGC API](https://partner.steamgames.com/doc/api/isteamugc).
- Sandbox and shortcut behavior can be checked against the ONI Wiki's [game settings](https://oxygennotincluded.wiki.gg/wiki/Game_Settings) and [controls](https://oxygennotincluded.wiki.gg/wiki/Controls) references.
- Scene-specific context is documented on the ONI Wiki's [Sleet Wheat](https://oxygennotincluded.wiki.gg/wiki/Sleet_Wheat) and [Storage Tile](https://oxygennotincluded.wiki.gg/wiki/Storage_Tile) pages.
