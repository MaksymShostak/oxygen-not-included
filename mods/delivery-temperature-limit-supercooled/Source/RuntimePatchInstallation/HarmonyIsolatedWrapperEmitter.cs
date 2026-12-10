#nullable enable

using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace DeliveryTemperatureLimit
{
    internal static class HarmonyIsolatedWrapperEmitter
    {
        private const BindingFlags Members =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static readonly Lazy<IsolatedFrames> isolatedFrames = new Lazy<IsolatedFrames>(BuildFrames);

        [ThreadStatic] private static Func<List<CodeInstruction>, List<CodeInstruction>>? rewriteTail;

        internal static MethodInfo? Emit(object creator, MethodInfo createReplacement, bool needsHostIsolation,
            Func<List<CodeInstruction>, List<CodeInstruction>>? auditedTailRewriter = null)
        {
            object? result;
            if (!needsHostIsolation)
            {
                if (auditedTailRewriter != null)
                    return null;
                result = createReplacement.Invoke(creator, null);
            }
            else
            {
                IsolatedFrames frames = isolatedFrames.Value;
                if (!Equals(createReplacement, frames.OriginalCreator))
                    return null;

                Func<List<CodeInstruction>, List<CodeInstruction>>? previous = rewriteTail;
                rewriteTail = auditedTailRewriter;
                try
                {
                    result = frames.Creator.Invoke(null, new[] { creator });
                }
                finally
                {
                    rewriteTail = previous;
                }
            }

            return result is ValueTuple<MethodInfo, Dictionary<int, CodeInstruction>> replacement
                ? replacement.Item1 : null;
        }

        private static List<CodeInstruction> RewriteIsolated(List<CodeInstruction> instructions, ILGenerator generator)
        {
            var rewritten = (List<CodeInstruction>)isolatedFrames.Value.FaultRewrite.Invoke(
                null, new object[] { instructions, generator })!;
            return rewriteTail == null ? rewritten : rewriteTail(rewritten);
        }

        private static IsolatedFrames BuildFrames()
        {
            Assembly harmony = typeof(PatchProcessor).Assembly;
            if (!Equals(harmony.GetName().Version, new Version(2, 4, 2, 0)))
                throw new NotSupportedException("Unsupported Harmony isolated emitter version.");

            MethodInfo getResult = FindMethod("CodeTranspiler", "GetResult", typeof(ILGenerator), typeof(MethodBase));
            MethodInfo finalizeCodes = FindMethod("MethodBodyReader", "FinalizeILCodes", typeof(List<MethodInfo>),
                typeof(bool), typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType(), typeof(List<Label>));
            MethodInfo finalizeCopy = FindMethod("MethodCopier", "Finalize", typeof(bool),
                typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType(), typeof(List<Label>));
            MethodInfo create = FindMethod("MethodCreator", "CreateReplacement");
            MethodInfo faultRewrite = FindMethod("FaultBlockRewriter", "Rewrite", typeof(List<CodeInstruction>), typeof(ILGenerator));
            MethodInfo rewriteIsolated = typeof(HarmonyIsolatedWrapperEmitter).GetMethod(nameof(RewriteIsolated), Members)!;

            var cloner = new FrameCloner(harmony);
            MethodInfo privateResult = cloner.Copy(getResult);
            MethodInfo privateCodes = cloner.Copy(finalizeCodes,
                (module, il) => cloner.ReplaceCall(module, il, getResult, privateResult));
            MethodInfo privateCopy = cloner.Copy(finalizeCopy,
                (module, il) => cloner.ReplaceCall(module, il, finalizeCodes, privateCodes));
            MethodInfo privateFaultRewrite = cloner.Copy(faultRewrite);
            MethodInfo privateCreator = cloner.Copy(create, (module, il) =>
            {
                cloner.ReplaceCall(module, il, finalizeCopy, privateCopy);
                cloner.ReplaceCall(module, il, faultRewrite, rewriteIsolated);
            });
            return new IsolatedFrames(create, privateCreator, privateFaultRewrite);

            MethodInfo FindMethod(string type, string name, params Type[] parameters) =>
                harmony.GetType("HarmonyLib." + type, throwOnError: true)!
                    .GetMethod(name, Members, null, parameters, null) ??
                    throw new MissingMethodException(type, name);
        }

        private sealed class IsolatedFrames
        {
            internal IsolatedFrames(MethodInfo originalCreator, MethodInfo creator, MethodInfo faultRewrite)
            {
                OriginalCreator = originalCreator;
                Creator = creator;
                FaultRewrite = faultRewrite;
            }

            internal MethodInfo OriginalCreator { get; }
            internal MethodInfo Creator { get; }
            internal MethodInfo FaultRewrite { get; }
        }

        private sealed class FrameCloner
        {
            private readonly ConstructorInfo constructor;
            private readonly MethodInfo generate;
            private readonly object callOpcode;

            internal FrameCloner(Assembly harmony)
            {
                Type definition = harmony.GetType("MonoMod.Utils.DynamicMethodDefinition", throwOnError: true)!;
                constructor = definition.GetConstructor(Members, null, new[] { typeof(MethodBase) }, null) ??
                    throw new MissingMethodException(definition.FullName, ".ctor");
                Type dynamicGenerator = harmony.GetType("MonoMod.Utils.DMDEmitDynamicMethodGenerator", throwOnError: true)!;
                Type generator = harmony.GetType("MonoMod.Utils.DMDGenerator`1", throwOnError: true)!
                    .MakeGenericType(dynamicGenerator);
                generate = generator.GetMethod("Generate", Members, null, new[] { definition, typeof(object) }, null) ??
                    throw new MissingMethodException(generator.FullName, "Generate");
                Type opcodes = harmony.GetType("Mono.Cecil.Cil.OpCodes", throwOnError: true)!;
                callOpcode = opcodes.GetField("Call", Members)?.GetValue(null) ??
                    throw new MissingFieldException(opcodes.FullName, "Call");
            }

            internal MethodInfo Copy(MethodInfo source, Action<object, IList>? rewrite = null)
            {
                using var definition = (IDisposable)constructor.Invoke(new object[] { source });
                if (rewrite != null)
                {
                    object body = Read(Read(definition, "Definition"), "Body");
                    rewrite(Read(definition, "Module"), (IList)Read(body, "Instructions"));
                }

                // Emit just these infrastructure frames with DynamicMethod, independently
                // of the live wrapper emitter selected in MonoMod.
                return (MethodInfo)generate.Invoke(null, new object?[] { definition, null })!;
            }

            internal void ReplaceCall(object module, IList instructions, MethodInfo source, MethodInfo replacement)
            {
                // A detached instance body becomes a static method with an explicit receiver.
                IEnumerable<Type> parameters = source.GetParameters().Select(parameter => parameter.ParameterType);
                if (!source.IsStatic)
                    parameters = new[] { source.DeclaringType! }.Concat(parameters);
                if (!replacement.IsStatic || source.ReturnType != replacement.ReturnType ||
                    !parameters.SequenceEqual(replacement.GetParameters().Select(parameter => parameter.ParameterType)))
                    throw new InvalidOperationException("The detached Harmony frame has an unexpected signature.");

                Type moduleType = module.GetType();
                MethodInfo import = moduleType.GetMethod("ImportReference", Members, null,
                    new[] { typeof(MethodBase) }, null) ??
                    throw new MissingMethodException(moduleType.FullName, "ImportReference");
                object signature = Read(import.Invoke(module, new object[] { source })!, "FullName");

                object? matchingInstruction = null;
                foreach (object instruction in instructions)
                {
                    string? opcode = Read(instruction, "OpCode").ToString();
                    if (opcode != "call" && opcode != "callvirt")
                        continue;
                    object operand = Read(instruction, "Operand");
                    if (!Equals(Read(operand, "FullName"), signature))
                        continue;
                    if (matchingInstruction != null)
                        throw new InvalidOperationException("The Harmony frame has more than one matching call site.");
                    matchingInstruction = instruction;
                }

                if (matchingInstruction == null)
                    throw new MissingMethodException(source.DeclaringType!.FullName, source.Name);

                Write(matchingInstruction, "Operand", import.Invoke(module, new object[] { replacement })!);
                Write(matchingInstruction, "OpCode", callOpcode);
            }

            private static object Read(object instance, string name) =>
                instance.GetType().GetProperty(name, Members)?.GetValue(instance) ??
                throw new MissingMemberException(instance.GetType().FullName, name);

            private static void Write(object instance, string name, object value)
            {
                PropertyInfo property = instance.GetType().GetProperty(name, Members) ??
                    throw new MissingMemberException(instance.GetType().FullName, name);
                property.SetValue(instance, value);
            }
        }
    }
}
