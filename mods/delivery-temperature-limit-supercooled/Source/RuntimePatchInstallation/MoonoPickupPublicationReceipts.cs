#nullable enable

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

        private MoonoPickupPublicationReceipts(Dictionary<MethodBase, byte[]> registryState,
            Dictionary<MethodBase, (byte[]?, MethodInfo)> completed)
        {
            this.registryState = registryState;
            this.completed = completed;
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
                Type? contract = publisher.GetType("OniMoono.Host.PickupPublicationReceiptsV1", throwOnError: false);
                if (contract == null || contract.Assembly != publisher)
                    return null;

                const BindingFlags fields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                FieldInfo? state = contract.GetField("RegistryState", fields);
                FieldInfo? receipts = contract.GetField("Completed", fields);
                if (state == null || !state.IsInitOnly || state.FieldType != typeof(Dictionary<MethodBase, byte[]>) ||
                    receipts == null || !receipts.IsInitOnly || receipts.FieldType != typeof(Dictionary<MethodBase, (byte[], MethodInfo)>))
                    return null;

                return state.GetValue(null) is Dictionary<MethodBase, byte[]> registry &&
                    receipts.GetValue(null) is Dictionary<MethodBase, (byte[]?, MethodInfo)> completed
                    ? new MoonoPickupPublicationReceipts(registry, completed) : null;
            }
            catch (Exception exception) when (EvidenceUnavailable(exception))
            {
                return null;
            }
        }

        internal bool IsFor(Dictionary<MethodBase, byte[]> state) => ReferenceEquals(registryState, state);

        internal bool TryGet(MethodBase target, out (byte[]? Metadata, MethodInfo Replacement) receipt) =>
            completed.TryGetValue(target, out receipt) && receipt.Replacement != null;

        private static bool EvidenceUnavailable(Exception exception) =>
            exception is ArgumentException || exception is InvalidOperationException ||
            exception is TypeLoadException || exception is AmbiguousMatchException ||
            exception is MemberAccessException || exception is TypeInitializationException ||
            exception is IOException || exception is BadImageFormatException || exception is NotSupportedException;
    }
}
