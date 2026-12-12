#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Owns one immutable provider-neutral runtime patch plan for the loaded
    /// game. Every selected contribution is complete before this plan exists.
    /// </summary>
    internal sealed class DeliveryTemperatureRuntimePatchPlan
    {
        private DeliveryTemperatureRuntimePatchPlan(
            IReadOnlyList<PreparedRuntimeAuthorityContribution>
                selectedContributions,
            IReadOnlyList<RuntimePatchGroupId> orderedPatchGroupIds,
            HarmonyPatchContractBindingVerifier.VerifiedBindings
                orderedPatchBindings,
            IReadOnlyList<RuntimeAuthorityRequirement>
                authorityRequirements,
            IReadOnlyList<ExternalModIntegrationOutcome>
                externalModIntegrationOutcomes,
            string? statusCompatibilityDiagnostic)
        {
            SelectedContributions = selectedContributions;
            OrderedPatchGroupIds = orderedPatchGroupIds;
            OrderedPatchBindings = orderedPatchBindings;
            AuthorityRequirements = authorityRequirements;
            ExternalModIntegrationOutcomes = externalModIntegrationOutcomes;
            StatusCompatibilityDiagnostic = statusCompatibilityDiagnostic;
        }

        internal IReadOnlyList<PreparedRuntimeAuthorityContribution>
            SelectedContributions { get; }

        internal IReadOnlyList<RuntimePatchGroupId> OrderedPatchGroupIds { get; }

        internal HarmonyPatchContractBindingVerifier.VerifiedBindings
            OrderedPatchBindings { get; }

        internal IReadOnlyList<RuntimeAuthorityRequirement>
            AuthorityRequirements { get; }

        internal IReadOnlyList<ExternalModIntegrationOutcome>
            ExternalModIntegrationOutcomes { get; }

        /// <summary>
        /// Explains why optional temperature-aware status integration was omitted
        /// while delivery correctness remained coherent. Null means no status-only
        /// compatibility degradation occurred.
        /// </summary>
        internal string? StatusCompatibilityDiagnostic { get; }

        internal static DeliveryTemperatureRuntimePatchPlan Create(
            bool checkTemperatureForStatusItems,
            RuntimePatchCapabilitySelection capabilitySelection)
        {
            if (capabilitySelection == null)
            {
                throw new ArgumentNullException(nameof(capabilitySelection));
            }

            RuntimeCapabilitySelectionEntry worldInventorySelection =
                capabilitySelection.GetCapabilitySelection(
                    RuntimeCapabilityId.WorldInventoryTemperaturePublication);
            RuntimeCapabilitySelectionEntry statusAvailabilitySelection =
                capabilitySelection.GetCapabilitySelection(
                    RuntimeCapabilityId.TemperatureStatusAvailability);
            bool selectStatusResponsibilities =
                checkTemperatureForStatusItems &&
                worldInventorySelection.HasSelectedContribution &&
                statusAvailabilitySelection.HasSelectedContribution;
            string? statusCompatibilityDiagnostic =
                checkTemperatureForStatusItems &&
                !selectStatusResponsibilities
                    ? CreateStatusCompatibilityDiagnostic(
                        !worldInventorySelection.HasSelectedContribution
                            ? worldInventorySelection
                            : statusAvailabilitySelection)
                    : null;

            var selectedContributions =
                new List<PreparedRuntimeAuthorityContribution>();
            for (int selectionIndex = 0;
                 selectionIndex <
                    capabilitySelection.CapabilitySelections.Count;
                 selectionIndex++)
            {
                RuntimeCapabilitySelectionEntry selection =
                    capabilitySelection.CapabilitySelections[selectionIndex];
                if (IsStatusResponsibility(selection.CapabilityId) &&
                    !selectStatusResponsibilities)
                {
                    continue;
                }

                if (selection.HasSelectedContribution)
                {
                    selectedContributions.Add(
                        selection.PrepareSelectedContribution());
                }
            }

            IReadOnlyList<ExternalModIntegrationOutcome>
                externalModIntegrationOutcomes =
                    ProjectExternalModIntegrationOutcomesForSelectedContributions(
                        capabilitySelection.ExternalModIntegrationOutcomes,
                        selectedContributions);
            return CreateCompletePlan(
                selectedContributions,
                externalModIntegrationOutcomes,
                statusCompatibilityDiagnostic);
        }

        /// <summary>
        /// Revalidates only the exact authorities captured by the immutable
        /// selected contributions. The installer invokes this at cold startup and
        /// again at the game-load boundary, never from gameplay hot paths.
        /// </summary>
        internal void VerifySelectedAuthority(
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            ValidateActivePrefixes(activePrefixes);
            for (int contributionIndex = 0;
                 contributionIndex < SelectedContributions.Count;
                 contributionIndex++)
            {
                PreparedRuntimeAuthorityContribution contribution =
                    SelectedContributions[contributionIndex];
                string contributionDisplayName =
                    GetContributionDisplayName(contribution);
                for (int requirementIndex = 0;
                     requirementIndex <
                        contribution.AuthorityRequirements.Count;
                     requirementIndex++)
                {
                    VerifyAuthorityRequirement(
                        contributionDisplayName,
                        contribution.AuthorityRequirements[requirementIndex],
                        activePrefixes);
                }
            }
        }

        private static DeliveryTemperatureRuntimePatchPlan CreateCompletePlan(
            IReadOnlyList<PreparedRuntimeAuthorityContribution>
                selectedContributions,
            IReadOnlyList<ExternalModIntegrationOutcome>
                externalModIntegrationOutcomes,
            string? statusCompatibilityDiagnostic)
        {
            var copiedContributions =
                new List<PreparedRuntimeAuthorityContribution>(
                    selectedContributions.Count);
            var orderedPatchGroupIds = new List<RuntimePatchGroupId>();
            var seenPatchGroupIds = new HashSet<RuntimePatchGroupId>();
            var orderedPatchBindings =
                new List<HarmonyPatchContractBinding>();
            var seenPatchBindings = new HashSet<(
                MethodBase TargetMethod,
                MethodInfo PatchMethod,
                HarmonyPatchContractKind PatchKind)>();
            var authorityRequirements =
                new List<RuntimeAuthorityRequirement>();

            for (int contributionIndex = 0;
                 contributionIndex < selectedContributions.Count;
                 contributionIndex++)
            {
                PreparedRuntimeAuthorityContribution contribution =
                    selectedContributions[contributionIndex] ??
                    throw new ArgumentException(
                        "A selected runtime contribution cannot be null.",
                        nameof(selectedContributions));
                copiedContributions.Add(contribution);

                for (int groupIndex = 0;
                     groupIndex < contribution.PatchGroupIds.Count;
                     groupIndex++)
                {
                    RuntimePatchGroupId groupId =
                        contribution.PatchGroupIds[groupIndex];
                    if (!seenPatchGroupIds.Add(groupId))
                    {
                        throw new InvalidOperationException(
                            "A complete runtime plan cannot repeat patch-group " +
                            "identity " + groupId.Value + ".");
                    }

                    orderedPatchGroupIds.Add(groupId);
                }

                for (int bindingIndex = 0;
                     bindingIndex < contribution.PatchBindings.Count;
                     bindingIndex++)
                {
                    HarmonyPatchContractBinding binding =
                        contribution.PatchBindings[bindingIndex];
                    var bindingIdentity = (
                        binding.TargetMethod,
                        binding.PatchMethod,
                        binding.PatchKind);
                    if (!seenPatchBindings.Add(bindingIdentity))
                    {
                        throw new InvalidOperationException(
                            "A complete runtime plan cannot repeat an exact " +
                            "Harmony patch binding.");
                    }

                    orderedPatchBindings.Add(binding);
                }

                for (int requirementIndex = 0;
                     requirementIndex <
                        contribution.AuthorityRequirements.Count;
                     requirementIndex++)
                {
                    authorityRequirements.Add(
                        contribution.AuthorityRequirements[requirementIndex]);
                }
            }

            var copiedOutcomes = new List<ExternalModIntegrationOutcome>(
                externalModIntegrationOutcomes.Count);
            for (int outcomeIndex = 0;
                 outcomeIndex < externalModIntegrationOutcomes.Count;
                 outcomeIndex++)
            {
                copiedOutcomes.Add(
                    externalModIntegrationOutcomes[outcomeIndex] ??
                    throw new ArgumentException(
                        "An external-mod integration outcome cannot be null.",
                        nameof(externalModIntegrationOutcomes)));
            }

            return new DeliveryTemperatureRuntimePatchPlan(
                new ReadOnlyCollection<PreparedRuntimeAuthorityContribution>(
                    copiedContributions),
                new ReadOnlyCollection<RuntimePatchGroupId>(
                    orderedPatchGroupIds),
                HarmonyPatchContractBindingVerifier.VerifyAll(
                    orderedPatchBindings),
                new ReadOnlyCollection<RuntimeAuthorityRequirement>(
                    authorityRequirements),
                new ReadOnlyCollection<ExternalModIntegrationOutcome>(
                    copiedOutcomes),
                statusCompatibilityDiagnostic);
        }

        private static bool IsStatusResponsibility(
            RuntimeCapabilityId capabilityId) =>
            capabilityId.Equals(
                RuntimeCapabilityId.WorldInventoryTemperaturePublication) ||
            capabilityId.Equals(
                RuntimeCapabilityId.TemperatureStatusAvailability);

        private static string CreateStatusCompatibilityDiagnostic(
            RuntimeCapabilitySelectionEntry unavailableSelection)
        {
            string diagnosticCode = unavailableSelection.DiagnosticCode ??
                throw new InvalidOperationException(
                    "An unavailable optional status responsibility requires a " +
                    "stable diagnostic code.");
            return "Temperature-aware resource-status integration is disabled " +
                "for this loaded game; existing ONI status availability remains " +
                "unchanged. Runtime capability " +
                unavailableSelection.CapabilityId.Value +
                " is unavailable (" + diagnosticCode + ").";
        }

        private static void ValidateActivePrefixes(
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            if (activePrefixes == null)
            {
                throw new ArgumentNullException(nameof(activePrefixes));
            }

            for (int prefixIndex = 0;
                 prefixIndex < activePrefixes.Count;
                 prefixIndex++)
            {
                if (activePrefixes[prefixIndex] == null)
                {
                    throw new ArgumentException(
                        "An active Harmony prefix descriptor cannot be null.",
                        nameof(activePrefixes));
                }
            }
        }

        private static void VerifyAuthorityRequirement(
            string contributionDisplayName,
            RuntimeAuthorityRequirement requirement,
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            switch (requirement.Kind)
            {
                case RuntimeAuthorityRequirementKind.KleiOriginal:
                    VerifyKleiOriginalAuthority(
                        contributionDisplayName,
                        requirement,
                        activePrefixes);
                    return;
                case RuntimeAuthorityRequirementKind.ExactOwnedReplacement:
                    VerifyExactOwnedReplacementAuthority(
                        contributionDisplayName,
                        requirement,
                        activePrefixes);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(requirement.Kind),
                        requirement.Kind,
                        "Unknown runtime-authority requirement kind.");
            }
        }

        private static void VerifyKleiOriginalAuthority(
            string contributionDisplayName,
            RuntimeAuthorityRequirement requirement,
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            ActiveHarmonyPrefixDescriptor? conflictingPrefix =
                HarmonyPatchContractVerifier.FindUnpermittedSkippingPrefix(
                    requirement.TargetMethod,
                    activePrefixes,
                    requirement.PermittedSkippingPrefixOwners,
                    requirement.VerifiedVeto);
            if (conflictingPrefix != null)
            {
                throw ChangedAuthority(
                    contributionDisplayName,
                    requirement.TargetMethod,
                    conflictingPrefix,
                    "Klei's original method is no longer the proved authority");
            }
        }

        private static void VerifyExactOwnedReplacementAuthority(
            string contributionDisplayName,
            RuntimeAuthorityRequirement requirement,
            IReadOnlyList<ActiveHarmonyPrefixDescriptor> activePrefixes)
        {
            MethodInfo requiredPrefixMethod =
                requirement.RequiredPrefixMethod ??
                throw new InvalidOperationException(
                    "An exact owned replacement requirement has no prefix method.");
            string requiredHarmonyOwner =
                requirement.RequiredHarmonyOwner ??
                throw new InvalidOperationException(
                    "An exact owned replacement requirement has no Harmony owner.");
            bool foundExactReplacement = false;
            for (int prefixIndex = 0;
                 prefixIndex < activePrefixes.Count;
                 prefixIndex++)
            {
                ActiveHarmonyPrefixDescriptor activePrefix =
                    activePrefixes[prefixIndex];
                if (Equals(
                        activePrefix.TargetMethod,
                        requirement.TargetMethod) &&
                    Equals(
                        activePrefix.PrefixMethod,
                        requiredPrefixMethod) &&
                    string.Equals(
                        activePrefix.HarmonyOwner,
                        requiredHarmonyOwner,
                        StringComparison.Ordinal))
                {
                    foundExactReplacement = true;
                    break;
                }
            }

            if (!foundExactReplacement)
            {
                throw new HarmonyPatchContractViolationException(
                    "Selected runtime contribution '" +
                    contributionDisplayName +
                    "' no longer has exact replacement prefix '" +
                    GetMethodDisplayName(requiredPrefixMethod) +
                    "' for target '" +
                    GetMethodDisplayName(requirement.TargetMethod) +
                    "' under Harmony owner '" +
                    requiredHarmonyOwner +
                    "'. No fallback was selected.");
            }

            ActiveHarmonyPrefixDescriptor? conflictingPrefix =
                HarmonyPatchContractVerifier.FindUnpermittedSkippingPrefix(
                    requirement.TargetMethod,
                    activePrefixes,
                    requirement.PermittedSkippingPrefixOwners);
            if (conflictingPrefix != null)
            {
                throw ChangedAuthority(
                    contributionDisplayName,
                    requirement.TargetMethod,
                    conflictingPrefix,
                    "an unpermitted skipping prefix can supersede the selected " +
                    "exact replacement");
            }
        }

        private static HarmonyPatchContractViolationException ChangedAuthority(
            string contributionDisplayName,
            MethodBase targetMethod,
            ActiveHarmonyPrefixDescriptor conflictingPrefix,
            string reason) =>
            new HarmonyPatchContractViolationException(
                "Selected runtime contribution '" +
                contributionDisplayName +
                "' failed its authority check for target '" +
                GetMethodDisplayName(targetMethod) +
                "': " + reason +
                ". Conflicting prefix '" +
                GetMethodDisplayName(conflictingPrefix.PrefixMethod) +
                "', Harmony owner '" +
                conflictingPrefix.HarmonyOwner +
                "', priority " +
                conflictingPrefix.Priority + ".");

        private static string GetContributionDisplayName(
            PreparedRuntimeAuthorityContribution contribution)
        {
            var patchGroupIds = new string[contribution.PatchGroupIds.Count];
            for (int index = 0;
                 index < contribution.PatchGroupIds.Count;
                 index++)
            {
                patchGroupIds[index] = contribution.PatchGroupIds[index].Value;
            }

            return patchGroupIds.Length == 0
                ? contribution.CapabilityId.Value
                : string.Join(", ", patchGroupIds);
        }

        private static string GetMethodDisplayName(MethodBase method) =>
            (method.DeclaringType?.FullName ?? "<unknown-type>") +
            "." + method.Name;

        private static IReadOnlyList<ExternalModIntegrationOutcome>
            ProjectExternalModIntegrationOutcomesForSelectedContributions(
                IReadOnlyList<ExternalModIntegrationOutcome> outcomes,
                IReadOnlyList<PreparedRuntimeAuthorityContribution>
                    selectedContributions)
        {
            var selectedExternalCapabilities = new HashSet<(
                DeclaredModIntegrationId IntegrationId,
                RuntimeCapabilityId CapabilityId)>();
            for (int contributionIndex = 0;
                 contributionIndex < selectedContributions.Count;
                 contributionIndex++)
            {
                PreparedRuntimeAuthorityContribution contribution =
                    selectedContributions[contributionIndex];
                DeclaredModIntegrationId? integrationId = contribution
                    .ImplementationIdentity.DeclaredExternalIntegrationId;
                if (integrationId.HasValue)
                {
                    selectedExternalCapabilities.Add((
                        integrationId.Value,
                        contribution.CapabilityId));
                }
            }

            var projectedOutcomes = new List<ExternalModIntegrationOutcome>(
                outcomes.Count);
            for (int outcomeIndex = 0;
                 outcomeIndex < outcomes.Count;
                 outcomeIndex++)
            {
                ExternalModIntegrationOutcome outcome = outcomes[outcomeIndex];
                var projectedCapabilities = new List<
                    ExternalModIntegrationCapabilityOutcome>(
                        outcome.Capabilities.Count);
                bool outcomeChanged = false;
                for (int capabilityIndex = 0;
                     capabilityIndex < outcome.Capabilities.Count;
                     capabilityIndex++)
                {
                    ExternalModIntegrationCapabilityOutcome capability =
                        outcome.Capabilities[capabilityIndex];
                    IntegrationCapabilityDisposition disposition =
                        capability.Disposition ==
                                IntegrationCapabilityDisposition.Selected &&
                            !selectedExternalCapabilities.Contains((
                                outcome.IntegrationId,
                                capability.CapabilityId))
                            ? IntegrationCapabilityDisposition.Ready
                            : capability.Disposition;
                    outcomeChanged |= disposition != capability.Disposition;
                    projectedCapabilities.Add(
                        new ExternalModIntegrationCapabilityOutcome(
                            capability.CapabilityId,
                            capability.Category,
                            capability.AuthorityObservation,
                            capability.ContractState,
                            disposition,
                            capability.DiagnosticCode,
                            capability.DiagnosticMessage));
                }

                projectedOutcomes.Add(outcomeChanged
                    ? new ExternalModIntegrationOutcome(
                        outcome.IntegrationId,
                        outcome.DisplayName,
                        outcome.Categories,
                        outcome.MatchState,
                        outcome.AssemblyIdentity,
                        outcome.AssemblyVersion,
                        outcome.FileVersion,
                        outcome.AssemblySha256,
                        projectedCapabilities,
                        outcome.Diagnostics)
                    : outcome);
            }

            return new ReadOnlyCollection<ExternalModIntegrationOutcome>(
                projectedOutcomes);
        }
    }

    internal enum RuntimePatchInstallerState
    {
        NotStarted,
        Verifying,
        Installed,
        Failed
    }

    /// <summary>
    /// One installation publication without patch bindings or game objects.
    /// CreateCompletePlan privately owns both read-only lists. Group IDs are
    /// values and sealed integration outcomes own their nested scalar lists.
    /// Retaining those lists therefore needs neither a live plan nor a recopy.
    /// </summary>
    internal sealed class RuntimePatchFacts
    {
        internal RuntimePatchFacts(
            RuntimePatchInstallerState installationState,
            DeliveryTemperatureRuntimePatchPlan? plan)
        {
            InstallationState = installationState;
            HasPlan = plan != null;
            OrderedPatchGroupIds = plan?.OrderedPatchGroupIds ?? Array.Empty<RuntimePatchGroupId>();
            StatusCompatibilityDiagnostic = plan?.StatusCompatibilityDiagnostic;
            ExternalModIntegrationOutcomes = plan?.ExternalModIntegrationOutcomes ??
                Array.Empty<ExternalModIntegrationOutcome>();
        }

        internal RuntimePatchInstallerState InstallationState { get; }
        internal bool HasPlan { get; }
        internal IReadOnlyList<RuntimePatchGroupId> OrderedPatchGroupIds { get; }
        internal string? StatusCompatibilityDiagnostic { get; }
        internal IReadOnlyList<ExternalModIntegrationOutcome> ExternalModIntegrationOutcomes { get; }
    }
}
