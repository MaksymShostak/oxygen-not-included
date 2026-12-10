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
        private const string Owner = "OniMoono.Host.GameTweaks.fetch-by-cell";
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

        private MoonoFetchByCellCompatibility(
            ActiveHarmonyPrefixDescriptor registration, MethodInfo managerPrefix, MethodInfo managerPostfix,
            MethodInfo groupPostfix, MethodInfo check, FieldInfo state, FieldInfo active, int off)
        {
            this.registration = registration;
            this.managerPrefix = managerPrefix;
            this.managerPostfix = managerPostfix;
            this.groupPostfix = groupPostfix;
            this.check = check;
            this.state = state;
            this.active = active;
            this.off = off;
        }

        internal static VerifiedYieldingPrefix? Prepare(
            IReadOnlyList<HarmonyPatchContractBinding> bindings,
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            MethodBase groupTarget = KleiPickupTemperatureGroupingPatches.ResolveFetchablesByPrefabIdUpdatePickupsTarget();
            ActiveHarmonyPrefixDescriptor? candidate = null;
            foreach (ActiveHarmonyPrefixDescriptor prefix in activePrefixes)
            {
                if (!Equals(prefix.TargetMethod, groupTarget) ||
                    !string.Equals(prefix.HarmonyOwner, Owner, StringComparison.Ordinal) ||
                    prefix.PrefixMethod.DeclaringType?.FullName != FetchByCellTypeName ||
                    prefix.PrefixMethod.Name != "GroupPre")
                    continue;

                if (candidate != null)
                    return null;
                candidate = prefix;
            }

            if (candidate == null)
                return null;
            MoonoFetchByCellCompatibility? proof = TryInspect(candidate);
            return proof == null ? null : new VerifiedYieldingPrefix(candidate,
                (stage, prefixPresent) => proof.VerifyLive(stage, prefixPresent, bindings));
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
                    registration.IsPrefixMethodPatched || tweak?.FullName != FetchByCellTypeName)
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
                if (managerPrefix == null || managerPostfix == null || groupPostfix == null || check == null ||
                    state == null || active == null || !state.IsPrivate || !active.IsPrivate ||
                    state.IsInitOnly || active.IsInitOnly || state.FieldType != stateType ||
                    active.FieldType != typeof(bool) || stateType == null ||
                    !stateType.IsEnum || Enum.GetUnderlyingType(stateType) != typeof(int) ||
                    !TryGetOffValue(stateType, out int off) || HasUnexpectedStateAccess(tweak, state, active, check,
                        managerPrefix, managerPostfix))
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
                    groupPostfix, check, state, active, off);
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return null;
            }
        }

        private bool VerifyLive(
            RuntimeAuthorityVerificationStage stage,
            bool prefixPresent,
            IReadOnlyList<HarmonyPatchContractBinding> bindings)
        {
            try
            {
                if (stage == RuntimeAuthorityVerificationStage.AfterInstallation && !AreBindingsInstalled(bindings))
                    return false;
                if (!prefixPresent)
                    return true;

                MethodInfo? outer = typeof(FetchManager).GetMethod(nameof(FetchManager.UpdatePickups),
                    new[] { typeof(Navigator), typeof(WorkerBase) });
                if (outer == null || !HasExpectedRegistrations(outer) ||
                    (Harmony.GetPatchInfo(registration.PrefixMethod)?.Owners.Count ?? 0) != 0 ||
                    (Harmony.GetPatchInfo(managerPrefix)?.Owners.Count ?? 0) != 0 ||
                    (Harmony.GetPatchInfo(managerPostfix)?.Owners.Count ?? 0) != 0 ||
                    (Harmony.GetPatchInfo(groupPostfix)?.Owners.Count ?? 0) != 0)
                    return false;

                return Convert.ToInt32(state.GetValue(null)) == off && active.GetValue(null) is false;
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return false;
            }
        }

        private bool HasExpectedRegistrations(MethodBase outer)
        {
            // A duplicate elsewhere can execute before the approved outer callback.
            int managerPrefixes = 0, managerPostfixes = 0, groupPrefixes = 0, groupPostfixes = 0;
            foreach (MethodBase target in Harmony.GetAllPatchedMethods())
            {
                Patches? patches = Harmony.GetPatchInfo(target);
                if (patches == null)
                    continue;

                foreach (Patch patch in patches.Prefixes)
                {
                    if (Equals(patch.PatchMethod, managerPrefix))
                    {
                        if (!Equals(target, outer) || patch.owner != Owner)
                            return false;
                        managerPrefixes++;
                    }
                    else if (Equals(patch.PatchMethod, registration.PrefixMethod))
                    {
                        if (!Equals(target, registration.TargetMethod) || patch.owner != Owner)
                            return false;
                        groupPrefixes++;
                    }
                    else if (IsDecisionMethod(patch.PatchMethod))
                        return false;
                }

                foreach (Patch patch in patches.Postfixes)
                {
                    if (Equals(patch.PatchMethod, managerPostfix))
                    {
                        if (!Equals(target, outer) || patch.owner != Owner)
                            return false;
                        managerPostfixes++;
                    }
                    else if (Equals(patch.PatchMethod, groupPostfix))
                    {
                        if (!Equals(target, registration.TargetMethod) || patch.owner != Owner)
                            return false;
                        groupPostfixes++;
                    }
                    else if (IsDecisionMethod(patch.PatchMethod))
                        return false;
                }

                if (patches.Transpilers.Any(patch => IsDecisionMethod(patch.PatchMethod)) ||
                    patches.Finalizers.Any(patch => IsDecisionMethod(patch.PatchMethod)) ||
                    patches.InnerPrefixes.Any(patch => IsDecisionMethod(patch.PatchMethod)) ||
                    patches.InnerPostfixes.Any(patch => IsDecisionMethod(patch.PatchMethod)))
                    return false;
            }
            return managerPrefixes == 1 && managerPostfixes == 1 && groupPrefixes == 1 && groupPostfixes == 1;
        }

        private bool IsDecisionMethod(MethodInfo method) =>
            Equals(method, check) || Equals(method, managerPrefix) || Equals(method, managerPostfix) ||
            Equals(method, groupPostfix) || Equals(method, registration.PrefixMethod);

        private static bool AreBindingsInstalled(IReadOnlyList<HarmonyPatchContractBinding> bindings)
        {
            foreach (HarmonyPatchContractBinding binding in bindings)
            {
                Patches? patches = Harmony.GetPatchInfo(binding.TargetMethod);
                if (patches == null)
                    return false;
                IEnumerable<Patch> registrations;
                switch (binding.PatchKind)
                {
                    case HarmonyPatchContractKind.Prefix: registrations = patches.Prefixes; break;
                    case HarmonyPatchContractKind.Postfix: registrations = patches.Postfixes; break;
                    case HarmonyPatchContractKind.Transpiler: registrations = patches.Transpilers; break;
                    case HarmonyPatchContractKind.Finalizer: registrations = patches.Finalizers; break;
                    default: return false;
                }
                if (registrations.Count(patch => patch.owner == DeliveryTemperatureRuntimePatchInstaller.HarmonyOwner &&
                    Equals(patch.PatchMethod, binding.PatchMethod)) != 1)
                    return false;
            }
            return true;
        }

        private static MethodInfo? PrivateMethod(Type type, string name, Type result, params Type[] parameters)
        {
            MethodInfo? method = type.GetMethod(name, DeclaredStatic, null, parameters, null);
            return method is { IsPrivate: true, IsGenericMethod: false } && method.ReturnType == result
                ? method : null;
        }

        private static bool HasNames(MethodInfo method, params string[] names) =>
            method.GetParameters().Select(parameter => parameter.Name).SequenceEqual(names);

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
            MethodInfo managerPrefix, MethodInfo managerPostfix)
        {
            foreach (MethodBase method in type.GetMethods(DeclaredMembers).Cast<MethodBase>()
                .Concat(type.GetConstructors(DeclaredMembers)))
            {
                if (method.GetMethodBody() == null)
                    continue;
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
                if (HasUnexpectedStateAccess(child, state, active, check, managerPrefix, managerPostfix))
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
