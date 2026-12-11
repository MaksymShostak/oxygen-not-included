#nullable enable

using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace OniMoono.Host
{
    /// <summary>
    /// Simulates a compatible Moono publisher in the hosted probe. Installed before the game's tweak registrations.
    /// </summary>
    internal static class PickupPublicationReceiptsV2
    {
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private const string DecisionTypeName = "OniMoono.GameTweaks.FetchByCell";
        private static readonly Type SharedState = typeof(PatchProcessor).Assembly.GetType("HarmonyLib.HarmonySharedState", true)!;
        private static readonly IDictionary Detours = (IDictionary)SharedState.Assembly.GetType("HarmonyLib.PatchTools", true)!
            .GetField("detours", PrivateStatic)!.GetValue(null)!;
        private static readonly Type DetourType = Detours.GetType().GetGenericArguments()[1];
        private static readonly PropertyInfo DetourTarget = DetourType.GetProperty("Target")!;
        private static readonly PropertyInfo DetourApplied = DetourType.GetInterfaces()
            .Select(contract => contract.GetProperty("IsApplied")).First(property => property != null)!;
        private static readonly MethodInfo RecordMethod = typeof(PickupPublicationReceiptsV2)
            .GetMethod(nameof(RecordCompletedPublication), PrivateStatic)!;
        private static readonly PropertyInfo InfixCallback = SharedState.Assembly.GetType("HarmonyLib.Infix", true)!
            .GetProperty("OuterMethod", BindingFlags.Instance | BindingFlags.NonPublic)!;
        private static FieldInfo? copyingField;
        internal static readonly Dictionary<MethodBase, byte[]> RegistryState =
            (Dictionary<MethodBase, byte[]>)SharedState.GetField("state", PrivateStatic)!.GetValue(null)!;
        internal static readonly Dictionary<MethodBase, (byte[]? Metadata, MethodInfo Replacement)> Completed =
            new Dictionary<MethodBase, (byte[]?, MethodInfo)>();
        internal static readonly Dictionary<MethodBase, (MethodInfo Replacement, MethodInfo[] Callbacks)> EffectiveDecisionCallbacks =
            new Dictionary<MethodBase, (MethodInfo, MethodInfo[])>();
        internal static Action<MethodBase>? AfterEmptyWrapperRebuilt;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Install()
        {
            var harmony = new Harmony("oni.fixture.moono.publisher");
            Type patchFunctions = SharedState.Assembly.GetType("HarmonyLib.PatchFunctions", true)!;
            MethodInfo updateWrapper = patchFunctions.GetMethod("UpdateWrapper", PrivateStatic | BindingFlags.Public)!;
            harmony.Patch(updateWrapper,
                transpiler: new HarmonyMethod(typeof(PickupPublicationReceiptsV2), nameof(ObserveEffectiveCallbacks)));
            harmony.Patch(SharedState.GetMethod("UpdatePatchInfo", PrivateStatic)!,
                transpiler: new HarmonyMethod(typeof(PickupPublicationReceiptsV2), nameof(ObservePublications)));
            // This rebuild also records the publisher's own UpdateWrapper detour.
            harmony.Patch(updateWrapper,
                postfix: new HarmonyMethod(typeof(PickupPublicationReceiptsV2), nameof(AfterWrapperRebuilt)));
        }

        internal static void ObserveReleasedCopies(Assembly host)
        {
            Type dependents = host.GetType("OniMoono.Host.PatchDependents", true)!;
            copyingField = dependents.GetField("copying", PrivateStatic)!;
            var harmony = new Harmony("oni.fixture.moono.copy-publisher");
            harmony.Patch(dependents.GetMethod("Rebuild", PrivateStatic)!,
                transpiler: new HarmonyMethod(typeof(PickupPublicationReceiptsV2), nameof(ObserveCopySite)));
        }

        private static IEnumerable<CodeInstruction> ObserveCopySite(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = instructions.ToList();
            FieldInfo updateWrapper = original.DeclaringType!.GetField("updateWrapper", PrivateStatic)!;
            MethodInfo invoke = typeof(MethodBase).GetMethod(nameof(MethodBase.Invoke), new[] { typeof(object), typeof(object[]) })!;
            int wrapper = body.FindIndex(instruction => instruction.opcode == OpCodes.Ldsfld && Equals(instruction.operand, updateWrapper));
            int call = wrapper < 0 ? -1 : body.FindIndex(wrapper + 1,
                instruction => instruction.opcode == OpCodes.Callvirt && Equals(instruction.operand, invoke));
            if (call < 0 || call + 1 >= body.Count || body[call + 1].opcode != OpCodes.Castclass ||
                !Equals(body[call + 1].operand, typeof(MethodInfo)))
                throw new InvalidOperationException("The fixture could not locate Moono's intentional copy site.");

            body[call].opcode = OpCodes.Call;
            body[call].operand = typeof(PickupPublicationReceiptsV2).GetMethod(nameof(InvokeReleaseRebuild), PrivateStatic)!;
            return body;
        }

        private static IEnumerable<CodeInstruction> ObserveEffectiveCallbacks(
            IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            Type functions = original.DeclaringType!;
            MethodInfo sorted = functions.GetMethod("GetSortedPatchMethods", PrivateStatic)!;
            MethodInfo infixes = functions.GetMethod("GetInfixes", PrivateStatic)!;
            MethodInfo captureSorted = typeof(PickupPublicationReceiptsV2).GetMethod(nameof(CaptureSorted), PrivateStatic)!;
            MethodInfo captureInfixes = typeof(PickupPublicationReceiptsV2).GetMethod(nameof(CaptureInfixes), PrivateStatic)!;
            MethodInfo record = typeof(PickupPublicationReceiptsV2).GetMethod(nameof(RecordEffectiveReplacement), PrivateStatic)!;
            var body = instructions.ToList();
            int ret = body.FindIndex(instruction => instruction.opcode == OpCodes.Ret);
            if (ret < 0 || ret != body.FindLastIndex(instruction => instruction.opcode == OpCodes.Ret) ||
                body[ret].blocks.Count != 0 ||
                body.Count(instruction => IsCallTo(instruction, sorted)) != 4 ||
                body.Count(instruction => IsCallTo(instruction, infixes)) != 2)
                throw new InvalidOperationException("The fixture could not locate Harmony's resolved callbacks and normal return.");

            LocalBuilder callbacks = generator.DeclareLocal(typeof(List<MethodInfo>));
            LocalBuilder capturedRoles = generator.DeclareLocal(typeof(int));
            body.InsertRange(ret, new[]
            {
                MoveEntryLabels(body[ret], OpCodes.Dup), new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldloc, callbacks), new CodeInstruction(OpCodes.Ldloc, capturedRoles),
                new CodeInstruction(OpCodes.Call, record)
            });
            for (int i = ret - 1; i >= 0; i--)
            {
                MethodInfo? capture = IsCallTo(body[i], sorted) ? captureSorted : IsCallTo(body[i], infixes) ? captureInfixes : null;
                if (capture == null)
                    continue;
                body.InsertRange(i + 1, new[]
                {
                    new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Ldloc, callbacks),
                    new CodeInstruction(OpCodes.Call, capture), new CodeInstruction(OpCodes.Ldloc, capturedRoles),
                    new CodeInstruction(OpCodes.Ldc_I4_1), new CodeInstruction(OpCodes.Add),
                    new CodeInstruction(OpCodes.Stloc, capturedRoles)
                });
            }
            body.InsertRange(0, new[]
            {
                new CodeInstruction(OpCodes.Newobj, typeof(List<MethodInfo>).GetConstructor(Type.EmptyTypes)!),
                new CodeInstruction(OpCodes.Stloc, callbacks), new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Stloc, capturedRoles)
            });
            return body;

            bool IsCallTo(CodeInstruction instruction, MethodInfo method) =>
                instruction.opcode == OpCodes.Call && Equals(instruction.operand, method);
        }

        private static void CaptureSorted(IEnumerable<MethodInfo> resolved, List<MethodInfo> callbacks) =>
            callbacks.AddRange(resolved.Where(IsDecisionCallback));

        private static void CaptureInfixes(IEnumerable infixes, List<MethodInfo> callbacks)
        {
            foreach (object infix in infixes)
                if (InfixCallback.GetValue(infix) is MethodInfo method && IsDecisionCallback(method))
                    callbacks.Add(method);
        }

        private static bool IsDecisionCallback(MethodInfo method) =>
            method?.DeclaringType?.FullName == DecisionTypeName &&
            (method.Name == "Check" || method.Name == "GroupPre" || method.Name == "GroupPost" ||
                method.Name == "ManagerPre" || method.Name == "ManagerPost");

        private static void RecordEffectiveReplacement(MethodInfo replacement, MethodBase original,
            List<MethodInfo> callbacks, int capturedRoles)
        {
            if (capturedRoles != 6)
                return;
            lock (RegistryState)
            lock (Detours)
                if (IsApplied(original, replacement))
                    EffectiveDecisionCallbacks[original] = (replacement, callbacks.ToArray());
        }

        private static object? InvokeReleaseRebuild(MethodBase emit, object? instance, object?[] arguments)
        {
            bool copying = copyingField?.GetValue(null) is true;
            object? replacement = emit.Invoke(instance, arguments);
            if (copying && arguments[0] is MethodBase original && replacement is MethodInfo method)
                RecordKnownCleanCopy(original, method);
            return replacement;
        }

        private static IEnumerable<CodeInstruction> ObservePublications(
            IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase original)
        {
            var body = instructions.ToList();
            FieldInfo? state = original.DeclaringType?.GetField("state", PrivateStatic);
            MethodInfo setter = typeof(Dictionary<MethodBase, byte[]>).GetProperty("Item")!.SetMethod!;
            int write = body.FindIndex(instruction => instruction.opcode == OpCodes.Callvirt && Equals(instruction.operand, setter));
            int complete = body.FindIndex(instruction => instruction.opcode == OpCodes.Ret);
            if (state == null || write < 3 || complete <= write ||
                body.FindLastIndex(instruction => instruction.opcode == OpCodes.Callvirt && Equals(instruction.operand, setter)) != write ||
                body.FindLastIndex(instruction => instruction.opcode == OpCodes.Ret) != complete ||
                body[write - 3].opcode != OpCodes.Ldsfld || !Equals(body[write - 3].operand, state) ||
                body[write - 2].opcode != OpCodes.Ldarg_0 ||
                body[write].blocks.Count != 0 || body[complete].blocks.Count != 0)
                throw new InvalidOperationException("The fixture could not locate Harmony's publication anchors.");

            // A reentrant or concurrent publisher can replace state[original] before this
            // invocation returns. Keep the actual setter argument in an invocation local.
            LocalBuilder metadata = generator.DeclareLocal(typeof(byte[]));
            body.InsertRange(complete, new[] {
                MoveEntryLabels(body[complete], OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldloc, metadata), new CodeInstruction(OpCodes.Call, RecordMethod)
            });
            body.InsertRange(write, new[] {
                MoveEntryLabels(body[write], OpCodes.Dup), new CodeInstruction(OpCodes.Stloc, metadata)
            });
            return body;
        }

        private static CodeInstruction MoveEntryLabels(CodeInstruction original, OpCode opcode)
        {
            var first = new CodeInstruction(opcode);
            first.labels.AddRange(original.labels);
            original.labels.Clear();
            return first;
        }

        private static void RecordCompletedPublication(MethodBase original, MethodInfo replacement, byte[]? metadata)
        {
            lock (RegistryState)
            {
                if (RegistryState.TryGetValue(original, out byte[]? current) && ReferenceEquals(current, metadata))
                    Completed[original] = (metadata, replacement);
            }
        }

        private static void AfterWrapperRebuilt(MethodBase original, PatchInfo patchInfo)
        {
            if (patchInfo.prefixes.Length != 0 || patchInfo.postfixes.Length != 0 || patchInfo.transpilers.Length != 0 ||
                patchInfo.finalizers.Length != 0 || patchInfo.innerprefixes.Length != 0 || patchInfo.innerpostfixes.Length != 0)
                return;

            AfterEmptyWrapperRebuilt?.Invoke(original);
        }

        internal static void RecordKnownCleanCopy(MethodBase original, MethodInfo replacement)
        {
            lock (RegistryState)
            lock (Detours)
            {
                if (!RegistryState.ContainsKey(original) && IsApplied(original, replacement) &&
                    EffectiveDecisionCallbacks.TryGetValue(original, out var observed) && observed.Callbacks.Length == 0 &&
                    Equals(AccessTools.Identifiable(observed.Replacement), AccessTools.Identifiable(replacement)))
                    Completed[original] = (null, replacement);
            }
        }

        private static bool IsApplied(MethodBase original, MethodInfo replacement)
        {
            object? detour = Detours[original];
            return detour != null && DetourApplied.GetValue(detour) is true &&
                DetourTarget.GetValue(detour) is MethodInfo actual &&
                Equals(AccessTools.Identifiable(actual), AccessTools.Identifiable(replacement));
        }
    }
}
