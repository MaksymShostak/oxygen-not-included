#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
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
        internal static bool ReturnsInactive(
            MethodInfo method, FieldInfo state, int off, FieldInfo active, bool runOriginal,
            bool verify, int? returnValue)
        {
            MethodBody? body = method.GetMethodBody();
            if (body == null)
                return false;

            var stack = new Stack<int>();
            var locals = new int?[body.LocalVariables.Count];
            List<CodeInstruction> code = PatchProcessor.GetOriginalInstructions(method);
            bool[]? protectedInstructions = ReadProtectedInstructions(code);
            if (protectedInstructions == null ||
                (body.ExceptionHandlingClauses.Count != 0 && !Array.Exists(protectedInstructions, value => value)))
                return false;
            int position = 0;
            // A supported idle branch terminates without a loop. Bound inspection even
            // when a candidate introduces a backward jump.
            for (int remaining = code.Count; remaining > 0 && position >= 0 && position < code.Count; remaining--)
            {
                if (protectedInstructions[position])
                    return false;
                CodeInstruction instruction = code[position++];
                OpCode op = instruction.opcode;
                if (op == OpCodes.Ret)
                {
                    return returnValue.HasValue
                        ? stack.Count == 1 && stack.Pop() == returnValue.Value
                        : stack.Count == 0;
                }

                if (op == OpCodes.Nop)
                    continue;

                if (TryReadConstant(instruction, out int constant))
                {
                    stack.Push(constant);
                    continue;
                }

                if (op == OpCodes.Ldsfld && instruction.operand is FieldInfo field)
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

                if (op == OpCodes.Stsfld && instruction.operand is FieldInfo write)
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

                if (TryLocal(instruction, out int index, out bool store))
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

                if (!(instruction.operand is Label destination) ||
                    !TryBranch(op, stack, out bool takeBranch))
                    return false;
                if (takeBranch)
                    position = code.FindIndex(candidate => candidate.labels.Contains(destination));
            }
            return false;
        }

        private static bool[]? ReadProtectedInstructions(List<CodeInstruction> code)
        {
            var protectedInstructions = new bool[code.Count];
            int depth = 0;
            for (int position = 0; position < code.Count; position++)
            {
                protectedInstructions[position] = depth > 0;
                foreach (ExceptionBlock block in code[position].blocks)
                {
                    if (block.blockType == ExceptionBlockType.BeginExceptionBlock)
                        depth++;
                    else if (block.blockType == ExceptionBlockType.EndExceptionBlock)
                        depth--;
                    if (depth < 0)
                        return null;
                    protectedInstructions[position] = true;
                }
            }
            return depth == 0 ? protectedInstructions : null;
        }

        private static bool IsVerificationFlag(FieldInfo field, MethodInfo method) =>
            field.DeclaringType == method.DeclaringType && field.IsStatic &&
            field.IsPrivate && field.IsInitOnly && field.FieldType == typeof(bool) &&
            field.Name == "verify";

        private static bool IsSkipFlag(FieldInfo field, MethodInfo method) =>
            field.DeclaringType == method.DeclaringType && field.IsStatic &&
            field.IsPrivate && field.FieldType == typeof(bool) && field.Name == "skipActive";

        private static bool TryReadConstant(CodeInstruction instruction, out int value)
        {
            OpCode op = instruction.opcode;
            if (op == OpCodes.Ldc_I4 && instruction.operand is int number)
            {
                value = number;
                return true;
            }
            if (op == OpCodes.Ldc_I4_S && instruction.operand is sbyte small)
            {
                value = small;
                return true;
            }

            value = op.Value - OpCodes.Ldc_I4_0.Value;
            return value >= -1 && value <= 8;
        }

        private static bool TryLocal(CodeInstruction instruction, out int index, out bool store)
        {
            OpCode op = instruction.opcode;
            store = op == OpCodes.Stloc || op == OpCodes.Stloc_S ||
                (op.Value >= OpCodes.Stloc_0.Value && op.Value <= OpCodes.Stloc_3.Value);
            if (op == OpCodes.Ldloc || op == OpCodes.Ldloc_S ||
                op == OpCodes.Stloc || op == OpCodes.Stloc_S)
            {
                index = instruction.operand is LocalVariableInfo local ? local.LocalIndex : -1;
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
