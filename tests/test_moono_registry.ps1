[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ModAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory,
    [Parameter(Mandatory)] [string] $MoonoAssembly,
    [string] $MoonoReleaseArchive
)

# Use a fresh .NET 8 process for the installed Harmony registry and game types.
# An optional official archive repeats the probe with Moono's shipped runtime and emitter.
$ErrorActionPreference = 'Stop'
$modPath = (Resolve-Path -LiteralPath $ModAssembly).Path
$managed = (Resolve-Path -LiteralPath $ManagedDirectory).Path
$moonoPath = (Resolve-Path -LiteralPath $MoonoAssembly).Path
$harmonyPath = (Resolve-Path -LiteralPath (Join-Path $managed '0Harmony.dll')).Path
$gameAssemblyPath = (Resolve-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll')).Path
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$fixtureDirectory = Join-Path ([IO.Path]::GetTempPath()) ("oni-moono-registry-" + [guid]::NewGuid().ToString('N'))
$fixture = Join-Path $fixtureDirectory 'MoonoRegistryProbe.dll'
$compatibleDirectory = Join-Path $fixtureDirectory 'compatible-host'
$compatibleFixture = Join-Path $compatibleDirectory 'OniMoono.dll'
$compatibleTweaks = Join-Path $compatibleDirectory 'OniMoono.GameTweaks.dll'
$fixtureSources = @((Join-Path $PSScriptRoot 'fixtures/MoonoRegistryProbe.cs'),
    (Join-Path $PSScriptRoot 'fixtures/MoonoPublicationReceiptFixture.cs'))
$engineAssemblies = @{
    'UnityEngine.dll' = 'oni-moono/player/engine/UnityEngine.dll'
    'UnityEngine.CoreModule.dll' = 'oni-moono/player/engine/UnityEngine.CoreModule.dll'
}
$extractedFiles = [Collections.Generic.List[string]]::new()
$oldToolsPath = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
$oldCertificate = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
$releaseRuntime = $null
$verifiedCompatibleInstallation = $false
$heldAssemblies = [Collections.Generic.List[IO.FileStream]]::new()
$releaseArchiveSha256 = $null
function Get-HeldAssemblySha256([string] $Path) {
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    $heldAssemblies.Add($stream)
    return (Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash
}

try {
    [void] [IO.Directory]::CreateDirectory($fixtureDirectory)
    # Deny writes and replacement while the probe processes load the hashed inputs.
    [string] $candidateSha256 = Get-HeldAssemblySha256 $modPath
    [string] $moonoSha256 = Get-HeldAssemblySha256 $moonoPath
    [string] $gameAssemblySha256 = Get-HeldAssemblySha256 $gameAssemblyPath
    [string] $harmonySha256 = Get-HeldAssemblySha256 $harmonyPath
    $harmonyVersion = [Reflection.AssemblyName]::GetAssemblyName($harmonyPath).Version.ToString()
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $sdk = & $dotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the checkout SDK.' }

    $runtimes = & $dotnet --list-runtimes
    if ($LASTEXITCODE -ne 0) { throw 'Could not enumerate installed .NET runtimes.' }
    $runtime = $runtimes | ForEach-Object {
        if ($_ -match '^Microsoft\.NETCore\.App (8\.0\.\d+) \[(.+)\]$') {
            [pscustomobject]@{ Version = [version] $Matches[1]; Path = Join-Path $Matches[2] $Matches[1] }
        }
    } | Sort-Object Version -Descending | Select-Object -First 1
    if ($null -eq $runtime) { throw 'The Moono registry probe requires an installed Microsoft.NETCore.App 8.0 runtime.' }

    $compilerDirectory = Join-Path (Split-Path $dotnet) "sdk/$sdk/Roslyn/bincore"
    $references = @('System.Private.CoreLib', 'System.Runtime', 'System.Console', 'System.Linq',
        'System.Runtime.Loader', 'System.Collections', 'System.Runtime.Serialization.Formatters', 'netstandard', 'mscorlib') |
        ForEach-Object { '/reference:' + (Join-Path $runtime.Path "$_.dll") }
    $references += "/reference:$harmonyPath"
    & $dotnet (Join-Path $compilerDirectory 'csc.dll') /nologo /noconfig /nostdlib /target:exe "/out:$fixture" $references $fixtureSources
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the isolated Moono registry probe.' }

    & $dotnet exec --fx-version $runtime.Version.ToString() --runtimeconfig (Join-Path $compilerDirectory 'csc.runtimeconfig.json') $fixture $managed $modPath $moonoPath
    if ($LASTEXITCODE -ne 0) { throw 'The Moono Harmony registry probe failed.' }

    if ($MoonoReleaseArchive) {
        if ($PSVersionTable.PSEdition -eq 'Desktop') {
            Add-Type -AssemblyName System.IO.Compression
            Add-Type -AssemblyName System.IO.Compression.FileSystem
        }
        $archivePath = (Resolve-Path -LiteralPath $MoonoReleaseArchive).Path
        $archiveStream = [IO.File]::Open($archivePath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        $archive = $null
        try {
            [string] $releaseArchiveSha256 = (Get-FileHash -Algorithm SHA256 -InputStream $archiveStream).Hash
            $archiveStream.Position = 0
            $archive = [IO.Compression.ZipArchive]::new($archiveStream, [IO.Compression.ZipArchiveMode]::Read, $true)
            foreach ($entry in $archive.Entries) {
                if ($entry.FullName -match '^oni-moono/player/([a-zA-Z0-9_.-]+\.dll|OniMoono\.(?:deps|runtimeconfig)\.json)$') {
                    $destination = Join-Path $fixtureDirectory $Matches[1]
                    $extractedFiles.Add($destination)
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destination)
                }
            }
            foreach ($assembly in $engineAssemblies.GetEnumerator()) {
                $entry = $archive.GetEntry($assembly.Value)
                if ($null -eq $entry) { throw "Moono archive is missing $($assembly.Value)." }
                $destination = Join-Path $fixtureDirectory $assembly.Key
                $extractedFiles.Add($destination)
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destination)
            }
        } finally {
            if ($null -ne $archive) {
                $archive.Dispose()
            }
            $archiveStream.Dispose()
        }

        # Use the release's dependency context with our fixture as the entry point.
        $runtimeConfig = Join-Path $fixtureDirectory 'OniMoono.runtimeconfig.json'
        $depsFile = Join-Path $fixtureDirectory 'OniMoono.deps.json'
        $releaseMoonoPath = Join-Path $fixtureDirectory 'OniMoono.GameTweaks.dll'
        if ((Get-HeldAssemblySha256 $releaseMoonoPath) -ne $moonoSha256) {
            throw 'The Moono DLL and release archive do not match.'
        }
        $releaseOutput = @(& $dotnet exec --runtimeconfig $runtimeConfig --depsfile $depsFile $fixture $managed $modPath $releaseMoonoPath $fixtureDirectory)
        if ($LASTEXITCODE -ne 0) { throw 'The Moono Harmony registry probe with the release Unity engine failed.' }
        $reportedRuntime = @($releaseOutput | Where-Object { $_ -match '^ONI fixture release runtime \d+\.\d+\.\d+$' })
        if ($reportedRuntime.Count -ne 1) {
            throw 'The Moono Harmony registry probe did not identify its release runtime.'
        }
        $releaseRuntime = $reportedRuntime[0].Substring('ONI fixture release runtime '.Length)

        # A separate process uses an actual OniMoono identity for publisher discovery.
        [void] [IO.Directory]::CreateDirectory($compatibleDirectory)
        foreach ($source in @($extractedFiles)) {
            $name = [IO.Path]::GetFileName($source)
            if ($name -eq 'OniMoono.dll' -or $name -eq 'OniMoono.GameTweaks.dll') { continue }
            $destination = Join-Path $compatibleDirectory $name
            $extractedFiles.Add($destination)
            [IO.File]::Copy($source, $destination)
        }
        $extractedFiles.Add($compatibleFixture)
        $extractedFiles.Add($compatibleTweaks)
        [IO.File]::Copy($releaseMoonoPath, $compatibleTweaks)
        if ((Get-HeldAssemblySha256 $compatibleTweaks) -ne $moonoSha256) {
            throw 'The compatible host did not receive the exact pinned GameTweaks assembly.'
        }
        & $dotnet (Join-Path $compilerDirectory 'csc.dll') /nologo /noconfig /nostdlib /target:exe "/out:$compatibleFixture" $references $fixtureSources
        if ($LASTEXITCODE -ne 0) { throw 'Could not compile the compatible host fixture.' }
        $compatibleRuntimeConfig = Join-Path $compatibleDirectory 'OniMoono.runtimeconfig.json'
        $compatibleDepsFile = Join-Path $compatibleDirectory 'OniMoono.deps.json'
        $compatibleOutput = @(& $dotnet exec --runtimeconfig $compatibleRuntimeConfig --depsfile $compatibleDepsFile $compatibleFixture $managed $modPath $compatibleTweaks $compatibleDirectory verify-compatible-installation)
        if ($LASTEXITCODE -ne 0 -or !($compatibleOutput -contains 'ONI fixture compatible host installed a verified plan')) {
            throw 'The compatible host did not pass the production installation probe.'
        }
        $verifiedCompatibleInstallation = $true
    }
} finally {
    foreach ($assemblyStream in $heldAssemblies) {
        $assemblyStream.Dispose()
    }
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $oldToolsPath
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $oldCertificate
    [IO.File]::Delete($fixture)
    foreach ($extractedFile in $extractedFiles) {
        [IO.File]::Delete($extractedFile)
    }
    if ([IO.Directory]::Exists($compatibleDirectory)) {
        [IO.Directory]::Delete($compatibleDirectory)
    }
    if ([IO.Directory]::Exists($fixtureDirectory)) {
        [IO.Directory]::Delete($fixtureDirectory)
    }
}

$receipt = [ordered]@{
    candidateSha256 = $candidateSha256
    moonoSha256 = $moonoSha256
    gameAssemblySha256 = $gameAssemblySha256
    harmonyVersion = $harmonyVersion
    harmonySha256 = $harmonySha256
    runtime = $runtime.Version.ToString()
    verifiedKleiBindings = 5
    admittedOff = $true
    refusedUnchecked = $true
    refusedOuterSkippingPrefix = $true
    keptDefaultFastJobs = $true
    keptDefaultFastOffsetTables = $true
    keptReadOnlyObservers = $true
    keptReleasedTimingSiblings = $true
    refusedMissingOrDuplicateMoonoCallbacks = $true
    refusedPatchedMoonoCallbacks = $true
    inspectedWithoutInvokingFactory = $true
    recheckedReappearingMoonoCallbacks = $true
    refusedMissingKleiBinding = $true
    refusedChangedPickupComparerPublication = $true
    refusedMoonoAuthorityWithoutPublisher = $true
    usedFixturePublisherFromStartup = $true
    refusedHiddenGroupPreBeforeInstallation = $true
    refusedUnverifiedPreexistingPickup = $true
    refusedUnpublishedClosedProofMethod = $true
    refusedMismatchedReceiptAfterRollback = $true
    verifiedEffectiveDecisionCallbackPlacements = $true
    refusedPreflightFactoryWithoutInvokingIt = $true
    refusedOutOfOrderInnerPickupPublication = $true
    refusedOutOfOrderDispatcherPublication = $true
    refusedUnpublishedSupercooledCallback = $true
    refusedWrapperAfterTranspilerRestoration = $true
    verifiedLoadedInputPaths = $true
    verifiedReleaseUnityEngine = [bool] $MoonoReleaseArchive
    verifiedReleaseRuntime = $releaseRuntime
    verifiedReleaseWrapperHooks = [bool] $MoonoReleaseArchive
    verifiedReleaseGameLoadAuthorityWithFixturePublisher = [bool] $MoonoReleaseArchive
    verifiedReleaseGameLoadRefusalWithoutPublisher = [bool] $MoonoReleaseArchive
    verifiedCompatibleHostProductionInstallation = $verifiedCompatibleInstallation
    verifiedReleaseScopedRefusalForUnreadableMetadata = [bool] $MoonoReleaseArchive
    verifiedReleaseRechecksAbsentPrefixAtGameLoad = [bool] $MoonoReleaseArchive
}
if ($MoonoReleaseArchive) {
    $receipt.releaseArchiveSha256 = $releaseArchiveSha256
}
[pscustomobject] $receipt | ConvertTo-Json -Compress
