#nullable enable

using System;

namespace DeliveryTemperatureLimit
{
    internal sealed class PublishedSupportReport
    {
        internal PublishedSupportReport(string path, string summary, SupportPlayerLogSnapshot? playerLog, SupportIssueUrl? issueUrl)
        {
            Path = path;
            Summary = summary;
            PlayerLog = playerLog;
            IssueUrl = issueUrl;
        }

        internal string Path { get; }
        internal string Summary { get; }
        internal SupportPlayerLogSnapshot? PlayerLog { get; }
        internal SupportIssueUrl? IssueUrl { get; }
    }

    /// <summary>Report choices belong to the open dialog. A failed attempt cannot reuse an older summary.</summary>
    internal sealed class SupportReportSession
    {
        internal bool IncludeGameLog { get; set; }

        internal bool Create(bool openIssueForm, Func<SupportReportKind, bool, PublishedSupportReport?> createReport,
            Action<string> openForm)
        {
            PublishedSupportReport? report = createReport(
                IncludeGameLog ? SupportReportKind.ExtendedPlayerLog : SupportReportKind.Standard, openIssueForm);
            if (report == null) return false;
            if (openIssueForm)
            {
                var url = report.IssueUrl ?? throw new InvalidOperationException("The saved report has no prepared issue URL.");
                openForm(url.Value);
            }
            return true;
        }
    }
}
