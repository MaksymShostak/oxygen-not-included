#nullable enable

using System;
using System.Collections.Generic;

namespace DeliveryTemperatureLimit
{
    /// <summary>
    /// Reads one publication per report. Translation starts only after the
    /// runtime has released its installation lock.
    /// </summary>
    internal sealed class SupportRuntimeProjection
    {
        private readonly Func<RuntimePatchFacts> capture;

        internal SupportRuntimeProjection(Func<RuntimePatchFacts> capture)
        {
            this.capture = capture ?? throw new ArgumentNullException(nameof(capture));
        }

        internal SupportRuntimeSnapshot Capture()
        {
            RuntimePatchFacts facts = capture();
            string installationState = facts.InstallationState.ToString();
            if (!facts.HasPlan)
            {
                return SupportRuntimeSnapshot.Unavailable(
                    installationState,
                    "No verified runtime patch plan was published.");
            }

            var selectedPatchGroups = new List<string>(
                facts.OrderedPatchGroupIds.Count);
            for (int index = 0; index < facts.OrderedPatchGroupIds.Count; index++)
            {
                selectedPatchGroups.Add(facts.OrderedPatchGroupIds[index].Value);
            }

            var externalModIntegrations =
                new List<SupportExternalModIntegrationSnapshot>(
                    facts.ExternalModIntegrationOutcomes.Count);
            for (int outcomeIndex = 0;
                 outcomeIndex < facts.ExternalModIntegrationOutcomes.Count;
                 outcomeIndex++)
            {
                externalModIntegrations.Add(
                    CreateExternalModIntegrationSnapshot(
                        facts.ExternalModIntegrationOutcomes[outcomeIndex]));
            }

            return SupportRuntimeSnapshot.Available(
                installationState,
                selectedPatchGroups,
                facts.StatusCompatibilityDiagnostic,
                externalModIntegrations);
        }

        private static SupportExternalModIntegrationSnapshot
            CreateExternalModIntegrationSnapshot(
                ExternalModIntegrationOutcome outcome)
        {
            var categories = new List<string>(outcome.Categories.Count);
            for (int categoryIndex = 0;
                 categoryIndex < outcome.Categories.Count;
                 categoryIndex++)
            {
                categories.Add(GetSupportCategoryName(
                    outcome.Categories[categoryIndex]));
            }

            var capabilities =
                new List<SupportExternalModCapabilitySnapshot>(
                    outcome.Capabilities.Count);
            for (int capabilityIndex = 0;
                 capabilityIndex < outcome.Capabilities.Count;
                 capabilityIndex++)
            {
                ExternalModIntegrationCapabilityOutcome capability =
                    outcome.Capabilities[capabilityIndex];
                capabilities.Add(
                    new SupportExternalModCapabilitySnapshot(
                        capability.CapabilityId.Value,
                        GetSupportAuthorityObservationName(
                            capability.AuthorityObservation),
                        GetSupportContractStateName(
                            capability.ContractState),
                        GetSupportDispositionName(
                            capability.Disposition),
                        capability.DiagnosticCode,
                        capability.DiagnosticMessage));
            }

            // The generic outcome's integration-level diagnostics have no
            // occurrence timestamps. Their exact bounded code/message pairs
            // are already retained by the affected capability snapshots. The
            // timestamped schema collection remains an inert extension slot
            // until an integration publishes genuine support diagnostics.
            return new SupportExternalModIntegrationSnapshot(
                outcome.IntegrationId.Value,
                outcome.DisplayName,
                categories,
                GetSupportMatchStateName(outcome.MatchState),
                CreateOptionalSupportFact(
                    outcome.AssemblyIdentity,
                    "Declared integration assembly identity was not observed."),
                CreateOptionalSupportFact(
                    outcome.AssemblyVersion,
                    "Declared integration assembly version was not observed."),
                CreateOptionalSupportFact(
                    outcome.FileVersion,
                    "Declared integration file version was not observed."),
                CreateOptionalSupportFact(
                    outcome.AssemblySha256,
                    "Declared integration assembly SHA-256 was not observed."),
                capabilities,
                Array.Empty<SupportDiagnosticSnapshot>());
        }

        private static string GetSupportCategoryName(
            ExternalModIntegrationCategory category)
        {
            switch (category)
            {
                case ExternalModIntegrationCategory.ExclusiveRuntimeAuthority:
                    return "exclusive-runtime-authority";
                case ExternalModIntegrationCategory.AdditiveInteroperability:
                    return "additive-interoperability";
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(category),
                        category,
                        "Unknown external-mod integration category.");
            }
        }

        private static string GetSupportMatchStateName(
            DeclaredModMatchState matchState)
        {
            switch (matchState)
            {
                case DeclaredModMatchState.NotMatched:
                    return "not-matched";
                case DeclaredModMatchState.Matched:
                    return "matched";
                case DeclaredModMatchState.Ambiguous:
                    return "ambiguous";
                case DeclaredModMatchState.InspectionUnavailable:
                    return "inspection-unavailable";
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(matchState),
                        matchState,
                        "Unknown declared-mod match state.");
            }
        }

        private static string GetSupportAuthorityObservationName(
            RuntimeAuthorityObservation authorityObservation)
        {
            switch (authorityObservation)
            {
                case RuntimeAuthorityObservation.DoesNotOwn:
                    return "does-not-own";
                case RuntimeAuthorityObservation.OwnsCompatible:
                    return "owns-compatible";
                case RuntimeAuthorityObservation.OwnsIncompatible:
                    return "owns-incompatible";
                case RuntimeAuthorityObservation.OwnershipUnavailable:
                    return "ownership-unavailable";
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(authorityObservation),
                        authorityObservation,
                        "Unknown runtime-authority observation.");
            }
        }

        private static string GetSupportContractStateName(
            IntegrationContractState contractState)
        {
            switch (contractState)
            {
                case IntegrationContractState.NotEvaluated:
                    return "not-evaluated";
                case IntegrationContractState.Compatible:
                    return "compatible";
                case IntegrationContractState.Incompatible:
                    return "incompatible";
                case IntegrationContractState.VerificationUnavailable:
                    return "verification-unavailable";
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(contractState),
                        contractState,
                        "Unknown integration contract state.");
            }
        }

        private static string GetSupportDispositionName(
            IntegrationCapabilityDisposition disposition)
        {
            switch (disposition)
            {
                case IntegrationCapabilityDisposition.NotApplicable:
                    return "not-applicable";
                case IntegrationCapabilityDisposition.Selected:
                    return "selected";
                case IntegrationCapabilityDisposition.Ready:
                    return "ready";
                case IntegrationCapabilityDisposition.Unavailable:
                    return "unavailable";
                case IntegrationCapabilityDisposition.ActivationBlocking:
                    return "activation-blocking";
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(disposition),
                        disposition,
                        "Unknown integration capability disposition.");
            }
        }

        private static SupportReportFact CreateOptionalSupportFact(
            object? value,
            string unavailableReason) =>
            value == null
                ? SupportReportFact.Unavailable(unavailableReason)
                : SupportReportFact.Available(
                    value.ToString() ??
                    throw new InvalidOperationException(
                        "An observed integration fact could not be formatted."));
    }
}
