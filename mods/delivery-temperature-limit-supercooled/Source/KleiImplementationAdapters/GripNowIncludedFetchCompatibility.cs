#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

namespace DeliveryTemperatureLimit
{
    internal static class GripNowIncludedFetchCompatibility
    {
        private const string GripId = "ItemDropPrevention";
        private const string PrefixType =
            "ItemDropPrevention.Patches.FetchManager_Patches+FetchManager_IsFetchablePickup_Patch";

        // Grip 1.2.0, Sgt-Imalas/Sgt_Imalas-Oni-Mods@f02592dd688e77c8d9d8667e5637ae19bc11b7b9.
        // Untagged or null pickups run the original. The tagged path writes and returns false.
        private static readonly OpCode[] VetoInstructions =
        {
            OpCodes.Ldarg_0, OpCodes.Ldnull, OpCodes.Call, OpCodes.Brfalse_S,
            OpCodes.Ldarg_0, OpCodes.Ldfld, OpCodes.Ldsfld, OpCodes.Callvirt, OpCodes.Brfalse_S,
            OpCodes.Ldarg_1, OpCodes.Ldc_I4_0, OpCodes.Stind_I1, OpCodes.Ldc_I4_0, OpCodes.Ret,
            OpCodes.Ldc_I4_1, OpCodes.Ret
        };

        internal static ActiveHarmonyPrefixDescriptor? FindVerifiedVeto(LoadedModInspectionContext context)
        {
            Assembly? gripAssembly = context.Match(new[] { GripId }, new[] { GripId }).MatchedAssembly;
            if (gripAssembly == null)
            {
                return null;
            }

            MethodInfo target = KleiDirectDeliveryEligibilityPatches.ResolveFetchManagerIsFetchablePickupTarget();
            foreach (ActiveHarmonyPrefixDescriptor prefix in context.ActiveHarmonyPrefixes)
            {
                MethodInfo method = prefix.PrefixMethod;
                if (Equals(prefix.TargetMethod, target) &&
                    string.Equals(prefix.HarmonyOwner, GripId, StringComparison.Ordinal) &&
                    ReferenceEquals(method.DeclaringType?.Assembly, gripAssembly) &&
                    string.Equals(method.DeclaringType?.FullName, PrefixType, StringComparison.Ordinal) &&
                    method.Name == "Prefix" && method.IsPublic && method.IsStatic &&
                    !method.IsGenericMethod && method.ReturnType == typeof(bool) &&
                    !prefix.IsPrefixMethodPatched &&
                    HasVetoSignature(method) &&
                    HasVetoBody(method, gripAssembly))
                {
                    return prefix;
                }
            }

            return null;
        }

        private static bool HasVetoSignature(MethodInfo method)
        {
            ParameterInfo[] parameters = method.GetParameters();
            return parameters.Length == 2 &&
                parameters[0].Name == "pickup" && parameters[0].ParameterType == typeof(Pickupable) &&
                parameters[1].Name == "__result" && parameters[1].ParameterType == typeof(bool).MakeByRefType();
        }

        private static bool HasVetoBody(MethodInfo method, Assembly gripAssembly)
        {
            MethodBody? body = method.GetMethodBody();
            if (body == null || body.LocalVariables.Count != 0 || body.ExceptionHandlingClauses.Count != 0)
            {
                return false;
            }

            List<CodeInstruction> code = DeliveryTemperatureRuntimePatchInstaller.ReadOriginalInstructions(method, out _);
            if (code.Count != VetoInstructions.Length)
            {
                return false;
            }

            for (int index = 0; index < code.Count; index++)
            {
                OpCode opcode = code[index].opcode;
                if (opcode == OpCodes.Brfalse)
                {
                    opcode = OpCodes.Brfalse_S;
                }

                if (opcode != VetoInstructions[index])
                {
                    return false;
                }
            }

            var unityObject = typeof(UnityEngine.Object);
            return Equals(code[2].operand, unityObject.GetMethod("op_Inequality", new[] { unityObject, unityObject })) &&
                Equals(code[5].operand, typeof(Pickupable).GetField(nameof(Pickupable.KPrefabID))) &&
                code[6].operand is FieldInfo heldTag && heldTag.FieldType == typeof(Tag) &&
                heldTag.Name == "BlockedFromDoingStuff" &&
                heldTag.DeclaringType == gripAssembly.GetType("ItemDropPrevention.ModAssets") &&
                Equals(code[7].operand, typeof(KPrefabID).GetMethod(nameof(KPrefabID.HasTag), new[] { typeof(Tag) })) &&
                code[3].operand is Label nullPickup && code[14].labels.Contains(nullPickup) &&
                code[8].operand is Label untaggedPickup && code[14].labels.Contains(untaggedPickup);
        }
    }
}
