# Retired decision on Moono pickup publication evidence

**Superseded on 12 December 2026 for issue #18.**
The current release uses ordinary conflict handling.
The automatic-fallback exception, both proposed publisher contracts and the optional launch helper are retired.
[Current acceptance criteria and review dispositions](2026-12-09-moono-fetch-by-cell-automatic-fallback.md#acceptance-contract)

A registered pickup replacement can bypass Klei's temperature grouping.
The proposed standard-install design required a host record matching the executing replacement, the registry metadata and the effective placement of decision callbacks.
The selected Moono release supplied no documented way to guarantee Klei control before Supercooled starts.
A simulated publisher could exercise the proposed interface but could not establish the player outcome.

The documented workaround is to protect the original save, turn off **Fetch checks by pile**, restart ONI with Supercooled enabled and verify the saved bounds on a copy.
A switch-off failure that can be reproduced is still actionable.
[Issue update](https://github.com/MaksymShostak/oxygen-not-included/issues/18#issuecomment-7636892684)

Reopen automatic fallback only when a released Moono version documents how to leave Klei in control before Supercooled starts and a tester can qualify that pair in game.
The earlier options and evidence are retained in Git at `4d6ae175de2f353de45db43fb0a74eefa2c57838`.
