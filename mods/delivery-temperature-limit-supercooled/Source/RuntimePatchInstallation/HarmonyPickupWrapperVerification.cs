#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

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

        private static readonly ConditionalWeakTable<MethodBase, TargetComparison> comparisons =
            new ConditionalWeakTable<MethodBase, TargetComparison>();

        internal static bool Verify(MethodBase original, MethodInfo active, Patches? patches,
            IReadOnlyList<HarmonyPatchContractBinding> bindings, MethodInfo? offsetTranspiler,
            byte[]? observedVersion, Func<MethodInfo, bool> isUnpatched, Func<MethodBase, bool> hasDetour)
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

                if (patches != null && !HarmonyEmittedMethodComparison.HasDirectCalls(active,
                    GetRequiredCalls(original, patches, bindings)))
                    return false;

                if (offsetTranspiler != null)
                {
                    if (transpilers.Count != 1 || !Equals(transpilers[0], offsetTranspiler))
                        return false;
                }
                else if (transpilers.Any(method => !isUnpatched(method) || !bindings.Any(binding =>
                    binding.PatchKind == HarmonyPatchContractKind.Transpiler &&
                    Equals(binding.TargetMethod, original) && Equals(binding.PatchMethod, method))))
                {
                    return false;
                }

                if (observedVersion != null && comparisons.TryGetValue(original, out TargetComparison? target) &&
                    target.Success is SuccessfulComparison cached &&
                    cached.Matches(active, observedVersion, bindings, offsetTranspiler,
                        prefixes, postfixes, transpilers, finalizers))
                    return cached.Shadow == null || isUnpatched(cached.Shadow);

                MethodInfo? shadow = null;
                MethodInfo? expected = offsetTranspiler == null
                    ? Emit(transpilers)
                    : MoonoFastOffsetTablesCompatibility.BuildExpectedWrapperWithOffset(offsetTranspiler, substitute =>
                    {
                        shadow = substitute;
                        return isUnpatched(substitute) ? Emit(new List<MethodInfo> { substitute }) : null;
                    });
                if (expected == null || !HarmonyEmittedMethodComparison.AreEquivalent(active, expected))
                    return false;

                if (observedVersion != null)
                {
                    // A Cecil preview can keep an assembly loaded. Retain one proof
                    // per target and keep live authority checks outside the proof.
                    comparisons.GetValue(original, _ => new TargetComparison()).Success =
                        new SuccessfulComparison(active, observedVersion, bindings, offsetTranspiler, shadow,
                            prefixes, postfixes, transpilers, finalizers);
                }
                return true;

                MethodInfo? Emit(List<MethodInfo> verifiedTranspilers)
                {
                    object emptyInfixes = Activator.CreateInstance(typeof(List<>).MakeGenericType(infixType))!;
                    object? config = Create(configType, original, null, prefixes, postfixes,
                        verifiedTranspilers, finalizers, emptyInfixes, emptyInfixes, false);
                    object? creator = config == null ? null : Create(creatorType, config);
                    MethodInfo? createReplacement = creatorType.GetMethod("CreateReplacement", Members);
                    const BindingFlags emitterMethods = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                    MethodInfo? getTranspiledBody = harmony.GetType("HarmonyLib.CodeTranspiler")?.GetMethod("GetResult", Members);
                    MethodInfo? rewriteFaultBlocks = harmony.GetType("HarmonyLib.FaultBlockRewriter")?.GetMethod("Rewrite", emitterMethods);
                    if (creator == null || createReplacement == null || getTranspiledBody == null || rewriteFaultBlocks == null)
                        return null;

                    bool isolate = hasDetour(getTranspiledBody) || hasDetour(rewriteFaultBlocks);
                    var tailMarker = Harmony.GetPatchInfo(rewriteFaultBlocks)?.Postfixes.Any(IsMoonoTailRewriter) == true;
                    Func<List<CodeInstruction>, List<CodeInstruction>>? decorate = tailMarker
                        ? instructions => AddTailCallMarkers(instructions, prefixes.Concat(postfixes).Concat(finalizers))
                        : (Func<List<CodeInstruction>, List<CodeInstruction>>?)null;
                    return HarmonyIsolatedWrapperEmitter.Emit(creator, createReplacement, isolate || tailMarker, decorate);
                }
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException ||
                exception is TargetInvocationException || exception is MemberAccessException || exception is TypeLoadException ||
                exception is NotSupportedException || exception is BadImageFormatException)
            {
                return false;
            }
        }

        private static IReadOnlyCollection<MethodInfo> GetRequiredCalls(MethodBase original, Patches patches,
            IReadOnlyList<HarmonyPatchContractBinding> bindings)
        {
            var required = new HashSet<MethodInfo>();
            foreach (HarmonyPatchContractBinding binding in bindings)
            {
                if (!Equals(binding.TargetMethod, original) || !GetPatches(binding.PatchKind).Any(patch =>
                    patch.owner == DeliveryTemperatureRuntimePatchInstaller.HarmonyOwner &&
                    Equals(patch.PatchMethod, binding.PatchMethod)))
                    continue;

                if (binding.PatchKind != HarmonyPatchContractKind.Transpiler)
                {
                    required.Add(binding.PatchMethod);
                    continue;
                }

                if (binding.PatchMethod.DeclaringType != typeof(KleiPickupTemperatureGroupingPatches))
                    continue;
                if (binding.PatchMethod.Name == nameof(KleiPickupTemperatureGroupingPatches.UpdatePickupsTranspiler) &&
                    Equals(original, KleiPickupTemperatureGroupingPatches.ResolveFetchablesByPrefabIdUpdatePickupsTarget()))
                    required.Add(KleiPickupTemperatureGroupingPatches.ResolveHaveSameTemperatureEligibilityClassTarget());
                if (binding.PatchMethod.Name == nameof(KleiPickupTemperatureGroupingPatches.PickupComparerTranspiler) &&
                    Equals(original, KleiPickupTemperatureGroupingPatches.ResolvePickupComparerIncludingPriorityCompareTarget()))
                    required.Add(KleiPickupTemperatureGroupingPatches.ResolveCompareTemperatureEligibilityClassesTarget());
            }
            return required;

            IEnumerable<Patch> GetPatches(HarmonyPatchContractKind kind) => kind switch
            {
                HarmonyPatchContractKind.Prefix => patches.Prefixes,
                HarmonyPatchContractKind.Postfix => patches.Postfixes,
                HarmonyPatchContractKind.Transpiler => patches.Transpilers,
                HarmonyPatchContractKind.Finalizer => patches.Finalizers,
                _ => Array.Empty<Patch>(),
            };
        }

        private static bool IsMoonoTailRewriter(Patch patch) => patch.owner == "OniMoono.Host.PatchFrames" &&
            patch.PatchMethod.Name == "RewritePostfix" && patch.PatchMethod.DeclaringType?.FullName == "OniMoono.Host.PatchFrames" &&
            patch.PatchMethod.Module.Assembly.GetName().Name == "OniMoono";

        private static List<CodeInstruction> AddTailCallMarkers(List<CodeInstruction> instructions, IEnumerable<MethodInfo> patches)
        {
            var patchTokens = new HashSet<(Module, int)>(patches
                .Where(method => !(method is DynamicMethod) &&
                    method.Module.Assembly.GetName().Name?.StartsWith("OniMoono", StringComparison.Ordinal) != true)
                .Select(method => (method.Module, method.MetadataToken)));

            // Moono prevents a terminal callback from becoming a tail call by
            // emitting a pair of instructions with no effect on the stack.
            int position = instructions.Count - 1;
            while (position >= 0)
            {
                if (instructions[position--].opcode != OpCodes.Ret)
                    continue;
                while (position >= 0 && instructions[position].opcode == OpCodes.Nop)
                    position--;
                if (position < 0)
                    break;

                CodeInstruction terminal = instructions[position];
                if ((terminal.opcode == OpCodes.Call || terminal.opcode == OpCodes.Callvirt) &&
                    terminal.operand is MethodInfo method && !(method is DynamicMethod) &&
                    patchTokens.Contains((method.Module, method.MetadataToken)))
                    instructions.InsertRange(position + 1, new[] { new CodeInstruction(OpCodes.Ldc_I4_0), new CodeInstruction(OpCodes.Pop) });
            }
            return instructions;
        }

        private sealed class TargetComparison
        {
            internal volatile SuccessfulComparison? Success;
        }

        private sealed class SuccessfulComparison
        {
            private readonly MethodInfo active;
            private readonly byte[] version;
            private readonly IReadOnlyList<HarmonyPatchContractBinding> bindings;
            private readonly MethodInfo? offset;
            private readonly List<MethodInfo> prefixes;
            private readonly List<MethodInfo> postfixes;
            private readonly List<MethodInfo> transpilers;
            private readonly List<MethodInfo> finalizers;

            internal SuccessfulComparison(MethodInfo active, byte[] version,
                IReadOnlyList<HarmonyPatchContractBinding> bindings, MethodInfo? offset, MethodInfo? shadow,
                List<MethodInfo> prefixes, List<MethodInfo> postfixes,
                List<MethodInfo> transpilers, List<MethodInfo> finalizers)
            {
                this.active = active;
                this.version = version;
                this.bindings = bindings;
                this.offset = offset;
                this.prefixes = prefixes;
                this.postfixes = postfixes;
                this.transpilers = transpilers;
                this.finalizers = finalizers;
                Shadow = shadow;
            }

            internal MethodInfo? Shadow { get; }

            internal bool Matches(MethodInfo current, byte[] observedVersion,
                IReadOnlyList<HarmonyPatchContractBinding> currentBindings, MethodInfo? offsetTranspiler,
                List<MethodInfo> currentPrefixes, List<MethodInfo> currentPostfixes,
                List<MethodInfo> currentTranspilers, List<MethodInfo> currentFinalizers) =>
                ReferenceEquals(active, current) && ReferenceEquals(version, observedVersion) &&
                ReferenceEquals(bindings, currentBindings) && Equals(offset, offsetTranspiler) &&
                prefixes.SequenceEqual(currentPrefixes) && postfixes.SequenceEqual(currentPostfixes) &&
                transpilers.SequenceEqual(currentTranspilers) && finalizers.SequenceEqual(currentFinalizers);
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
