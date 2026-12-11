#nullable enable

using System;
using System.Collections.Generic;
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
        private readonly HashSet<MethodBase>? confirmedProofPublications;

        internal HarmonyRegistrySnapshot(
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes,
            IReadOnlyDictionary<MethodBase, IReadOnlyList<HarmonyRegistration>> byTarget,
            bool innerPickupPublicationVerified,
            bool pickupComparerPublicationVerified,
            HashSet<MethodBase>? confirmedProofPublications,
            bool effectiveDecisionPlacementsVerified)
        {
            ActivePrefixes = activePrefixes;
            this.byTarget = byTarget;
            InnerPickupPublicationVerified = innerPickupPublicationVerified;
            PickupComparerPublicationVerified = pickupComparerPublicationVerified;
            this.confirmedProofPublications = confirmedProofPublications;
            EffectiveDecisionPlacementsVerified = effectiveDecisionPlacementsVerified;
        }

        internal IReadOnlyList<ActiveHarmonyPrefixDescriptor> ActivePrefixes { get; }
        internal bool InnerPickupPublicationVerified { get; }
        internal bool PickupComparerPublicationVerified { get; }
        internal bool EffectiveDecisionPlacementsVerified { get; }
        internal IEnumerable<MethodBase> Targets => byTarget.Keys;

        internal bool HasConfirmedProofPublication(MethodBase method) =>
            confirmedProofPublications?.Contains(method) == true;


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
