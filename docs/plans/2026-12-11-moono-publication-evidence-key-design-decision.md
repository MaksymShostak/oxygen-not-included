# Key design decision for Moono pickup publication evidence

**Use the standard mod install for issue 18.**
Read the two ADHD sections for a one-minute comparison, or allow four minutes for the full decision.

**Issue 18 · Slice 002 · Option A selected · 11 December 2026**

**Decision · Option A.**
Keep the standard mod install and consume receipts issued by the publisher from the first publication.
The current integration contract puts that record in the Moono host.
The maintainer also approved recording effective decision-callback placements, including a factory that returns `Check` on an unrelated Harmony target.
[Issue 18](https://github.com/MaksymShostak/oxygen-not-included/issues/18) · [Implementation plan](2026-12-09-moono-fetch-by-cell-automatic-fallback.md#full-range-review-of-ca86186)

## Why the launch path matters

A publication receipt pairs the wrapper that actually executes with the exact registry metadata recorded for it when publication completes.
Harmony 2.4.2 installs a class-unpatch replacement before it publishes the metadata.
Two completed operations can leave a mismatch at startup.
[Class-unpatch sequence](https://github.com/pardeike/Harmony/blob/v2.4.2.0/Harmony/Public/PatchClassProcessor.cs#L209-L224) · [Harmony registry publication](https://github.com/pardeike/Harmony/blob/v2.4.2.0/Harmony/Internal/HarmonySharedState.cs#L129-L140)

| Event                           | Executing wrapper | Registry metadata |
| ------------------------------- | ----------------- | ----------------- |
| The first operation installs A  | A                 | Previous state    |
| The second operation installs B | B                 | Previous state    |
| The second operation publishes  | B                 | B                 |
| The first operation publishes   | B                 | A                 |

Both wrappers now point to the same original in Harmony's lookup.
A late observer can verify only the writes it witnesses.
If Supercooled rebuilds from A's metadata at startup, it can discard a foreign patch that is still active in B.
Moono installs its pickup wrappers before Supercooled's ordinary mod startup, so the first receipt has to come from an earlier point.
[Moono host startup](https://github.com/tigin-backwards/oni-moono/blob/v2026.12.09.02/src/OniMoono.Host/Program.cs#L431-L451) · [Moono pickup patch installation](https://github.com/tigin-backwards/oni-moono/blob/v2026.12.09.02/src/OniMoono.GameTweaks/FetchByCell.cs#L189-L206)

**Verified so far.**
Public `bf41c89` passed the hosted Supercooled suite, both probes, and the required checks against ONI `766861`.
The newer signed `ca86186` remains local after full-range review found unresolved startup and dispatcher authority gaps.
The follow-up safeguards compile and the TRX retention workflow passes static checks.
Both await hosted verification.
[Hosted Windows job](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48787813282/job/149992786227) · [Required checks](https://github.com/MaksymShostak/oxygen-not-included/actions/runs/48787782565/job/149997090480) · [Open findings](2026-12-09-moono-fetch-by-cell-automatic-fallback.md#full-range-review-of-ca86186)

## Option A · Keep the standard mod install

### ADHD quick read

**Keep the current install and launch steps.**

- **Player action** Install Supercooled as usual and launch a compatible Moono build as usual.
- **Dependency** Moono or Harmony supplies a receipt from the first installation.
  Supercooled reads it before modifying either pickup method.
- **Main trade-off** This keeps the current player setup and makes the release depend on a compatible upstream build.
- **Planning estimate** Allow half to one engineering day to specify and check the contract, then two to four engineering days for Supercooled integration and managed verification once a compatible build exists.
  Upstream delivery has no committed date.
- **Decision** Standard install selected.

Ask the publisher for a versioned, read-only record that binds the applied replacement to its completed registration snapshot by original method.
The publisher must cover the outer dispatcher, inner pickup method and later replacements, including clean Moono removal and dependent rebuilds.
Moono sometimes installs a copy without writing a Harmony registry row.
The host must attest those copies explicitly before Supercooled can use them as evidence.
Approve any prototype in a separate repository or any upstream submission as its own scope.
[Moono dependent rebuilds](https://github.com/tigin-backwards/oni-moono/blob/v2026.12.09.02/src/OniMoono.Host/PatchDependents.cs#L247-L284)

## Option B · Allow an opt-in launch helper

### ADHD quick read

**Choose this if an extra player setup step is acceptable.**

- **Player action** Install the helper and configure the Moono launch to use it.
  Keep that launch configuration for sessions using this compatibility path.
- **Dependency** A helper built in this repo starts before Moono and captures the receipt on a qualified Moono build.
- **Main trade-off** This gives Supercooled ownership of the helper and adds a component to install, qualify and support.
- **Planning estimate** Allow one to two engineering days to prove the startup order on the pinned build.
  If the proof passes, allow two to four more for packaging, safeguards, documentation and managed verification.
- **Decision action** Reopen this record before adopting the launch helper.

Use CoreCLR's documented startup hook in the launched Moono process to observe the shipped Harmony assembly before Moono installs its first pickup wrapper.
Use process-local settings and bind the receipt to that runtime and the exact applied replacement.
Qualify the pinned Windows release with the helper present, absent and incompatible.
Validate the helper before starting the game and keep the existing safe refusal when receipt collection is unavailable.
The startup hook runs before the app can handle exceptions, so the prototype must demonstrate a usable launch when the helper fails.
[.NET host startup hook](https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md) · [Moono assembly preload](https://github.com/tigin-backwards/oni-moono/blob/v2026.12.09.02/src/OniMoono.Host/AssemblyPolicy.cs#L175-L191)

## Acceptance for either option

Use observed publication receipts for authority decisions.
Any design that replays existing wrappers needs separate approval.

1. Prove that the executing dispatcher and inner pickup wrapper match completed publications before Supercooled mutates a pre-patched target.
   Exercise the reversed publication order and preserve the foreign patches when authority is ambiguous.
2. Verify all five Supercooled callbacks after installation and after Moono unregisters.
   Reject a wrapper whose grouping transpiler was altered when it was emitted.
3. Use the production game-load gate for both outcomes.
   A clean `Off` session enforces temperature limits, including after clean Moono removal and a correctly published replacement.
   An ambiguous publication withholds enforcement and warns only the affected colony.
   A later proved colony can recover.
4. Sign the repair, obtain a clear full-range Astra Max review, and verify the full suite, both probes and required checks on the exact published SHA.
   Run the suite and probes only on GitHub-hosted Windows.
   [Repository testing policy](../../AGENTS.md)

Keep `Unchecked` refused pending the separate player qualification of cold launch, real deliveries and save reload.
The two options select how to establish startup authority for Slice 002.
[Cold-start and player qualification plan](2026-12-09-moono-fetch-by-cell-automatic-fallback.md#slice-003--complete-automatic-fallback-on-a-normal-cold-start)

**Next action** Review the [publisher contract](2026-12-09-moono-fetch-by-cell-automatic-fallback.md#standard-install-publisher-contract-v2) before coordinating a compatible Moono build.
