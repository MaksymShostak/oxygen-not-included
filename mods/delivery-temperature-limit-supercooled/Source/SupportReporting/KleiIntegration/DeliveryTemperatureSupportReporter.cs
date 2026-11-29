#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace DeliveryTemperatureLimit
{
    internal static class DeliveryTemperatureSupportReporter
    {
        private static readonly object SnapshotSynchronization = new object();
        private static readonly SupportDiagnosticBuffer DiagnosticBuffer =
            new SupportDiagnosticBuffer();

        private static int reportCreationInProgress;

        private static KleiCurrentModSupportSnapshot? currentModSnapshot;
        private static KleiLoadedModsSupportSnapshot loadedModsSnapshot =
            KleiLoadedModsSupportSnapshot.Unpublished();

        internal static void Initialize(
            KMod.Mod currentMod,
            Assembly assembly)
        {
            try
            {
                KleiCurrentModSupportSnapshot captured =
                    KleiSupportReportSnapshotReader.CaptureCurrentMod(
                        currentMod,
                        assembly);
                lock (SnapshotSynchronization)
                {
                    currentModSnapshot = captured;
                }

                Record(
                    "DTL-SUPPORT-REPORTER-INITIALIZED",
                    SupportDiagnosticSeverity.Information,
                    "The local support reporter initialized.");
            }
            catch (Exception exception)
            {
                try
                {
                    Debug.LogError(
                        "Delivery Temperature Limit support reporter initialization failed. " +
                        exception);
                }
                catch (Exception)
                {
                }
            }
        }

        internal static void PublishLoadedMods(
            IReadOnlyList<KMod.Mod> loadedMods)
        {
            try
            {
                KleiLoadedModsSupportSnapshot captured =
                    KleiSupportReportSnapshotReader.CaptureLoadedMods(
                        loadedMods);
                lock (SnapshotSynchronization)
                {
                    loadedModsSnapshot = captured;
                }

                Record(
                    "DTL-SUPPORT-LOADED-MODS-PUBLISHED",
                    SupportDiagnosticSeverity.Information,
                    "The sanitized active loaded-mod snapshot was published.");
            }
            catch (Exception exception)
            {
                Record(
                    "DTL-SUPPORT-LOADED-MODS-FAILED",
                    SupportDiagnosticSeverity.Warning,
                    "The active loaded-mod snapshot could not be published.",
                    exception);
            }
        }

        internal static void Record(
            string code,
            SupportDiagnosticSeverity severity,
            string message,
            Exception? exception = null)
        {
            try
            {
                DiagnosticBuffer.Record(
                    code,
                    severity,
                    message,
                    DateTimeOffset.UtcNow,
                    exception);
            }
            catch (Exception recordingException)
            {
                try
                {
                    Debug.LogError(
                        "Delivery Temperature Limit could not retain support diagnostic '" +
                        code +
                        "': " +
                        recordingException);
                }
                catch (Exception)
                {
                }
            }

            MirrorToPlayerLog(code, severity, message, exception);
        }

        internal static string? CreateStandardReport() =>
            CreateReport(SupportReportKind.Standard);

        internal static string? CreateExtendedReport() =>
            CreateReport(SupportReportKind.ExtendedPlayerLog);

        private static string? CreateReport(SupportReportKind reportKind)
        {
            if (Interlocked.CompareExchange(ref reportCreationInProgress, 1, 0) != 0)
                return null;
            try
            {
                string finalPath;
                string summary;
                SupportPlayerLogSnapshot? playerLog;
                try { finalPath = WriteLocalReport(reportKind, out summary, out playerLog); }
                catch (Exception exception)
                {
                    SupportReportPlayerPresenter.PresentFailure(
                        STRINGS.DELIVERY_TEMPERATURE_LIMIT.OPTIONS.STATUS_REPORT_FAILED, exception);
                    return null;
                }
                // A presentation failure is not a report-creation failure.
                SupportReportPlayerPresenter.PresentSuccess(finalPath, summary, playerLog);
                return summary;
            }
            finally { Volatile.Write(ref reportCreationInProgress, 0); }
        }

        private static string WriteLocalReport(SupportReportKind reportKind, out string compactSummary,
            out SupportPlayerLogSnapshot? playerLog)
        {
            KleiCurrentModSupportSnapshot currentMod;
            KleiLoadedModsSupportSnapshot loadedMods;
            lock (SnapshotSynchronization)
            {
                currentMod = currentModSnapshot ??
                    throw new InvalidOperationException(
                        "The support reporter did not capture the current mod identity during startup.");
                loadedMods = loadedModsSnapshot;
            }

            Guid reportId = Guid.NewGuid();
            DateTimeOffset generatedAtUtc = DateTimeOffset.UtcNow;
            string reportFileName = SupportReportFileName.Create(
                generatedAtUtc,
                reportId);
            SupportReportDocument document =
                KleiSupportReportSnapshotReader.CreateDocument(
                    reportKind,
                    reportId,
                    generatedAtUtc,
                    currentMod,
                    loadedMods,
                    DeliveryTemperatureRuntimePatchInstaller
                        .CaptureSupportReportSnapshot(),
                    DiagnosticBuffer.CaptureSnapshot(),
                    DiagnosticBuffer.OmittedDistinctDiagnosticCount);
            // The final file-size check can shorten an already bounded log excerpt.
            string path = SupportReportJsonFileWriter.Write(document, reportFileName, out var savedDocument);
            playerLog = savedDocument.PlayerLog;
            compactSummary = SupportReportSummaryRenderer.Render(savedDocument, reportFileName);
            return path;
        }

        private static void MirrorToPlayerLog(
            string code,
            SupportDiagnosticSeverity severity,
            string message,
            Exception? exception)
        {
            try
            {
                string logMessage =
                    "Delivery Temperature Limit [" + code + "]: " + message;
                if (exception != null)
                {
                    logMessage += " " + exception;
                }

                switch (severity)
                {
                    case SupportDiagnosticSeverity.Information:
                        Debug.Log(logMessage);
                        break;
                    case SupportDiagnosticSeverity.Warning:
                        Debug.LogWarning(logMessage);
                        break;
                    case SupportDiagnosticSeverity.Error:
                        Debug.LogError(logMessage);
                        break;
                    default:
                        Debug.LogError(
                            "Delivery Temperature Limit received an unknown support diagnostic severity for " +
                            code +
                            ".");
                        break;
                }
            }
            catch (Exception)
            {
                // Diagnostics must never interfere with mod behavior.
            }
        }
    }
}
