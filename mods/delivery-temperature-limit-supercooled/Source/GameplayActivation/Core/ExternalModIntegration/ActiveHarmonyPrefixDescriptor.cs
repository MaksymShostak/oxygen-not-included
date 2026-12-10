#nullable enable

using System;
using System.Reflection;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Immutable BCL-only copy of the authority facts for one active Harmony
    /// prefix. The authority verifier distinguishes Boolean prefixes that can skip
    /// the original from observers that cannot.
    /// </summary>
    internal sealed class ActiveHarmonyPrefixDescriptor
    {
        internal ActiveHarmonyPrefixDescriptor(
            MethodBase targetMethod,
            MethodInfo prefixMethod,
            string harmonyOwner,
            int priority,
            bool isPrefixMethodPatched = false)
        {
            TargetMethod = targetMethod ??
                throw new ArgumentNullException(nameof(targetMethod));
            PrefixMethod = prefixMethod ??
                throw new ArgumentNullException(nameof(prefixMethod));
            HarmonyOwner = ExternalModIntegrationModelValidation
                .RequireExactBoundedText(
                    harmonyOwner,
                    nameof(harmonyOwner),
                    256,
                    "An active Harmony prefix owner");
            Priority = priority;
            IsPrefixMethodPatched = isPrefixMethodPatched;
        }

        internal MethodBase TargetMethod { get; }

        internal MethodInfo PrefixMethod { get; }

        internal string HarmonyOwner { get; }

        internal int Priority { get; }

        internal bool IsPrefixMethodPatched { get; }

        internal bool IsSameRegistration(ActiveHarmonyPrefixDescriptor other) =>
            Equals(TargetMethod, other.TargetMethod) &&
            Equals(PrefixMethod, other.PrefixMethod) &&
            string.Equals(HarmonyOwner, other.HarmonyOwner, StringComparison.Ordinal);
    }
}
