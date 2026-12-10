using System.Reflection;
using System.Runtime.Loader;

namespace DeliveryTemperatureLimit.Tests.OniModPipelineIntegration;

/// <summary>Loads the exact merged build and its installed game types for managed contract tests.</summary>
internal sealed class InstalledModAssemblyContext : AssemblyLoadContext, IDisposable
{
    // MonoMod can retain the generated IL reader's generic types for the whole process.
    // Readers that use the implicit generator must share this non-collectible context.
    internal const string HarmonyMetadataTests = "InstalledHarmonyMetadata";
    internal static readonly Lazy<InstalledModAssemblyContext> HarmonyMetadata =
        new(() => new InstalledModAssemblyContext(isCollectible: false));

    private readonly string managed = Environment.GetEnvironmentVariable("ONI_MANAGED_ASSEMBLY_DIRECTORY")!;
    internal Assembly Candidate { get; }
    internal InstalledModAssemblyContext(bool isCollectible = true) : this(FindBuild(), isCollectible) { }

    internal InstalledModAssemblyContext(string path, bool isCollectible = true) : base("InstalledModContracts", isCollectible) =>
        Candidate = LoadFromAssemblyPath(path);

    private static string FindBuild()
    {
        var builds = PipelineProvenanceBoundAssemblyLocator.CreateForCurrentPipelineEnvironment().ProbeExactPipelineBuildDataRows();
        if (builds.Count == 0) Skip.Test("This installed contract needs the pipeline build result.");
        return builds.Single().AssemblyPath;
    }

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is null or "mscorlib" or "netstandard" or "System" || name.Name.StartsWith("System.", StringComparison.Ordinal))
            return null;
        var path = Path.Combine(managed, name.Name + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }

    public void Dispose()
    {
        if (IsCollectible)
            Unload();
    }
}
