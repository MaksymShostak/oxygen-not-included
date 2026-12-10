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
            AccessTools.Method(typeof(string), nameof(string.Format), new[] { typeof(string), typeof(object[]) }),
            AccessTools.Method(typeof(string), nameof(string.Concat), new[] { typeof(string), typeof(string) }),
            AccessTools.Method(typeof(global::Debug), nameof(global::Debug.Log), new[] { typeof(object) }),
        };

        private static readonly HashSet<OpCode> TimingOperations = new HashSet<OpCode>
        {
            OpCodes.Nop, OpCodes.Ret, OpCodes.Pop, OpCodes.Dup, OpCodes.Ldstr,
            OpCodes.Add, OpCodes.Sub, OpCodes.Mul, OpCodes.Div,
            OpCodes.Conv_I8, OpCodes.Conv_R8, OpCodes.Ldc_R8,
            OpCodes.Ldloca, OpCodes.Ldloca_S, OpCodes.Stelem_Ref,
        };

        private enum TimingStackValue
        {
            Unknown,
            Int32,
            Int64,
            Floating,
            PositiveInt32,
            PositiveInt64,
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

            var stack = new Stack<TimingStackValue>();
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

                if ((op == OpCodes.Newarr && Equals(operand, typeof(object))) ||
                    (op == OpCodes.Box && operand is Type type && IsTimingValue(type)))
                    continue;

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

        private static bool TrackTimingStack(MethodBody body, Stack<TimingStackValue> stack, OpCode op, object? operand)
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

            TimingStackValue right = pops >= 1 ? stack.Pop() : TimingStackValue.Unknown;
            TimingStackValue left = pops >= 2 ? stack.Pop() : TimingStackValue.Unknown;
            if (pops == 3)
                stack.Pop();

            TimingStackValue result = TimingStackValue.Unknown;
            if (op == OpCodes.Div)
            {
                if (left == TimingStackValue.Floating && right == TimingStackValue.Floating)
                    result = TimingStackValue.Floating;
                // The integral heap conversion divides by a positive literal. Positivity
                // excludes both zero and the signed overflow from division by minus one.
                else if (right == TimingStackValue.PositiveInt32 && TimingNumericType(left) == TimingStackValue.Int32)
                    result = TimingStackValue.Int32;
                else if (right == TimingStackValue.PositiveInt64 && TimingNumericType(left) == TimingStackValue.Int64)
                    result = TimingStackValue.Int64;
                else
                    return false;
            }
            else if (op == OpCodes.Dup)
            {
                stack.Push(right);
                result = right;
            }
            else if (op == OpCodes.Conv_I8)
                result = right == TimingStackValue.PositiveInt32 || right == TimingStackValue.PositiveInt64
                    ? TimingStackValue.PositiveInt64 : TimingStackValue.Int64;
            else if (op == OpCodes.Ldc_R8 || op == OpCodes.Conv_R8)
                result = TimingStackValue.Floating;
            else if (callee != null)
                result = TimingNumericType(callee.ReturnType);
            else if (op == OpCodes.Ldsfld && operand is FieldInfo field)
                result = TimingNumericType(field.FieldType);
            else if (op == OpCodes.Add || op == OpCodes.Sub || op == OpCodes.Mul)
                result = TimingNumericType(left) == TimingNumericType(right) ? TimingNumericType(left) : TimingStackValue.Unknown;
            else if (TryReadConstant(op, operand, out int constant))
                result = constant > 0 ? TimingStackValue.PositiveInt32 : TimingStackValue.Int32;
            else if (TryLocal(op, operand, out int local, out bool store))
            {
                if (local < 0 || local >= body.LocalVariables.Count)
                    return false;
                if (!store)
                    result = TimingNumericType(body.LocalVariables[local].LocalType);
            }

            if (op.StackBehaviourPush != StackBehaviour.Push0 && callee?.ReturnType != typeof(void))
                stack.Push(result);
            return true;
        }

        private static TimingStackValue TimingNumericType(Type type) =>
            type == typeof(double) ? TimingStackValue.Floating :
            type == typeof(long) ? TimingStackValue.Int64 :
            type == typeof(int) ? TimingStackValue.Int32 : TimingStackValue.Unknown;

        private static TimingStackValue TimingNumericType(TimingStackValue value) =>
            value == TimingStackValue.PositiveInt32 ? TimingStackValue.Int32 :
            value == TimingStackValue.PositiveInt64 ? TimingStackValue.Int64 : value;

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
            var offsets = new int[code.Length];
            int offset = 0;
            for (int index = 0; index < code.Length; index++)
            {
                offsets[index] = offset;
                var instruction = code[index];
                offset += instruction.Key.Size + OperandSize(instruction.Key.OperandType, instruction.Value);
            }
            if (offset != bytes.Length)
                return false;

            int position = 0;
            // A supported idle branch terminates without a loop. Bound inspection even
            // when a candidate introduces a backward jump.
            for (int remaining = code.Length; remaining > 0 && position >= 0 && position < code.Length; remaining--)
            {
                offset = offsets[position];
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
