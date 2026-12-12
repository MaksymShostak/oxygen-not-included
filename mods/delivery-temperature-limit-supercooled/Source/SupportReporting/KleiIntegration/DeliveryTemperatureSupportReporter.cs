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

        private static (KleiCurrentModSupportSnapshot Mod, SupportRuntimeProjection Runtime)? initialized;
        private static KleiLoadedModsSupportSnapshot loadedModsSnapshot =
            KleiLoadedModsSupportSnapshot.Unpublished();

        /// <summary>Binds the live publication reader for the lifetime of this mod identity.</summary>
        internal static void Initialize(
            KMod.Mod currentMod,
            Assembly assembly,
            Func<RuntimePatchFacts> captureRuntimeFacts)
        {
            try
            {
                KleiCurrentModSupportSnapshot captured =
                    KleiSupportReportSnapshotReader.CaptureCurrentMod(
                        currentMod,
                        assembly);
                var runtime = new SupportRuntimeProjection(captureRuntimeFacts);
                lock (SnapshotSynchronization)
                {
                    initialized = (captured, runtime);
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
                    Debug.LogWarning(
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
                    Debug.LogWarning(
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

        internal static PublishedSupportReport? CreateReport(SupportReportKind reportKind, bool requestHandoff)
        {
            if (Interlocked.CompareExchange(ref reportCreationInProgress, 1, 0) != 0)
                return null;
            try
            {
                PublishedSupportReport report;
                try { report = WriteLocalReport(reportKind, requestHandoff); }
                catch (Exception exception)
                {
                    SupportReportPlayerPresenter.PresentFailure(
                        STRINGS.DELIVERY_TEMPERATURE_LIMIT.OPTIONS.STATUS_REPORT_FAILED, exception);
                    return null;
                }
                // A presentation failure is not a report-creation failure.
                SupportReportPlayerPresenter.PresentSuccess(report.Path, report.Summary, report.PlayerLog);
                return report;
            }
            finally { Volatile.Write(ref reportCreationInProgress, 0); }
        }

        private static (KleiCurrentModSupportSnapshot, KleiLoadedModsSupportSnapshot, SupportRuntimeSnapshot)
            CaptureReportInputs()
        {
            KleiCurrentModSupportSnapshot currentMod;
            KleiLoadedModsSupportSnapshot loadedMods;
            SupportRuntimeProjection projection;
            lock (SnapshotSynchronization)
            {
                (currentMod, projection) = initialized ??
                    throw new InvalidOperationException(
                        "The support reporter did not capture the current mod identity during startup.");
                loadedMods = loadedModsSnapshot;
            }

            // Installation can emit diagnostics. Never nest our snapshot lock around its reader.
            return (currentMod, loadedMods, projection.Capture());
        }

        private static PublishedSupportReport WriteLocalReport(SupportReportKind reportKind, bool requestHandoff)
        {
            var (currentMod, loadedMods, runtime) = CaptureReportInputs();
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
                    runtime,
                    DiagnosticBuffer.CaptureSnapshot(),
                    DiagnosticBuffer.OmittedDistinctDiagnosticCount);
            // The final file-size check can shorten an already bounded log excerpt.
            return SupportReportJsonFileWriter.Write(document, reportFileName, Application.persistentDataPath,
                requestHandoff);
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
                    case SupportDiagnosticSeverity.Error:
                        // KCrashReporter opens the game's crash dialog on a Unity error.
                        // The support report retains the original severity and exception.
                        Debug.LogWarning(logMessage);
                        break;
                    default:
                        Debug.LogWarning(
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
