# Oxygen Not Included mods

Source, translations and development tooling for **Delivery Temperature Limit (Supercooled)**, a maintained continuation of Delivery Temperature Limit.
The mod lets you set minimum and maximum temperatures for deliveries to storage and buildings, with optional limits for construction materials.

## Explore the mod

[View Delivery Temperature Limit (Supercooled) on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3759075866).

- [Set a temperature range for deliveries](mods/delivery-temperature-limit-supercooled/README.md#what-it-does) or [enable limits for construction materials](mods/delivery-temperature-limit-supercooled/README.md#mod-options).
- [Check game compatibility and available languages](mods/delivery-temperature-limit-supercooled/README.md#compatibility--localisation).
- [Protect your save if delivery temperature limits are off](SUPPORT.md#delivery-temperature-limits-are-off), including the workaround for **Moono Tweaks**.
- [Troubleshoot a Windows crash when quitting ONI](SUPPORT.md#oni-crashes-on-exit-on-windows).
- [Report a bug](https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-bug.yml)
- [Suggest a feature](https://github.com/MaksymShostak/oxygen-not-included/issues/new?template=temperature-limit-feature.yml)
- [Create a local diagnostic report and decide what to share](SUPPORT.md#fastest-reporting-path).

## Contribute

- [Contribution guidelines](CONTRIBUTING.md)
- [Translate the mod](mods/delivery-temperature-limit-supercooled/translator-handbook.md)
- [Translation template](mods/delivery-temperature-limit-supercooled/translations/delivery_temperature_limit.pot) and [language catalogs](mods/delivery-temperature-limit-supercooled/translations)

## Develop and release

ONI Mod Pipeline is the supported command-line workflow for validating, building, testing, installing and preparing this mod for manual Workshop upload.
Choose the guide for the step you are working on.

| Task                                   | Guide                                                                                        |
| -------------------------------------- | -------------------------------------------------------------------------------------------- |
| Configure a checkout                   | [Getting started](tools/oni-mod-pipeline/manual/setting-up-a-checkout.md)                    |
| Build, test and install changes        | [Developing ONI mods](tools/oni-mod-pipeline/manual/building-testing-and-installing-mods.md) |
| Prepare an immutable release candidate | [Preparing ONI mod releases](tools/oni-mod-pipeline/manual/preparing-releases.md)            |
| Define a mod's pipeline inputs         | [Profile reference](tools/oni-mod-pipeline/manual/profile-reference.md)                      |
| Resolve a diagnostic                   | [Troubleshooting](tools/oni-mod-pipeline/manual/troubleshooting.md)                          |

[ONI mod development workflow](tools/oni-mod-pipeline/manual/development-and-release-workflow.md) explains the command lifecycle and exact-artifact discipline.
The pipeline stops at `ready-for-upload`; a human performs the authenticated Publish action.

## Licence and attribution

See [LICENSE](LICENSE) for the repository's licensing terms and the [mod credits](mods/delivery-temperature-limit-supercooled/README.md#credits) for its predecessors.
Delivery Temperature Limit (Supercooled) is a community mod and is not affiliated with, sponsored by, or endorsed by Klei Entertainment.
