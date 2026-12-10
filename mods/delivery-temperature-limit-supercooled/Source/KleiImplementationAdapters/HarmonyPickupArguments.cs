#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

namespace DeliveryTemperatureLimit
{
    /// <summary>Classifies writable injections without constructing attributes on a foreign callback.</summary>
    internal static class HarmonyPickupArguments
    {
        [Flags]
        private enum Writes
        {
            None = 0,
            Arguments = 1,
            Result = 2,
            Unknown = Arguments | Result,
        }

        internal static bool CanWriteArguments(MethodBase original, MethodInfo callback) =>
            (GetWrites(original, callback) & Writes.Arguments) != 0;

        internal static bool CanWriteResult(MethodBase original, MethodInfo callback) =>
            (GetWrites(original, callback) & Writes.Result) != 0;

        private static Writes GetWrites(MethodBase original, MethodInfo callback)
        {
            try
            {
                ParameterInfo[] parameters = callback.GetParameters();
                if (parameters.Length == 0)
                    return Writes.None;

                bool hasAttributes = !(callback is DynamicMethod);
                var scoped = new Dictionary<string, string?>(StringComparer.Ordinal);
                if (hasAttributes)
                {
                    if (!AddScopeMappings(callback.GetCustomAttributesData(), scoped))
                        return Writes.Unknown;
                    for (Type? type = callback.DeclaringType; type != null; type = type.BaseType)
                    {
                        if (!AddScopeMappings(type.GetCustomAttributesData(), scoped))
                            return Writes.Unknown;
                    }
                }

                Writes writes = Writes.None;
                foreach (ParameterInfo parameter in parameters)
                {
                    string? name = parameter.Name;
                    if (name == null)
                        return Writes.Unknown;

                    // Harmony 2.4.2 determines reserved injections before resolving
                    // ordinary argument names and indices. A parameter-level index
                    // keeps the parameter's declared name during that first step.
                    if (hasAttributes)
                    {
                        if (!TryReadMappings(parameter.GetCustomAttributesData(), out var mappings))
                            return Writes.Unknown;
                        if (mappings.Count != 0)
                            name = mappings[0].OriginalName ?? name;
                        else if (scoped.TryGetValue(name, out string? alias))
                            name = alias ?? name;
                    }

                    bool writableParameter = parameter.ParameterType.IsByRef || parameter.IsOut;
                    if (name == "__args")
                        writes |= Writes.Arguments;
                    else if (name == "__result" || name == "__resultRef")
                    {
                        if (!(original is MethodInfo target) || target.ReturnType == typeof(void))
                            return Writes.Unknown;
                        if (writableParameter || name == "__resultRef")
                            writes |= Writes.Result;
                    }
                    // __state is stored in a patch-local slot. Any other by-ref
                    // injection can expose original arguments, fields or the receiver.
                    else if (name != "__state" && writableParameter)
                        writes |= Writes.Arguments;
                }
                return writes;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException ||
                exception is NotSupportedException || exception is TypeLoadException || exception is IOException ||
                exception is CustomAttributeFormatException || exception is BadImageFormatException)
            {
                return Writes.Unknown;
            }
        }

        private static bool AddScopeMappings(IList<CustomAttributeData> attributes, Dictionary<string, string?> scoped)
        {
            if (!TryReadMappings(attributes, out var mappings))
                return false;
            foreach (var mapping in mappings)
            {
                if (mapping.OriginalName != null && !scoped.ContainsKey(mapping.OriginalName))
                    scoped.Add(mapping.OriginalName, string.IsNullOrEmpty(mapping.NewName) ? null : mapping.NewName);
            }
            return true;
        }

        private static bool TryReadMappings(IList<CustomAttributeData> attributes,
            out IReadOnlyList<(string? OriginalName, string? NewName)> mappings)
        {
            List<(string? OriginalName, string? NewName)>? found = null;
            foreach (CustomAttributeData attribute in attributes)
            {
                if (attribute.AttributeType.Name != nameof(HarmonyArgument))
                    continue;

                // Harmony recognizes this simple name even on foreign attribute types.
                // Only the installed attribute has verified constructor semantics.
                var arguments = attribute.ConstructorArguments;
                if (attribute.AttributeType != typeof(HarmonyArgument) || attribute.NamedArguments.Count != 0 ||
                    arguments.Count < 1 || arguments.Count > 2 ||
                    (arguments[0].ArgumentType != typeof(string) && arguments[0].ArgumentType != typeof(int)) ||
                    (arguments.Count == 2 && arguments[1].ArgumentType != typeof(string)))
                {
                    mappings = Array.Empty<(string?, string?)>();
                    return false;
                }

                found ??= new List<(string?, string?)>();
                found.Add((arguments[0].Value as string, arguments.Count == 2 ? arguments[1].Value as string : null));
            }
            mappings = found ?? (IReadOnlyList<(string?, string?)>)Array.Empty<(string?, string?)>();
            return true;
        }
    }
}
