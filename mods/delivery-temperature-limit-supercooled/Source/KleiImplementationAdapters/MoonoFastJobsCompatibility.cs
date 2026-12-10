#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Recognizes the Moono scheduler that consumes the unchanged pickup job collection.
    /// The audited December 8 and 9 releases share the same scheduler body fingerprint.
    /// </summary>
    internal static class MoonoFastJobsCompatibility
    {
        private const string Owner = "OniMoono.Host.GameTweaks.fast-jobs";
        private const string FastJobsType = "OniMoono.GameTweaks.FastJobs";
        private const string AuditedBodyFingerprint =
            "22-AA-7B-B4-0F-CD-7C-DC-CC-45-4F-AB-FC-65-78-58-6B-B6-31-74-D9-D4-17-09-BF-89-26-3A-C1-90-84-66";
        private const string AuditedHandoffFingerprint =
            "80-F3-DF-FD-60-05-88-4E-1E-AD-C7-79-68-10-F6-7C-CC-4C-41-78-64-CD-C4-16-C7-C6-3A-5A-E3-EC-E1-3D";

        internal static bool TryVerify(
            MethodBase target, HarmonyRegistration patch, Module moonoModule,
            HashSet<MethodBase> dependencies)
        {
            if (patch.Owner != Owner || patch.Kind != HarmonyPatchContractKind.Prefix)
                return false;

            try
            {
                MethodInfo prefix = patch.Method;
                Type? fastJobs = prefix.DeclaringType;
                if (!Equals(target, KleiPickupTemperatureGroupingPatches.ResolvePickupInstanceJobRunnerTarget()) ||
                    fastJobs?.FullName != FastJobsType || !fastJobs.Module.Equals(moonoModule) ||
                    prefix.Name != "Run" || !prefix.IsStatic || !prefix.IsPrivate ||
                    prefix.IsGenericMethod || prefix.ReturnType != typeof(bool))
                    return false;

                ParameterInfo[] parameters = prefix.GetParameters();
                if (parameters.Length != 2 ||
                    parameters[0].Name != "__instance" || parameters[0].ParameterType != typeof(JobManager) ||
                    parameters[1].Name != "work_items" || parameters[1].ParameterType != typeof(IWorkItemCollection))
                    return false;

                // Run yields to Klei without workers. Otherwise Scheduler.Run receives
                // the same collection and Work dispatches its indices via InternalDoWorkItem.
                if (MoonoFastOffsetTablesCompatibility.FingerprintTypeFamily(fastJobs, out MethodBase[] methods) !=
                    AuditedBodyFingerprint)
                    return false;

                Type? batch = fastJobs.GetNestedType("Batch", BindingFlags.NonPublic);
                Type? handoff = moonoModule.GetType("OniMoono.GameTweaks.BatchHandOver`1");
                if (batch == null || handoff == null || !handoff.IsGenericTypeDefinition ||
                    MoonoFastOffsetTablesCompatibility.FingerprintTypeFamily(
                        handoff.MakeGenericType(batch), out MethodBase[] handoffMethods) != AuditedHandoffFingerprint)
                    return false;

                dependencies.UnionWith(methods);
                dependencies.UnionWith(handoffMethods);
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException ||
                exception is InvalidOperationException || exception is NotSupportedException ||
                exception is BadImageFormatException || exception is TypeLoadException ||
                exception is IOException || exception is MemberAccessException || exception is AmbiguousMatchException)
            {
                return false;
            }
        }
    }
}
