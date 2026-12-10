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

        internal HarmonyRegistrySnapshot(
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes,
            IReadOnlyDictionary<MethodBase, IReadOnlyList<HarmonyRegistration>> byTarget)
        {
            ActivePrefixes = activePrefixes;
            this.byTarget = byTarget;
        }

        internal IReadOnlyList<ActiveHarmonyPrefixDescriptor> ActivePrefixes { get; }
        internal IEnumerable<MethodBase> Targets => byTarget.Keys;

        internal IReadOnlyList<HarmonyRegistration> Read(MethodBase target) =>
            byTarget.TryGetValue(target, out IReadOnlyList<HarmonyRegistration>? registrations) && registrations != null
                ? registrations : Array.Empty<HarmonyRegistration>();

        internal bool IsPatched(MethodBase method) => byTarget.ContainsKey(method);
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
