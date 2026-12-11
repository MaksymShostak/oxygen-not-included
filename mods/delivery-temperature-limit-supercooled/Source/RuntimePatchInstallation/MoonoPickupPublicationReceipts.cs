#nullable enable

using HarmonyLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace DeliveryTemperatureLimit
{
    /// <summary>Reads the Moono publisher's completed replacement and registry pairs under Harmony's registry lock.</summary>
    internal sealed class MoonoPickupPublicationReceipts
    {
        private readonly Dictionary<MethodBase, byte[]> registryState;
        private readonly Dictionary<MethodBase, (byte[]? Metadata, MethodInfo Replacement)> completed;
        private readonly Dictionary<MethodBase, (MethodInfo Replacement, MethodInfo[] Callbacks)> effectiveDecisionCallbacks;

        private MoonoPickupPublicationReceipts(Dictionary<MethodBase, byte[]> registryState,
            Dictionary<MethodBase, (byte[]?, MethodInfo)> completed,
            Dictionary<MethodBase, (MethodInfo, MethodInfo[])> effectiveDecisionCallbacks)
        {
            this.registryState = registryState;
            this.completed = completed;
            this.effectiveDecisionCallbacks = effectiveDecisionCallbacks;
        }

        internal static MoonoPickupPublicationReceipts? Find(Assembly? gameTweaks, out bool hostDetected)
        {
            hostDetected = false;
            try
            {
                Assembly? host = null;
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "OniMoono")
                        continue;
                    hostDetected = true;
                    if (host != null || assembly.IsDynamic)
                        return null;
                    host = assembly;
                }

                if (host == null || gameTweaks?.IsDynamic == true)
                    return null;
                if (gameTweaks != null)
                {
                    string? directory = Path.GetDirectoryName(gameTweaks.Location);
                    StringComparison pathComparison = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    if (string.IsNullOrEmpty(directory) ||
                        !string.Equals(directory, Path.GetDirectoryName(host.Location), pathComparison))
                        return null;
                }
                return ReadFrom(host);
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return null;
            }
        }

        internal static MoonoPickupPublicationReceipts? ReadFrom(Assembly publisher)
        {
            try
            {
                Type? contract = publisher.GetType("OniMoono.Host.PickupPublicationReceiptsV2", throwOnError: false);
                if (contract == null || contract.Assembly != publisher)
                    return null;

                const BindingFlags fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                FieldInfo? state = contract.GetField("RegistryState", fields);
                FieldInfo? receipts = contract.GetField("Completed", fields);
                FieldInfo? placements = contract.GetField("EffectiveDecisionCallbacks", fields);
                if (state == null || !state.IsInitOnly || state.FieldType != typeof(Dictionary<MethodBase, byte[]>) ||
                    receipts == null || !receipts.IsInitOnly || receipts.FieldType != typeof(Dictionary<MethodBase, (byte[], MethodInfo)>) ||
                    placements == null || !placements.IsInitOnly ||
                    placements.FieldType != typeof(Dictionary<MethodBase, (MethodInfo, MethodInfo[])>))
                    return null;

                return state.GetValue(null) is Dictionary<MethodBase, byte[]> registry &&
                    receipts.GetValue(null) is Dictionary<MethodBase, (byte[]?, MethodInfo)> completed &&
                    placements.GetValue(null) is Dictionary<MethodBase, (MethodInfo, MethodInfo[])> effective
                    ? new MoonoPickupPublicationReceipts(registry, completed, effective) : null;
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return null;
            }
        }

        internal bool IsFor(Dictionary<MethodBase, byte[]> state) => ReferenceEquals(registryState, state);

        internal bool TryGet(MethodBase target, out (byte[]? Metadata, MethodInfo Replacement) receipt) =>
            completed.TryGetValue(target, out receipt) && receipt.Replacement != null;

        internal MethodInfo[]? ReadEffectiveDecisionCallbacks(MethodBase target, MethodInfo appliedReplacement) =>
            effectiveDecisionCallbacks.TryGetValue(target, out var observed) && observed.Replacement != null &&
            Equals(AccessTools.Identifiable(observed.Replacement), appliedReplacement) ? observed.Callbacks : null;

        private static bool EvidenceUnavailable(Exception exception) =>
            exception is ArgumentException || exception is InvalidOperationException ||
            exception is TypeLoadException || exception is AmbiguousMatchException ||
            exception is MemberAccessException || exception is TypeInitializationException ||
            exception is IOException || exception is BadImageFormatException || exception is NotSupportedException;
    }
}
