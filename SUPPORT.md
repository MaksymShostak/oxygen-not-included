# Support

For help with Delivery Temperature Limit (Supercooled), choose what you saw.

- [Delivery temperature limits are off](#delivery-temperature-limits-are-off)
- [Temperature controls are unavailable](#temperature-controls-are-unavailable)
- [A Duplicant skips a pile or makes no delivery](#a-duplicant-skips-a-pile-or-makes-no-delivery)
- [ONI crashes on exit on Windows](#oni-crashes-on-exit-on-windows)
- [Report a Supercooled bug](#fastest-reporting-path)

For general Oxygen Not Included problems, see [Klei's support resources](https://support.klei.com/hc/en-us/sections/360006123791-Oxygen-Not-Included).

## Delivery temperature limits are off

**Keep your original save.**
This warning means Supercooled cannot enforce your limits.
Saving over the original while limits are off can erase the temperatures you set on buildings.
Select **Back to main menu** if offered, then make a copy of your colony save.
If you already saved over the original, copy a manual save or autosave from before the warning.

### If you use Moono Tweaks

**Fetch checks by pile** changes how ONI chooses pickups.
Supercooled leaves Moono's setting alone, so you need to switch it off yourself.

1. In **Moono Tweaks**, turn off **Fetch checks by pile** (`fetch-by-cell`).
   Leave Supercooled enabled.
2. Quit ONI completely and restart it.
3. Load the copy.
   If the warning returns, stop before saving.
   Otherwise, select a building where you previously set limits and check **At least** and **Below**.

I tested the [Moono workaround](https://github.com/MaksymShostak/oxygen-not-included/issues/18) on ONI build `766861` with Moono `v2026.12.09.02`.
With the tweak off, a Duplicant passed a nearer pile of hot Ceramic and delivered cooler Ceramic to the bin.
The same limits and delivery behaviour held after reloading the copy.

Other mods can also change how Duplicants choose materials.
If you do not use Moono or the warning persists after restarting with the tweak off, [report the problem](#fastest-reporting-path).
Include your ONI build, mod versions and whether the warning appeared at startup or when loading a colony.

## Temperature controls are unavailable

If you see only **Delivery Temperature Limit controls are unavailable**, your existing limits are unchanged.
Restart ONI before trying to edit them again.

## A Duplicant skips a pile or makes no delivery

Select the destination and check the range in its side screen.
**At least** includes the temperature you enter.
**Below** excludes it.
For example, a bin set to **At least 250 K** and **Below 295 K** accepts Ceramic at 250 K and rejects it at 295 K, even if the hotter pile is closer.

- Leave one field blank to set just a minimum or maximum.
  If both fields have the same value, no material can qualify.
- To test the range on a copy, select **Clear** and check whether the same material can now reach the building.
- **Warn when temperature limits block delivery** changes the **Lacks Resources** warning.
  Turning it off leaves delivery filtering active.

## Fastest reporting path

1. In Oxygen Not Included, open **Mods → Delivery Temperature Limit → Options** and select **Report a bug…**.
2. Leave **Include game log (optional)** unchecked for a standard report.
   Select it only if recent game logs would help explain the failure.
3. Select **Continue to GitHub**.
   This creates a fresh local report and sends its summary to GitHub to prefill the bug form.
4. Review the form and describe what happened.
   To share the full JSON file, open it, check its contents and attach it yourself.

To inspect a report before opening GitHub, expand **Advanced troubleshooting** and select **Create local report**.
The same section lets you **Open report folder** or **Copy last report summary**.

If the mod fails before Options opens, follow [If the reporter cannot run](#if-the-reporter-cannot-run).

## Standard versus extended reports

A **standard report** is the default.
It collects the structured mod, game, settings, compatibility, and diagnostic facts listed below.
It does not locate or read `Player.log`.

Select **Include game log (optional)** before creating the report when a failure needs recent game logs.
This extended report adds a bounded excerpt of `Player.log` to the structured facts.
The report status and issue summary say when the saved excerpt was shortened.

The extended report reads at most the most recent 6 MiB of raw log data, replaces known user-profile, ONI-data, and installation-root path prefixes on a best-effort basis, and keeps the complete JSON below 12 MiB.
`Player.log` contains output from the game and other mods, so automatic redaction cannot guarantee removal of every sensitive value.
Review the extended report before attaching it.

## What is collected

A standard report includes:

- a new random report ID and UTC generation time;
- the ONI build, branch, game and Unity versions, platform, process architecture, locale, and active DLC identifiers - or an explicit unavailable state when DLC discovery fails;
- this mod's static ID, title, package and assembly versions, and current Temperature Limit settings together with the selected temperature unit;
- the already-verified runtime patch plan and FastTrack compatibility state;
- sanitized active-mod titles, static IDs, declared versions, assembly names and versions, load order, and source kind, with no mod paths;
- bounded Temperature Limit diagnostic codes, severity, timestamps, repeat counts, sanitized messages, and sanitized exception details; and
- explicit information about facts that were included, unavailable, excluded, redacted, or truncated.

The report retains at most 512 active mods, 128 distinct diagnostics, and 2,048 characters per diagnostic message.
Any omitted or shortened data is disclosed in the report.

## What is not collected

The standard report does not collect:

- absolute paths;
- user or account names;
- Steam user IDs;
- IP addresses or other network information;
- environment variables;
- save files or save metadata;
- screenshots or crash dumps;
- full game logs, including `Player.log`; or
- other mods' configuration contents.

The reporter does not contain an uploader or telemetry client.
Its only network-adjacent action is asking the operating system to open the fixed GitHub bug-form URL in your browser.

## If the reporter cannot run

If the mod does not load far enough to show its options, open the [Temperature Limit bug form directly](https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml).
Describe the shortest reproduction and expected behavior.
Attach the current `Player.log` if it is available; the form deliberately keeps attachments optional for startup failures.

Klei maintains current platform-specific instructions in [Logs and Useful Information for Bug Reports](https://support.klei.com/hc/en-us/articles/360029555392-Logs-and-Useful-Information-for-Bug-Reports).

## Before restarting after a crash

**Copy `Player.log` before relaunching ONI** so the next session does not replace the crash details.
On Windows, paste `%APPDATA%\..\LocalLow\Klei\Oxygen Not Included` into File Explorer's address bar.
See [Klei's log locations](https://support.klei.com/hc/en-us/articles/360029555392-Logs-and-Useful-Information-for-Bug-Reports) for other platforms.

### ONI crashes on exit on Windows

If Windows reports a crash only after you select **Quit**, [save the log before restarting](#before-restarting-after-a-crash).
I reproduced one such crash on ONI build `766861` at the main menu with all mods disabled and no colony loaded.
Unity documents a [Windows shutdown crash after an accessibility tool interacts with the game](https://unity.com/releases/editor/whats-new/6000.3.21f1) under `UUM-146676`.

The timing alone cannot identify the cause.
When reporting a crash, say whether it happened while loading, playing, saving or quitting, and whether you saw a Supercooled warning first.
If the crash appears related to Supercooled, [open a bug report](#fastest-reporting-path) and review the log for private information before attaching it.

## Public attachment privacy

GitHub issues and their attachments in this repository are public.
Open every generated report, log, image, or archive and remove anything you do not want to publish before uploading it.

Extended reports can contain arbitrary text written by ONI or other mods even after best-effort path redaction.
Local report files are never submitted, synchronized, or deleted by the mod; you decide whether to attach or remove them.
