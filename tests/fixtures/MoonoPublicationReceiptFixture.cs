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
    internal static class PickupPublicationReceiptsV1
    {
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly Type SharedState = typeof(PatchProcessor).Assembly.GetType("HarmonyLib.HarmonySharedState", true)!;
        private static readonly IDictionary Detours = (IDictionary)SharedState.Assembly.GetType("HarmonyLib.PatchTools", true)!
            .GetField("detours", PrivateStatic)!.GetValue(null)!;
        private static readonly Type DetourType = Detours.GetType().GetGenericArguments()[1];
        private static readonly PropertyInfo DetourTarget = DetourType.GetProperty("Target")!;
        private static readonly PropertyInfo DetourApplied = DetourType.GetInterfaces()
            .Select(contract => contract.GetProperty("IsApplied")).First(property => property != null)!;
        private static readonly MethodInfo RecordMethod = typeof(PickupPublicationReceiptsV1)
            .GetMethod(nameof(RecordCompletedPublication), PrivateStatic)!;
        internal static readonly Dictionary<MethodBase, byte[]> RegistryState =
            (Dictionary<MethodBase, byte[]>)SharedState.GetField("state", PrivateStatic)!.GetValue(null)!;
        internal static readonly Dictionary<MethodBase, (byte[]? Metadata, MethodInfo Replacement)> Completed =
            new Dictionary<MethodBase, (byte[]?, MethodInfo)>();
        internal static Action<MethodBase>? AfterEmptyWrapperRebuilt;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Install()
        {
            var harmony = new Harmony("oni.fixture.moono.publisher");
            harmony.Patch(SharedState.GetMethod("UpdatePatchInfo", PrivateStatic)!,
                transpiler: new HarmonyMethod(typeof(PickupPublicationReceiptsV1), nameof(ObservePublications)));
            harmony.Patch(SharedState.Assembly.GetType("HarmonyLib.PatchFunctions", true)!
                .GetMethod("UpdateWrapper", PrivateStatic | BindingFlags.Public)!,
                postfix: new HarmonyMethod(typeof(PickupPublicationReceiptsV1), nameof(RecordCleanCopy)));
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

        private static void RecordCleanCopy(MethodBase original, PatchInfo patchInfo, MethodInfo __result)
        {
            if (patchInfo.prefixes.Length != 0 || patchInfo.postfixes.Length != 0 || patchInfo.transpilers.Length != 0 ||
                patchInfo.finalizers.Length != 0 || patchInfo.innerprefixes.Length != 0 || patchInfo.innerpostfixes.Length != 0)
                return;

            AfterEmptyWrapperRebuilt?.Invoke(original);
            lock (RegistryState)
            lock (Detours)
            {
                object? detour = Detours[original];
                if (!RegistryState.ContainsKey(original) && detour != null && DetourApplied.GetValue(detour) is true &&
                    DetourTarget.GetValue(detour) is MethodInfo actual &&
                    Equals(AccessTools.Identifiable(actual), AccessTools.Identifiable(__result)))
                    Completed[original] = (null, __result);
            }
        }
    }
}
