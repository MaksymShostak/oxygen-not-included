#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Cold-boundary observations of each patched target. The same registry read supplies
    /// skipping-prefix checks, exact binding readback and changes to proof methods.
    /// </summary>
    internal sealed class HarmonyRegistrySnapshot
    {
        private readonly IReadOnlyDictionary<MethodBase, IReadOnlyList<HarmonyRegistration>> byTarget;
        private readonly HashSet<MethodBase>? unpublishedWrapperTargets;
        private readonly Func<MethodBase, IReadOnlyList<HarmonyPatchContractBinding>, MethodInfo?, bool>? verifyPickupWrapper;
        private readonly IEnumerable<MethodBase> targets;

        internal HarmonyRegistrySnapshot(
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes,
            IReadOnlyDictionary<MethodBase, IReadOnlyList<HarmonyRegistration>> byTarget,
            HashSet<MethodBase>? unpublishedWrapperTargets = null,
            Func<MethodBase, IReadOnlyList<HarmonyPatchContractBinding>, MethodInfo?, bool>? verifyPickupWrapper = null,
            IEnumerable<MethodBase>? wrapperTargets = null)
        {
            ActivePrefixes = activePrefixes;
            this.byTarget = byTarget;
            this.unpublishedWrapperTargets = unpublishedWrapperTargets;
            this.verifyPickupWrapper = verifyPickupWrapper;
            targets = wrapperTargets == null ? byTarget.Keys : byTarget.Keys.Union(wrapperTargets);
        }

        internal IReadOnlyList<ActiveHarmonyPrefixDescriptor> ActivePrefixes { get; }
        internal IEnumerable<MethodBase> Targets => targets;
        internal bool HasUnpublishedWrapper(MethodBase target) =>
            unpublishedWrapperTargets?.Contains(target) == true;
        internal bool VerifyPickupWrapper(MethodBase target, IReadOnlyList<HarmonyPatchContractBinding> bindings,
            MethodInfo? offsetTranspiler = null) => verifyPickupWrapper?.Invoke(target, bindings, offsetTranspiler) == true;


        internal IReadOnlyList<HarmonyRegistration> Read(MethodBase target) =>
            byTarget.TryGetValue(target, out IReadOnlyList<HarmonyRegistration>? registrations) && registrations != null
                ? registrations : Array.Empty<HarmonyRegistration>();
    }

    internal readonly struct HarmonyRegistration
    {
        internal HarmonyRegistration(MethodInfo method, string owner, HarmonyPatchContractKind? kind, int priority)
        {
            Method = method;
            Owner = owner;
            Kind = kind;
            Priority = priority;
        }

        internal MethodInfo Method { get; }
        internal string Owner { get; }
        // Inner patches matter for duplicate detection. They are outside the
        // kinds Supercooled can verify as one of its prepared bindings.
        internal HarmonyPatchContractKind? Kind { get; }
        internal int Priority { get; }
    }
}
