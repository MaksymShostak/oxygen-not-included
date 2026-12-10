#nullable enable

using HarmonyLib;
using System;
using System.Collections;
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

        private const string MoonoParameterAdapterFingerprint =
            "01-89-92-E7-C7-0C-67-7E-5C-A3-17-10-F8-04-3A-C4-E9-C0-80-27-3B-6C-BB-52-72-DD-B0-18-45-5B-56-9E";

        private static readonly HashSet<string> emitterTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "HarmonyLib.ByteBuffer", "HarmonyLib.Code", "HarmonyLib.CodeInstruction",
            "HarmonyLib.CodeInstructionExtensions", "HarmonyLib.CodeTranspiler", "HarmonyLib.Emitter",
            "HarmonyLib.ExceptionBlock", "HarmonyLib.FaultBlockRewriter", "HarmonyLib.ILInstruction",
            "HarmonyLib.InjectedParameter", "HarmonyLib.InlineSignatureParser", "HarmonyLib.LocalBuilderState",
            "HarmonyLib.MethodBodyReader", "HarmonyLib.MethodCopier",
            "HarmonyLib.MethodCreator", "HarmonyLib.MethodCreatorConfig", "HarmonyLib.MethodCreatorTools",
            "HarmonyLib.MethodPatcherTools", "HarmonyLib.PatchArgumentExtensions", "HarmonyLib.PatchSorter", "HarmonyLib.VariableState",
            "MonoMod.Utils.Cil.CecilILGenerator", "MonoMod.Utils.Cil.ILGeneratorShim", "MonoMod.Utils.Cil.ILGeneratorShimExt",
            "MonoMod.Utils.DMDCecilGenerator",
            "MonoMod.Utils.DMDEmitDynamicMethodGenerator", "MonoMod.Utils.DMDEmitMethodBuilderGenerator",
            "MonoMod.Utils.DMDGenerator`1", "MonoMod.Utils.DynamicMethodDefinition", "MonoMod.Utils.DynamicReferenceManager",
            "MonoMod.Utils.IDMDGenerator",
            "MonoMod.Utils.MMReflectionImporter", "MonoMod.Utils.ReflectionHelper", "MonoMod.Utils._DMDEmit",
        };

        private static readonly ConditionalWeakTable<MethodBase, TargetComparison> comparisons =
            new ConditionalWeakTable<MethodBase, TargetComparison>();

        private static readonly ConditionalWeakTable<MethodInfo, ParameterAdapterProof> parameterAdapterProofs =
            new ConditionalWeakTable<MethodInfo, ParameterAdapterProof>();

        internal static bool Verify(MethodBase original, MethodInfo active, Patches? patches,
            IReadOnlyList<HarmonyPatchContractBinding> bindings, MethodInfo? offsetTranspiler,
            byte[]? observedVersion, Func<MethodInfo, bool> isUnpatched, Func<MethodBase, bool> hasDetour,
            IEnumerable<MethodBase> detourTargets)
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

                if (!TryReadEmitterMode(harmony, original, hasDetour, detourTargets, out var emitterMode))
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

                bool cacheable = observedVersion != null || patches == null;
                if (cacheable && comparisons.TryGetValue(original, out TargetComparison? target) &&
                    target.Success is SuccessfulComparison cached &&
                    cached.Matches(active, observedVersion, bindings, offsetTranspiler, emitterMode,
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

                if (cacheable)
                {
                    // A Cecil preview can keep an assembly loaded. Retain one proof
                    // per target and keep live authority checks outside the proof.
                    comparisons.GetValue(original, _ => new TargetComparison()).Success =
                        new SuccessfulComparison(active, observedVersion, bindings, offsetTranspiler, shadow, emitterMode,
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
                    if (creator == null || createReplacement == null)
                        return null;

                    Func<List<CodeInstruction>, List<CodeInstruction>>? decorate = emitterMode.MarkTailCalls
                        ? instructions => AddTailCallMarkers(instructions, prefixes.Concat(postfixes).Concat(finalizers))
                        : (Func<List<CodeInstruction>, List<CodeInstruction>>?)null;
                    return HarmonyIsolatedWrapperEmitter.Emit(creator, createReplacement, emitterMode.Isolated, decorate);
                }
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException ||
                exception is TargetInvocationException || exception is MemberAccessException || exception is TypeLoadException ||
                exception is NotSupportedException || exception is BadImageFormatException)
            {
                return false;
            }
        }

        private static bool TryReadEmitterMode(Assembly harmony, MethodBase original, Func<MethodBase, bool> hasDetour,
            IEnumerable<MethodBase> detourTargets, out (bool Isolated, bool MarkTailCalls) mode)
        {
            mode = default;
            MethodInfo? parameterHook = null;
            foreach (MethodBase method in detourTargets)
            {
                Type? type = method.DeclaringType;
                if (type?.Assembly != harmony)
                    continue;
                while (type.DeclaringType is Type parent)
                    type = parent;
                if (type.IsGenericType)
                    type = type.GetGenericTypeDefinition();
                if (type.FullName == null || (!emitterTypes.Contains(type.FullName) &&
                    (type != typeof(PatchProcessor) || method.Name != nameof(PatchProcessor.ReadMethodBody))))
                    continue;

                switch ((method.DeclaringType?.FullName, method.Name))
                {
                    case ("HarmonyLib.CodeTranspiler", "GetResult"):
                        if (!TryGetMoonoPostfix(method, "PatchDependents", "Recorded", hasDetour, out _))
                            return false;
                        mode.Isolated = true;
                        break;
                    case ("HarmonyLib.FaultBlockRewriter", "Rewrite"):
                        if (!TryGetMoonoPostfix(method, "PatchFrames", "RewritePostfix", hasDetour, out _))
                            return false;
                        mode = (true, true);
                        break;
                    case ("HarmonyLib.MethodCreatorTools", "EmitCallParameter"):
                        if (parameterHook != null ||
                            !TryGetMoonoPostfix(method, "PatchParameterTypes", "CallParameters", hasDetour, out parameterHook))
                            return false;
                        break;
                    default:
                        return false;
                }
            }
            return parameterHook == null || HasUnchangedCallParameters(parameterHook, original);
        }

        private static bool TryGetMoonoPostfix(MethodBase target, string hostType, string hookName,
            Func<MethodBase, bool> hasDetour, out MethodInfo? hook)
        {
            hook = null;
            Patches? patches = Harmony.GetPatchInfo(target);
            if (patches == null || patches.Prefixes.Count != 0 || patches.Postfixes.Count != 1 ||
                patches.Transpilers.Count != 0 || patches.Finalizers.Count != 0 ||
                patches.InnerPrefixes.Count != 0 || patches.InnerPostfixes.Count != 0)
                return false;

            Patch postfix = patches.Postfixes[0];
            MethodInfo callback = postfix.PatchMethod;
            string owner = hostType == "PatchDependents" ? "OniMoono.Host.PatchDependents" : "OniMoono.Host.PatchFrames";
            if (postfix.owner != owner || callback.Name != hookName ||
                callback.DeclaringType?.FullName != "OniMoono.Host." + hostType ||
                callback.Module.Assembly.GetName().Name != "OniMoono" ||
                !Equals(callback.Module, callback.Module.Assembly.ManifestModule) || hasDetour(callback))
                return false;

            hook = callback;
            return true;
        }

        private static bool HasUnchangedCallParameters(MethodInfo hook, MethodBase original)
        {
            // The shipped parameter adapter is inert for targets absent from its rewrite table.
            if (!parameterAdapterProofs.GetValue(hook, method => new ParameterAdapterProof(method)).Matches)
                return false;

            const BindingFlags fields = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            Type hostType = hook.DeclaringType!;
            Assembly harmony = typeof(PatchProcessor).Assembly;
            FieldInfo? config = harmony.GetType("HarmonyLib.MethodCreator")?.GetField("config", Members);
            FieldInfo? configOriginal = harmony.GetType("HarmonyLib.MethodCreatorConfig")?.GetField("original", Members);
            if (config == null || configOriginal == null ||
                !Equals(hostType.GetField("config", fields)?.GetValue(null), config) ||
                !Equals(hostType.GetField("configOriginal", fields)?.GetValue(null), configOriginal))
                return false;

            object? gate = hostType.GetField("gate", fields)?.GetValue(null);
            FieldInfo? table = hostType.GetField("replaced", fields);
            if (gate == null || table == null || !(table.GetValue(null) is IDictionary replacements) ||
                replacements.GetType() != table.FieldType)
                return false;

            lock (gate)
            {
                foreach (object key in replacements.Keys)
                    if (!(key is ValueTuple<MethodBase, Module, int> replacement) || Equals(replacement.Item1, original))
                        return false;
            }
            return true;
        }

        private sealed class ParameterAdapterProof
        {
            internal ParameterAdapterProof(MethodInfo method)
            {
                Matches = MoonoFastOffsetTablesCompatibility.ComputeFingerprint(new MethodBase[] { method }) ==
                    MoonoParameterAdapterFingerprint;
            }

            internal bool Matches { get; }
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
            private readonly byte[]? version;
            private readonly IReadOnlyList<HarmonyPatchContractBinding> bindings;
            private readonly MethodInfo? offset;
            private readonly (bool Isolated, bool MarkTailCalls) emitterMode;
            private readonly List<MethodInfo> prefixes;
            private readonly List<MethodInfo> postfixes;
            private readonly List<MethodInfo> transpilers;
            private readonly List<MethodInfo> finalizers;

            internal SuccessfulComparison(MethodInfo active, byte[]? version,
                IReadOnlyList<HarmonyPatchContractBinding> bindings, MethodInfo? offset, MethodInfo? shadow,
                (bool Isolated, bool MarkTailCalls) emitterMode,
                List<MethodInfo> prefixes, List<MethodInfo> postfixes,
                List<MethodInfo> transpilers, List<MethodInfo> finalizers)
            {
                this.active = active;
                this.version = version;
                this.bindings = bindings;
                this.offset = offset;
                this.emitterMode = emitterMode;
                this.prefixes = prefixes;
                this.postfixes = postfixes;
                this.transpilers = transpilers;
                this.finalizers = finalizers;
                Shadow = shadow;
            }

            internal MethodInfo? Shadow { get; }

            internal bool Matches(MethodInfo current, byte[]? observedVersion,
                IReadOnlyList<HarmonyPatchContractBinding> currentBindings, MethodInfo? offsetTranspiler,
                (bool Isolated, bool MarkTailCalls) currentEmitterMode,
                List<MethodInfo> currentPrefixes, List<MethodInfo> currentPostfixes,
                List<MethodInfo> currentTranspilers, List<MethodInfo> currentFinalizers) =>
                ReferenceEquals(active, current) && ReferenceEquals(version, observedVersion) &&
                ReferenceEquals(bindings, currentBindings) && Equals(offset, offsetTranspiler) &&
                emitterMode == currentEmitterMode &&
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
