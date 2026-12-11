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

        // Registry readback can recover a generic definition instead of its closed
        // registration. An unresolved return parameter can stand for bool.
        internal static bool MaySkipOriginal(MethodInfo method) =>
            method.ReturnType == typeof(bool) || method.ReturnType.IsGenericParameter || IsPatchMethodFactory(method);

        internal static bool IsPatchMethodFactory(MethodInfo method)
        {
            Type result = method.ReturnType;
            if (!method.IsStatic || (result != typeof(MethodInfo) && result != typeof(DynamicMethod) && !result.IsGenericParameter))
                return false;

            // Harmony invokes this factory signature for patch methods. The
            // registration itself does not identify the effective callback.
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 1)
                return false;
            Type parameter = parameters[0].ParameterType;
            // Harmony needs different exact types in the two slots, even if the
            // registry was only able to recover the open generic definition.
            return parameter != result && (parameter == typeof(MethodBase) || parameter.IsGenericParameter);
        }
    }
}
