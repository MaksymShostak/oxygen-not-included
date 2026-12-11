#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Records completed Harmony publications for the retained Moono pickup path.
    /// A receipt pairs the exact serialized registry entry with its replacement.
    /// </summary>
    internal sealed class MoonoPickupPublicationObserver
    {
        private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly MethodInfo RecordMethod = typeof(MoonoPickupPublicationObserver)
            .GetMethod(nameof(RecordCompletedPublication), PrivateStatic)!;
        private static MoonoPickupPublicationObserver? armed;

        private readonly Dictionary<MethodBase, byte[]> serializedState;
        private readonly Dictionary<MethodBase, (byte[] Metadata, MethodInfo Replacement)> completed =
            new Dictionary<MethodBase, (byte[], MethodInfo)>();
        private readonly HashSet<MethodBase> targets;

        internal MoonoPickupPublicationObserver(
            Dictionary<MethodBase, byte[]> serializedState, MethodBase innerTarget, MethodInfo[] callbacks)
        {
            this.serializedState = serializedState;
            Callbacks = callbacks;
            targets = new HashSet<MethodBase>(callbacks) { innerTarget };

            MethodInfo? publisher = typeof(PatchProcessor).Assembly.GetType("HarmonyLib.HarmonySharedState")?
                .GetMethod("UpdatePatchInfo", PrivateStatic, null,
                    new[] { typeof(MethodBase), typeof(MethodInfo), typeof(PatchInfo) }, null);
            if (publisher == null || publisher.ReturnType != typeof(void))
                throw new HarmonyPatchContractViolationException("Could not resolve Harmony's patch publication method.");
            Binding = new HarmonyPatchContractBinding(publisher,
                typeof(MoonoPickupPublicationObserver).GetMethod(nameof(ObservePublications), PrivateStatic)!,
                HarmonyPatchContractKind.Transpiler);
        }

        internal static MoonoPickupPublicationObserver? Current => Volatile.Read(ref armed);
        internal static MethodInfo CompletionCallback => RecordMethod;
        internal HarmonyPatchContractBinding Binding { get; }
        internal IReadOnlyList<MethodInfo> Callbacks { get; }
        internal DeliveryTemperatureRuntimePatchInstaller.HarmonyPublication? PublisherPublication { get; set; }

        internal void Arm()
        {
            if (Interlocked.CompareExchange(ref armed, this, null) != null)
                throw new HarmonyPatchContractViolationException("A Moono pickup publication observer is already active.");
        }

        internal void Disarm() => Interlocked.CompareExchange(ref armed, null, this);

        // The installer holds the same state monitor through registry readback and authority verification.
        internal MethodInfo? ReadReplacement(Dictionary<MethodBase, byte[]> state, MethodBase target) =>
            ReferenceEquals(state, serializedState) && completed.TryGetValue(target, out var publication) &&
            state.TryGetValue(target, out byte[]? metadata) && ReferenceEquals(metadata, publication.Metadata)
                ? publication.Replacement : null;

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
                throw new HarmonyPatchContractViolationException("Harmony's serialized patch publication anchors could not be verified.");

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
            MoonoPickupPublicationObserver? observer = Current;
            if (observer == null || metadata == null || !observer.targets.Contains(original))
                return;

            lock (observer.serializedState)
            {
                if (observer.serializedState.TryGetValue(original, out byte[]? current) && ReferenceEquals(current, metadata))
                    observer.completed[original] = (metadata, replacement);
            }
        }
    }
}
