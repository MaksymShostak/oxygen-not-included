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
$harmonyPath = Join-Path $managed '0Harmony.dll'
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$fixtureDirectory = Join-Path ([IO.Path]::GetTempPath()) ("oni-moono-registry-" + [guid]::NewGuid().ToString('N'))
$fixture = Join-Path $fixtureDirectory 'MoonoRegistryProbe.dll'
$engineAssemblies = @{
    'UnityEngine.dll' = 'oni-moono/player/engine/UnityEngine.dll'
    'UnityEngine.CoreModule.dll' = 'oni-moono/player/engine/UnityEngine.CoreModule.dll'
}
$extractedFiles = [Collections.Generic.List[string]]::new()
$oldToolsPath = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
$oldCertificate = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
$releaseRuntime = $null
try {
    [void] [IO.Directory]::CreateDirectory($fixtureDirectory)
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
    $references += '/reference:' + (Join-Path $managed 'Assembly-CSharp-firstpass.dll')
    $references += '/reference:' + (Join-Path $managed 'Assembly-CSharp.dll')
    & $dotnet (Join-Path $compilerDirectory 'csc.dll') /nologo /noconfig /nostdlib /target:exe "/out:$fixture" $references (Join-Path $PSScriptRoot 'fixtures/MoonoRegistryProbe.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the isolated Moono registry probe.' }

    & $dotnet exec --fx-version $runtime.Version.ToString() --runtimeconfig (Join-Path $compilerDirectory 'csc.runtimeconfig.json') $fixture $managed $modPath $moonoPath
    if ($LASTEXITCODE -ne 0) { throw 'The Moono Harmony registry probe failed.' }

    if ($MoonoReleaseArchive) {
        if ($PSVersionTable.PSEdition -eq 'Desktop') {
            Add-Type -AssemblyName System.IO.Compression.FileSystem
        }
        $archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $MoonoReleaseArchive).Path)
        try {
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
            $archive.Dispose()
        }

        # Use the release's dependency context with our fixture as the entry point.
        $runtimeConfig = Join-Path $fixtureDirectory 'OniMoono.runtimeconfig.json'
        $depsFile = Join-Path $fixtureDirectory 'OniMoono.deps.json'
        $releaseMoonoPath = Join-Path $fixtureDirectory 'OniMoono.GameTweaks.dll'
        if ((Get-FileHash -LiteralPath $releaseMoonoPath).Hash -ne (Get-FileHash -LiteralPath $moonoPath).Hash) {
            throw 'The Moono DLL and release archive do not match.'
        }
        $releaseOutput = @(& $dotnet exec --runtimeconfig $runtimeConfig --depsfile $depsFile $fixture $managed $modPath $releaseMoonoPath $fixtureDirectory)
        if ($LASTEXITCODE -ne 0) { throw 'The Moono Harmony registry probe with the release Unity engine failed.' }
        $reportedRuntime = @($releaseOutput | Where-Object { $_ -match '^ONI fixture release runtime \d+\.\d+\.\d+$' })
        if ($reportedRuntime.Count -ne 1) {
            throw 'The Moono Harmony registry probe did not identify its release runtime.'
        }
        $releaseRuntime = $reportedRuntime[0].Substring('ONI fixture release runtime '.Length)
    }
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $oldToolsPath
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $oldCertificate
    [IO.File]::Delete($fixture)
    foreach ($extractedFile in $extractedFiles) {
        [IO.File]::Delete($extractedFile)
    }
    if ([IO.Directory]::Exists($fixtureDirectory)) {
        [IO.Directory]::Delete($fixtureDirectory)
    }
}

[pscustomobject]@{
    candidateSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $modPath).Hash
    moonoSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $moonoPath).Hash
    harmonyVersion = [Reflection.AssemblyName]::GetAssemblyName($harmonyPath).Version.ToString()
    harmonySha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $harmonyPath).Hash
    runtime = $runtime.Version.ToString()
    verifiedKleiBindings = 5
    admittedOff = $true
    refusedUnchecked = $true
    refusedOuterSkippingPrefix = $true
    refusedWorkerTranspiler = $true
    keptDefaultFastJobs = $true
    refusedUnknownJobReplacement = $true
    acceptedUnregisteredJobCopy = $true
    refusedAliasedDispatchArgument = $true
    refusedChangedSortDelegate = $true
    refusedPatchedMoonoCallbacks = $true
    refusedPatchedProductCallback = $true
    refusedPatchedTemperatureHelper = $true
    acceptedRestoredTranspiler = $true
    refusedDuplicateProductBeforeRegistration = $true
    keptDefaultFastOffsetTables = $true
    refusedPatchedOffsetHelper = $true
    refusedStaleOffsetDispatcher = $true
    inspectedWithoutInvokingFactory = $true
    refusedMissingKleiBinding = $true
    verifiedReleaseUnityEngine = [bool] $MoonoReleaseArchive
    verifiedReleaseRuntime = $releaseRuntime
    verifiedReleaseWrapperHooks = [bool] $MoonoReleaseArchive
} | ConvertTo-Json -Compress
