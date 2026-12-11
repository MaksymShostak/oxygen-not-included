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
    /// Checks the small inactive branch of a Moono pickup callback as IL data.
    /// Calls and side effects outside that branch cannot serve as evidence of delegation.
    /// </summary>
    internal static class MoonoInactivePickupPath
    {
        internal static bool HasTerminalOffDecision(MethodInfo check, FieldInfo state, int off)
        {
            MethodBody? body = check.GetMethodBody();
            byte[]? bytes = body?.GetILAsByteArray();
            if (body == null || bytes == null)
                return false;

            var code = PatchProcessor.ReadMethodBody(check).ToArray();
            int[]? offsets = ReadOffsets(code, bytes.Length);
            int rawStore = Array.FindIndex(code, IsStateStore);
            if (offsets == null || rawStore < 0 || Array.FindIndex(code, rawStore + 1, IsStateStore) >= 0)
                return false;

            bool IsStateStore(KeyValuePair<OpCode, object> instruction) =>
                instruction.Key == OpCodes.Stsfld && Equals(instruction.Value, state);

            int next = rawStore + 1;
            while (next < code.Length && code[next].Key == OpCodes.Nop)
                next++;
            if (next < code.Length && code[next].Key == OpCodes.Ret)
                return OutsideExceptionRegions(rawStore, next);

            // Both released Check bodies use the same local to choose between Off and On
            // and then to return after logging Off. The On tail can check another feature.
            // Match the decision without NOPs, but check control flow at raw IL offsets.
            int[] decision = Enumerable.Range(0, code.Length).Where(index => code[index].Key != OpCodes.Nop).ToArray();
            int store = Array.BinarySearch(decision, rawStore);
            int entry = store - 5;
            int offReturn = store + 8;
            if (entry < 0 || offReturn + 1 >= decision.Length || !OutsideExceptionRegions(decision[entry], decision[offReturn]) ||
                !TryLocal(InstructionAt(entry).Key, InstructionAt(entry).Value, out int reason, out bool writesReason) ||
                writesReason || reason < 0 || reason >= body.LocalVariables.Count ||
                body.LocalVariables[reason].LocalType != typeof(string) ||
                !BranchesTo(entry + 1, OpCodes.Brfalse, OpCodes.Brfalse_S, store - 1) ||
                !ReadsConstant(store - 3, out int offValue) || offValue != off ||
                !BranchesTo(store - 2, OpCodes.Br, OpCodes.Br_S, store) ||
                !ReadsConstant(store - 1, out int otherValue) || otherValue == off ||
                !LoadsReason(store + 1) ||
                !BranchesTo(store + 2, OpCodes.Brfalse, OpCodes.Brfalse_S, offReturn + 1) ||
                InstructionAt(store + 3).Key != OpCodes.Ldstr || !LoadsReason(store + 4) || InstructionAt(store + 5).Key != OpCodes.Ldstr ||
                !Calls(store + 6, typeof(string), nameof(string.Concat), typeof(string), typeof(string), typeof(string)) ||
                !Calls(store + 7, typeof(global::Debug), nameof(global::Debug.Log), typeof(object)) ||
                InstructionAt(offReturn).Key != OpCodes.Ret)
                return false;

            // No other edge can enter between the decision load and the Off return.
            for (int index = 0; index < code.Length; index++)
            {
                OpCode op = code[index].Key;
                OperandType operand = op.OperandType;
                if (operand == OperandType.InlineSwitch)
                    return false;
                // The two tests must read the same unaliased decision local.
                if ((op == OpCodes.Ldloca || op == OpCodes.Ldloca_S) &&
                    (!(code[index].Value is LocalVariableInfo local) || local.LocalIndex == reason ||
                        local.LocalIndex < 0 || local.LocalIndex >= body.LocalVariables.Count))
                    return false;
                if (operand != OperandType.ShortInlineBrTarget && operand != OperandType.InlineBrTarget)
                    continue;

                int target = BranchOffset(index);
                if (target > offsets[decision[entry]] && target <= offsets[decision[offReturn]] &&
                    index != decision[entry + 1] && index != decision[store - 2])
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

            KeyValuePair<OpCode, object> InstructionAt(int index) => code[decision[index]];

            bool ReadsConstant(int index, out int value) =>
                TryReadConstant(InstructionAt(index).Key, InstructionAt(index).Value, out value);

            bool LoadsReason(int index) =>
                TryLocal(InstructionAt(index).Key, InstructionAt(index).Value, out int local, out bool write) && !write && local == reason;

            bool BranchesTo(int index, OpCode longForm, OpCode shortForm, int target)
            {
                OpCode op = InstructionAt(index).Key;
                if (op != longForm && op != shortForm)
                    return false;

                int rawTarget = Array.BinarySearch(offsets, BranchOffset(decision[index]));
                // A branch can land on its exact destination or preceding NOPs only.
                return rawTarget > decision[target - 1] && rawTarget <= decision[target];
            }

            int BranchOffset(int index)
            {
                OpCode op = code[index].Key;
                int operandOffset = offsets[index] + op.Size;
                return op.OperandType == OperandType.ShortInlineBrTarget
                    ? operandOffset + 1 + unchecked((sbyte)bytes[operandOffset])
                    : operandOffset + 4 + ReadInt32(bytes, operandOffset);
            }

            bool Calls(int index, Type type, string name, params Type[] parameters) =>
                InstructionAt(index).Key == OpCodes.Call && Equals(InstructionAt(index).Value, AccessTools.Method(type, name, parameters));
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
