#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Checks the small inactive branch of a Moono pickup callback as IL data.
    /// Calls and side effects outside that branch cannot serve as evidence of delegation.
    /// </summary>
    internal static class MoonoInactivePickupPath
    {
        private const int FormatArgumentCount = 4;
        private const string MainTimingFormat =
            "FETCHSTATS f{0}: {1:F2} calls a frame; main wall {2:F3} ms a frame ({3:F3} a call); ";
        private const string GroupTimingFormat =
            "group items {0:F3} ms a frame ({1:F3} a call); frame {2:F2} ms; managed heap {3} MB";
        private static readonly MethodInfo TimingFormat =
            AccessTools.Method(typeof(string), nameof(string.Format), new[] { typeof(string), typeof(object[]) });
        private static readonly HashSet<MethodInfo> TimingCalls = new HashSet<MethodInfo>
        {
            AccessTools.Method(typeof(Stopwatch), nameof(Stopwatch.GetTimestamp), Type.EmptyTypes),
            AccessTools.PropertyGetter(typeof(Stopwatch), nameof(Stopwatch.Elapsed)),
            AccessTools.PropertyGetter(typeof(TimeSpan), nameof(TimeSpan.TotalSeconds)),
            AccessTools.PropertyGetter(typeof(UnityEngine.Time), nameof(UnityEngine.Time.frameCount)),
            AccessTools.Method(typeof(Math), nameof(Math.Max), new[] { typeof(long), typeof(long) }),
            AccessTools.Method(typeof(Interlocked), nameof(Interlocked.Read), new[] { typeof(long).MakeByRefType() }),
            AccessTools.Method(typeof(Interlocked), nameof(Interlocked.Add), new[] { typeof(long).MakeByRefType(), typeof(long) }),
            AccessTools.Method(typeof(Interlocked), nameof(Interlocked.Exchange), new[] { typeof(long).MakeByRefType(), typeof(long) }),
            AccessTools.Method(typeof(GC), nameof(GC.GetTotalMemory), new[] { typeof(bool) }),
            TimingFormat,
            AccessTools.Method(typeof(string), nameof(string.Concat), new[] { typeof(string), typeof(string) }),
            AccessTools.Method(typeof(global::Debug), nameof(global::Debug.Log), new[] { typeof(object) }),
        };

        private static readonly HashSet<OpCode> TimingOperations = new HashSet<OpCode>
        {
            OpCodes.Nop, OpCodes.Ret, OpCodes.Pop, OpCodes.Dup, OpCodes.Ldstr,
            OpCodes.Add, OpCodes.Sub, OpCodes.Mul, OpCodes.Div,
            OpCodes.Conv_I8, OpCodes.Conv_R8, OpCodes.Ldc_R8,
            OpCodes.Ldloca, OpCodes.Ldloca_S, OpCodes.Newarr, OpCodes.Stelem_Ref, OpCodes.Box,
        };

        private enum TimingValueKind
        {
            Unknown,
            Int32,
            Int64,
            Floating,
            FormatLiteral,
            FormatArguments,
            BoxedNumber,
        }

        // The shipping optional fetch-stats callbacks use argument-free timing,
        // counters and logging. Validate the entire body before treating it as observational.
        internal static bool IsTimingCallback(MethodInfo method, HashSet<MethodBase> dependencies)
        {
            MethodBody? body = method.GetMethodBody();
            byte[]? bytes = body?.GetILAsByteArray();
            if (body == null || bytes == null || body.ExceptionHandlingClauses.Count != 0 ||
                body.LocalVariables.Any(local => !IsTimingValue(local.LocalType) && local.LocalType != typeof(TimeSpan)))
                return false;

            var stack = new Stack<(TimingValueKind Kind, int? Constant)>();
            var branchTargets = new HashSet<int>();
            int offset = 0;
            foreach (var instruction in PatchProcessor.ReadMethodBody(method))
            {
                if (branchTargets.Remove(offset) && stack.Count != 0)
                    return false;
                OpCode op = instruction.Key;
                object? operand = instruction.Value;
                offset += op.Size + OperandSize(op.OperandType, operand);
                if (offset > bytes.Length || !TrackTimingStack(body, stack, op, operand))
                    return false;
                if (TimingOperations.Contains(op) || TryReadConstant(op, operand, out _) || TryLocal(op, operand, out _, out _))
                    continue;

                if ((op == OpCodes.Ldsfld || op == OpCodes.Stsfld || op == OpCodes.Ldsflda) &&
                    operand is FieldInfo field && IsTimingField(method.DeclaringType!, field, op))
                    continue;

                if ((op == OpCodes.Call || op == OpCodes.Callvirt) &&
                    operand is MethodInfo callee && TimingCalls.Contains(callee))
                {
                    dependencies.Add(callee);
                    continue;
                }

                // The released timing branches carry no stack values across control flow.
                int displacement = op == OpCodes.Bge_S ? unchecked((sbyte)bytes[offset - 1]) :
                    op == OpCodes.Bge ? ReadInt32(bytes, offset - 4) : -1;
                if (stack.Count == 0 && displacement >= 0 && displacement < bytes.Length - offset)
                {
                    branchTargets.Add(offset + displacement);
                    continue;
                }

                return false;
            }
            return offset == bytes.Length && offset != 0 && stack.Count == 0 && branchTargets.Count == 0;
        }

        private static bool TrackTimingStack(
            MethodBody body, Stack<(TimingValueKind Kind, int? Constant)> stack, OpCode op, object? operand)
        {
            if (op == OpCodes.Ret)
                return stack.Count == 0;

            MethodInfo? callee = (op == OpCodes.Call || op == OpCodes.Callvirt) ? operand as MethodInfo : null;
            int pops;
            switch (op.StackBehaviourPop)
            {
                case StackBehaviour.Pop0: pops = 0; break;
                case StackBehaviour.Pop1:
                case StackBehaviour.Popi:
                case StackBehaviour.Popref: pops = 1; break;
                case StackBehaviour.Pop1_pop1:
                case StackBehaviour.Popi_popi: pops = 2; break;
                case StackBehaviour.Popref_popi_popref: pops = 3; break;
                case StackBehaviour.Varpop when callee != null:
                    pops = callee.GetParameters().Length + (callee.IsStatic ? 0 : 1);
                    break;
                default: return false;
            }
            if (stack.Count < pops)
                return false;

            var right = pops >= 1 ? stack.Pop() : default;
            var left = pops >= 2 ? stack.Pop() : default;
            var array = pops == 3 ? stack.Pop() : default;

            TimingValueKind result = TimingValueKind.Unknown;
            int? literal = null;
            if (op == OpCodes.Div)
            {
                // The integral heap conversion divides by a positive literal. Positivity
                // excludes both zero and the signed overflow from division by minus one.
                if (left.Kind != right.Kind || (right.Kind != TimingValueKind.Floating &&
                    ((right.Kind != TimingValueKind.Int32 && right.Kind != TimingValueKind.Int64) || !(right.Constant > 0))))
                    return false;
                result = right.Kind;
            }
            else if (Equals(callee, TimingFormat))
            {
                // Only the two released format strings and four-slot arrays can reach this overload.
                if (op != OpCodes.Call || left.Kind != TimingValueKind.FormatLiteral || right.Kind != TimingValueKind.FormatArguments)
                    return false;
            }
            else if (op == OpCodes.Ldstr && (Equals(operand, MainTimingFormat) || Equals(operand, GroupTimingFormat)))
                result = TimingValueKind.FormatLiteral;
            else if (op == OpCodes.Newarr)
            {
                if (!Equals(operand, typeof(object)) || right.Kind != TimingValueKind.Int32 || right.Constant != FormatArgumentCount)
                    return false;
                result = TimingValueKind.FormatArguments;
            }
            else if (op == OpCodes.Stelem_Ref)
            {
                if (array.Kind != TimingValueKind.FormatArguments || right.Kind != TimingValueKind.BoxedNumber ||
                    left.Kind != TimingValueKind.Int32 || !(left.Constant >= 0 && left.Constant < FormatArgumentCount))
                    return false;
            }
            else if (op == OpCodes.Box)
            {
                if (!(operand is Type type) || !IsTimingValue(type) || right.Kind != TimingNumericType(type))
                    return false;
                result = TimingValueKind.BoxedNumber;
            }
            else if (op == OpCodes.Dup)
            {
                stack.Push(right);
                result = right.Kind;
                literal = right.Constant;
            }
            else if (op == OpCodes.Conv_I8)
            {
                result = TimingValueKind.Int64;
                literal = right.Constant;
            }
            else if (op == OpCodes.Ldc_R8 || op == OpCodes.Conv_R8)
                result = TimingValueKind.Floating;
            else if (callee != null)
                result = TimingNumericType(callee.ReturnType);
            else if (op == OpCodes.Ldsfld && operand is FieldInfo field)
                result = TimingNumericType(field.FieldType);
            else if (op == OpCodes.Add || op == OpCodes.Sub || op == OpCodes.Mul)
                result = left.Kind == right.Kind && (left.Kind == TimingValueKind.Int32 ||
                    left.Kind == TimingValueKind.Int64 || left.Kind == TimingValueKind.Floating)
                    ? left.Kind : TimingValueKind.Unknown;
            else if (TryReadConstant(op, operand, out int constant))
            {
                result = TimingValueKind.Int32;
                literal = constant;
            }
            else if (TryLocal(op, operand, out int local, out bool store))
            {
                if (local < 0 || local >= body.LocalVariables.Count)
                    return false;
                if (!store)
                    result = TimingNumericType(body.LocalVariables[local].LocalType);
            }

            if (op.StackBehaviourPush != StackBehaviour.Push0 && callee?.ReturnType != typeof(void))
                stack.Push((result, literal));
            return true;
        }

        private static TimingValueKind TimingNumericType(Type type) =>
            type == typeof(double) ? TimingValueKind.Floating :
            type == typeof(long) ? TimingValueKind.Int64 :
            type == typeof(int) ? TimingValueKind.Int32 : TimingValueKind.Unknown;

        private static bool IsTimingValue(Type type) =>
            type == typeof(int) || type == typeof(long) || type == typeof(double);

        private static bool IsTimingField(Type host, FieldInfo field, OpCode op)
        {
            if (Equals(field, typeof(Stopwatch).GetField(nameof(Stopwatch.Frequency))))
                return op == OpCodes.Ldsfld;
            if (field.DeclaringType != host || !field.IsStatic || !field.IsPrivate)
                return false;
            if (op == OpCodes.Ldsflda)
                return field.Name == "workerTicks" && field.FieldType == typeof(long);

            switch (field.Name)
            {
                case "clock":
                    return op == OpCodes.Ldsfld && field.IsInitOnly && field.FieldType == typeof(Stopwatch);
                case "mainStart":
                case "itemStart":
                case "mainTicks":
                case "workerTicks":
                case "calls":
                    return field.FieldType == typeof(long);
                case "windowStartFrame":
                    return field.FieldType == typeof(int);
                case "windowStartTime":
                    return field.FieldType == typeof(double);
                default:
                    return false;
            }
        }

        internal static bool HasTerminalOffDecision(MethodInfo check, FieldInfo state, int off)
        {
            MethodBody? body = check.GetMethodBody();
            byte[]? bytes = body?.GetILAsByteArray();
            if (body == null || bytes == null)
                return false;

            var code = PatchProcessor.ReadMethodBody(check).ToArray();
            int[]? offsets = ReadOffsets(code, bytes.Length);
            int store = Array.FindIndex(code, IsStateStore);
            if (offsets == null || store < 0 || Array.FindIndex(code, store + 1, IsStateStore) >= 0)
                return false;

            bool IsStateStore(KeyValuePair<OpCode, object> instruction) =>
                instruction.Key == OpCodes.Stsfld && Equals(instruction.Value, state);

            int next = store + 1;
            while (next < code.Length && code[next].Key == OpCodes.Nop)
                next++;
            if (next < code.Length && code[next].Key == OpCodes.Ret)
                return OutsideExceptionRegions(store, next);

            // Both released Check bodies use the same local to choose between Off and On
            // and then to return after logging Off. The On tail can check another feature.
            int entry = store - 5;
            int offReturn = store + 8;
            if (entry < 0 || offReturn + 1 >= code.Length || !OutsideExceptionRegions(entry, offReturn) ||
                !TryLocal(code[entry].Key, code[entry].Value, out int reason, out bool writesReason) ||
                writesReason || reason < 0 || reason >= body.LocalVariables.Count ||
                body.LocalVariables[reason].LocalType != typeof(string) ||
                !BranchesTo(entry + 1, OpCodes.Brfalse, OpCodes.Brfalse_S, store - 1) ||
                !TryReadConstant(code[store - 3].Key, code[store - 3].Value, out int offValue) || offValue != off ||
                !BranchesTo(store - 2, OpCodes.Br, OpCodes.Br_S, store) ||
                !TryReadConstant(code[store - 1].Key, code[store - 1].Value, out int otherValue) || otherValue == off ||
                !LoadsReason(store + 1) ||
                !BranchesTo(store + 2, OpCodes.Brfalse, OpCodes.Brfalse_S, offReturn + 1) ||
                code[store + 3].Key != OpCodes.Ldstr || !LoadsReason(store + 4) || code[store + 5].Key != OpCodes.Ldstr ||
                !Calls(store + 6, typeof(string), nameof(string.Concat), typeof(string), typeof(string), typeof(string)) ||
                !Calls(store + 7, typeof(global::Debug), nameof(global::Debug.Log), typeof(object)) ||
                code[offReturn].Key != OpCodes.Ret)
                return false;

            // No other edge can enter between the decision load and the Off return.
            for (int index = 0; index < code.Length; index++)
            {
                OpCode op = code[index].Key;
                OperandType operand = op.OperandType;
                if (operand == OperandType.InlineSwitch || op == OpCodes.Ldloca || op == OpCodes.Ldloca_S)
                    return false;
                if (operand != OperandType.ShortInlineBrTarget && operand != OperandType.InlineBrTarget)
                    continue;

                int target = BranchOffset(index);
                if (target > offsets[entry] && target <= offsets[offReturn] && index != entry + 1 && index != store - 2)
                    return false;
            }
            return true;

            bool OutsideExceptionRegions(int first, int last)
            {
                for (int index = first; index <= last; index++)
                {
                    if (IsProtected(body, offsets[index]))
                        return false;
                }
                return true;
            }

            bool LoadsReason(int index) =>
                TryLocal(code[index].Key, code[index].Value, out int local, out bool write) && !write && local == reason;

            bool BranchesTo(int index, OpCode longForm, OpCode shortForm, int target) =>
                (code[index].Key == longForm || code[index].Key == shortForm) && BranchOffset(index) == offsets[target];

            int BranchOffset(int index)
            {
                OpCode op = code[index].Key;
                int operandOffset = offsets[index] + op.Size;
                return op.OperandType == OperandType.ShortInlineBrTarget
                    ? operandOffset + 1 + unchecked((sbyte)bytes[operandOffset])
                    : operandOffset + 4 + ReadInt32(bytes, operandOffset);
            }

            bool Calls(int index, Type type, string name, params Type[] parameters) =>
                code[index].Key == OpCodes.Call && Equals(code[index].Value, AccessTools.Method(type, name, parameters));
        }

        internal static bool ReturnsInactive(
            MethodInfo method, FieldInfo state, int off, FieldInfo active, bool runOriginal,
            bool verify, int? returnValue)
        {
            MethodBody? body = method.GetMethodBody();
            if (body == null)
                return false;

            var stack = new Stack<int>();
            var locals = new int?[body.LocalVariables.Count];
            byte[]? bytes = body.GetILAsByteArray();
            if (bytes == null)
                return false;

            // ReadMethodBody decodes operands without consulting Harmony's patch
            // registry. GetOriginalInstructions resolves transpiler factories.
            var code = PatchProcessor.ReadMethodBody(method).ToArray();
            int[]? offsets = ReadOffsets(code, bytes.Length);
            if (offsets == null)
                return false;

            int position = 0;
            // A supported idle branch terminates without a loop. Bound inspection even
            // when a candidate introduces a backward jump.
            for (int remaining = code.Length; remaining > 0 && position >= 0 && position < code.Length; remaining--)
            {
                int offset = offsets[position];
                if (IsProtected(body, offset))
                    return false;
                var instruction = code[position++];
                OpCode op = instruction.Key;
                object? operand = instruction.Value;
                if (op == OpCodes.Ret)
                {
                    return returnValue.HasValue
                        ? stack.Count == 1 && stack.Pop() == returnValue.Value
                        : stack.Count == 0;
                }

                if (op == OpCodes.Nop)
                    continue;

                if (TryReadConstant(op, operand, out int constant))
                {
                    stack.Push(constant);
                    continue;
                }

                if (op == OpCodes.Ldsfld && operand is FieldInfo field)
                {
                    if (Equals(field, state))
                        stack.Push(off);
                    else if (Equals(field, active))
                        stack.Push(0);
                    else if (IsVerificationFlag(field, method))
                        stack.Push(verify ? 1 : 0);
                    else
                        return false;
                    continue;
                }

                if (op == OpCodes.Stsfld && operand is FieldInfo write)
                {
                    // Clearing the per-call flags is the only permitted side effect.
                    if ((!Equals(write, active) && !IsSkipFlag(write, method)) ||
                        stack.Count == 0 || stack.Pop() != 0)
                        return false;
                    continue;
                }

                if (op == OpCodes.Ldarg_3 && method.ReturnType == typeof(bool))
                {
                    stack.Push(runOriginal ? 1 : 0);
                    continue;
                }

                if (TryLocal(op, operand, out int index, out bool store))
                {
                    if (index < 0 || index >= locals.Length)
                        return false;
                    Type localType = body.LocalVariables[index].LocalType;
                    if (localType != typeof(int) && localType != typeof(bool) && localType != state.FieldType)
                        return false;
                    if (store)
                    {
                        if (stack.Count == 0)
                            return false;
                        int value = stack.Pop();
                        // Narrow stores can change the value that a later branch observes.
                        if (localType == typeof(bool) && value != 0 && value != 1)
                            return false;
                        locals[index] = value;
                    }
                    else
                    {
                        if (!locals[index].HasValue)
                            return false;
                        stack.Push(locals[index]!.Value);
                    }
                    continue;
                }

                if (op == OpCodes.Ceq && stack.Count >= 2)
                {
                    stack.Push(stack.Pop() == stack.Pop() ? 1 : 0);
                    continue;
                }

                if (!TryBranch(op, stack, out bool takeBranch))
                    return false;
                if (takeBranch)
                {
                    int operandOffset = offset + op.Size;
                    int operandSize = OperandSize(op.OperandType, operand);
                    int displacement = operandSize == 1
                        ? unchecked((sbyte)bytes[operandOffset])
                        : ReadInt32(bytes, operandOffset);
                    position = Array.BinarySearch(offsets, operandOffset + operandSize + displacement);
                }
            }
            return false;
        }

        private static int[]? ReadOffsets(KeyValuePair<OpCode, object>[] code, int bodyLength)
        {
            var offsets = new int[code.Length];
            int offset = 0;
            for (int index = 0; index < code.Length; index++)
            {
                offsets[index] = offset;
                var instruction = code[index];
                offset += instruction.Key.Size + OperandSize(instruction.Key.OperandType, instruction.Value);
            }
            return offset == bodyLength ? offsets : null;
        }

        private static bool IsProtected(MethodBody body, int offset)
        {
            foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
            {
                if ((offset >= clause.TryOffset && offset < clause.TryOffset + clause.TryLength) ||
                    (offset >= clause.HandlerOffset && offset < clause.HandlerOffset + clause.HandlerLength) ||
                    (clause.Flags == ExceptionHandlingClauseOptions.Filter &&
                        offset >= clause.FilterOffset && offset < clause.HandlerOffset))
                    return true;
            }
            return false;
        }

        private static int OperandSize(OperandType type, object? operand)
        {
            switch (type)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch when operand is Array targets:
                    return 4 * (targets.Length + 1);
                default:
                    return 4;
            }
        }

        private static int ReadInt32(byte[] bytes, int offset) =>
            bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24);

        private static bool IsVerificationFlag(FieldInfo field, MethodInfo method) =>
            field.DeclaringType == method.DeclaringType && field.IsStatic &&
            field.IsPrivate && field.IsInitOnly && field.FieldType == typeof(bool) &&
            field.Name == "verify";

        private static bool IsSkipFlag(FieldInfo field, MethodInfo method) =>
            field.DeclaringType == method.DeclaringType && field.IsStatic &&
            field.IsPrivate && field.FieldType == typeof(bool) && field.Name == "skipActive";

        private static bool TryReadConstant(OpCode op, object? operand, out int value)
        {
            if (op == OpCodes.Ldc_I4 && operand is int number)
            {
                value = number;
                return true;
            }
            if (op == OpCodes.Ldc_I4_S && operand is sbyte small)
            {
                value = small;
                return true;
            }

            value = op.Value - OpCodes.Ldc_I4_0.Value;
            return value >= -1 && value <= 8;
        }

        private static bool TryLocal(OpCode op, object? operand, out int index, out bool store)
        {
            store = op == OpCodes.Stloc || op == OpCodes.Stloc_S ||
                (op.Value >= OpCodes.Stloc_0.Value && op.Value <= OpCodes.Stloc_3.Value);
            if (op == OpCodes.Ldloc || op == OpCodes.Ldloc_S ||
                op == OpCodes.Stloc || op == OpCodes.Stloc_S)
            {
                index = operand is LocalVariableInfo local ? local.LocalIndex : -1;
                return true;
            }

            index = op.Value - (store ? OpCodes.Stloc_0.Value : OpCodes.Ldloc_0.Value);
            return index >= 0 && index < 4;
        }

        private static bool TryBranch(OpCode op, Stack<int> stack, out bool takeBranch)
        {
            if (op == OpCodes.Br || op == OpCodes.Br_S)
            {
                takeBranch = true;
                return true;
            }

            bool whenTrue = op == OpCodes.Brtrue || op == OpCodes.Brtrue_S;
            bool whenFalse = op == OpCodes.Brfalse || op == OpCodes.Brfalse_S;
            if ((whenTrue || whenFalse) && stack.Count > 0)
            {
                takeBranch = (stack.Pop() != 0) == whenTrue;
                return true;
            }

            bool equal = op == OpCodes.Beq || op == OpCodes.Beq_S;
            bool unequal = op == OpCodes.Bne_Un || op == OpCodes.Bne_Un_S;
            if ((equal || unequal) && stack.Count >= 2)
            {
                takeBranch = (stack.Pop() == stack.Pop()) == equal;
                return true;
            }

            takeBranch = false;
            return false;
        }
    }
}
