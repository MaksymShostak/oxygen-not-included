#nullable enable

using System;
using System.Reflection;
using System.Reflection.Emit;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Immutable BCL-only copy of the authority facts for one active Harmony
    /// prefix. Harmony may resolve a factory to a skipping prefix when building the wrapper.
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

        internal static bool MaySkipOriginal(MethodInfo method)
        {
            Type result = method.ReturnType;
            if (result == typeof(bool))
                return true;
            if (!method.IsStatic || (result != typeof(MethodInfo) && result != typeof(DynamicMethod)))
                return false;

            // Harmony invokes this factory signature internally. Its registration
            // cannot prove the effective prefix without executing foreign code.
            ParameterInfo[] parameters = method.GetParameters();
            return parameters.Length == 1 && parameters[0].ParameterType == typeof(MethodBase);
        }
    }
}
