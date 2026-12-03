using MaksymShostak.OniModPipeline.EnvironmentDiscovery;

namespace MaksymShostak.OniModPipeline.Tests.Fixtures;

internal static class PipelineTestSdk
{
    internal static string TargetFramework => $"net{DotnetSdkPolicy.MinimumVersion.ToString(2)}";

    internal static void CopyConfigurationTo(string directory)
    {
        using var source = DotnetSdkPolicy.OpenConfiguration();
        using var destination = File.Create(Path.Combine(directory, "global.json"));
        source.CopyTo(destination);
    }
}
