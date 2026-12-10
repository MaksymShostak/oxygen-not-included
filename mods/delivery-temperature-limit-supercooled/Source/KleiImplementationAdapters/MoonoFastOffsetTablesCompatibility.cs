#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Proves the separately installed offset updater leaves the dispatcher’s pickup job in place.
    /// The two Moono tweaks have independent owners and this allowance applies only to the
    /// companion implementation inspected in the December 8 and 9 releases.
    /// </summary>
    internal static class MoonoFastOffsetTablesCompatibility
    {
        private const string Owner = "OniMoono.Host.GameTweaks.fast-offset-tables";
        private const string OffsetType = "OniMoono.GameTweaks.FastOffsetTables";
        private const string ReportType = "OniMoono.Tweaks.TranspilerCounts";
        private const string AuditedBodyFingerprint =
            "D5-4D-D3-0C-27-B3-CC-09-E6-12-05-1C-53-5B-70-7B-C5-F7-97-45-9A-46-0C-72-4F-7F-4F-BF-7D-8F-94-86";
        private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;

        internal static bool TryVerify(
            MethodBase outer, HarmonyRegistration patch, Module moonoModule, HarmonyRegistrySnapshot registry,
            HashSet<MethodBase> dependencies)
        {
            Type? offset = patch.Method.DeclaringType;
            if (patch.Owner != Owner || patch.Kind != HarmonyPatchContractKind.Transpiler ||
                offset?.FullName != OffsetType || !offset.Module.Equals(moonoModule) ||
                patch.Method.Name != "UpdatePickupsTranspiler" ||
                !patch.Method.IsStatic || !patch.Method.IsPrivate || patch.Method.IsGenericMethod ||
                patch.Method.ReturnType != typeof(IEnumerable<CodeInstruction>) ||
                !patch.Method.GetParameters().Select(parameter => parameter.ParameterType)
                    .SequenceEqual(new[] { typeof(IEnumerable<CodeInstruction>), typeof(MethodBase) }) ||
                registry.Read(outer).Count(entry => entry.Kind == HarmonyPatchContractKind.Transpiler) != 1)
                return false;

            try
            {
                if (!HasOriginalJobCalls(outer))
                    return false;

                Type? reporter = moonoModule.GetType(ReportType);
                if (reporter == null)
                    return false;

                MethodBase[] methods = ReadMethods(offset).Concat(ReadMethods(reporter))
                    .OrderBy(MemberIdentity, StringComparer.Ordinal).ToArray();
                if (ComputeFingerprint(methods) != AuditedBodyFingerprint)
                    return false;

                dependencies.UnionWith(methods);
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException ||
                exception is NotSupportedException || exception is BadImageFormatException ||
                exception is TypeLoadException || exception is IOException || exception is MemberAccessException)
            {
                return false;
            }
        }

        private static bool HasOriginalJobCalls(MethodBase outer)
        {
            FieldInfo? offsetJobs = typeof(FetchManager).GetField("updateOffsetTables", Declared);
            FieldInfo? pickupJobs = typeof(FetchManager).GetField("updatePickupsWorkItems", Declared);
            MethodInfo? run = typeof(GlobalJobManager).GetMethod("Run", Declared, null,
                new[] { typeof(IWorkItemCollection) }, null);
            if (offsetJobs == null || pickupJobs == null || run == null ||
                !run.IsStatic || run.ReturnType != typeof(void))
                return false;

            // The transpiler replaces the first Run and inserts the FetchManager argument.
            // Verify that the two Run instructions take the offset and pickup collections
            // in that order, each loaded directly from this dispatcher.
            var instructions = PatchProcessor.ReadMethodBody(outer).ToArray();
            int[] calls = Enumerable.Range(0, instructions.Length)
                .Where(index => instructions[index].Key == OpCodes.Call && Equals(instructions[index].Value, run))
                .ToArray();
            return calls.Length == 2 && LoadsJobCollection(calls[0], offsetJobs) &&
                LoadsJobCollection(calls[1], pickupJobs);

            bool LoadsJobCollection(int index, FieldInfo field) =>
                index >= 2 && instructions[index - 2].Key == OpCodes.Ldarg_0 &&
                instructions[index - 1].Key == OpCodes.Ldfld && Equals(instructions[index - 1].Value, field);
        }

        private static IEnumerable<MethodBase> ReadMethods(Type type) =>
            type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared))
                .Concat(type.GetNestedTypes(Declared).SelectMany(ReadMethods));

        // Fingerprint complete in-memory bodies, substituting resolved member identities
        // and string values for build-local tokens. The digest covers the callback,
        // its search predicate, the replacement offset updater and the helper bodies it
        // uses. It is independent of the assembly file, MVID and metadata row numbers.
        private static string? ComputeFingerprint(MethodBase[] methods)
        {
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            foreach (MethodBase method in methods)
            {
                MethodBody? body = method.GetMethodBody();
                byte[]? il = body?.GetILAsByteArray();
                if (body == null || il == null)
                    return null;

                writer.Write(MemberIdentity(method));
                foreach (ParameterInfo parameter in method.GetParameters())
                    writer.Write(parameter.Name ?? string.Empty);
                writer.Write(body.InitLocals);
                writer.Write(body.MaxStackSize);
                writer.Write(body.LocalVariables.Count);
                foreach (LocalVariableInfo local in body.LocalVariables)
                {
                    writer.Write(TypeIdentity(local.LocalType));
                    writer.Write(local.IsPinned);
                }

                writer.Write(body.ExceptionHandlingClauses.Count);
                foreach (ExceptionHandlingClause clause in body.ExceptionHandlingClauses)
                {
                    writer.Write((int)clause.Flags);
                    writer.Write(clause.TryOffset);
                    writer.Write(clause.TryLength);
                    writer.Write(clause.HandlerOffset);
                    writer.Write(clause.HandlerLength);
                    if (clause.Flags == ExceptionHandlingClauseOptions.Clause)
                        writer.Write(TypeIdentity(clause.CatchType!));
                    if (clause.Flags == ExceptionHandlingClauseOptions.Filter)
                        writer.Write(clause.FilterOffset);
                }

                int offset = 0;
                writer.Write(il.Length);
                foreach (var instruction in PatchProcessor.ReadMethodBody(method))
                {
                    OpCode op = instruction.Key;
                    offset += op.Size;
                    writer.Write(op.Value);
                    int size = GetOperandSize(op.OperandType, instruction.Value);
                    if (size < 0 || offset > il.Length - size)
                        return null;
                    if (instruction.Value is MemberInfo member)
                        writer.Write(MemberIdentity(member));
                    else if (instruction.Value is string value)
                        writer.Write(value);
                    else if (op.OperandType == OperandType.InlineField || op.OperandType == OperandType.InlineMethod ||
                        op.OperandType == OperandType.InlineType || op.OperandType == OperandType.InlineTok ||
                        op.OperandType == OperandType.InlineSig || op.OperandType == OperandType.InlineString)
                        return null;
                    else
                        writer.Write(il, offset, size);
                    offset += size;
                }
                if (offset != il.Length)
                    return null;
            }

            writer.Flush();
            using SHA256 sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(data.ToArray()));
        }

        private static int GetOperandSize(OperandType type, object? operand)
        {
            switch (type)
            {
                case OperandType.InlineNone: return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: return 1;
                case OperandType.InlineVar: return 2;
                case OperandType.InlineI8:
                case OperandType.InlineR: return 8;
                case OperandType.InlineSwitch: return operand is Array targets ? 4 * (targets.Length + 1) : -1;
                default: return 4;
            }
        }

        private static string MemberIdentity(MemberInfo member)
        {
            if (member is Type type)
                return TypeIdentity(type);

            string owner = TypeIdentity(member.DeclaringType!);
            if (member is FieldInfo field)
                return owner + ":" + field.Name + ":" + field.IsStatic + ":" + TypeIdentity(field.FieldType);

            if (member is MethodBase method)
            {
                string parameters = string.Join(",", method.GetParameters().Select(parameter => TypeIdentity(parameter.ParameterType)));
                string result = method is MethodInfo info ? TypeIdentity(info.ReturnType) : string.Empty;
                string genericArguments = method.IsGenericMethod
                    ? string.Join(",", method.GetGenericArguments().Select(TypeIdentity)) : string.Empty;
                return owner + ":" + method.Name + ":" + method.IsStatic + ":" + result + "<" + genericArguments + ">(" + parameters + ")";
            }

            throw new NotSupportedException();
        }

        private static string TypeIdentity(Type type)
        {
            if (type.IsGenericParameter)
                return (type.DeclaringMethod == null ? "!" : "!!") + type.GenericParameterPosition;
            if (type.IsByRef || type.IsPointer)
                return TypeIdentity(type.GetElementType()!) + (type.IsByRef ? "&" : "*");
            if (type.IsArray)
                return TypeIdentity(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";

            Assembly assembly = type.Assembly;
            string? library = assembly == typeof(object).Assembly || assembly == typeof(Stopwatch).Assembly
                ? "platform" : assembly.GetName().Name;
            if (!type.IsGenericType)
                return library + ":" + type.FullName;

            return library + ":" + type.GetGenericTypeDefinition().FullName + "<" +
                string.Join(",", type.GetGenericArguments().Select(TypeIdentity)) + ">";
        }
    }
}
