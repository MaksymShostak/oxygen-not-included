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
    /// Compares the live pickup wrapper with an isolated emission from the current
    /// Harmony registry. The preview never detours a method or runs a foreign transpiler.
    /// </summary>
    internal static class HarmonyPickupWrapperVerification
    {
        private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.DeclaredOnly | BindingFlags.Instance;

        internal static bool Verify(MethodBase original, MethodInfo active, Patches? patches,
            IReadOnlyList<HarmonyPatchContractBinding> bindings, MethodInfo? offsetTranspiler,
            Func<MethodInfo, bool> isUnpatched)
        {
            if (Harmony.DEBUG || patches?.InnerPrefixes.Count > 0 || patches?.InnerPostfixes.Count > 0)
                return false;

            try
            {
                Assembly harmony = typeof(PatchProcessor).Assembly;
                Type? sorterType = harmony.GetType("HarmonyLib.PatchSorter");
                Type? configType = harmony.GetType("HarmonyLib.MethodCreatorConfig");
                Type? creatorType = harmony.GetType("HarmonyLib.MethodCreator");
                Type? infixType = harmony.GetType("HarmonyLib.Infix");
                if (sorterType == null || configType == null || creatorType == null || infixType == null)
                    return false;

                var prefixes = Sort(sorterType, patches?.Prefixes);
                var postfixes = Sort(sorterType, patches?.Postfixes);
                var finalizers = Sort(sorterType, patches?.Finalizers);
                var transpilers = Sort(sorterType, patches?.Transpilers);
                if (prefixes == null || postfixes == null || finalizers == null || transpilers == null)
                    return false;

                MethodInfo? expected;
                if (offsetTranspiler != null)
                {
                    if (transpilers.Count != 1 || !Equals(transpilers[0], offsetTranspiler))
                        return false;

                    expected = MoonoFastOffsetTablesCompatibility.BuildExpectedWrapperWithOffset(offsetTranspiler,
                        substitute => isUnpatched(substitute) ? Emit(new List<MethodInfo> { substitute }) : null);
                }
                else
                {
                    if (transpilers.Any(method => !isUnpatched(method) || !bindings.Any(binding =>
                        binding.PatchKind == HarmonyPatchContractKind.Transpiler &&
                        Equals(binding.TargetMethod, original) && Equals(binding.PatchMethod, method))))
                        return false;

                    expected = Emit(transpilers);
                }

                return expected != null && HarmonyEmittedMethodComparison.AreEquivalent(active, expected);

                MethodInfo? Emit(List<MethodInfo> verifiedTranspilers)
                {
                    object emptyInfixes = Activator.CreateInstance(typeof(List<>).MakeGenericType(infixType))!;
                    object? config = Create(configType, original, null, prefixes, postfixes,
                        verifiedTranspilers, finalizers, emptyInfixes, emptyInfixes, false);
                    object? creator = config == null ? null : Create(creatorType, config);
                    object? result = creator == null ? null : creatorType.GetMethod("CreateReplacement", Members)?.Invoke(creator, null);
                    return result is ValueTuple<MethodInfo, Dictionary<int, CodeInstruction>> replacement
                        ? replacement.Item1 : null;
                }
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException ||
                exception is TargetInvocationException || exception is MemberAccessException || exception is TypeLoadException ||
                exception is NotSupportedException || exception is BadImageFormatException)
            {
                return false;
            }
        }

        private static object? Create(Type type, params object?[] arguments) =>
            Activator.CreateInstance(type, Members, null, arguments, null);

        private static List<MethodInfo>? Sort(Type sorterType, IEnumerable<Patch>? patches)
        {
            if (patches == null)
                return new List<MethodInfo>();

            var unsorted = patches.ToArray();
            if (unsorted.Length == 0)
                return new List<MethodInfo>();
            if (unsorted.Any(patch => patch.debug))
                return null;

            // Sort registrations without Harmony's GetSortedPatchMethods, which invokes factories.
            object? sorter = Create(sorterType, unsorted, false);
            if (sorter == null || !(sorterType.GetMethod("Sort", Members)?.Invoke(sorter, null) is Patch[] sorted))
                return null;

            var methods = new List<MethodInfo>(sorted.Length);
            foreach (Patch patch in sorted)
            {
                MethodInfo method = patch.PatchMethod;
                if (method.ReturnType == typeof(MethodInfo) || method.ReturnType == typeof(DynamicMethod))
                    return null;
                methods.Add(method);
            }
            return methods;
        }
    }
}
