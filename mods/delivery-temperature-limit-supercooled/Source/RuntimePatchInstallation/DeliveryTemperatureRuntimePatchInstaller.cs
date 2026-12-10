#nullable enable

using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
                ApplyPreparedPatchesWithExactRollback(
                    harmony,
                    preparedPatches);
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
                    lock (startupBoundary.Mutation)
                    lock (startupBoundary.State)
                    lock (startupBoundary.Detours)
                    {
                        // Selection may have taken time. Verify and install against
                        // a fresh snapshot while the same Harmony monitors are held.
                        VerifiedYieldingPrefix? yieldingPrefix = patchPlan.AuthorityRequirements
                            .Select(requirement => requirement.VerifiedYieldingPrefix)
                            .SingleOrDefault(prefix => prefix != null);
                        startupRegistry = ReadHarmonyRegistry(includeOtherKinds: yieldingPrefix != null, discoverMoono: true, startupBoundary);
                        startupActivePrefixes = startupRegistry.ActivePrefixes;
                        patchPlan.VerifySelectedAuthority(startupActivePrefixes, registry: startupRegistry);
                        HarmonyPatchContractBindingVerifier.VerifiedBindings preparedPatches = PrepareSelectedRuntimePatches(patchPlan);

                        System.Action? verifyInstallation = null;
                        if (yieldingPrefix != null)
                        {
                            verifyInstallation = () =>
                            {
                                HarmonyRegistrySnapshot installedRegistry = ReadHarmonyRegistry(
                                    includeOtherKinds: true, discoverMoono: false, startupBoundary);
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
                        ApplyPreparedPatchesWithExactRollback(harmony, preparedPatches, verifyInstallation);
                        installedPatchPlan = patchPlan;
                        installedHarmony = harmony;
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

                bool verifyExecutablePath = patchPlan.AuthorityRequirements.Any(requirement => requirement.VerifiedYieldingPrefix != null);
                HarmonyRegistryBoundary? boundary = verifyExecutablePath ? ResolveRegistryBoundary() : null;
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
                return authorized;

                bool AuthorizeAndStart()
                {
                    try
                    {
                        if (verifyExecutablePath && boundary == null)
                            throw new HarmonyPatchContractViolationException(
                                "Could not capture and verify Moono pickup authority during game load.");
                        HarmonyRegistrySnapshot registry = boundary == null ? CaptureHarmonyRegistry() :
                            ReadHarmonyRegistry(includeOtherKinds: true, discoverMoono: false, boundary);
                        patchPlan.VerifySelectedAuthority(registry.ActivePrefixes, RuntimeAuthorityVerificationStage.AfterInstallation, registry);
                    }
                    catch (HarmonyPatchContractViolationException exception)
                    {
                        refusal = exception;
                        return false;
                    }

                    _ = DeliveryTemperatureGameSessionHost.EnsureGameSession(game.GetInstanceID());
                    CacheGameLoadAuthorityOutcome(game, wasAuthorized: true);
                    return true;
                }
            }
        }

        internal static HarmonyRegistrySnapshot CaptureHarmonyRegistry(
            bool includeOtherKinds = false, bool discoverMoono = false)
        {
            HarmonyRegistryBoundary? boundary = ResolveRegistryBoundary();
            if (boundary != null)
            {
                lock (boundary.Mutation)
                lock (boundary.State)
                lock (boundary.Detours)
                    return ReadHarmonyRegistry(includeOtherKinds, discoverMoono, boundary);
            }

            return ReadHarmonyRegistry(includeOtherKinds, discoverMoono, boundary: null);
        }

        private static HarmonyRegistrySnapshot ReadHarmonyRegistry(
            bool includeOtherKinds, bool discoverMoono, HarmonyRegistryBoundary? boundary)
        {
            var observed = new Dictionary<MethodBase, Patches>();
            foreach (MethodBase targetMethod in Harmony.GetAllPatchedMethods())
            {
                Patches? patchInformation = Harmony.GetPatchInfo(targetMethod);
                if (patchInformation != null && patchInformation.Owners.Count != 0)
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
            IEnumerable<MethodBase>? wrapperTargets = null;
            Func<MethodBase, IReadOnlyList<HarmonyPatchContractBinding>, MethodInfo?, bool>? verifyPickupWrapper = null;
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

                // Moono can recompile an inlined caller without publishing a patch
                // record. Compare the applied body even when Harmony has no metadata.
                Dictionary<MethodBase, MethodInfo> wrappers = boundary.ReadAppliedWrappers();
                var registryVersions = new Dictionary<MethodBase, byte[]>(boundary.State);
                wrapperTargets = boundary.Detours.Keys.Cast<MethodBase>().ToArray();
                verifyPickupWrapper = (target, bindings, offsetTranspiler) =>
                {
                    lock (boundary.Mutation)
                    lock (boundary.State)
                    lock (boundary.Detours)
                    {
                        registryVersions.TryGetValue(target, out byte[]? version);
                        wrappers.TryGetValue(target, out MethodInfo? replacement);
                        if (!boundary.MatchesObservation(target, version, replacement))
                            return false;
                        observed.TryGetValue(target, out Patches? patches);
                        return replacement == null ? patches == null : HarmonyPickupWrapperVerification.Verify(
                            target, replacement, patches, bindings, offsetTranspiler, version, HasOriginalBody,
                            boundary.Detours.Contains, boundary.Detours.Keys.Cast<MethodBase>());

                        bool HasOriginalBody(MethodInfo method)
                        {
                            if (observed.ContainsKey(method))
                                return false;
                            registryVersions.TryGetValue(method, out byte[]? methodVersion);
                            wrappers.TryGetValue(method, out MethodInfo? methodWrapper);
                            return boundary.MatchesObservation(method, methodVersion, methodWrapper) &&
                                (methodWrapper == null || HarmonyPickupWrapperVerification.Verify(method, methodWrapper, null,
                                    Array.Empty<HarmonyPatchContractBinding>(), null, methodVersion, _ => false,
                                    boundary.Detours.Contains, boundary.Detours.Keys.Cast<MethodBase>()));
                        }
                    }
                };
            }

            return new HarmonyRegistrySnapshot(prefixes.AsReadOnly(), registrations, verifyPickupWrapper, wrapperTargets);
        }

        private static void AddRegistrations(
            List<HarmonyRegistration> registrations, IEnumerable<Patch> patches,
            HarmonyPatchContractKind? kind, MethodBase target)
        {
            foreach (Patch patch in patches)
            {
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

            if (capabilityId.Equals(RuntimeCapabilityId.PickupTemperatureGrouping))
            {
                // Both the scheduler and the worker must reach the grouping method.
                var collection = KleiPickupTemperatureGroupingPatches.ResolvePickupCollectionTargets();
                foreach (MethodInfo upstream in new[]
                {
                    KleiPickupTemperatureGroupingPatches.ResolvePickupDispatcherTarget(),
                    KleiPickupTemperatureGroupingPatches.ResolvePickupWorkerRunTarget(),
                    KleiPickupTemperatureGroupingPatches.ResolvePickupJobRunnerTarget(),
                    KleiPickupTemperatureGroupingPatches.ResolvePickupNextWorkItemTarget(),
                    collection.Dispatch,
                    collection.Count,
                    collection.Add,
                })
                    requirements.Add(new RuntimeAuthorityRequirement(upstream,
                        RuntimeAuthorityRequirementKind.KleiOriginal, requiredHarmonyOwner: null,
                        requiredPrefixMethod: null, Array.Empty<string>()));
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
            KleiPickupTemperatureGroupingPatches
                .VerifyKleiPickupGroupingPatchContracts();
            MethodInfo updateTarget = KleiPickupTemperatureGroupingPatches
                .ResolveFetchablesByPrefabIdUpdatePickupsTarget();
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
                KleiPickupTemperatureGroupingPatches
                    .ResolvePickupComparerIncludingPriorityCompareTarget(),
                typeof(KleiPickupTemperatureGroupingPatches),
                nameof(KleiPickupTemperatureGroupingPatches
                    .PickupComparerTranspiler));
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

        private static void VerifyTranspiler(
            MethodInfo targetMethod,
            Func<IEnumerable<CodeInstruction>,
                System.Reflection.Emit.ILGenerator,
                IEnumerable<CodeInstruction>> transpiler)
        {
            System.Reflection.Emit.ILGenerator generator;
            List<CodeInstruction> instructions =
                PatchProcessor.GetOriginalInstructions(
                    targetMethod,
                    out generator);
            _ = new List<CodeInstruction>(
                transpiler(instructions, generator));
        }

        private static void VerifyTranspiler(
            MethodInfo targetMethod,
            Func<IEnumerable<CodeInstruction>, IEnumerable<CodeInstruction>>
                transpiler)
        {
            System.Reflection.Emit.ILGenerator generator;
            List<CodeInstruction> instructions =
                PatchProcessor.GetOriginalInstructions(
                    targetMethod,
                    out generator);
            _ = generator;
            _ = new List<CodeInstruction>(transpiler(instructions));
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
            System.Action? verifyInstallation = null) =>
            ApplyPatchBatch(harmony, preparedPatches, RegisterHarmonyPatch, verifyInstallation);

        private static void ApplyPatchBatch(
            Harmony harmony,
            HarmonyPatchContractBindingVerifier.VerifiedBindings preparedPatches,
            System.Action<Harmony, HarmonyPatchContractBinding> register,
            System.Action? verifyInstallation)
        {
            var attemptedPatches = new List<(HarmonyPatchContractBinding Binding, Patch Expected, (object? Instance, bool IsApplied) PriorDetour)>(
                preparedPatches.Count);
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

                for (int patchIndex = 0;
                     patchIndex < preparedPatches.Count;
                     patchIndex++)
                {
                    HarmonyPatchContractBinding preparedPatch =
                        preparedPatches[patchIndex];
                    // A previous registration can itself run reentrant patch code.
                    RequireUnregistered(preparedPatch);

                    // Registry removal alone cannot establish that the call's
                    // wrapper stopped executing. Retain each pre-call detour.
                    attemptedPatches.Add((preparedPatch, DescribeExpectedBinding(harmony, preparedPatch),
                        boundary.ReadDetour(preparedPatch.TargetMethod)));
                    register(harmony, preparedPatch);
                }
                verifyInstallation?.Invoke();
            }
            catch (Exception installationException)
            {
                int unresolved = RollBackExactInstalledMethods(harmony, attemptedPatches,
                    mutationLockTaken && stateLockTaken && detoursLockTaken && HasSingleHarmonyProcessor() ? boundary : null);
                if (unresolved == 0 && installationException is
                    HarmonyPatchContractViolationException)
                {
                    throw;
                }

                throw new HarmonyPatchContractViolationException(
                    "Delivery Temperature Limit patch application or readback failed. " +
                    (unresolved == 0
                        ? "Attempt-owned registrations were removed."
                        : "Unresolved Harmony changes require a fresh process. Count: " + unresolved + "."),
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

        private static HarmonyRegistryBoundary? ResolveRegistryBoundary()
        {
            Type processor = typeof(PatchProcessor);
            // Class unpatches use the state and detour monitors separately.
            // Hold both in Harmony's mutation order so an in-flight class job
            // cannot change the active wrapper during verification or acquire
            // a copy of the entries that exist only during a failed attempt.
            if (!Equals(processor.Assembly.GetName().Version, new Version(2, 4, 2, 0)) ||
                !HasSingleHarmonyProcessor())
                return null;

            const BindingFlags members = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.NonPublic;
            FieldInfo? locker = processor.GetField("locker", members);
            Type? sharedState = processor.Assembly.GetType("HarmonyLib.HarmonySharedState");
            FieldInfo? state = sharedState?.GetField("state", members);
            FieldInfo? originals = sharedState?.GetField("originals", members);
            FieldInfo? detours = processor.Assembly.GetType("HarmonyLib.PatchTools")?.GetField("detours", members);
            if (locker == null || !locker.IsInitOnly || locker.FieldType != typeof(object) ||
                state == null || !state.IsInitOnly || state.FieldType != typeof(Dictionary<MethodBase, byte[]>) ||
                originals == null || !originals.IsInitOnly || originals.FieldType != typeof(Dictionary<MethodInfo, MethodBase>) ||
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
            return new HarmonyRegistryBoundary(mutation, serializedState, activeDetours, publishedWrappers, target, isApplied);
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

        private static void RegisterHarmonyPatch(Harmony harmony, HarmonyPatchContractBinding binding)
        {
            var method = new HarmonyMethod(binding.PatchMethod);
            switch (binding.PatchKind)
            {
                case HarmonyPatchContractKind.Prefix: harmony.Patch(binding.TargetMethod, prefix: method); break;
                case HarmonyPatchContractKind.Postfix: harmony.Patch(binding.TargetMethod, postfix: method); break;
                case HarmonyPatchContractKind.Transpiler: harmony.Patch(binding.TargetMethod, transpiler: method); break;
                case HarmonyPatchContractKind.Finalizer: harmony.Patch(binding.TargetMethod, finalizer: method); break;
                default: throw new ArgumentOutOfRangeException(nameof(binding.PatchKind), binding.PatchKind,
                    "Unknown prepared Harmony patch kind.");
            }
        }

        private static int RollBackExactInstalledMethods(
            Harmony harmony,
            IReadOnlyList<(HarmonyPatchContractBinding Binding, Patch Expected, (object? Instance, bool IsApplied) PriorDetour)> attemptedPatches,
            HarmonyRegistryBoundary? boundary)
        {
            int unresolved = 0;
            for (int patchIndex = attemptedPatches.Count - 1;
                 patchIndex >= 0;
                 patchIndex--)
            {
                var (attempt, expected, priorDetour) = attemptedPatches[patchIndex];
                try
                {
                    if (!HasUniqueLoadedPatchModule(attempt.PatchMethod.Module))
                    {
                        unresolved++;
                        continue;
                    }
                    var matches = GetRegistrations(attempt).ToArray();
                    if (matches.Length == 0)
                    {
                        if (boundary == null || !boundary.HasPublishedWrapper(attempt.TargetMethod) ||
                            !boundary.IsSameDetour(attempt.TargetMethod, priorDetour))
                            unresolved++;
                        continue;
                    }
                    if (boundary == null || matches.Length != 1 || matches[0].Kind != attempt.PatchKind ||
                        !MatchesAttempt(matches[0].Patch, expected) || !boundary.HasPublishedWrapper(attempt.TargetMethod))
                    {
                        unresolved++;
                        continue;
                    }

                    harmony.Unpatch(attempt.TargetMethod, attempt.PatchMethod);
                    if (GetRegistrations(attempt).Any() || !boundary.HasPublishedWrapper(attempt.TargetMethod))
                        unresolved++;
                }
                catch (Exception)
                {
                    // An uninspectable entry must not prevent compensation of others.
                    unresolved++;
                }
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

        private sealed class HarmonyRegistryBoundary
        {
            private readonly Dictionary<MethodInfo, MethodBase> publishedWrappers;
            private readonly PropertyInfo detourTarget;
            private readonly PropertyInfo detourApplied;

            internal HarmonyRegistryBoundary(object mutation, Dictionary<MethodBase, byte[]> state, IDictionary detours,
                Dictionary<MethodInfo, MethodBase> publishedWrappers, PropertyInfo detourTarget, PropertyInfo detourApplied)
            {
                Mutation = mutation;
                State = state;
                Detours = detours;
                this.publishedWrappers = publishedWrappers;
                this.detourTarget = detourTarget;
                this.detourApplied = detourApplied;
            }

            internal object Mutation { get; }
            internal Dictionary<MethodBase, byte[]> State { get; }
            internal IDictionary Detours { get; }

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

            // Harmony records each actual replacement only after publishing its patch
            // info. A class unpatch can have changed the detour without reaching that
            // publication, even while the mutation, state and detour locks are held.
            internal bool HasPublishedWrapper(MethodBase method)
            {
                var detour = ReadDetour(method);
                if (detour.Instance == null)
                    return !State.ContainsKey(method);
                if (!detour.IsApplied || !State.ContainsKey(method))
                    return false;

                var replacement = detourTarget.GetValue(detour.Instance) as MethodInfo;
                var identifiable = replacement == null ? null : AccessTools.Identifiable(replacement) as MethodInfo;
                if (identifiable == null)
                    return false;

                lock (publishedWrappers)
                    return publishedWrappers.TryGetValue(identifiable, out MethodBase original) && Equals(original, method);
            }

            internal Dictionary<MethodBase, MethodInfo> ReadAppliedWrappers()
            {
                var result = new Dictionary<MethodBase, MethodInfo>();
                foreach (DictionaryEntry entry in Detours)
                {
                    if (entry.Key is MethodBase method && detourApplied.GetValue(entry.Value) is true &&
                        detourTarget.GetValue(entry.Value) is MethodInfo replacement)
                        result.Add(method, replacement);
                }
                return result;
            }

            internal bool MatchesObservation(MethodBase method, byte[]? version, MethodInfo? replacement)
            {
                State.TryGetValue(method, out byte[]? currentVersion);
                if (!ReferenceEquals(currentVersion, version))
                    return false;

                var current = ReadDetour(method);
                return replacement == null ? current.Instance == null : current.IsApplied &&
                    ReferenceEquals(detourTarget.GetValue(current.Instance), replacement);
            }

        }
    }
}
