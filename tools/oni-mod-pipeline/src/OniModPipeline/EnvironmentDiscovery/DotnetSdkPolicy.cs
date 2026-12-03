using System.Text.Json;

namespace MaksymShostak.OniModPipeline.EnvironmentDiscovery;

internal static class DotnetSdkPolicy
{
    private const int FeatureBandSize = 100;

    internal static Version MinimumVersion { get; } = ReadMinimumVersion();

    internal static bool SupportsSelectedVersion(string version) =>
        Version.TryParse(version, out var selected) &&
        selected.Revision < 0 &&
        selected >= MinimumVersion &&
        selected.Major == MinimumVersion.Major &&
        selected.Minor == MinimumVersion.Minor &&
        selected.Build / FeatureBandSize == MinimumVersion.Build / FeatureBandSize;

    internal static Stream OpenConfiguration() =>
        typeof(DotnetSdkPolicy).Assembly.GetManifestResourceStream("OniModPipeline.global.json")
        ?? throw new InvalidOperationException("The pipeline assembly is missing its global.json resource.");

    private static Version ReadMinimumVersion()
    {
        using var configuration = OpenConfiguration();
        using var document = JsonDocument.Parse(configuration, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        });
        var version = document.RootElement.GetProperty("sdk").GetProperty("version").GetString();
        return Version.Parse(version ?? throw new InvalidDataException("global.json must declare sdk.version."));
    }
}
