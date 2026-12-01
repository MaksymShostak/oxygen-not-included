namespace MaksymShostak.OniModPipeline.ContentIntegrity;

internal sealed record ReleaseContentManifest(
    int SchemaVersion,
    IReadOnlyList<ReleaseContentEntry> Entries,
    string ContentDigest)
{
    internal string PreviewSha256 => Entries.Single(entry =>
        entry.ContentArea == ContentArea.WorkshopListing && entry.Role == ContentRole.Preview).Sha256;
}
