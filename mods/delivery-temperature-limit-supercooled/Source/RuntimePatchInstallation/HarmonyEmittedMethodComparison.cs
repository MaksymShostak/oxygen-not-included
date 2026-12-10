#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace DeliveryTemperatureLimit
{
    internal static class HarmonyEmittedMethodComparison
    {
        private const BindingFlags InstanceFields =
            BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly Dictionary<ushort, OpCode> OpCodesByValue =
            typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.FieldType == typeof(OpCode))
                .Select(field => (OpCode)field.GetValue(null)!)
                .ToDictionary(op => unchecked((ushort)op.Value));

        internal static bool AreEquivalent(MethodInfo active, MethodInfo expected)
        {
            try
            {
                if (!BitConverter.IsLittleEndian || active.ReturnType != expected.ReturnType ||
                    active.CallingConvention != expected.CallingConvention ||
                    !active.GetParameters().Select(parameter => parameter.ParameterType)
                        .SequenceEqual(expected.GetParameters().Select(parameter => parameter.ParameterType)))
                    return false;

                if (active is DynamicMethod || expected is DynamicMethod)
                {
                    return active is DynamicMethod activeDynamic && expected is DynamicMethod expectedDynamic &&
                        CompareDynamic(activeDynamic, expectedDynamic);
                }

                MethodBody? activeBody = active.GetMethodBody();
                MethodBody? expectedBody = expected.GetMethodBody();
                if (activeBody == null || expectedBody == null || activeBody.InitLocals != expectedBody.InitLocals ||
                    activeBody.MaxStackSize != expectedBody.MaxStackSize ||
                    !activeBody.LocalVariables.Select(local => (local.LocalType, local.IsPinned, local.LocalIndex))
                        .SequenceEqual(expectedBody.LocalVariables.Select(local => (local.LocalType, local.IsPinned, local.LocalIndex))) ||
                    !activeBody.ExceptionHandlingClauses.Select(GetClause)
                        .SequenceEqual(expectedBody.ExceptionHandlingClauses.Select(GetClause)))
                    return false;

                return CompareInstructions(activeBody.GetILAsByteArray(), expectedBody.GetILAsByteArray(),
                    (kind, token) => ResolveMetadata(active, kind, token),
                    (kind, token) => ResolveMetadata(expected, kind, token));
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return false;
            }
        }

        internal static bool HasDirectCalls(MethodInfo active, IReadOnlyCollection<MethodInfo> requiredCalls)
        {
            if (requiredCalls.Count == 0)
                return true;

            try
            {
                if (!BitConverter.IsLittleEndian)
                    return false;

                byte[]? code;
                Func<OperandType, int, object?> resolve;
                if (active is DynamicMethod dynamicMethod)
                {
                    object? resolver = FindResolverField()?.GetValue(dynamicMethod);
                    if (!IsSupportedResolver(resolver))
                        return false;
                    code = Read<byte[]>(resolver!, "m_code");
                    IList tokens = Read<IList>(Read<object>(resolver!, "m_scope"), "m_tokens");
                    resolve = (kind, token) => ResolveDynamic(tokens, kind, token);
                }
                else
                {
                    code = active.GetMethodBody()?.GetILAsByteArray();
                    resolve = (kind, token) => ResolveMetadata(active, kind, token);
                }

                if (code == null)
                    return false;

                var missing = new HashSet<MethodInfo>(requiredCalls);
                for (int offset = 0; offset < code.Length;)
                {
                    if (!TryReadInstruction(code, offset, out OpCode instruction, out int operand, out int size))
                        return false;
                    if ((instruction == OpCodes.Call || instruction == OpCodes.Callvirt) &&
                        resolve(instruction.OperandType, BitConverter.ToInt32(code, operand)) is MethodInfo called)
                        missing.Remove(called);
                    offset = operand + size;
                }
                return missing.Count == 0;
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return false;
            }
        }

        private static bool EvidenceUnavailable(Exception exception) =>
            exception is ArgumentException || exception is InvalidOperationException ||
            exception is NotSupportedException || exception is MemberAccessException ||
            exception is TargetInvocationException || exception is InvalidCastException ||
            exception is TypeLoadException || exception is BadImageFormatException ||
            exception is System.IO.IOException;

        private static FieldInfo? FindResolverField() =>
            typeof(DynamicMethod).GetField("_resolver", InstanceFields) ??
            typeof(DynamicMethod).GetField("m_resolver", InstanceFields);

        private static bool IsSupportedResolver(object? resolver) =>
            resolver?.GetType().FullName == "System.Reflection.Emit.DynamicResolver";

        private static (ExceptionHandlingClauseOptions Kind, Type? CatchType, int TryStart,
            int TryLength, int HandlerStart, int HandlerLength, int FilterStart) GetClause(
                ExceptionHandlingClause clause) =>
            (clause.Flags, clause.Flags == ExceptionHandlingClauseOptions.Clause ? clause.CatchType : null,
                clause.TryOffset, clause.TryLength, clause.HandlerOffset, clause.HandlerLength,
                clause.Flags == ExceptionHandlingClauseOptions.Filter ? clause.FilterOffset : 0);

        private static bool CompareDynamic(DynamicMethod active, DynamicMethod expected)
        {
            // Require a known runtime resolver shape before reading its generated IL.
            FieldInfo? resolverField = FindResolverField();
            if (resolverField == null || active.InitLocals != expected.InitLocals)
                return false;

            object? activeResolver = resolverField.GetValue(active);
            if (activeResolver == null || !IsSupportedResolver(activeResolver))
                return false;

            object? expectedResolver = resolverField.GetValue(expected);
            if (expectedResolver == null)
            {
                // This bakes the preview's resolver without invoking its body.
                MethodInfo? descriptor = typeof(DynamicMethod).GetMethod("GetMethodDescriptor",
                    InstanceFields, null, Type.EmptyTypes, null);
                if (descriptor == null || descriptor.ReturnType != typeof(RuntimeMethodHandle))
                    return false;
                descriptor.Invoke(expected, null);
                expectedResolver = resolverField.GetValue(expected);
            }

            if (expectedResolver == null || activeResolver.GetType() != expectedResolver.GetType() ||
                Read<int>(activeResolver, "m_stackSize") != Read<int>(expectedResolver, "m_stackSize") ||
                ReadField(activeResolver, "m_exceptionHeader") != null ||
                ReadField(expectedResolver, "m_exceptionHeader") != null ||
                !Read<byte[]>(activeResolver, "m_localSignature")
                    .SequenceEqual(Read<byte[]>(expectedResolver, "m_localSignature")) ||
                !CompareDynamicExceptions(ReadExceptions(activeResolver), ReadExceptions(expectedResolver)))
                return false;

            IList activeTokens = Read<IList>(Read<object>(activeResolver, "m_scope"), "m_tokens");
            IList expectedTokens = Read<IList>(Read<object>(expectedResolver, "m_scope"), "m_tokens");
            return CompareInstructions(Read<byte[]>(activeResolver, "m_code"), Read<byte[]>(expectedResolver, "m_code"),
                (kind, token) => ResolveDynamic(activeTokens, kind, token),
                (kind, token) => ResolveDynamic(expectedTokens, kind, token));
        }

        private static Array? ReadExceptions(object resolver)
        {
            object? exceptions = ReadField(resolver, "m_exceptions");
            if (exceptions == null)
                return null;
            if (exceptions is Array array && array.Rank == 1 &&
                array.GetType().GetElementType()?.FullName == "System.Reflection.Emit.__ExceptionInfo")
                return array;
            throw new InvalidOperationException("Could not read the generated method exception table.");
        }

        private static bool CompareDynamicExceptions(Array? active, Array? expected)
        {
            int count = active?.Length ?? 0;
            if (count != (expected?.Length ?? 0))
                return false;

            for (int index = 0; index < count; index++)
            {
                object? left = active!.GetValue(index);
                object? right = expected!.GetValue(index);
                if (left == null || right == null || left.GetType() != right.GetType() ||
                    Read<int>(left, "m_startAddr") != Read<int>(right, "m_startAddr") ||
                    Read<int>(left, "m_endAddr") != Read<int>(right, "m_endAddr") ||
                    Read<int>(left, "m_endFinally") != Read<int>(right, "m_endFinally"))
                    return false;

                int catches = Read<int>(left, "m_currentCatch");
                if (catches < 0 || catches != Read<int>(right, "m_currentCatch") ||
                    !EqualActiveSlots<int>(left, right, "m_filterAddr", catches) ||
                    !EqualActiveSlots<int>(left, right, "m_catchAddr", catches) ||
                    !EqualActiveSlots<int>(left, right, "m_catchEndAddr", catches) ||
                    !EqualActiveSlots<int>(left, right, "m_type", catches) ||
                    !EqualActiveSlots<Type>(left, right, "m_catchClass", catches))
                    return false;
            }

            return true;
        }

        private static bool EqualActiveSlots<T>(object active, object expected, string field, int count)
        {
            T[] left = Read<T[]>(active, field);
            T[] right = Read<T[]>(expected, field);
            return left.Length >= count && right.Length >= count &&
                left.Take(count).SequenceEqual(right.Take(count));
        }

        private static object? ReadField(object instance, string name)
        {
            FieldInfo? field = instance.GetType().GetField(name, InstanceFields);
            if (field == null)
                throw new MissingFieldException(instance.GetType().FullName, name);
            return field.GetValue(instance);
        }

        private static T Read<T>(object instance, string name) =>
            ReadField(instance, name) is T value ? value :
                throw new InvalidOperationException("Could not read the generated method field " + name + ".");

        private static object? ResolveMetadata(MethodInfo method, OperandType kind, int token)
        {
            if (kind == OperandType.InlineString)
                return method.Module.ResolveString(token);
            // Standalone signatures may reference types in their own token scope.
            if (kind == OperandType.InlineSig)
                return null;

            return method.Module.ResolveMember(token, method.DeclaringType?.GetGenericArguments(),
                method.GetGenericArguments());
        }

        private static object? ResolveDynamic(IList tokens, OperandType kind, int token)
        {
            int index = token & 0x00ffffff;
            if (index <= 0 || index >= tokens.Count || kind == OperandType.InlineSig)
                return null;

            object? value = tokens[index];
            switch (value)
            {
                case RuntimeMethodHandle method:
                    return MethodBase.GetMethodFromHandle(method);
                case RuntimeFieldHandle field:
                    return FieldInfo.GetFieldFromHandle(field);
                case RuntimeTypeHandle type:
                    return Type.GetTypeFromHandle(type);
                case string text when kind == OperandType.InlineString:
                    return text;
                case DynamicMethod method:
                    return method;
            }

            Type? tokenType = value?.GetType();
            if (tokenType == null || tokenType.Assembly != typeof(DynamicMethod).Assembly)
                return null;

            switch (tokenType.FullName)
            {
                case "System.Reflection.Emit.GenericMethodInfo":
                    return MethodBase.GetMethodFromHandle(Read<RuntimeMethodHandle>(value!, "m_methodHandle"),
                        Read<RuntimeTypeHandle>(value!, "m_context"));
                case "System.Reflection.Emit.GenericFieldInfo":
                    return FieldInfo.GetFieldFromHandle(Read<RuntimeFieldHandle>(value!, "m_fieldHandle"),
                        Read<RuntimeTypeHandle>(value!, "m_context"));
                default:
                    return null;
            }
        }

        private static bool CompareInstructions(byte[]? active, byte[]? expected,
            Func<OperandType, int, object?> resolveActive, Func<OperandType, int, object?> resolveExpected)
        {
            if (active == null || expected == null || active.Length == 0 || active.Length != expected.Length)
                return false;

            int offset = 0;
            while (offset < active.Length)
            {
                if (!TryReadInstruction(active, offset, out OpCode instruction, out int operandStart, out int size))
                    return false;
                for (int index = offset; index < operandStart; index++)
                    if (active[index] != expected[index])
                        return false;

                switch (instruction.OperandType)
                {
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                        object? operand = resolveActive(instruction.OperandType, BitConverter.ToInt32(active, operandStart));
                        if (operand == null ||
                            !Equals(operand, resolveExpected(instruction.OperandType, BitConverter.ToInt32(expected, operandStart))))
                            return false;
                        break;
                    default:
                        for (int index = operandStart; index < operandStart + size; index++)
                        {
                            if (active[index] != expected[index])
                                return false;
                        }
                        break;
                }
                offset = operandStart + size;
            }
            return true;
        }

        private static bool TryReadInstruction(byte[] bytes, int offset,
            out OpCode instruction, out int operandStart, out int operandSize)
        {
            ushort operation = bytes[offset++];
            if (operation == 0xfe && offset < bytes.Length)
                operation = (ushort)(0xfe00 | bytes[offset++]);
            operandStart = offset;
            operandSize = 0;
            if (!OpCodesByValue.TryGetValue(operation, out instruction) || operation == 0xfe)
                return false;

            operandSize = GetOperandSize(instruction.OperandType, bytes, operandStart);
            return operandSize >= 0 && operandSize <= bytes.Length - operandStart;
        }

        private static int GetOperandSize(OperandType kind, byte[] bytes, int offset)
        {
            switch (kind)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR:
                    return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    if (bytes.Length - offset < 4)
                        return -1;
                    int count = BitConverter.ToInt32(bytes, offset);
                    return count < 0 || count > (bytes.Length - offset - 4) / 4 ? -1 : 4 + count * 4;
                default:
                    return -1;
            }
        }
    }
}
