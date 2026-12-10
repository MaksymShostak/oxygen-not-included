#nullable enable

using System;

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
        private readonly Func<RuntimeAuthorityVerificationStage, bool, bool> revalidate;

        internal VerifiedYieldingPrefix(
            ActiveHarmonyPrefixDescriptor registration,
            Func<RuntimeAuthorityVerificationStage, bool, bool> revalidate)
        {
            Registration = registration ?? throw new ArgumentNullException(nameof(registration));
            this.revalidate = revalidate ?? throw new ArgumentNullException(nameof(revalidate));
        }

        internal ActiveHarmonyPrefixDescriptor Registration { get; }

        internal bool Revalidate(RuntimeAuthorityVerificationStage stage, bool prefixPresent) =>
            revalidate(stage, prefixPresent);
    }
}
