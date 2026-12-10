#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Proves that an already-yielded Moono pickup prefix lets Klei group pickups.
    /// Discovery uses the active registration and loaded methods because Moono is the host.
    /// </summary>
    internal sealed class MoonoFetchByCellCompatibility
    {
        internal const string Owner = "OniMoono.Host.GameTweaks.fetch-by-cell";
        private const string StatsOwner = "OniMoono.Host.GameTweaks.fetch-stats";
        private const string FetchByCellTypeName = "OniMoono.GameTweaks.FetchByCell";
        private const BindingFlags DeclaredStatic =
            BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags DeclaredMembers =
            DeclaredStatic | BindingFlags.Instance;

        private readonly ActiveHarmonyPrefixDescriptor registration;
        private readonly MethodInfo managerPrefix;
        private readonly MethodInfo managerPostfix;
        private readonly MethodInfo groupPostfix;
        private readonly MethodInfo check;
        private readonly FieldInfo state;
        private readonly FieldInfo active;
        private readonly int off;
        private readonly HashSet<MethodBase> proofMethods;
        private readonly HashSet<int> proofMethodTokens;

        private MoonoFetchByCellCompatibility(
            ActiveHarmonyPrefixDescriptor registration, MethodInfo managerPrefix, MethodInfo managerPostfix,
            MethodInfo groupPostfix, MethodInfo check, FieldInfo state, FieldInfo active, int off,
            HashSet<MethodBase> proofMethods)
        {
            this.registration = registration;
            this.managerPrefix = managerPrefix;
            this.managerPostfix = managerPostfix;
            this.groupPostfix = groupPostfix;
            this.check = check;
            this.state = state;
            this.active = active;
            this.off = off;
            this.proofMethods = proofMethods;
            proofMethodTokens = new HashSet<int>(proofMethods.Select(method => method.MetadataToken));
        }

        internal static VerifiedYieldingPrefix? Prepare(
            IReadOnlyList<HarmonyPatchContractBinding> bindings,
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            MethodBase groupTarget = KleiPickupTemperatureGroupingPatches.ResolveFetchablesByPrefabIdUpdatePickupsTarget();
            ActiveHarmonyPrefixDescriptor? candidate = null;
            foreach (ActiveHarmonyPrefixDescriptor prefix in activePrefixes)
            {
                if (!Equals(prefix.TargetMethod, groupTarget) || !IsGroupingRegistration(prefix))
                    continue;

                if (candidate != null)
                    return null;
                candidate = prefix;
            }

            if (candidate == null)
                return null;
            MoonoFetchByCellCompatibility? proof = TryInspect(candidate);
            return proof == null ? null : new VerifiedYieldingPrefix(candidate,
                (stage, prefixPresent, registry) => proof.VerifyLive(stage, prefixPresent, registry, bindings));
        }

        internal static bool IsGroupingRegistration(ActiveHarmonyPrefixDescriptor registration)
        {
            if (registration.TargetMethod.DeclaringType != typeof(FetchManager.FetchablesByPrefabId) ||
                registration.TargetMethod.Name != "UpdatePickups" || registration.HarmonyOwner != Owner ||
                registration.PrefixMethod.DeclaringType?.FullName != FetchByCellTypeName ||
                registration.PrefixMethod.Name != "GroupPre" || registration.PrefixMethod.ReturnType != typeof(bool))
                return false;

            ParameterInfo[] parameters = registration.TargetMethod.GetParameters();
            return parameters.Length == 2 && parameters[0].ParameterType == typeof(Navigator) &&
                parameters[1].ParameterType == typeof(int);
        }

        /// <summary>
        /// Verifies the bodies and writers that make Off an absorbing state for pickup grouping.
        /// A live authority decision still requires the actual bindings and state.
        /// </summary>
        internal static MoonoFetchByCellCompatibility? TryInspect(ActiveHarmonyPrefixDescriptor registration)
        {
            try
            {
                MethodInfo groupPrefix = registration.PrefixMethod;
                Type? tweak = groupPrefix.DeclaringType;
                MethodBase groupTarget = KleiPickupTemperatureGroupingPatches.ResolveFetchablesByPrefabIdUpdatePickupsTarget();
                if (!Equals(registration.TargetMethod, groupTarget) || registration.HarmonyOwner != Owner ||
                    registration.IsPrefixMethodPatched || tweak?.FullName != FetchByCellTypeName ||
                    !DeliveryTemperatureRuntimePatchInstaller.HasUniqueLoadedPatchModule(groupPrefix.Module))
                    return null;

                if (!Equals(groupPrefix, PrivateMethod(tweak, "GroupPre", typeof(bool),
                    typeof(FetchManager.FetchablesByPrefabId), typeof(Navigator), typeof(int), typeof(bool))) ||
                    !HasNames(groupPrefix, "__instance", "worker_navigator", "worker", "__runOriginal"))
                    return null;

                MethodInfo? managerPrefix = PrivateMethod(tweak, "ManagerPre", typeof(void),
                    typeof(FetchManager), typeof(Navigator));
                MethodInfo? managerPostfix = PrivateMethod(tweak, "ManagerPost", typeof(void), typeof(FetchManager));
                MethodInfo? groupPostfix = PrivateMethod(tweak, "GroupPost", typeof(void),
                    typeof(FetchManager.FetchablesByPrefabId), typeof(Navigator));
                MethodInfo? check = PrivateMethod(tweak, "Check", typeof(void));
                FieldInfo? state = tweak.GetField("state", DeclaredStatic);
                FieldInfo? active = tweak.GetField("active", DeclaredStatic);
                Type? stateType = tweak.GetNestedType("State", BindingFlags.NonPublic);
                var inspectedMethods = new HashSet<MethodBase>();
                if (managerPrefix == null || managerPostfix == null || groupPostfix == null || check == null ||
                    state == null || active == null || !state.IsPrivate || !active.IsPrivate ||
                    state.IsInitOnly || active.IsInitOnly || state.FieldType != stateType ||
                    HasThreadOrContextStorage(state) || HasThreadOrContextStorage(active) ||
                    active.FieldType != typeof(bool) || stateType == null ||
                    !stateType.IsEnum || Enum.GetUnderlyingType(stateType) != typeof(int) ||
                    !TryGetOffValue(stateType, out int off) || !MoonoInactivePickupPath.HasTerminalOffDecision(check, state, off) ||
                    HasUnexpectedStateAccess(tweak, state, active, check,
                        managerPrefix, managerPostfix, inspectedMethods))
                    return null;

                foreach (bool verify in new[] { false, true })
                {
                    if (!MoonoInactivePickupPath.ReturnsInactive(groupPrefix, state, off, active, true, verify, 1) ||
                        !MoonoInactivePickupPath.ReturnsInactive(groupPrefix, state, off, active, false, verify, 1) ||
                        !MoonoInactivePickupPath.ReturnsInactive(managerPrefix, state, off, active, false, verify, null) ||
                        !MoonoInactivePickupPath.ReturnsInactive(managerPostfix, state, off, active, false, verify, null) ||
                        !MoonoInactivePickupPath.ReturnsInactive(groupPostfix, state, off, active, false, verify, null))
                        return null;
                }

                return new MoonoFetchByCellCompatibility(registration, managerPrefix, managerPostfix,
                    groupPostfix, check, state, active, off, inspectedMethods);
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return null;
            }
        }

        private void VerifyLive(
            RuntimeAuthorityVerificationStage stage,
            bool prefixPresent,
            HarmonyRegistrySnapshot? registry,
            IReadOnlyList<HarmonyPatchContractBinding> bindings)
        {
            if (registry == null)
                throw Refused(registration.TargetMethod, "the current Harmony registry was unavailable");

            if (stage == RuntimeAuthorityVerificationStage.AfterInstallation)
            {
                VerifyInstalledBindings(bindings, registry);
                if (!KleiPickupTemperatureGroupingPatches.UsesNativePickupComparerDelegate())
                    throw Refused(registration.TargetMethod, "the live pickup sort delegate has changed");
                foreach (MethodInfo helper in new[]
                {
                    KleiPickupTemperatureGroupingPatches.ResolveHaveSameTemperatureEligibilityClassTarget(),
                    KleiPickupTemperatureGroupingPatches.ResolveCompareTemperatureEligibilityClassesTarget(),
                    KleiPickupTemperatureGroupingPatches.ResolveTemperatureEligibilityClassKeyTarget(),
                })
                {
                    if (registry.Read(helper).Count != 0 || !registry.VerifyPickupWrapper(helper, Array.Empty<HarmonyPatchContractBinding>()))
                        throw Refused(registration.TargetMethod, "Harmony changed Supercooled pickup helper " + helper.Name);
                }
            }

            var dispatch = (Outer: KleiPickupTemperatureGroupingPatches.ResolvePickupDispatcherTarget(),
                Worker: KleiPickupTemperatureGroupingPatches.ResolvePickupWorkerRunTarget(),
                StaticRunner: KleiPickupTemperatureGroupingPatches.ResolvePickupJobRunnerTarget(),
                InstanceRunner: KleiPickupTemperatureGroupingPatches.ResolvePickupInstanceJobRunnerTarget());
            var collection = KleiPickupTemperatureGroupingPatches.ResolvePickupCollectionTargets();
            MethodInfo nextWorkItem = KleiPickupTemperatureGroupingPatches.ResolvePickupNextWorkItemTarget();
            var protectedTargets = new HashSet<MethodBase>(bindings.Select(binding => binding.TargetMethod))
            {
                dispatch.Outer,
                registration.TargetMethod,
                dispatch.Worker,
                dispatch.StaticRunner,
                dispatch.InstanceRunner,
                nextWorkItem,
                collection.Dispatch,
                collection.Count,
                collection.Add,
            };
            var companionDependencies = new HashSet<MethodBase>();
            bool callbacksRemain = VerifyRegistrations(dispatch, collection, nextWorkItem, protectedTargets, registry, bindings, prefixPresent,
                companionDependencies, out MethodInfo? offsetTranspiler);
            if (callbacksRemain)
                VerifyInactiveCallbacks(registry, companionDependencies);

            foreach (MethodBase target in protectedTargets)
            {
                if (!registry.VerifyPickupWrapper(target, bindings, Equals(target, dispatch.Outer) ? offsetTranspiler : null))
                    throw Refused(target, "the active pickup wrapper does not match the verified registrations");
            }
        }

        private void VerifyInactiveCallbacks(HarmonyRegistrySnapshot registry, HashSet<MethodBase> companionDependencies)
        {
            if (!DeliveryTemperatureRuntimePatchInstaller.HasUniqueLoadedPatchModule(registration.PrefixMethod.Module))
                throw Refused(registration.TargetMethod, "Moono's callback module is ambiguous in the loaded assemblies");

            foreach (MethodBase method in companionDependencies.Concat(proofMethods)
                .Concat(registry.Targets.Where(IsProofMethod)).Distinct())
            {
                if (registry.Read(method).Count != 0 ||
                    !registry.VerifyPickupWrapper(method, Array.Empty<HarmonyPatchContractBinding>()))
                    throw Refused(registration.TargetMethod, "Harmony changed Moono proof method " + method.Name);
            }

            try
            {
                if (state.GetValue(null) is Enum mode && Convert.ToInt32(mode) == off &&
                    active.GetValue(null) is false)
                    return;
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                throw Refused(registration.TargetMethod, "Moono's live state could not be read");
            }

            throw Refused(registration.TargetMethod, "Moono's pickup callbacks have yet to yield");
        }

        private bool VerifyRegistrations(
            (MethodInfo Outer, MethodInfo Worker, MethodInfo StaticRunner, MethodInfo InstanceRunner) dispatch,
            (MethodInfo Dispatch, MethodInfo Count, MethodInfo Add) collection,
            MethodInfo nextWorkItem,
            HashSet<MethodBase> protectedTargets, HarmonyRegistrySnapshot registry,
            IReadOnlyList<HarmonyPatchContractBinding> bindings, bool prefixPresent,
            HashSet<MethodBase> companionDependencies, out MethodInfo? offsetTranspiler)
        {
            offsetTranspiler = null;
            // A duplicate elsewhere can execute before the approved outer callback.
            int managerPrefixes = 0, managerPostfixes = 0, groupPrefixes = 0, groupPostfixes = 0;
            bool callbacksRemain = false;
            bool fastJobsSeen = false;
            MethodInfo comparer = KleiPickupTemperatureGroupingPatches.ResolvePickupComparerIncludingPriorityCompareTarget();
            MethodBase? potentiallySkippedTarget = null;
            var registeredStats = new HashSet<MethodInfo>();
            foreach (MethodBase target in registry.Targets)
            {
                foreach (HarmonyRegistration patch in registry.Read(target))
                {
                    // A transpiler or inner patch can change the worker's call to pickup grouping.
                    if (Equals(target, dispatch.Worker) && (patch.Kind == HarmonyPatchContractKind.Transpiler || patch.Kind == null))
                        throw Refused(target, "an unverified Harmony patch can bypass the pickup worker dispatch");

                    bool instanceRunner = Equals(target, dispatch.InstanceRunner);
                    if ((Equals(target, collection.Dispatch) || Equals(target, collection.Count) || Equals(target, collection.Add)) &&
                        (patch.Kind != HarmonyPatchContractKind.Prefix || ActiveHarmonyPrefixDescriptor.MaySkipOriginal(patch.Method)))
                        throw Refused(target, "an unverified Harmony patch can change pickup collection dispatch");

                    if (patch.Kind == HarmonyPatchContractKind.Prefix && protectedTargets.Contains(target))
                    {
                        if (HarmonyPickupArguments.CanWriteArguments(target, patch.Method) &&
                            !(patch.Owner == DeliveryTemperatureRuntimePatchInstaller.HarmonyOwner &&
                            bindings.Any(binding => binding.PatchKind == HarmonyPatchContractKind.Prefix &&
                                Equals(binding.TargetMethod, target) && Equals(binding.PatchMethod, patch.Method))))
                            throw Refused(target, "an unverified Harmony prefix can replace a pickup dispatch argument");
                        if (instanceRunner && ActiveHarmonyPrefixDescriptor.MaySkipOriginal(patch.Method))
                        {
                            if (fastJobsSeen || !MoonoFastJobsCompatibility.TryVerify(target, patch,
                                registration.PrefixMethod.Module, companionDependencies))
                                throw Refused(target, "an unverified Harmony prefix can replace the instance pickup job runner");
                            fastJobsSeen = true;
                            callbacksRemain = true;
                            continue;
                        }
                    }
                    bool pickupDecision = Equals(target, comparer) || Equals(target, nextWorkItem);
                    bool canAlterResult = patch.Kind == HarmonyPatchContractKind.Postfix || patch.Kind == HarmonyPatchContractKind.Finalizer;
                    if (pickupDecision && canAlterResult &&
                        (patch.Method.ReturnType != typeof(void) || HarmonyPickupArguments.CanWriteResult(target, patch.Method)))
                        throw Refused(target, "an unverified Harmony callback can replace the pickup decision result");

                    // A non-void prefix may also be a factory that returns the effective
                    // Boolean prefix. Harmony's registration exposes the factory method.
                    if ((Equals(target, dispatch.Outer) || Equals(target, registration.TargetMethod)) &&
                        patch.Kind == HarmonyPatchContractKind.Prefix &&
                        ActiveHarmonyPrefixDescriptor.MaySkipOriginal(patch.Method) &&
                        !Equals(patch.Method, registration.PrefixMethod))
                        potentiallySkippedTarget = target;

                    callbacksRemain |= IsProofMethod(patch.Method);
                    if (!IsDecisionMethod(patch.Method))
                    {
                        if (!protectedTargets.Contains(target) || !IsMoonoCallback(patch))
                            continue;

                        if (Equals(target, dispatch.Outer) && MoonoFastOffsetTablesCompatibility.TryVerify(
                            dispatch.Outer, patch, registration.PrefixMethod.Module, registry, companionDependencies))
                            offsetTranspiler = patch.Method;
                        else if (!(TryVerifyStatsCallback(dispatch.Outer, target, patch, companionDependencies) &&
                            registeredStats.Add(patch.Method)))
                            throw Refused(target, "Moono registered an unverified pickup callback " + patch.Method.Name);
                        callbacksRemain = true;
                        continue;
                    }

                    if (patch.Owner != Owner)
                        throw Refused(target, "a Moono decision callback has an unexpected Harmony owner");

                    if (Equals(patch.Method, managerPrefix) && Equals(target, dispatch.Outer) &&
                        patch.Kind == HarmonyPatchContractKind.Prefix)
                    {
                        managerPrefixes++;
                    }
                    else if (Equals(patch.Method, managerPostfix) && Equals(target, dispatch.Outer) &&
                        patch.Kind == HarmonyPatchContractKind.Postfix)
                    {
                        managerPostfixes++;
                    }
                    else if (Equals(patch.Method, registration.PrefixMethod) && Equals(target, registration.TargetMethod) &&
                        patch.Kind == HarmonyPatchContractKind.Prefix)
                    {
                        groupPrefixes++;
                    }
                    else if (Equals(patch.Method, groupPostfix) && Equals(target, registration.TargetMethod) &&
                        patch.Kind == HarmonyPatchContractKind.Postfix)
                    {
                        groupPostfixes++;
                    }
                    else
                        throw Refused(target, "a Moono decision callback is registered outside its expected role");
                }
            }

            if (groupPrefixes != (prefixPresent ? 1 : 0) ||
                managerPrefixes > 1 || managerPostfixes > 1 || groupPostfixes > 1 ||
                (prefixPresent && (managerPrefixes != 1 || managerPostfixes != 1 || groupPostfixes != 1)))
                throw Refused(registration.TargetMethod, "Moono's pickup callback registrations are incomplete or duplicated");

            if (potentiallySkippedTarget != null)
                throw Refused(potentiallySkippedTarget, "a skipping Harmony prefix or factory can bypass the pickup path");

            return callbacksRemain;
        }

        private bool IsMoonoCallback(HarmonyRegistration patch)
        {
            Assembly assembly = patch.Method.Module.Assembly;
            if (ReferenceEquals(assembly, registration.PrefixMethod.Module.Assembly) ||
                patch.Owner.StartsWith("OniMoono.Host.", StringComparison.Ordinal))
                return true;

            string? assemblyName = assembly.GetName().Name;
            return assemblyName == "OniMoono.GameTweaks" || assemblyName == "OniMoono";
        }

        private bool TryVerifyStatsCallback(
            MethodBase outer, MethodBase target, HarmonyRegistration patch, HashSet<MethodBase> dependencies)
        {
            if (patch.Owner != StatsOwner || patch.Method.DeclaringType != registration.PrefixMethod.DeclaringType)
                return false;

            string? expectedName = null;
            if (patch.Kind == HarmonyPatchContractKind.Prefix)
                expectedName = Equals(target, outer) ? "StatsMainPre" :
                    Equals(target, registration.TargetMethod) ? "StatsItemPre" : null;
            else if (patch.Kind == HarmonyPatchContractKind.Postfix)
                expectedName = Equals(target, outer) ? "StatsMainPost" :
                    Equals(target, registration.TargetMethod) ? "StatsItemPost" : null;

            try
            {
                return expectedName != null &&
                    Equals(patch.Method, PrivateMethod(patch.Method.DeclaringType!, expectedName, typeof(void))) &&
                    MoonoInactivePickupPath.IsTimingCallback(patch.Method, dependencies);
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return false;
            }
        }

        private bool IsDecisionMethod(MethodInfo method) =>
            Equals(method, check) || Equals(method, managerPrefix) || Equals(method, managerPostfix) ||
            Equals(method, groupPostfix) || Equals(method, registration.PrefixMethod);

        // A constructed generic method or declaring type shares its definition's metadata
        // token. Check both using the actual loaded module that supplied the proof.
        private bool IsProofMethod(MethodBase method) =>
            !(method is DynamicMethod) && method.Module.Equals(registration.PrefixMethod.Module) &&
            proofMethodTokens.Contains(method.MetadataToken);

        private static void VerifyInstalledBindings(
            IReadOnlyList<HarmonyPatchContractBinding> bindings, HarmonyRegistrySnapshot registry)
        {
            var verifiedModules = new HashSet<Module>();
            foreach (HarmonyPatchContractBinding binding in bindings)
            {
                Module module = binding.PatchMethod.Module;
                if (verifiedModules.Add(module) && !DeliveryTemperatureRuntimePatchInstaller.HasUniqueLoadedPatchModule(module))
                    throw Refused(binding.TargetMethod, "Supercooled's callback module is ambiguous in the loaded assemblies");

                HarmonyRegistration[] matching = registry.Read(binding.TargetMethod)
                    .Where(patch => Equals(patch.Method, binding.PatchMethod)).Take(2).ToArray();
                if (matching.Length != 1 || matching[0].Owner != DeliveryTemperatureRuntimePatchInstaller.HarmonyOwner ||
                    matching[0].Kind != binding.PatchKind || registry.Read(binding.PatchMethod).Count != 0 ||
                    !registry.VerifyPickupWrapper(binding.PatchMethod, Array.Empty<HarmonyPatchContractBinding>()))
                    throw Refused(binding.TargetMethod, "Supercooled could not verify its installed binding " +
                        binding.PatchMethod.Name);
            }

            foreach (MethodBase target in bindings.Select(binding => binding.TargetMethod).Distinct())
            {
                if (!registry.VerifyPickupWrapper(target, bindings))
                    throw Refused(target, "the installed pickup wrapper does not match the verified bindings");
            }
        }

        private static HarmonyPatchContractViolationException Refused(MethodBase target, string reason) =>
            new HarmonyPatchContractViolationException(
                "Pickup grouping authority failed for " + target.DeclaringType?.FullName + "." + target.Name +
                " because " + reason + ".");

        private static MethodInfo? PrivateMethod(Type type, string name, Type result, params Type[] parameters)
        {
            MethodInfo? method = type.GetMethod(name, DeclaredStatic, null, parameters, null);
            return method is { IsPrivate: true, IsGenericMethod: false } && method.ReturnType == result
                ? method : null;
        }

        private static bool HasNames(MethodInfo method, params string[] names) =>
            method.GetParameters().Select(parameter => parameter.Name).SequenceEqual(names);

        // A Unity-thread observation must describe the flags that pickup workers read.
        private static bool HasThreadOrContextStorage(FieldInfo field) =>
            field.IsDefined(typeof(ThreadStaticAttribute), inherit: false) ||
            field.IsDefined(typeof(ContextStaticAttribute), inherit: false);

        private static bool TryGetOffValue(Type state, out int off)
        {
            off = 0;
            if (!(state.GetField("Off")?.GetRawConstantValue() is int offValue) ||
                !(state.GetField("On")?.GetRawConstantValue() is int onValue) ||
                !(state.GetField("Unchecked")?.GetRawConstantValue() is int uncheckedValue) ||
                offValue == onValue || offValue == uncheckedValue || onValue == uncheckedValue)
                return false;

            off = offValue;
            return true;
        }

        private static bool HasUnexpectedStateAccess(
            Type type, FieldInfo state, FieldInfo active, MethodInfo check,
            MethodInfo managerPrefix, MethodInfo managerPostfix, HashSet<MethodBase> inspectedMethods)
        {
            foreach (MethodBase method in type.GetMethods(DeclaredMembers).Cast<MethodBase>()
                .Concat(type.GetConstructors(DeclaredMembers)))
            {
                if (method.GetMethodBody() == null)
                    return true;
                inspectedMethods.Add(method);
                foreach (KeyValuePair<OpCode, object> instruction in PatchProcessor.ReadMethodBody(method))
                {
                    if (Equals(instruction.Value, check) &&
                        (!Equals(method, managerPrefix) || instruction.Key != OpCodes.Call))
                        return true;

                    bool touchesState = Equals(instruction.Value, state);
                    bool touchesActive = Equals(instruction.Value, active);
                    if (!(touchesState || touchesActive) || instruction.Key == OpCodes.Ldsfld)
                        continue;
                    if (instruction.Key != OpCodes.Stsfld ||
                        (touchesState && !Equals(method, check)) ||
                        (touchesActive && !Equals(method, managerPrefix) && !Equals(method, managerPostfix)))
                        return true;
                }
            }

            foreach (Type child in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (HasUnexpectedStateAccess(child, state, active, check, managerPrefix, managerPostfix, inspectedMethods))
                    return true;
            }
            return false;
        }

        private static bool EvidenceUnavailable(Exception exception) =>
            exception is ArgumentException || exception is InvalidOperationException ||
            exception is TypeLoadException || exception is AmbiguousMatchException ||
            exception is MemberAccessException || exception is TypeInitializationException ||
            exception is BadImageFormatException || exception is System.IO.IOException ||
            exception is NotSupportedException || exception is InvalidProgramException ||
            exception is TargetInvocationException;
    }
}
