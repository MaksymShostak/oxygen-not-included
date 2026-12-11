#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;

namespace DeliveryTemperatureLimit
{
    internal enum RuntimeAuthorityVerificationStage
    {
        BeforeInstallation,
        AfterInstallation
    }

    /// <summary>
    /// Identifies a registered replacement whose current behavior delegates to the original.
    /// The inspector rechecks live evidence at each authority boundary, including installed
    /// bindings if the external prefix has since been removed.
    /// </summary>
    internal sealed class VerifiedYieldingPrefix
    {
        private readonly Action<RuntimeAuthorityVerificationStage, bool, HarmonyRegistrySnapshot?> verify;

        internal VerifiedYieldingPrefix(
            ActiveHarmonyPrefixDescriptor registration,
            Action<RuntimeAuthorityVerificationStage, bool, HarmonyRegistrySnapshot?> verify,
            IReadOnlyList<MethodBase>? publicationWatchTargets = null,
            IReadOnlyList<HarmonyPatchContractBinding>? installedBindings = null)
        {
            Registration = registration ?? throw new ArgumentNullException(nameof(registration));
            this.verify = verify ?? throw new ArgumentNullException(nameof(verify));
            PublicationWatchTargets = publicationWatchTargets ?? Array.Empty<MethodBase>();
            InstalledBindings = installedBindings ?? Array.Empty<HarmonyPatchContractBinding>();
        }

        internal ActiveHarmonyPrefixDescriptor Registration { get; }
        internal IReadOnlyList<MethodBase> PublicationWatchTargets { get; }
        internal IReadOnlyList<HarmonyPatchContractBinding> InstalledBindings { get; }

        internal void Verify(RuntimeAuthorityVerificationStage stage, bool prefixPresent, HarmonyRegistrySnapshot? registry) =>
            verify(stage, prefixPresent, registry);
    }
}
