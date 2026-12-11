#nullable enable

using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using System.Threading;
using UnityEngine;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Verifies the complete selected runtime contract before applying any
    /// selected patch, then owns exact-method rollback and game-load authority.
    /// </summary>
    internal static class DeliveryTemperatureRuntimePatchInstaller
    {
        internal const string HarmonyOwner =
            "MaksymShostak.DeliveryTemperatureLimit";

        private static readonly object InstallationSynchronization = new object();

        private static readonly RuntimeCapabilityId
            GameSessionLifecycleCapabilityId =
                new RuntimeCapabilityId("game-session-lifecycle");
        private static readonly RuntimeCapabilityId
            WorldParentTopologyCapabilityId =
                new RuntimeCapabilityId("world-parent-topology");
        private static readonly RuntimeCapabilityId
            AuthoritativeFetchTemperatureEligibilityCapabilityId =
                new RuntimeCapabilityId(
                    "authoritative-fetch-temperature-eligibility");

        private static readonly RuntimePatchGroupId
            GameSessionLifecyclePatchGroupId =
                new RuntimePatchGroupId("game-session-lifecycle");
        private static readonly RuntimePatchGroupId
            WorldParentTopologyPatchGroupId =
                new RuntimePatchGroupId("world-parent-topology");
        private static readonly RuntimePatchGroupId
            KleiAuthoritativeFetchTemperatureEligibilityPatchGroupId =
                new RuntimePatchGroupId(
                    "klei-authoritative-fetch-temperature-eligibility");
        private static readonly RuntimePatchGroupId
            KleiWorldInventoryTemperaturePublicationPatchGroupId =
                new RuntimePatchGroupId(
                    "klei-world-inventory-temperature-publication");
        private static readonly RuntimePatchGroupId
            TemperatureStatusAvailabilityPatchGroupId =
                new RuntimePatchGroupId("temperature-status-availability");
        private static readonly RuntimePatchGroupId
            KleiPickupTemperatureGroupingPatchGroupId =
                new RuntimePatchGroupId("klei-pickup-temperature-grouping");
        private static readonly RuntimePatchGroupId
            KleiDirectDeliveryEligibilityPatchGroupId =
                new RuntimePatchGroupId("klei-direct-delivery-eligibility");

        private static RuntimePatchInstallerState runtimeInstallerState =
            RuntimePatchInstallerState.NotStarted;
        private static bool topologyIndependentPatchesInstalled;
        private static DeliveryTemperatureRuntimePatchPlan? installedPatchPlan;
        private static Harmony? installedHarmony;
        private static HarmonyPublication? installedMoonoComparerPublication;
        private static MoonoPickupPublicationReceipts? installedMoonoReceipts;
        private static bool recheckAbsentMoonoPrefix;
        private static HarmonyPublication? installedInnerPickupPublication;
        private static Patch[]? installedDispatcherTranspilers;
        private static WeakReference<Game>? mostRecentlyEvaluatedGameLoad;
        private static bool mostRecentGameLoadWasAuthorized;

        internal static SupportRuntimeSnapshot CaptureSupportReportSnapshot()
        {
            lock (InstallationSynchronization)
            {
                string installationState = runtimeInstallerState.ToString();
                return installedPatchPlan != null
                    ? installedPatchPlan.CreateSupportReportSnapshot(
                        installationState)
                    : SupportRuntimeSnapshot.Unavailable(
                        installationState,
                        "No verified runtime patch plan was published.");
            }
        }

        internal static void InstallLoadedModTopologyIndependentPatches(
            Harmony harmony)
        {
            ValidateHarmonyOwner(harmony);
            lock (InstallationSynchronization)
            {
                if (topologyIndependentPatchesInstalled)
                {
                    return;
                }

                HarmonyPatchContractBindingVerifier.VerifiedBindings
                    preparedPatches =
                    PrepareLoadedModTopologyIndependentPatches();
                MoonoPickupPublicationReceipts? receipts = MoonoPickupPublicationReceipts.Find(null, out bool moonoHostDetected);
                ApplyPreparedPatchesWithExactRollback(
                    harmony,
                    preparedPatches,
                    receipts: receipts,
                    moonoHostDetected: moonoHostDetected);
                topologyIndependentPatchesInstalled = true;
            }
        }

        internal static void InstallLoadedModTopologyDependentPatches(
            Harmony harmony,
            IReadOnlyList<KMod.Mod> loadedMods)
        {
            ValidateHarmonyOwner(harmony);
            if (loadedMods == null)
            {
                throw new ArgumentNullException(nameof(loadedMods));
            }

            lock (InstallationSynchronization)
            {
                switch (runtimeInstallerState)
                {
                    case RuntimePatchInstallerState.Installed:
                        return;
                    case RuntimePatchInstallerState.Verifying:
                        throw new InvalidOperationException(
                            "Delivery Temperature Limit runtime patch installation " +
                            "re-entered while verification was in progress.");
                    case RuntimePatchInstallerState.Failed:
                        throw new InvalidOperationException(
                            "Delivery Temperature Limit runtime patch installation " +
                            "previously failed and cannot be retried against a " +
                            "partially initialized process.");
                    case RuntimePatchInstallerState.NotStarted:
                        runtimeInstallerState =
                            RuntimePatchInstallerState.Verifying;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(
                            nameof(runtimeInstallerState),
                            runtimeInstallerState,
                            "Unknown runtime patch installer state.");
                }

                try
                {
                    HarmonyRegistrySnapshot startupRegistry = CaptureHarmonyRegistry();
                    IReadOnlyList<ActiveHarmonyPrefixDescriptor> startupActivePrefixes = startupRegistry.ActivePrefixes;
                    LoadedModInspectionContext loadedModInspectionContext =
                        CreateLoadedModInspectionContext(
                            loadedMods,
                            startupActivePrefixes);
                    var declaredIntegrationCatalog =
                        new DeclaredModIntegrationCatalog(new[]
                        {
                            FastTrackRuntimeAuthorityIntegrationInspector
                                .DeclaredIntegrationDescriptor
                        });
                    var fastTrackRuntimeAuthorityInspector =
                        new FastTrackRuntimeAuthorityIntegrationInspector(
                            new FastTrackCompatibilityInspector(
                                new FastTrackAssemblyFileIdentityReader(),
                                FastTrackSupportedAssemblyBuildCatalog.Declared),
                            new FastTrackRuntimeAuthorityContributionBuilder());
                    DeclaredIntegrationPreparationResult
                        declaredIntegrationPreparation =
                            DeclaredExternalModIntegrationPreparation.Prepare(
                                declaredIntegrationCatalog,
                                loadedModInspectionContext,
                                new IRuntimeAuthorityIntegrationInspector[]
                                {
                                    fastTrackRuntimeAuthorityInspector
                                },
                                Array.Empty<
                                    IAdditiveInteroperabilityInspector>());
                    IReadOnlyList<RuntimeCapabilityDefinition>
                        runtimeCapabilityDefinitions =
                            CreateRuntimeCapabilityDefinitions(loadedModInspectionContext);
                    RuntimePatchCapabilitySelection capabilitySelection =
                        RuntimePatchCapabilitySelector.Select(
                            runtimeCapabilityDefinitions,
                            declaredIntegrationPreparation
                                .RuntimeAuthorityContributions,
                            declaredIntegrationPreparation
                                .ExternalModIntegrationOutcomes);
                    DeliveryTemperatureRuntimePatchPlan patchPlan =
                        DeliveryTemperatureRuntimePatchPlan.Create(
                            DeliveryTemperatureLimitOptions.Instance
                                .CheckTemperatureForStatusItems,
                            capabilitySelection);

                    HarmonyRegistryBoundary startupBoundary = ResolveRegistryBoundary() ??
                        throw new HarmonyPatchContractViolationException(
                            "Delivery Temperature Limit cannot establish safe Harmony rollback before patching.");
                    VerifiedYieldingPrefix? yieldingPrefix = patchPlan.AuthorityRequirements
                        .Select(requirement => requirement.VerifiedYieldingPrefix)
                        .SingleOrDefault(prefix => prefix != null);
                    MoonoPickupPublicationReceipts? receipts = MoonoPickupPublicationReceipts.Find(
                        yieldingPrefix?.Registration.PrefixMethod.Module.Assembly, out bool moonoHostDetected);
                    if (yieldingPrefix != null && receipts?.IsFor(startupBoundary.State) != true)
                        throw new HarmonyPatchContractViolationException(
                            "The Moono pickup fallback requires publication receipts from a compatible Moono host before registration.");

                    lock (startupBoundary.Mutation)
                    lock (startupBoundary.State)
                    lock (startupBoundary.Detours)
                    {
                        // Selection may have taken time. Verify and install against
                        // a fresh snapshot while the same Harmony monitors are held.
                        startupRegistry = ReadHarmonyRegistry(includeOtherKinds: yieldingPrefix != null, discoverMoono: true,
                            startupBoundary, yieldingPrefix: yieldingPrefix, receipts: receipts);
                        startupActivePrefixes = startupRegistry.ActivePrefixes;
                        Patch[]? dispatcherTranspilers = moonoHostDetected ? ReadDispatcherTranspilers(startupBoundary) : null;
                        RequireVerifiedDirectPickupPublication(patchPlan, startupRegistry, startupBoundary, receipts);
                        patchPlan.VerifySelectedAuthority(startupActivePrefixes, registry: startupRegistry);
                        HarmonyPatchContractBindingVerifier.VerifiedBindings preparedPatches = PrepareSelectedRuntimePatches(patchPlan);
                        bool verifyAbsence = yieldingPrefix == null && moonoHostDetected;
                        if (verifyAbsence)
                            RequireAttestedMoonoPickupBeforeInstallation(startupBoundary, receipts);

                        HarmonyPublication? comparerPublication = null;
                        HarmonyPublication? innerPublication = null;
                        System.Action<IReadOnlyDictionary<MethodBase, HarmonyPublication?>>? verifyInstallation = null;
                        if (yieldingPrefix != null)
                        {
                            verifyInstallation = publications =>
                            {
                                MethodBase comparer = KleiPickupTemperatureGroupingPatches.ResolvePickupComparerIncludingPriorityCompareTarget();
                                publications.TryGetValue(comparer, out comparerPublication);
                                HarmonyRegistrySnapshot installedRegistry = ReadHarmonyRegistry(
                                    includeOtherKinds: true, discoverMoono: false, startupBoundary,
                                    verifyPickupPublications: true, comparerPublication, yieldingPrefix, receipts);
                                RequireDispatcherTranspilers(startupBoundary, dispatcherTranspilers);
                                RequireVerifiedDirectPickupPublication(patchPlan, installedRegistry, startupBoundary, receipts);
                                patchPlan.VerifySelectedAuthority(installedRegistry.ActivePrefixes,
                                    RuntimeAuthorityVerificationStage.AfterInstallation, installedRegistry);
                                if (installedRegistry.ActivePrefixes.Any(prefix => prefix.IsSameRegistration(yieldingPrefix.Registration)))
                                {
                                    DeliveryTemperatureSupportReporter.Record(
                                        "DTL-MOONO-FETCH-BY-CELL-YIELDED",
                                        SupportDiagnosticSeverity.Information,
                                        "Moono yielded FetchablesByPrefabId.UpdatePickups to Klei and temperature grouping.",
                                        mirrorToPlayerLog: false);
                                }
                            };
                        }
                        else if (verifyAbsence)
                        {
                            verifyInstallation = publications =>
                            {
                                MethodBase inner = KleiPickupTemperatureGroupingPatches.ResolveFetchablesByPrefabIdUpdatePickupsTarget();
                                publications.TryGetValue(inner, out innerPublication);
                                if (!HasAttestedInnerPickup(startupBoundary, receipts, innerPublication))
                                    throw new HarmonyPatchContractViolationException("Could not confirm the inner pickup publication after installation.");
                                RequireOrdinaryMoonoPickupRoute(startupBoundary, receipts);
                                RequireDispatcherTranspilers(startupBoundary, dispatcherTranspilers);
                                HarmonyRegistrySnapshot installedRegistry = ReadHarmonyRegistry(
                                    includeOtherKinds: receipts != null, discoverMoono: false, startupBoundary);
                                RequireVerifiedDirectPickupPublication(patchPlan, installedRegistry, startupBoundary, receipts);
                                if (receipts != null)
                                {
                                    HarmonyPatchContractBinding? comparer = patchPlan.OrderedPatchBindings.FirstOrDefault(IsKleiComparerBinding);
                                    if (comparer != null)
                                        publications.TryGetValue(comparer.TargetMethod, out comparerPublication);
                                    VerifyInstalledPickupAfterMoonoAbsence(patchPlan, installedRegistry, startupBoundary, receipts, comparerPublication);
                                }
                                patchPlan.VerifySelectedAuthority(installedRegistry.ActivePrefixes,
                                    RuntimeAuthorityVerificationStage.AfterInstallation, installedRegistry);
                            };
                        }
                        ApplyPreparedPatchesWithExactRollback(harmony, preparedPatches, verifyInstallation, receipts, moonoHostDetected);
                        installedPatchPlan = patchPlan;
                        installedHarmony = harmony;
                        installedMoonoComparerPublication = comparerPublication;
                        installedMoonoReceipts = receipts;
                        recheckAbsentMoonoPrefix = verifyAbsence;
                        installedInnerPickupPublication = innerPublication;
                        installedDispatcherTranspilers = dispatcherTranspilers;
                        mostRecentlyEvaluatedGameLoad = null;
                        runtimeInstallerState = RuntimePatchInstallerState.Installed;
                    }

                    if (patchPlan.StatusCompatibilityDiagnostic != null)
                    {
                        DeliveryTemperatureSupportReporter.Record(
                            "DTL-STATUS-COMPATIBILITY-DEGRADED",
                            SupportDiagnosticSeverity.Error,
                            "Delivery Temperature Limit: " +
                            patchPlan.StatusCompatibilityDiagnostic);
                    }
                }
                catch
                {
                    installedPatchPlan = null;
                    installedHarmony = null;
                    installedMoonoComparerPublication = null;
                    installedMoonoReceipts = null;
                    mostRecentlyEvaluatedGameLoad = null;
                    runtimeInstallerState = RuntimePatchInstallerState.Failed;
                    throw;
                }
            }
        }

        internal static bool TryStartAuthorizedGameSession(Game game)
        {
            if (game == null)
            {
                return false;
            }

            lock (InstallationSynchronization)
            {
                if (mostRecentlyEvaluatedGameLoad != null &&
                    mostRecentlyEvaluatedGameLoad.TryGetTarget(
                        out Game? evaluatedGame) &&
                    ReferenceEquals(evaluatedGame, game))
                {
                    return mostRecentGameLoadWasAuthorized;
                }

                DeliveryTemperatureRuntimePatchPlan patchPlan =
                    installedPatchPlan ??
                    throw new InvalidOperationException(
                        "Game-load authority was requested before the runtime " +
                        "patch plan was installed.");
                if (runtimeInstallerState != RuntimePatchInstallerState.Installed ||
                    installedHarmony == null)
                {
                    throw new InvalidOperationException(
                        "Game-load authority was requested from an incomplete " +
                        "runtime patch installation.");
                }

                return AuthorizeAndStartGameSession(game, patchPlan, game.GetInstanceID, installedMoonoComparerPublication,
                    installedMoonoReceipts, recheckAbsentMoonoPrefix, installedInnerPickupPublication, installedDispatcherTranspilers);
            }
        }

        private static bool AuthorizeAndStartGameSession(
            Game game, DeliveryTemperatureRuntimePatchPlan patchPlan, Func<int> getGameInstanceId,
            HarmonyPublication? comparerPublication, MoonoPickupPublicationReceipts? receipts,
            bool verifyAbsence, HarmonyPublication? innerPublication, Patch[]? dispatcherTranspilers)
        {
            VerifiedYieldingPrefix? yieldingPrefix = patchPlan.AuthorityRequirements
                .Select(requirement => requirement.VerifiedYieldingPrefix).SingleOrDefault(prefix => prefix != null);
            bool verifyMoono = yieldingPrefix != null || verifyAbsence;
            HarmonyRegistryBoundary? boundary = verifyMoono ? ResolveRegistryBoundary() : null;
            HarmonyPatchContractViolationException? refusal = null;
            bool authorized;
            if (boundary != null)
            {
                lock (boundary.Mutation)
                lock (boundary.State)
                lock (boundary.Detours)
                    authorized = AuthorizeAndStart();
            }
            else
                authorized = AuthorizeAndStart();

            if (refusal != null)
                ReportGameLoadRefusal(game, refusal);
            return authorized;

            bool AuthorizeAndStart()
            {
                try
                {
                    VerifyGameLoadEvidence(verifyMoono, () =>
                    {
                        if (verifyMoono && (boundary == null ||
                            (yieldingPrefix != null && receipts?.IsFor(boundary.State) != true)))
                            throw new HarmonyPatchContractViolationException(
                                "Could not verify the Moono publisher's pickup receipts during game load.");
                        if (verifyAbsence && !HasAttestedInnerPickup(boundary!, receipts, innerPublication))
                            throw new HarmonyPatchContractViolationException("Could not verify the inner pickup publication during game load.");
                        if (verifyAbsence)
                            RequireOrdinaryMoonoPickupRoute(boundary!, receipts);
                        if (boundary != null)
                            RequireDispatcherTranspilers(boundary, dispatcherTranspilers);
                        HarmonyRegistrySnapshot registry = boundary == null ? CaptureHarmonyRegistry() :
                            ReadHarmonyRegistry(includeOtherKinds: yieldingPrefix != null || (verifyAbsence && receipts != null), discoverMoono: false, boundary,
                                verifyPickupPublications: yieldingPrefix != null, comparerPublication, yieldingPrefix, receipts);
                        if (boundary != null)
                            RequireVerifiedDirectPickupPublication(patchPlan, registry, boundary, receipts);
                        if (verifyAbsence && receipts != null)
                            VerifyInstalledPickupAfterMoonoAbsence(patchPlan, registry, boundary!, receipts, comparerPublication);
                        patchPlan.VerifySelectedAuthority(registry.ActivePrefixes, RuntimeAuthorityVerificationStage.AfterInstallation, registry);
                    });
                }
                catch (HarmonyPatchContractViolationException exception)
                {
                    refusal = exception;
                    return false;
                }
                _ = DeliveryTemperatureGameSessionHost.EnsureGameSession(getGameInstanceId());
                CacheGameLoadAuthorityOutcome(game, wasAuthorized: true);
                return true;
            }
        }

        private static void ReportGameLoadRefusal(Game game, HarmonyPatchContractViolationException refusal)
        {
            CacheGameLoadAuthorityOutcome(game, wasAuthorized: false);
            RuntimeFailureReporting.QueueGameLoadWarning(game);
            DeliveryTemperatureSupportReporter.Record(
                "DTL-GAME-LOAD-AUTHORITY-REJECTED",
                SupportDiagnosticSeverity.Error,
                "Delivery Temperature Limit rejected this game load " +
                "because selected patch authority changed. No game " +
                "session or fallback was published.",
                refusal);
        }

        internal static HarmonyRegistrySnapshot CaptureHarmonyRegistry(
            bool includeOtherKinds = false, bool discoverMoono = false, bool verifyPickupPublications = false,
            HarmonyPublication? comparerPublication = null, VerifiedYieldingPrefix? yieldingPrefix = null,
            MoonoPickupPublicationReceipts? receipts = null)
        {
            HarmonyRegistryBoundary? boundary = ResolveRegistryBoundary();
            if (boundary != null)
            {
                lock (boundary.Mutation)
                lock (boundary.State)
                lock (boundary.Detours)
                    return ReadHarmonyRegistry(includeOtherKinds, discoverMoono, boundary, verifyPickupPublications,
                        comparerPublication, yieldingPrefix, receipts);
            }

            return ReadHarmonyRegistry(includeOtherKinds, discoverMoono, boundary: null, verifyPickupPublications,
                comparerPublication, yieldingPrefix, receipts);
        }

        private static bool HarmonyEvidenceUnavailable(Exception exception) =>
            exception is SerializationException || exception is TypeLoadException || exception is ReflectionTypeLoadException ||
            exception is System.IO.IOException || exception is BadImageFormatException || exception is MemberAccessException ||
            exception is ArgumentException || exception is NotSupportedException || exception is InvalidCastException;

        private static void VerifyGameLoadEvidence(bool verifyMoono, System.Action verify)
        {
            try
            {
                verify();
            }
            catch (Exception exception) when (verifyMoono && HarmonyEvidenceUnavailable(exception))
            {
                throw new HarmonyPatchContractViolationException("Could not read the Harmony pickup evidence during game load.", exception);
            }
        }

        private static void RequireVerifiedDirectPickupPublication(DeliveryTemperatureRuntimePatchPlan plan,
            HarmonyRegistrySnapshot registry, HarmonyRegistryBoundary boundary, MoonoPickupPublicationReceipts? receipts)
        {
            if (receipts == null || !plan.SelectedContributions.Any(contribution =>
                contribution.CapabilityId.Equals(RuntimeCapabilityId.DirectDeliveryEligibility) &&
                contribution.ImplementationIdentity.Equals(RuntimeAuthorityImplementationIdentity.KleiBaseline)))
                return;
            MethodBase directPickup = KleiDirectDeliveryEligibilityPatches.ResolveFetchManagerIsFetchablePickupTarget();
            if (!boundary.HasPublisherReceipt(directPickup, receipts))
                throw new HarmonyPatchContractViolationException("Could not verify the executing FetchManager.IsFetchablePickup publication.");
            foreach (RuntimeAuthorityRequirement requirement in plan.AuthorityRequirements)
            {
                ActiveHarmonyPrefixDescriptor? veto = requirement.VerifiedVeto;
                if (veto == null)
                    continue;
                if (!boundary.HasPublisherReceipt(veto.TargetMethod, receipts) ||
                    (registry.ActivePrefixes.Any(prefix => prefix.IsSameRegistration(veto)) &&
                        (!HasUniqueLoadedPatchModule(veto.PrefixMethod.Module) || !boundary.HasPublisherReceipt(veto.PrefixMethod, receipts))))
                    throw new HarmonyPatchContractViolationException("Could not verify the executing Harmony publication for the Grip pickup veto.");
            }
        }

        private static void RequireAttestedMoonoPickupBeforeInstallation(
            HarmonyRegistryBoundary boundary, MoonoPickupPublicationReceipts? receipts)
        {
            if (!HasAttestedInnerPickup(boundary, receipts, earlierPublication: null))
                throw new HarmonyPatchContractViolationException(
                    "Could not verify the executing Moono pickup publication before installing the selected plan.");
            RequireOrdinaryMoonoPickupRoute(boundary, receipts);
        }

        private static void RequireOrdinaryMoonoPickupRoute(HarmonyRegistryBoundary boundary, MoonoPickupPublicationReceipts? receipts)
        {
            MethodInfo? dispatcher = MoonoFetchByCellCompatibility.FindDispatcher();
            if (dispatcher == null || !(receipts == null ? boundary.IsUnpatched(dispatcher) : boundary.HasPublisherReceipt(dispatcher, receipts)))
                throw new HarmonyPatchContractViolationException("Could not verify the executing FetchManager.UpdatePickups publication.");
            var prefixes = new List<HarmonyRegistration>();
            Patches? dispatcherPatches = Harmony.GetPatchInfo(dispatcher);
            if (dispatcherPatches != null)
                AddRegistrations(prefixes, dispatcherPatches.Prefixes, HarmonyPatchContractKind.Prefix, dispatcher);
            if (prefixes.Any(prefix => ActiveHarmonyPrefixDescriptor.MaySkipOriginal(prefix.Method)))
                throw new HarmonyPatchContractViolationException("A skipping Harmony prefix on FetchManager.UpdatePickups can bypass the pickup path.");
            if (receipts != null)
                boundary.VerifyEffectiveDecisionPlacements(proof: null, receipts);
        }

        private static Patch[] ReadDispatcherTranspilers(HarmonyRegistryBoundary boundary)
        {
            MethodInfo target = MoonoFetchByCellCompatibility.FindDispatcher() ?? throw new HarmonyPatchContractViolationException(
                "Could not verify the FetchManager.UpdatePickups dispatcher.");
            Patch[] patches = Harmony.GetPatchInfo(target)?.Transpilers.ToArray() ?? Array.Empty<Patch>();
            var observed = new List<HarmonyRegistration>(patches.Length);
            AddRegistrations(observed, patches, HarmonyPatchContractKind.Transpiler, target);
            foreach (HarmonyRegistration transpiler in observed)
                if (!HasUniqueLoadedPatchModule(transpiler.Method.Module) || !boundary.IsUnpatched(transpiler.Method) ||
                    ActiveHarmonyPrefixDescriptor.IsPatchMethodFactory(transpiler.Method))
                    throw new HarmonyPatchContractViolationException("Could not verify the dispatcher transpiler " + GetMethodDisplayName(transpiler.Method) + ".");
            return patches;
        }

        private static void RequireDispatcherTranspilers(HarmonyRegistryBoundary boundary, Patch[]? expected)
        {
            if (expected == null)
                return;
            Patch[] actual = ReadDispatcherTranspilers(boundary);
            if (actual.Length != expected.Length || !expected.Zip(actual,
                (prior, current) => Equals(prior.PatchMethod, current.PatchMethod) && MatchesAttempt(current, prior)).All(match => match))
                throw new HarmonyPatchContractViolationException("The FetchManager.UpdatePickups dispatcher transpilers changed after verification.");
        }

        private static bool IsKleiComparerBinding(HarmonyPatchContractBinding binding) =>
            binding.PatchMethod.DeclaringType == typeof(KleiPickupTemperatureGroupingPatches) &&
            binding.PatchMethod.Name == nameof(KleiPickupTemperatureGroupingPatches.PickupComparerTranspiler);

        private static void VerifyInstalledPickupAfterMoonoAbsence(DeliveryTemperatureRuntimePatchPlan plan,
            HarmonyRegistrySnapshot registry, HarmonyRegistryBoundary boundary, MoonoPickupPublicationReceipts receipts,
            HarmonyPublication? comparerPublication)
        {
            var bindings = plan.OrderedPatchBindings.Where(binding =>
                binding.PatchMethod.DeclaringType == typeof(KleiPickupTemperatureGroupingPatches)).ToArray();
            MoonoFetchByCellCompatibility.VerifyInstalledBindings(bindings, registry);
            foreach (HarmonyPatchContractBinding binding in bindings)
            {
                bool callbackConfirmed = binding.PatchKind == HarmonyPatchContractKind.Transpiler
                    ? boundary.IsUnpatched(binding.PatchMethod) : boundary.HasPublisherReceipt(binding.PatchMethod, receipts);
                bool comparerUnchanged = !IsKleiComparerBinding(binding) ||
                    (comparerPublication is HarmonyPublication expected && boundary.IsCurrentPublication(binding.TargetMethod, expected));
                if (!callbackConfirmed || !comparerUnchanged || !boundary.HasPublisherReceipt(binding.TargetMethod, receipts))
                    throw new HarmonyPatchContractViolationException(
                        "Could not verify an installed pickup publication for " + GetMethodDisplayName(binding.PatchMethod) + ".");
            }
        }

        private static bool HasAttestedInnerPickup(HarmonyRegistryBoundary boundary,
            MoonoPickupPublicationReceipts? receipts, HarmonyPublication? earlierPublication)
        {
            MethodBase target = KleiPickupTemperatureGroupingPatches.ResolveFetchablesByPrefabIdUpdatePickupsTarget();
            if (receipts != null)
                return boundary.HasPublisherReceipt(target, receipts);
            return earlierPublication is HarmonyPublication expected
                ? boundary.IsCurrentPublication(target, expected) : boundary.IsUnpatched(target);
        }

        private static HarmonyRegistrySnapshot ReadHarmonyRegistry(
            bool includeOtherKinds, bool discoverMoono, HarmonyRegistryBoundary? boundary,
            bool verifyPickupPublications = false, HarmonyPublication? comparerPublication = null,
            VerifiedYieldingPrefix? yieldingPrefix = null, MoonoPickupPublicationReceipts? receipts = null)
        {
            var observed = new Dictionary<MethodBase, Patches>();
            foreach (MethodBase targetMethod in Harmony.GetAllPatchedMethods())
            {
                Patches? patchInformation = Harmony.GetPatchInfo(targetMethod);
                if (patchInformation == null)
                    continue;
                bool hasEntries = false;
                foreach (Patch patch in EnumeratePatchEntries(patchInformation))
                {
                    if (patch == null)
                        throw new HarmonyPatchContractViolationException(
                            "Harmony returned a missing registration on " + GetMethodDisplayName(targetMethod) + ".");
                    hasEntries = true;
                }
                if (hasEntries)
                    observed.Add(targetMethod, patchInformation);
            }

            var registrations = new Dictionary<MethodBase, IReadOnlyList<HarmonyRegistration>>();
            var prefixes = new List<ActiveHarmonyPrefixDescriptor>();
            foreach (KeyValuePair<MethodBase, Patches> target in observed)
            {
                var targetRegistrations = new List<HarmonyRegistration>();
                AddRegistrations(targetRegistrations, target.Value.Prefixes, HarmonyPatchContractKind.Prefix, target.Key);
                foreach (HarmonyRegistration prefix in targetRegistrations)
                {
                    prefixes.Add(new ActiveHarmonyPrefixDescriptor(target.Key, prefix.Method,
                        prefix.Owner, prefix.Priority, observed.ContainsKey(prefix.Method)));
                }
            }

            // Ordinary ONI uses the existing prefix evidence. Additional patch kinds
            // are needed only to prove the live Moono grouping exception.
            includeOtherKinds |= discoverMoono && prefixes.Any(MoonoFetchByCellCompatibility.IsGroupingRegistration);
            bool innerPickupPublicationVerified = false;
            bool pickupComparerPublicationVerified = false;
            bool effectiveDecisionPlacementsVerified = false;
            HashSet<MethodBase>? confirmedProofPublications = null;
            if (includeOtherKinds)
            {
                if (boundary == null)
                    throw new HarmonyPatchContractViolationException(
                        "Could not capture a consistent Harmony registry for Moono pickup authority.");

                foreach (KeyValuePair<MethodBase, Patches> target in observed)
                {
                    var targetRegistrations = new List<HarmonyRegistration>();
                    AddRegistrations(targetRegistrations, target.Value.Prefixes, HarmonyPatchContractKind.Prefix, target.Key);
                    AddRegistrations(targetRegistrations, target.Value.Postfixes, HarmonyPatchContractKind.Postfix, target.Key);
                    AddRegistrations(targetRegistrations, target.Value.Transpilers, HarmonyPatchContractKind.Transpiler, target.Key);
                    AddRegistrations(targetRegistrations, target.Value.Finalizers, HarmonyPatchContractKind.Finalizer, target.Key);
                    AddRegistrations(targetRegistrations, target.Value.InnerPrefixes, null, target.Key);
                    AddRegistrations(targetRegistrations, target.Value.InnerPostfixes, null, target.Key);
                    registrations.Add(target.Key, targetRegistrations.AsReadOnly());
                }

                if (yieldingPrefix != null && receipts != null)
                {
                    boundary.VerifyEffectiveDecisionPlacements(yieldingPrefix, receipts);
                    effectiveDecisionPlacementsVerified = true;
                    confirmedProofPublications = new HashSet<MethodBase>();
                    foreach (MethodBase method in yieldingPrefix.PublicationWatchTargets)
                        if (boundary.HasPublisherReceiptForProofMethod(method, receipts))
                            confirmedProofPublications.Add(method);
                    innerPickupPublicationVerified = boundary.HasPublisherReceipt(yieldingPrefix.Registration.TargetMethod, receipts);
                    if (verifyPickupPublications)
                    {
                        foreach (HarmonyPatchContractBinding binding in yieldingPrefix.InstalledBindings)
                        {
                            // Unpatching a modified transpiler does not repair wrappers it already emitted.
                            // Harmony 2.4.2 retains the callback's metadata row even after its last patch is removed.
                            bool verified = binding.PatchKind == HarmonyPatchContractKind.Transpiler
                                ? boundary.IsUnpatched(binding.PatchMethod) : boundary.HasPublisherReceipt(binding.PatchMethod, receipts);
                            if (verified)
                                confirmedProofPublications.Add(binding.PatchMethod);
                        }

                        // Moono's four callbacks never target the comparer. A later
                        // publication there cannot inherit the batch's proof.
                        MethodBase comparer = KleiPickupTemperatureGroupingPatches.ResolvePickupComparerIncludingPriorityCompareTarget();
                        pickupComparerPublicationVerified = comparerPublication is HarmonyPublication installedComparer &&
                            boundary.IsCurrentPublication(comparer, installedComparer) && boundary.HasPublisherReceipt(comparer, receipts);
                    }
                }
            }

            return new HarmonyRegistrySnapshot(prefixes.AsReadOnly(), registrations,
                innerPickupPublicationVerified, pickupComparerPublicationVerified, confirmedProofPublications,
                effectiveDecisionPlacementsVerified);
        }

        private static void AddRegistrations(
            List<HarmonyRegistration> registrations, IEnumerable<Patch> patches,
            HarmonyPatchContractKind? kind, MethodBase target)
        {
            foreach (Patch patch in patches)
            {
                if (patch == null)
                    throw new HarmonyPatchContractViolationException(
                        "Harmony returned a missing registration on " + GetMethodDisplayName(target) + ".");
                MethodInfo? method;
                try
                {
                    method = patch.PatchMethod;
                }
                catch (Exception exception) when (exception is InvalidOperationException ||
                    exception is ArgumentException || exception is MemberAccessException ||
                    exception is TypeLoadException || exception is BadImageFormatException ||
                    exception is System.IO.IOException || exception is NotSupportedException)
                {
                    method = null;
                }
                if (method == null)
                    throw new HarmonyPatchContractViolationException(
                        "A Harmony registration could not resolve its patch method on " + GetMethodDisplayName(target) + ".");
                registrations.Add(new HarmonyRegistration(method, patch.owner, kind, patch.priority));
            }
        }

        private static LoadedModInspectionContext
            CreateLoadedModInspectionContext(
                IReadOnlyList<KMod.Mod> loadedMods,
                IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            var loadedModCandidates = new List<LoadedModCandidate>(
                loadedMods.Count);
            for (int modIndex = 0; modIndex < loadedMods.Count; modIndex++)
            {
                KMod.Mod? loadedMod = loadedMods[modIndex];
                if (loadedMod == null ||
                    string.IsNullOrWhiteSpace(loadedMod.staticID))
                {
                    continue;
                }

                var loadedAssemblies = new List<Assembly>();
                if (loadedMod.loaded_mod_data?.dlls != null)
                {
                    foreach (Assembly loadedAssembly in
                             loadedMod.loaded_mod_data.dlls)
                    {
                        loadedAssemblies.Add(loadedAssembly);
                    }
                }

                loadedModCandidates.Add(new LoadedModCandidate(
                    loadedMod.IsActive(),
                    loadedMod.staticID,
                    loadedAssemblies));
            }

            return new LoadedModInspectionContext(
                loadedModCandidates,
                activePrefixes);
        }

        private static IReadOnlyList<RuntimeCapabilityDefinition>
            CreateRuntimeCapabilityDefinitions(LoadedModInspectionContext loadedModInspectionContext)
        {
            var definitions = new List<RuntimeCapabilityDefinition>(7)
            {
                CreateBuiltInRuntimeCapabilityDefinition(
                    GameSessionLifecycleCapabilityId,
                    RuntimeCapabilityCriticality.Required,
                    GameSessionLifecyclePatchGroupId,
                    PrepareGameSessionLifecyclePatches),
                CreateBuiltInRuntimeCapabilityDefinition(
                    WorldParentTopologyCapabilityId,
                    RuntimeCapabilityCriticality.Required,
                    WorldParentTopologyPatchGroupId,
                    PrepareWorldParentTopologyPatches),
                CreateBuiltInRuntimeCapabilityDefinition(
                    AuthoritativeFetchTemperatureEligibilityCapabilityId,
                    RuntimeCapabilityCriticality.Required,
                    KleiAuthoritativeFetchTemperatureEligibilityPatchGroupId,
                    PrepareKleiAuthoritativeFetchTemperatureEligibilityPatches),
                CreateBuiltInRuntimeCapabilityDefinition(
                    RuntimeCapabilityId
                        .WorldInventoryTemperaturePublication,
                    RuntimeCapabilityCriticality.Optional,
                    KleiWorldInventoryTemperaturePublicationPatchGroupId,
                    PrepareKleiWorldInventoryTemperaturePatches),
                CreateBuiltInRuntimeCapabilityDefinition(
                    RuntimeCapabilityId.TemperatureStatusAvailability,
                    RuntimeCapabilityCriticality.Optional,
                    TemperatureStatusAvailabilityPatchGroupId,
                    PrepareTemperatureStatusAvailabilityPatches),
                CreateBuiltInRuntimeCapabilityDefinition(
                    RuntimeCapabilityId.PickupTemperatureGrouping,
                    RuntimeCapabilityCriticality.Required,
                    KleiPickupTemperatureGroupingPatchGroupId,
                    PrepareKleiPickupTemperatureGroupingPatches,
                    loadedModInspectionContext),
                CreateBuiltInRuntimeCapabilityDefinition(
                    RuntimeCapabilityId.DirectDeliveryEligibility,
                    RuntimeCapabilityCriticality.Required,
                    KleiDirectDeliveryEligibilityPatchGroupId,
                    PrepareKleiDirectDeliveryEligibilityPatches,
                    loadedModInspectionContext)
            };
            return definitions.AsReadOnly();
        }

        private static RuntimeCapabilityDefinition
            CreateBuiltInRuntimeCapabilityDefinition(
                RuntimeCapabilityId capabilityId,
                RuntimeCapabilityCriticality criticality,
                RuntimePatchGroupId patchGroupId,
                Action<ICollection<HarmonyPatchContractBinding>>
                    preparePatchBindings,
                LoadedModInspectionContext? loadedModInspectionContext = null) =>
            new RuntimeCapabilityDefinition(
                capabilityId,
                criticality,
                () => PrepareKleiBaselineContribution(
                        capabilityId,
                        patchGroupId,
                        preparePatchBindings,
                        loadedModInspectionContext),
                atomicBundleId: null);

        private static PreparedRuntimeAuthorityContribution
            PrepareKleiBaselineContribution(
                RuntimeCapabilityId capabilityId,
                RuntimePatchGroupId patchGroupId,
                Action<ICollection<HarmonyPatchContractBinding>>
                    preparePatchBindings,
                LoadedModInspectionContext? loadedModInspectionContext)
        {
            if (preparePatchBindings == null)
            {
                throw new ArgumentNullException(nameof(preparePatchBindings));
            }

            var bindings = new List<HarmonyPatchContractBinding>();
            preparePatchBindings(bindings);
            HarmonyPatchContractBindingVerifier.VerifiedBindings
                verifiedBindings =
                    HarmonyPatchContractBindingVerifier.VerifyAll(bindings);
            ActiveHarmonyPrefixDescriptor? verifiedVeto = loadedModInspectionContext != null &&
                capabilityId.Equals(RuntimeCapabilityId.DirectDeliveryEligibility)
                    ? GripNowIncludedFetchCompatibility.FindVerifiedVeto(loadedModInspectionContext)
                    : null;
            VerifiedYieldingPrefix? verifiedYieldingPrefix = loadedModInspectionContext != null &&
                capabilityId.Equals(RuntimeCapabilityId.PickupTemperatureGrouping)
                    ? MoonoFetchByCellCompatibility.Prepare(verifiedBindings, loadedModInspectionContext.ActiveHarmonyPrefixes)
                    : null;
            return new PreparedRuntimeAuthorityContribution(
                RuntimeAuthorityImplementationIdentity.KleiBaseline,
                capabilityId,
                new[] { patchGroupId },
                RuntimeAuthorityObservation.OwnsCompatible,
                verifiedBindings,
                CreateKleiOriginalAuthorityRequirements(capabilityId, verifiedBindings, verifiedVeto, verifiedYieldingPrefix),
                diagnosticCode: null,
                diagnosticMessage: null);
        }

        private static IReadOnlyList<RuntimeAuthorityRequirement>
            CreateKleiOriginalAuthorityRequirements(
                RuntimeCapabilityId capabilityId,
                IReadOnlyList<HarmonyPatchContractBinding> bindings,
                ActiveHarmonyPrefixDescriptor? verifiedVeto,
                VerifiedYieldingPrefix? verifiedYieldingPrefix)
        {
            var requirements = new List<RuntimeAuthorityRequirement>(
                bindings.Count);
            var requiredTargets = new HashSet<MethodBase>();
            for (int bindingIndex = 0;
                 bindingIndex < bindings.Count;
                 bindingIndex++)
            {
                MethodBase targetMethod = bindings[bindingIndex].TargetMethod;
                if (!requiredTargets.Add(targetMethod))
                {
                    continue;
                }

                requirements.Add(new RuntimeAuthorityRequirement(
                    targetMethod,
                    RuntimeAuthorityRequirementKind.KleiOriginal,
                    requiredHarmonyOwner: null,
                    requiredPrefixMethod: null,
                    Array.Empty<string>(),
                    Equals(targetMethod, verifiedVeto?.TargetMethod) ? verifiedVeto : null,
                    Equals(targetMethod, verifiedYieldingPrefix?.Registration.TargetMethod) ? verifiedYieldingPrefix : null));
            }

            if (capabilityId.Equals(RuntimeCapabilityId.DirectDeliveryEligibility))
            {
                // A skipping prefix on the upstream collector can bypass all inner sweep gates.
                var contexts = typeof(List<Chore.Precondition.Context>);
                var collect = HarmonyPatchContractVerifier.RequireInstanceMethod(typeof(GlobalChoreProvider),
                    "CollectChores", DeclaredMemberVisibility.Public, typeof(void),
                    new[] { typeof(ChoreConsumerState), contexts, contexts });
                var sweep = HarmonyPatchContractVerifier.RequireInstanceMethod(
                    KleiDirectDeliveryEligibilityPatches.ResolveClearableManagerType(), "CollectChores",
                    DeclaredMemberVisibility.Public, typeof(void),
                    new[] { typeof(List<GlobalChoreProvider.Fetch>), typeof(ChoreConsumerState), contexts, contexts });
                foreach (var upstream in new[] { collect, sweep })
                    requirements.Add(new RuntimeAuthorityRequirement(upstream, RuntimeAuthorityRequirementKind.KleiOriginal,
                        requiredHarmonyOwner: null, requiredPrefixMethod: null, Array.Empty<string>()));
            }
            return requirements.AsReadOnly();
        }

        private static HarmonyPatchContractBindingVerifier.VerifiedBindings
            PrepareLoadedModTopologyIndependentPatches()
        {
            var preparedPatches = new List<HarmonyPatchContractBinding>();

            MethodInfo buildingConfigurationTarget =
                TemperatureLimitedDeliveryTargetPrefabConfigurator
                    .ResolveBuildingConfigurationTarget();
            _ = TemperatureLimitedDeliveryTargetPrefabConfigurator
                .ResolveBuildingConfigurationTableField();
            AddPostfix(
                preparedPatches,
                buildingConfigurationTarget,
                typeof(TemperatureLimitedDeliveryTargetPrefabConfigurator),
                nameof(TemperatureLimitedDeliveryTargetPrefabConfigurator
                    .ConfigureTemperatureLimitedDeliveryTargetPrefabsPostfix));

            AddPostfix(
                preparedPatches,
                ConstructionMaterialTemperatureLimit
                    .ResolveMaterialSelectionPanelPrefabInitializationTarget(),
                typeof(ConstructionMaterialTemperatureLimit),
                nameof(ConstructionMaterialTemperatureLimit
                    .MaterialSelectionPanelPrefabInitializationPostfix));
            AddPostfix(
                preparedPatches,
                ConstructionMaterialTemperatureLimit
                    .ResolveMaterialSelectionPanelConfigurationTarget(),
                typeof(ConstructionMaterialTemperatureLimit),
                nameof(ConstructionMaterialTemperatureLimit
                    .MaterialSelectionPanelConfigurationPostfix));
            AddPostfix(
                preparedPatches,
                ConstructionMaterialTemperatureLimit
                    .ResolveBuildingDefinitionInstantiationTarget(),
                typeof(ConstructionMaterialTemperatureLimit),
                nameof(ConstructionMaterialTemperatureLimit
                    .BuildingDefinitionInstantiationPostfix));
            AddPostfix(
                preparedPatches,
                ConstructionMaterialTemperatureLimit
                    .ResolveBuildingDefinitionPostProcessingTarget(),
                typeof(ConstructionMaterialTemperatureLimit),
                nameof(ConstructionMaterialTemperatureLimit
                    .BuildingDefinitionPostProcessingPostfix));
            _ = ConstructionMaterialTemperatureLimit
                .ResolveDetailsScreenMaterialSelectionPanelField();

            AddPostfix(
                preparedPatches,
                TemperatureLimitSideScreenRegistrationPatches
                    .ResolveDetailsScreenPrefabInitializationTarget(),
                typeof(TemperatureLimitSideScreenRegistrationPatches),
                nameof(TemperatureLimitSideScreenRegistrationPatches
                    .DetailsScreenPrefabInitializationPostfix));
            AddPostfix(
                preparedPatches,
                ComplexFabricatorTemperatureLimitLayoutPatches
                    .ResolveComplexFabricatorSideScreenShowTarget(),
                typeof(ComplexFabricatorTemperatureLimitLayoutPatches),
                nameof(ComplexFabricatorTemperatureLimitLayoutPatches
                    .ComplexFabricatorSideScreenShowPostfix));

            return HarmonyPatchContractBindingVerifier.VerifyAll(
                preparedPatches);
        }

        private static HarmonyPatchContractBindingVerifier.VerifiedBindings
            PrepareSelectedRuntimePatches(
                DeliveryTemperatureRuntimePatchPlan patchPlan)
        {
            return patchPlan.OrderedPatchBindings;
        }

        private static void PrepareGameSessionLifecyclePatches(
            ICollection<HarmonyPatchContractBinding> patches)
        {
            AddPrefix(
                patches,
                DeliveryTemperatureGameLoadAuthorityPatches
                    .ResolveGameOnPrefabInitTarget(),
                typeof(DeliveryTemperatureGameLoadAuthorityPatches),
                nameof(DeliveryTemperatureGameLoadAuthorityPatches
                    .GameOnPrefabInitPrefix));

            MethodInfo destroyInstancesTarget =
                DeliveryTemperatureGameSessionShutdownPatches
                    .ResolveGameDestroyInstancesTarget();
            AddPrefix(
                patches,
                destroyInstancesTarget,
                typeof(DeliveryTemperatureGameSessionShutdownPatches),
                nameof(DeliveryTemperatureGameSessionShutdownPatches
                    .GameDestroyInstancesPrefix));
            AddFinalizer(
                patches,
                destroyInstancesTarget,
                typeof(DeliveryTemperatureGameSessionShutdownPatches),
                nameof(DeliveryTemperatureGameSessionShutdownPatches
                    .GameDestroyInstancesFinalizer));
        }

        private static void PrepareWorldParentTopologyPatches(
            ICollection<HarmonyPatchContractBinding> patches)
        {
            AddPostfix(
                patches,
                WorldParentTopologyPatches
                    .ResolveClusterManagerRegisterWorldContainerTarget(),
                typeof(WorldParentTopologyPatches),
                nameof(WorldParentTopologyPatches
                    .RegisterWorldContainerPostfix));
            AddPrefix(
                patches,
                WorldParentTopologyPatches
                    .ResolveClusterManagerUnregisterWorldContainerTarget(),
                typeof(WorldParentTopologyPatches),
                nameof(WorldParentTopologyPatches
                    .UnregisterWorldContainerPrefix));
            AddPostfix(
                patches,
                WorldParentTopologyPatches
                    .ResolveWorldContainerSetParentIdxTarget(),
                typeof(WorldParentTopologyPatches),
                nameof(WorldParentTopologyPatches.SetParentIdxPostfix));
        }

        private static void
            PrepareKleiAuthoritativeFetchTemperatureEligibilityPatches(
                ICollection<HarmonyPatchContractBinding> patches)
        {
            AddPostfix(
                patches,
                KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .ResolveGlobalChoreProviderAddChoreTarget(),
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .GlobalChoreProviderAddChorePostfix));

            MethodInfo removeChoreTarget =
                KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .ResolveGlobalChoreProviderRemoveChoreTarget();
            AddPrefix(
                patches,
                removeChoreTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .GlobalChoreProviderRemoveChorePrefix));
            AddPostfix(
                patches,
                removeChoreTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .GlobalChoreProviderRemoveChorePostfix));

            MethodInfo tagsChangedTarget =
                KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .ResolveFetchChoreOnTagsChangedTarget();
            AddPrefix(
                patches,
                tagsChangedTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .FetchChoreOnTagsChangedPrefix));
            AddPostfix(
                patches,
                tagsChangedTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .FetchChoreOnTagsChangedPostfix));

            MethodInfo updateTarget =
                KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .ResolveGlobalChoreProviderUpdateStorageFetchableBitsTarget();
            VerifyTranspiler(
                updateTarget,
                KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .UpdateStorageFetchableBitsTranspiler);
            AddPrefix(
                patches,
                updateTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .UpdateStorageFetchableBitsPrefix));
            AddTranspiler(
                patches,
                updateTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .UpdateStorageFetchableBitsTranspiler));
            AddPostfix(
                patches,
                updateTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .UpdateStorageFetchableBitsPostfix));
            AddFinalizer(
                patches,
                updateTarget,
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .UpdateStorageFetchableBitsFinalizer));

            AddPostfix(
                patches,
                KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .ResolveGlobalChoreProviderClearableHasDestinationTarget(),
                typeof(KleiAuthoritativeFetchTemperatureEligibilityPatches),
                nameof(KleiAuthoritativeFetchTemperatureEligibilityPatches
                    .ClearableHasDestinationPostfix));
        }

        private static void PrepareKleiWorldInventoryTemperaturePatches(
            ICollection<HarmonyPatchContractBinding> patches)
        {
            MethodInfo target = KleiWorldInventoryTemperaturePatches
                .ResolveWorldInventoryUpdateTarget();
            VerifyTranspiler(
                target,
                KleiWorldInventoryTemperaturePatches
                    .WorldInventoryUpdateTranspiler);
            AddPrefix(
                patches,
                target,
                typeof(KleiWorldInventoryTemperaturePatches),
                nameof(KleiWorldInventoryTemperaturePatches
                    .WorldInventoryUpdatePrefix));
            AddTranspiler(
                patches,
                target,
                typeof(KleiWorldInventoryTemperaturePatches),
                nameof(KleiWorldInventoryTemperaturePatches
                    .WorldInventoryUpdateTranspiler));
            AddPostfix(
                patches,
                target,
                typeof(KleiWorldInventoryTemperaturePatches),
                nameof(KleiWorldInventoryTemperaturePatches
                    .WorldInventoryUpdatePostfix));
            AddFinalizer(
                patches,
                target,
                typeof(KleiWorldInventoryTemperaturePatches),
                nameof(KleiWorldInventoryTemperaturePatches
                    .WorldInventoryUpdateFinalizer));
        }

        private static void PrepareTemperatureStatusAvailabilityPatches(
            ICollection<HarmonyPatchContractBinding> patches)
        {
            MethodInfo target = TemperatureStatusAvailabilityPatches
                .ResolveFetchListStatusItemUpdaterRender200msTarget();
            VerifyTranspiler(
                target,
                TemperatureStatusAvailabilityPatches.Render200msTranspiler);
            AddTranspiler(
                patches,
                target,
                typeof(TemperatureStatusAvailabilityPatches),
                nameof(TemperatureStatusAvailabilityPatches
                    .Render200msTranspiler));
        }

        private static void PrepareKleiPickupTemperatureGroupingPatches(
            ICollection<HarmonyPatchContractBinding> patches)
        {
            MethodInfo updateTarget = KleiPickupTemperatureGroupingPatches
                .ResolveFetchablesByPrefabIdUpdatePickupsTarget();
            MethodInfo comparerTarget = KleiPickupTemperatureGroupingPatches
                .ResolvePickupComparerIncludingPriorityCompareTarget();
            KleiPickupTemperatureGroupingPatches.VerifyKleiPickupGroupingPatchContracts();
            AddPrefix(
                patches,
                updateTarget,
                typeof(KleiPickupTemperatureGroupingPatches),
                nameof(KleiPickupTemperatureGroupingPatches.UpdatePickupsPrefix));
            AddTranspiler(
                patches,
                updateTarget,
                typeof(KleiPickupTemperatureGroupingPatches),
                nameof(KleiPickupTemperatureGroupingPatches
                    .UpdatePickupsTranspiler));
            AddPostfix(
                patches,
                updateTarget,
                typeof(KleiPickupTemperatureGroupingPatches),
                nameof(KleiPickupTemperatureGroupingPatches.UpdatePickupsPostfix));
            AddFinalizer(
                patches,
                updateTarget,
                typeof(KleiPickupTemperatureGroupingPatches),
                nameof(KleiPickupTemperatureGroupingPatches
                    .UpdatePickupsFinalizer));
            AddTranspiler(
                patches,
                comparerTarget,
                typeof(KleiPickupTemperatureGroupingPatches),
                nameof(KleiPickupTemperatureGroupingPatches
                    .PickupComparerTranspiler));
        }

        internal static List<CodeInstruction> ReadOriginalInstructions(MethodBase target, out ILGenerator generator)
        {
            HarmonyRegistryBoundary boundary = ReadBoundHarmonyRegistry() ?? throw new HarmonyPatchContractViolationException(
                "Could not establish a stable Harmony registry for original instruction inspection.");
            lock (boundary.Mutation)
            lock (boundary.State)
            {
                // Harmony 2.4.2 resolves factories even when no transpiler is applied.
                if (Harmony.GetPatchInfo(target)?.Transpilers.Any(patch => patch == null ||
                    ActiveHarmonyPrefixDescriptor.IsPatchMethodFactory(patch.PatchMethod)) == true)
                    throw new HarmonyPatchContractViolationException(
                        "Could not safely read original instructions because a transpiler factory is registered on " +
                        GetMethodDisplayName(target) + ".");
                return PatchProcessor.GetOriginalInstructions(target, out generator);
            }
        }

        private static void PrepareKleiDirectDeliveryEligibilityPatches(
            ICollection<HarmonyPatchContractBinding> patches)
        {
            KleiDirectDeliveryEligibilityPatches
                .VerifyKleiDirectDeliveryEligibilityPatchContracts();
            AddPostfix(
                patches,
                KleiDirectDeliveryEligibilityPatches
                    .ResolveFetchManagerIsFetchablePickupTarget(),
                typeof(KleiDirectDeliveryEligibilityPatches),
                nameof(KleiDirectDeliveryEligibilityPatches
                    .IsFetchablePickupPostfix));
            AddTranspiler(
                patches,
                KleiDirectDeliveryEligibilityPatches
                    .ResolveClearableManagerEvaluateFetchRangeTarget(),
                typeof(KleiDirectDeliveryEligibilityPatches),
                nameof(KleiDirectDeliveryEligibilityPatches
                    .ClearableManagerEvaluateFetchRangeTranspiler));
            AddTranspiler(
                patches,
                KleiDirectDeliveryEligibilityPatches
                    .ResolveFetchAreaChoreStatesInstanceBeginTarget(),
                typeof(KleiDirectDeliveryEligibilityPatches),
                nameof(KleiDirectDeliveryEligibilityPatches
                    .FetchAreaChoreBeginTranspiler));
            AddTranspiler(
                patches,
                KleiDirectDeliveryEligibilityPatches
                    .ResolveFetchAreaChoreCandidateDelegateTarget(),
                typeof(KleiDirectDeliveryEligibilityPatches),
                nameof(KleiDirectDeliveryEligibilityPatches
                    .FetchAreaCandidateDelegateTranspiler));
        }

        internal static void VerifyTranspiler(MethodInfo target,
            Func<IEnumerable<CodeInstruction>, ILGenerator, IEnumerable<CodeInstruction>> transpiler) =>
            VerifyTranspiler(target, transpiler.Method, transpiler);

        internal static void VerifyTranspiler(MethodInfo target,
            Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>> transpiler) =>
            VerifyTranspiler(target, transpiler.Method, (instructions, _) => transpiler(instructions));

        internal static void VerifyTranspiler(MethodInfo target,
            Func<IEnumerable<CodeInstruction>, MethodBase, IEnumerable<CodeInstruction>> transpiler) =>
            VerifyTranspiler(target, transpiler.Method, (instructions, _) => transpiler(instructions, target));

        private static void VerifyTranspiler(MethodInfo target, MethodInfo callback,
            Func<IEnumerable<CodeInstruction>, ILGenerator, IEnumerable<CodeInstruction>> invoke)
        {
            HarmonyRegistryBoundary boundary = ReadBoundHarmonyRegistry() ?? throw new HarmonyPatchContractViolationException(
                "Could not establish a stable Harmony registry for transpiler preflight.");
            lock (boundary.Mutation)
            lock (boundary.State)
            lock (boundary.Detours)
            {
                if (!boundary.IsUnpatched(callback))
                    throw new HarmonyPatchContractViolationException(
                        "Could not safely invoke the Supercooled transpiler " + GetMethodDisplayName(callback) + ".");
                List<CodeInstruction> instructions = ReadOriginalInstructions(target, out ILGenerator generator);
                _ = new List<CodeInstruction>(invoke(instructions, generator));
            }
        }

        private static void AddPrefix(
            ICollection<HarmonyPatchContractBinding> patches,
            MethodBase targetMethod,
            Type patchDeclaringType,
            string patchMethodName) =>
            AddPreparedPatch(
                patches,
                targetMethod,
                patchDeclaringType,
                patchMethodName,
                HarmonyPatchContractKind.Prefix);

        private static void AddPostfix(
            ICollection<HarmonyPatchContractBinding> patches,
            MethodBase targetMethod,
            Type patchDeclaringType,
            string patchMethodName) =>
            AddPreparedPatch(
                patches,
                targetMethod,
                patchDeclaringType,
                patchMethodName,
                HarmonyPatchContractKind.Postfix);

        private static void AddTranspiler(
            ICollection<HarmonyPatchContractBinding> patches,
            MethodBase targetMethod,
            Type patchDeclaringType,
            string patchMethodName) =>
            AddPreparedPatch(
                patches,
                targetMethod,
                patchDeclaringType,
                patchMethodName,
                HarmonyPatchContractKind.Transpiler);

        private static void AddFinalizer(
            ICollection<HarmonyPatchContractBinding> patches,
            MethodBase targetMethod,
            Type patchDeclaringType,
            string patchMethodName) =>
            AddPreparedPatch(
                patches,
                targetMethod,
                patchDeclaringType,
                patchMethodName,
                HarmonyPatchContractKind.Finalizer);

        private static void AddPreparedPatch(
            ICollection<HarmonyPatchContractBinding> patches,
            MethodBase targetMethod,
            Type patchDeclaringType,
            string patchMethodName,
            HarmonyPatchContractKind patchKind)
        {
            MethodInfo patchMethod = HarmonyPatchContractVerifier
                .RequireSingleMatch(
                    patchDeclaringType.GetMethods(
                        BindingFlags.DeclaredOnly |
                        BindingFlags.Static |
                        BindingFlags.NonPublic),
                    candidate => string.Equals(
                        candidate.Name,
                        patchMethodName,
                        StringComparison.Ordinal),
                    patchDeclaringType.FullName + "." + patchMethodName);
            patches.Add(new HarmonyPatchContractBinding(
                targetMethod,
                patchMethod,
                patchKind));
        }

        private static void ApplyPreparedPatchesWithExactRollback(
            Harmony harmony,
            HarmonyPatchContractBindingVerifier.VerifiedBindings
                preparedPatches,
            System.Action<IReadOnlyDictionary<MethodBase, HarmonyPublication?>>? verifyInstallation = null,
            MoonoPickupPublicationReceipts? receipts = null,
            bool moonoHostDetected = false) =>
            ApplyPatchBatch(harmony, preparedPatches, RegisterHarmonyPatch, verifyInstallation, receipts, moonoHostDetected);

        private static void ApplyPatchBatch(
            Harmony harmony,
            HarmonyPatchContractBindingVerifier.VerifiedBindings preparedPatches,
            Func<Harmony, HarmonyPatchContractBinding, MethodInfo?> register,
            System.Action<IReadOnlyDictionary<MethodBase, HarmonyPublication?>>? verifyInstallation,
            MoonoPickupPublicationReceipts? receipts,
            bool moonoHostDetected)
        {
            var attemptedPatches = new List<(HarmonyPatchContractBinding Binding, Patch Expected, (object? Instance, bool IsApplied) PriorDetour)>(
                preparedPatches.Count);
            var publications = new Dictionary<MethodBase, HarmonyPublication?>();
            HarmonyRegistryBoundary? boundary = ResolveRegistryBoundary();
            bool mutationLockTaken = false;
            bool stateLockTaken = false;
            bool detoursLockTaken = false;
            try
            {
                if (boundary == null)
                    throw new HarmonyPatchContractViolationException(
                        "Delivery Temperature Limit cannot establish safe Harmony rollback before patching.");

                Monitor.Enter(boundary.Mutation, ref mutationLockTaken);
                Monitor.Enter(boundary.State, ref stateLockTaken);
                Monitor.Enter(boundary.Detours, ref detoursLockTaken);

                foreach (Module module in preparedPatches.Select(binding => binding.PatchMethod.Module).Distinct())
                {
                    if (!HasUniqueLoadedPatchModule(module))
                        throw new HarmonyPatchContractViolationException(
                            "Delivery Temperature Limit patch module is ambiguous before registration.");
                }

                foreach (HarmonyPatchContractBinding binding in preparedPatches)
                    RequireUnregistered(binding);

                foreach (MethodBase target in preparedPatches.Select(binding => binding.TargetMethod).Distinct())
                    VerifyRebuildBase(boundary, target);

                for (int patchIndex = 0;
                     patchIndex < preparedPatches.Count;
                     patchIndex++)
                {
                    HarmonyPatchContractBinding preparedPatch =
                        preparedPatches[patchIndex];
                    // A previous registration can itself run reentrant patch code.
                    RequireUnregistered(preparedPatch);

                    MethodBase target = preparedPatch.TargetMethod;
                    VerifyRebuildBase(boundary, target);
                    if (preparedPatch.PatchKind == HarmonyPatchContractKind.Transpiler && !boundary.IsUnpatched(preparedPatch.PatchMethod))
                        throw new HarmonyPatchContractViolationException("Could not safely invoke the prepared transpiler " +
                            GetMethodDisplayName(preparedPatch.PatchMethod) + ".");
                    HarmonyPublication prior = boundary.ReadPublication(target);
                    attemptedPatches.Add((preparedPatch, DescribeExpectedBinding(harmony, preparedPatch),
                        prior.Detour));
                    // A throwing call may leave a nested actor's publication. Only
                    // a returned replacement can attribute a registration to this call.
                    MethodInfo? replacement = register(harmony, preparedPatch);
                    if (replacement == null)
                    {
                        if (!prior.IsSamePublication(boundary.ReadPublication(target)))
                            publications[target] = null;
                        throw new HarmonyPatchContractViolationException(
                            "Could not confirm the required registration " + GetMethodDisplayName(preparedPatch.PatchMethod) + ".");
                    }
                    else
                        boundary.TrackPublication(target, prior, publications, receipts, replacement);
                    if (!publications.TryGetValue(target, out HarmonyPublication? admitted) || admitted == null)
                        throw new HarmonyPatchContractViolationException(
                            "Could not confirm the required registration " + GetMethodDisplayName(preparedPatch.PatchMethod) + ".");
                }
                verifyInstallation?.Invoke(publications);
                foreach (var (binding, expected, _) in attemptedPatches)
                {
                    var observed = GetRegistrations(binding).Take(2).ToArray();
                    bool publicationConfirmed = receipts != null ? boundary.HasPublisherReceipt(binding.TargetMethod, receipts) :
                        publications.TryGetValue(binding.TargetMethod, out HarmonyPublication? owned) && owned != null &&
                            boundary.IsCurrentPublication(binding.TargetMethod, owned.Value);
                    if (observed.Length != 1 || observed[0].Kind != binding.PatchKind || !MatchesAttempt(observed[0].Patch, expected) ||
                        !publicationConfirmed)
                        throw new HarmonyPatchContractViolationException(
                            "Could not confirm the required registration " + GetMethodDisplayName(binding.PatchMethod) + ".");
                }

                void VerifyRebuildBase(HarmonyRegistryBoundary current, MethodBase target)
                {
                    if (moonoHostDetected && receipts == null)
                    {
                        if (!current.IsUnpatched(target) &&
                            (!publications.TryGetValue(target, out HarmonyPublication? owned) || owned == null ||
                                !current.IsCurrentPublication(target, owned.Value)))
                            throw new HarmonyPatchContractViolationException(
                                "A matching Moono publication receipt is required before rebuilding " + GetMethodDisplayName(target) + ".");
                    }
                    else if (!current.CanVerifyPublication(target, receipts))
                    {
                        throw new HarmonyPatchContractViolationException(receipts != null
                            ? "A matching Moono publication receipt is required before rebuilding " + GetMethodDisplayName(target) + "."
                            : "A Harmony publication on " + GetMethodDisplayName(target) + " is incomplete before registration.");
                    }

                    if (!HasUniqueRebuildModules(target))
                        throw new HarmonyPatchContractViolationException(
                            "A loaded Harmony callback module is ambiguous before rebuilding " + GetMethodDisplayName(target) + ".");
                    if (receipts != null && !current.RebuildUsesVerifiedCallbacks(target))
                        throw new HarmonyPatchContractViolationException(
                            "Could not safely rebuild " + GetMethodDisplayName(target) + " with an unverified transpiler or callback factory.");
                }
            }
            catch (Exception installationException)
            {
                IReadOnlyList<string> unresolved = RollBackExactInstalledMethods(harmony, attemptedPatches, publications,
                    mutationLockTaken && stateLockTaken && detoursLockTaken && HasSingleHarmonyProcessor() ? boundary : null,
                    receipts);
                if (unresolved.Count == 0 && installationException is
                    HarmonyPatchContractViolationException)
                {
                    throw;
                }

                throw new HarmonyPatchContractViolationException(
                    "Delivery Temperature Limit patch application or readback failed. " +
                    (unresolved.Count == 0
                        ? "Attempt-owned registrations were removed."
                        : "Unresolved Harmony changes require a fresh process. Count: " + unresolved.Count + ". " +
                            string.Join(" ", unresolved.Take(5))),
                    installationException);
            }
            finally
            {
                if (detoursLockTaken)
                    Monitor.Exit(boundary!.Detours);
                if (stateLockTaken)
                    Monitor.Exit(boundary!.State);
                if (mutationLockTaken)
                    Monitor.Exit(boundary!.Mutation);
            }
        }

        private static void RequireUnregistered(HarmonyPatchContractBinding attempt)
        {
            // A matching method may belong to another actor. Exact-method unpatch
            // has no owner filter and therefore must never remove such a match.
            if (GetRegistrations(attempt).Any())
                throw new HarmonyPatchContractViolationException(
                    "A prepared patch already has a registration on " + GetMethodDisplayName(attempt.TargetMethod) + ".");
        }

        private static HarmonyRegistryBoundary? ResolveRegistryBoundary() =>
            HasSingleHarmonyProcessor() ? ReadBoundHarmonyRegistry() : null;

        private static HarmonyRegistryBoundary? ReadBoundHarmonyRegistry()
        {
            Type processor = typeof(PatchProcessor);
            // Class unpatches use the state and detour monitors separately.
            // Hold both in Harmony's mutation order so an in-flight class job
            // cannot change the active wrapper during verification or acquire
            // a copy of the entries that exist only during a failed attempt.
            if (!Equals(processor.Assembly.GetName().Version, new Version(2, 4, 2, 0)))
                return null;

            const BindingFlags members = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.NonPublic;
            FieldInfo? locker = processor.GetField("locker", members);
            Type? sharedState = processor.Assembly.GetType("HarmonyLib.HarmonySharedState");
            FieldInfo? state = sharedState?.GetField("state", members);
            FieldInfo? originals = sharedState?.GetField("originals", members);
            MethodInfo? readPatchInfo = sharedState?.GetMethod("GetPatchInfo", members, null, new[] { typeof(MethodBase) }, null);
            FieldInfo? detours = processor.Assembly.GetType("HarmonyLib.PatchTools")?.GetField("detours", members);
            if (locker == null || !locker.IsInitOnly || locker.FieldType != typeof(object) ||
                state == null || !state.IsInitOnly || state.FieldType != typeof(Dictionary<MethodBase, byte[]>) ||
                originals == null || !originals.IsInitOnly || originals.FieldType != typeof(Dictionary<MethodInfo, MethodBase>) ||
                readPatchInfo?.ReturnType != typeof(PatchInfo) ||
                detours == null || !detours.IsInitOnly || !IsNativeDetourDictionary(detours.FieldType))
                return null;

            Type detourType = detours.FieldType.GetGenericArguments()[1];
            PropertyInfo? target = detourType.GetProperty("Target");
            PropertyInfo? isApplied = detourType.GetInterfaces()
                .Select(contract => contract.GetProperty("IsApplied"))
                .FirstOrDefault(property => property != null);
            object? mutation = locker.GetValue(null);
            var serializedState = state.GetValue(null) as Dictionary<MethodBase, byte[]>;
            var publishedWrappers = originals.GetValue(null) as Dictionary<MethodInfo, MethodBase>;
            var activeDetours = detours.GetValue(null) as IDictionary;
            if (mutation == null || serializedState == null || publishedWrappers == null || activeDetours == null ||
                target?.PropertyType != typeof(MethodBase) || isApplied?.PropertyType != typeof(bool))
                return null;
            return new HarmonyRegistryBoundary(mutation, serializedState, activeDetours, publishedWrappers, target, isApplied, readPatchInfo);
        }

        private static bool IsNativeDetourDictionary(Type type)
        {
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Dictionary<,>))
                return false;
            Type[] arguments = type.GetGenericArguments();
            return arguments[0] == typeof(MethodBase) && arguments[1].FullName == "MonoMod.Core.ICoreDetour";
        }

        private static bool HasSingleHarmonyProcessor()
        {
            try
            {
                Type processor = typeof(PatchProcessor);
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly != processor.Assembly &&
                        assembly.GetType(processor.FullName!, throwOnError: false) is Type other &&
                        other != processor)
                        return false;
                }
                return true;
            }
            catch (Exception exception) when (exception is TypeLoadException ||
                exception is System.IO.IOException || exception is NotSupportedException)
            {
                return false;
            }
        }

        // Harmony stores a module MVID and metadata token rather than an assembly instance.
        internal static bool HasUniqueLoadedPatchModule(Module candidate)
        {
            try
            {
                Guid mvid = candidate.ModuleVersionId;
                bool foundCandidate = false;
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    foreach (Module module in assembly.GetLoadedModules())
                    {
                        if (module.ModuleVersionId != mvid)
                            continue;
                        if (foundCandidate || !module.Equals(candidate))
                            return false;
                        foundCandidate = true;
                    }
                }
                return foundCandidate;
            }
            catch (Exception exception) when (exception is TypeLoadException || exception is ArgumentException ||
                exception is System.IO.IOException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidOperationException || exception is BadImageFormatException)
            {
                return false;
            }
        }

        private static MethodInfo? RegisterHarmonyPatch(Harmony harmony, HarmonyPatchContractBinding binding)
        {
            var method = new HarmonyMethod(binding.PatchMethod);
            switch (binding.PatchKind)
            {
                case HarmonyPatchContractKind.Prefix: return harmony.Patch(binding.TargetMethod, prefix: method);
                case HarmonyPatchContractKind.Postfix: return harmony.Patch(binding.TargetMethod, postfix: method);
                case HarmonyPatchContractKind.Transpiler: return harmony.Patch(binding.TargetMethod, transpiler: method);
                case HarmonyPatchContractKind.Finalizer: return harmony.Patch(binding.TargetMethod, finalizer: method);
                default: throw new ArgumentOutOfRangeException(nameof(binding.PatchKind), binding.PatchKind,
                    "Unknown prepared Harmony patch kind.");
            }
        }

        private static IReadOnlyList<string> RollBackExactInstalledMethods(
            Harmony harmony,
            IReadOnlyList<(HarmonyPatchContractBinding Binding, Patch Expected, (object? Instance, bool IsApplied) PriorDetour)> attemptedPatches,
            Dictionary<MethodBase, HarmonyPublication?> publications,
            HarmonyRegistryBoundary? boundary,
            MoonoPickupPublicationReceipts? receipts)
        {
            var unresolved = new List<string>();
            for (int patchIndex = attemptedPatches.Count - 1;
                 patchIndex >= 0;
                 patchIndex--)
            {
                var (attempt, expected, priorDetour) = attemptedPatches[patchIndex];
                try
                {
                    if (!HasUniqueLoadedPatchModule(attempt.PatchMethod.Module))
                    {
                        RecordResidual("the patch module is ambiguous");
                        continue;
                    }
                    var matches = GetRegistrations(attempt).ToArray();
                    if (matches.Length == 0)
                    {
                        if (boundary == null || !boundary.CanVerifyPublication(attempt.TargetMethod, receipts) ||
                            !boundary.IsSameDetour(attempt.TargetMethod, priorDetour))
                            RecordResidual("registry metadata disappeared and the previous detour could not be verified");
                        continue;
                    }
                    MethodBase target = attempt.TargetMethod;
                    if (boundary == null || matches.Length != 1 || matches[0].Kind != attempt.PatchKind ||
                        !MatchesAttempt(matches[0].Patch, expected) || !boundary.CanVerifyPublication(target, receipts) ||
                        !publications.TryGetValue(target, out HarmonyPublication? owned) || owned == null)
                    {
                        RecordResidual("the installation could not establish exclusive ownership of the registration and detour");
                        continue;
                    }

                    HarmonyPublication prior = boundary.ReadPublication(target);
                    if (!owned.Value.IsSamePublication(prior))
                    {
                        RecordResidual("Harmony published a different registration or detour after the batch operation");
                        continue;
                    }

                    if (!HasUniqueRebuildModules(target))
                    {
                        publications[target] = null;
                        RecordResidual("a surviving callback module is ambiguous");
                        continue;
                    }
                    if (!boundary.HasVerifiableExactRemoval(attempt) ||
                        (receipts == null && !boundary.IsStockHarmonyRemovalPath()))
                    {
                        publications[target] = null;
                        RecordResidual("the unpatch can execute code outside the stock Harmony removal path");
                        continue;
                    }
                    Patches before = Harmony.GetPatchInfo(target)!;
                    harmony.Unpatch(attempt.TargetMethod, attempt.PatchMethod);
                    if (!HasExactRemovalDelta(before, Harmony.GetPatchInfo(target), attempt.PatchMethod) ||
                        !boundary.CanVerifyPublication(target, receipts))
                    {
                        publications[target] = null;
                        RecordResidual("the exact removal could not be confirmed");
                        continue;
                    }
                    boundary.TrackPublication(target, prior, publications, receipts);
                }
                catch (Exception exception)
                {
                    // An uninspectable entry must not prevent compensation of others.
                    publications[attempt.TargetMethod] = null;
                    RecordResidual("rollback failed with " + exception.GetType().Name);
                }

                void RecordResidual(string reason) => unresolved.Add(GetMethodDisplayName(attempt.TargetMethod) +
                    " / " + attempt.PatchMethod.Name + " could not be restored because " + reason + ".");
            }
            return unresolved;
        }

        private static Patch DescribeExpectedBinding(Harmony harmony, HarmonyPatchContractBinding binding)
        {
            Patches? current = Harmony.GetPatchInfo(binding.TargetMethod);
            // Harmony appends a single patch using the current count for its kind.
            int index = binding.PatchKind switch
            {
                HarmonyPatchContractKind.Prefix => current?.Prefixes.Count ?? 0,
                HarmonyPatchContractKind.Postfix => current?.Postfixes.Count ?? 0,
                HarmonyPatchContractKind.Transpiler => current?.Transpilers.Count ?? 0,
                HarmonyPatchContractKind.Finalizer => current?.Finalizers.Count ?? 0,
                _ => throw new HarmonyPatchContractViolationException("Unknown prepared Harmony patch kind.")
            };
            return new Patch(new HarmonyMethod(binding.PatchMethod), index, harmony.Id);
        }

        private static bool MatchesAttempt(Patch actual, Patch expected) =>
            actual.owner == expected.owner && actual.index == expected.index && actual.priority == expected.priority &&
            actual.debug == expected.debug && actual.before.SequenceEqual(expected.before, StringComparer.Ordinal) &&
            actual.after.SequenceEqual(expected.after, StringComparer.Ordinal);

        private static IEnumerable<(Patch Patch, HarmonyPatchContractKind? Kind)> GetRegistrations(
            HarmonyPatchContractBinding binding)
        {
            Patches? patches = Harmony.GetPatchInfo(binding.TargetMethod);
            if (patches == null)
                return Enumerable.Empty<(Patch, HarmonyPatchContractKind?)>();

            return WithKind(patches.Prefixes, HarmonyPatchContractKind.Prefix)
                .Concat(WithKind(patches.Postfixes, HarmonyPatchContractKind.Postfix))
                .Concat(WithKind(patches.Transpilers, HarmonyPatchContractKind.Transpiler))
                .Concat(WithKind(patches.Finalizers, HarmonyPatchContractKind.Finalizer))
                .Concat(WithKind(patches.InnerPrefixes, null))
                .Concat(WithKind(patches.InnerPostfixes, null))
                .Where(registration => Equals(registration.Patch.PatchMethod, binding.PatchMethod));
        }

        private static IEnumerable<(Patch Patch, HarmonyPatchContractKind? Kind)> WithKind(
            IEnumerable<Patch> patches, HarmonyPatchContractKind? kind) =>
            patches.Select(patch => (patch, kind));

        private static bool HasUniqueRebuildModules(MethodBase target)
        {
            Patches? patches = Harmony.GetPatchInfo(target);
            return patches == null || EnumeratePatchEntries(patches)
                .Select(patch => patch.PatchMethod.Module).Distinct().All(HasUniqueLoadedPatchModule);
        }

        private static IEnumerable<Patch> EnumeratePatchEntries(Patches patches) =>
            patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers)
                .Concat(patches.Finalizers).Concat(patches.InnerPrefixes).Concat(patches.InnerPostfixes);

        private static bool HasExactRemovalDelta(Patches before, Patches? after, MethodInfo removed) =>
            Preserved(before.Prefixes, after?.Prefixes, removed) && Preserved(before.Postfixes, after?.Postfixes, removed) &&
            Preserved(before.Transpilers, after?.Transpilers, removed) && Preserved(before.Finalizers, after?.Finalizers, removed) &&
            Preserved(before.InnerPrefixes, after?.InnerPrefixes, removed) && Preserved(before.InnerPostfixes, after?.InnerPostfixes, removed);

        private static bool Preserved(IEnumerable<Patch> before, IEnumerable<Patch>? after, MethodInfo removed)
        {
            Patch[] surviving = before.Where(patch => !Equals(patch.PatchMethod, removed)).ToArray();
            Patch[] actual = after?.ToArray() ?? Array.Empty<Patch>();
            return surviving.Length == actual.Length && surviving.Zip(actual,
                (expected, observed) => Equals(expected.PatchMethod, observed.PatchMethod) && MatchesAttempt(observed, expected)).All(matches => matches);
        }

        private static void CacheGameLoadAuthorityOutcome(
            Game game,
            bool wasAuthorized)
        {
            mostRecentlyEvaluatedGameLoad = new WeakReference<Game>(game);
            mostRecentGameLoadWasAuthorized = wasAuthorized;
        }

        private static void ValidateHarmonyOwner(Harmony harmony)
        {
            if (harmony == null)
            {
                throw new ArgumentNullException(nameof(harmony));
            }

            if (!string.Equals(
                    harmony.Id,
                    HarmonyOwner,
                    StringComparison.Ordinal))
            {
                throw new HarmonyPatchContractViolationException(
                    "Delivery Temperature Limit requires Harmony owner '" +
                    HarmonyOwner +
                    "', but ONI supplied '" +
                    harmony.Id +
                    "'.");
            }
        }

        private static string GetMethodDisplayName(MethodBase method) =>
            (method.DeclaringType?.FullName ?? "<unknown-type>") +
            "." +
            method.Name;

        private enum RuntimePatchInstallerState
        {
            NotStarted,
            Verifying,
            Installed,
            Failed
        }

        internal readonly struct HarmonyPublication
        {
            internal HarmonyPublication(byte[]? metadata, (object? Instance, bool IsApplied) detour, int? version)
            {
                Metadata = metadata;
                Detour = detour;
                Version = version;
            }

            internal byte[]? Metadata { get; }
            internal (object? Instance, bool IsApplied) Detour { get; }
            internal int? Version { get; }

            internal bool IsSamePublication(HarmonyPublication other) =>
                ReferenceEquals(Metadata, other.Metadata) && ReferenceEquals(Detour.Instance, other.Detour.Instance) &&
                Detour.IsApplied == other.Detour.IsApplied;
        }

        private sealed class HarmonyRegistryBoundary
        {
            private readonly Dictionary<MethodInfo, MethodBase> publishedWrappers;
            private readonly PropertyInfo detourTarget;
            private readonly PropertyInfo detourApplied;
            private readonly MethodInfo readPatchInfo;

            internal HarmonyRegistryBoundary(object mutation, Dictionary<MethodBase, byte[]> state, IDictionary detours,
                Dictionary<MethodInfo, MethodBase> publishedWrappers, PropertyInfo detourTarget, PropertyInfo detourApplied,
                MethodInfo readPatchInfo)
            {
                Mutation = mutation;
                State = state;
                Detours = detours;
                this.publishedWrappers = publishedWrappers;
                this.detourTarget = detourTarget;
                this.detourApplied = detourApplied;
                this.readPatchInfo = readPatchInfo;
            }

            internal object Mutation { get; }
            internal Dictionary<MethodBase, byte[]> State { get; }
            internal IDictionary Detours { get; }

            internal bool IsUnpatched(MethodBase method) => !State.ContainsKey(method) && !Detours.Contains(method);

            internal bool IsStockHarmonyRemovalPath()
            {
                Assembly harmonyAssembly = typeof(PatchProcessor).Assembly;
                return !Detours.Keys.OfType<MethodBase>().Any(method =>
                    (method.Module.Assembly == harmonyAssembly ||
                        method.Module.Assembly.GetName().Name?.StartsWith("MonoMod.", StringComparison.Ordinal) == true) &&
                    ReadDetour(method).IsApplied);
            }

            internal bool HasVerifiableExactRemoval(HarmonyPatchContractBinding binding)
            {
                MethodInfo? unpatch = typeof(Harmony).GetMethod(nameof(Harmony.Unpatch), new[] { typeof(MethodBase), typeof(MethodInfo) });
                MethodInfo? createProcessor = typeof(Harmony).GetMethod(nameof(Harmony.CreateProcessor), new[] { typeof(MethodBase) });
                MethodInfo? processorUnpatch = typeof(PatchProcessor).GetMethod(nameof(PatchProcessor.Unpatch), new[] { typeof(MethodInfo) });
                ConstructorInfo? processorConstructor = typeof(PatchProcessor).GetConstructor(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                    new[] { typeof(Harmony), typeof(MethodBase) }, null);
                MethodInfo? remove = typeof(PatchInfo).GetMethod("RemovePatch", BindingFlags.Instance | BindingFlags.NonPublic |
                    BindingFlags.Public | BindingFlags.DeclaredOnly, null, new[] { typeof(MethodInfo) }, null);
                Patches? registered = Harmony.GetPatchInfo(binding.TargetMethod);
                bool innerDestinationsUnchanged = registered == null ||
                    (registered.InnerPrefixes.Count == 0 && registered.InnerPostfixes.Count == 0);
                return innerDestinationsUnchanged && unpatch != null && createProcessor != null && processorUnpatch != null &&
                    processorConstructor != null && remove != null && IsUnpatched(unpatch) && IsUnpatched(createProcessor) &&
                    IsUnpatched(processorUnpatch) && IsUnpatched(processorConstructor) && IsUnpatched(remove) &&
                    RebuildUsesVerifiedCallbacks(binding.TargetMethod, binding.PatchMethod);
            }

            internal bool RebuildUsesVerifiedCallbacks(MethodBase target, MethodInfo? removed = null)
            {
                Patches? registered = Harmony.GetPatchInfo(target);
                if (registered == null)
                    return true;
                return registered.InnerPrefixes.Count == 0 && registered.InnerPostfixes.Count == 0 &&
                    !EnumeratePatchEntries(registered).Any(patch => !Equals(patch.PatchMethod, removed) &&
                        (patch.PatchMethod.ContainsGenericParameters || ActiveHarmonyPrefixDescriptor.IsPatchMethodFactory(patch.PatchMethod))) &&
                    !registered.Transpilers.Any(patch => !Equals(patch.PatchMethod, removed) &&
                        (patch.PatchMethod.Module != typeof(DeliveryTemperatureRuntimePatchInstaller).Module || !IsUnpatched(patch.PatchMethod)));
            }

            internal void VerifyEffectiveDecisionPlacements(VerifiedYieldingPrefix? proof, MoonoPickupPublicationReceipts receipts)
            {
                if (!receipts.IsFor(State))
                    throw new HarmonyPatchContractViolationException("The Moono publisher does not cover this Harmony registry.");

                foreach (MethodBase target in Detours.Keys.OfType<MethodBase>())
                {
                    MethodInfo[]? callbacks;
                    try
                    {
                        var (detour, isApplied) = ReadDetour(target);
                        if (detour == null || !isApplied)
                            continue;
                        MethodInfo? replacement = ReadIdentifiableTarget(detour);
                        callbacks = replacement == null ? null : receipts.ReadEffectiveDecisionCallbacks(target, replacement);
                    }
                    catch (Exception exception) when (PublicationEvidenceUnavailable(exception))
                    {
                        throw new HarmonyPatchContractViolationException(
                            "Could not read the applied Harmony detour on " + GetMethodDisplayName(target) + ".", exception);
                    }
                    if (callbacks == null)
                        throw new HarmonyPatchContractViolationException(
                            "Could not verify the effective Moono decision callback placements on " + GetMethodDisplayName(target) + ".");
                    if (callbacks.Any(callback => proof?.AllowsDecisionCallbackOn(target, callback) != true))
                        throw new HarmonyPatchContractViolationException(
                            "An executing Moono decision callback is registered outside its expected role on " + GetMethodDisplayName(target) + ".");
                }
            }

            internal bool CanVerifyPublication(MethodBase method, MoonoPickupPublicationReceipts? receipts,
                MethodInfo? replacement = null) => receipts == null
                ? HasPublishedWrapper(method, replacement)
                : HasPublisherReceipt(method, receipts) && (replacement == null || HasPublishedWrapper(method, replacement));

            internal bool HasPublisherReceiptForProofMethod(MethodBase method, MoonoPickupPublicationReceipts receipts)
            {
                if (!HasPublisherReceipt(method, receipts))
                    return false;
                return !method.ContainsGenericParameters || Detours.Keys.OfType<MethodBase>()
                    .Where(key => !(key is DynamicMethod) && Equals(key.Module, method.Module) && key.MetadataToken == method.MetadataToken)
                    .All(key => HasPublisherReceipt(key, receipts));
            }

            // Read the publisher's record under the same state and detour locks as the registry snapshot.
            internal bool HasPublisherReceipt(MethodBase method, MoonoPickupPublicationReceipts receipts)
            {
                if (!receipts.IsFor(State))
                    return false;
                if (IsUnpatched(method))
                    return true;
                if (!receipts.TryGet(method, out var receipt))
                    return false;

                try
                {
                    bool hasMetadata = State.TryGetValue(method, out byte[]? metadata);
                    if (receipt.Metadata != null)
                        return ReferenceEquals(metadata, receipt.Metadata) && HasMatchingPublication(method, receipt.Replacement);

                    // Moono can publish an original-code copy without a PatchInfo row.
                    return !hasMetadata && ReadAppliedReplacement(method) is MethodInfo actual &&
                        Equals(actual, AccessTools.Identifiable(receipt.Replacement));
                }
                catch (Exception exception) when (PublicationEvidenceUnavailable(exception))
                {
                    return false;
                }
            }

            internal (object? Instance, bool IsApplied) ReadDetour(MethodBase method)
            {
                object? instance = Detours[method];
                return (instance, instance != null && detourApplied.GetValue(instance) is true);
            }

            internal bool IsSameDetour(MethodBase method, (object? Instance, bool IsApplied) prior)
            {
                var current = ReadDetour(method);
                return ReferenceEquals(current.Instance, prior.Instance) && current.IsApplied == prior.IsApplied;
            }

            internal HarmonyPublication ReadPublication(MethodBase method)
            {
                State.TryGetValue(method, out byte[]? metadata);
                int? version = metadata == null ? 0 : (readPatchInfo.Invoke(null, new object[] { method }) as PatchInfo)?.VersionCount;
                return new HarmonyPublication(metadata, ReadDetour(method), version);
            }

            internal bool IsCurrentPublication(MethodBase method, HarmonyPublication expected)
            {
                try
                {
                    return State.TryGetValue(method, out byte[]? metadata) && ReferenceEquals(metadata, expected.Metadata) &&
                        IsSameDetour(method, expected.Detour);
                }
                catch (Exception exception) when (PublicationEvidenceUnavailable(exception))
                {
                    return false;
                }
            }

            internal void TrackPublication(MethodBase method, HarmonyPublication prior,
                Dictionary<MethodBase, HarmonyPublication?> publications, MoonoPickupPublicationReceipts? receipts,
                MethodInfo? replacement = null)
            {
                try
                {
                    HarmonyPublication current = ReadPublication(method);
                    if (replacement == null && prior.IsSamePublication(current))
                        return;

                    // Track one publication made by this call, beginning at the last
                    // publication attributed to the batch on this target, if any.
                    if ((!publications.TryGetValue(method, out HarmonyPublication? last) ||
                        (last.HasValue && last.Value.IsSamePublication(prior))) &&
                        prior.Version is int version && version >= 0 && current.Version == (long)version + 1 &&
                        current.Metadata != null && CanVerifyPublication(method, receipts, replacement))
                    {
                        publications[method] = current;
                        return;
                    }
                }
                catch (Exception exception) when (PublicationEvidenceUnavailable(exception))
                {
                    // Failure to attribute a change must not hide the original registration error.
                }
                publications[method] = null;
            }

            // Harmony records each actual replacement only after publishing its patch
            // info. A class unpatch can have changed the detour without reaching that
            // publication, even while the mutation, state and detour locks are held.
            internal bool HasPublishedWrapper(MethodBase method, MethodInfo? expectedReplacement = null)
            {
                try
                {
                    return HasMatchingPublication(method, expectedReplacement);
                }
                catch (Exception exception) when (PublicationEvidenceUnavailable(exception))
                {
                    return false;
                }
            }

            private bool HasMatchingPublication(MethodBase method, MethodInfo? expectedReplacement)
            {
                var detour = ReadDetour(method);
                if (detour.Instance == null)
                    return expectedReplacement == null && !State.ContainsKey(method);
                if (!detour.IsApplied || !State.ContainsKey(method))
                    return false;

                MethodInfo? identifiable = ReadIdentifiableTarget(detour.Instance);
                if (identifiable == null || (expectedReplacement != null &&
                    !Equals(identifiable, AccessTools.Identifiable(expectedReplacement))))
                    return false;

                lock (publishedWrappers)
                    return publishedWrappers.TryGetValue(identifiable, out MethodBase original) && Equals(original, method);
            }

            private MethodInfo? ReadAppliedReplacement(MethodBase method)
            {
                var (instance, isApplied) = ReadDetour(method);
                return instance != null && isApplied ? ReadIdentifiableTarget(instance) : null;
            }

            private MethodInfo? ReadIdentifiableTarget(object detour) =>
                detourTarget.GetValue(detour) is MethodInfo replacement ? AccessTools.Identifiable(replacement) as MethodInfo : null;

            private static bool PublicationEvidenceUnavailable(Exception exception) =>
                exception is TargetInvocationException || exception is ArgumentException ||
                exception is MemberAccessException || exception is InvalidOperationException ||
                exception is TypeLoadException || exception is NotSupportedException;
        }
    }
}
