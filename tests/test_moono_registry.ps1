[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ModAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory,
    [Parameter(Mandatory)] [string] $MoonoAssembly
)

# Use a fresh .NET 8 process for the installed Harmony registry and game types.
# The fixture enables the in-process serializer and Cecil emitter for that process.
$ErrorActionPreference = 'Stop'
$modPath = (Resolve-Path -LiteralPath $ModAssembly).Path
$managed = (Resolve-Path -LiteralPath $ManagedDirectory).Path
$moonoPath = (Resolve-Path -LiteralPath $MoonoAssembly).Path
$harmonyPath = Join-Path $managed '0Harmony.dll'
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$fixtureDirectory = Join-Path ([IO.Path]::GetTempPath()) ("oni-moono-registry-" + [guid]::NewGuid().ToString('N'))
$fixture = Join-Path $fixtureDirectory 'MoonoRegistryProbe.dll'
$oldToolsPath = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
$oldCertificate = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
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
    & $dotnet (Join-Path $compilerDirectory 'csc.dll') /nologo /noconfig /nostdlib /target:exe "/out:$fixture" $references (Join-Path $PSScriptRoot 'fixtures/MoonoRegistryProbe.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the isolated Moono registry probe.' }

    & $dotnet exec --fx-version $runtime.Version.ToString() --runtimeconfig (Join-Path $compilerDirectory 'csc.runtimeconfig.json') $fixture $managed $modPath $moonoPath
    if ($LASTEXITCODE -ne 0) { throw 'The Moono Harmony registry probe failed.' }
} finally {
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $oldToolsPath
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $oldCertificate
    [IO.File]::Delete($fixture)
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
    refusedPatchedMoonoCallbacks = $true
    keptDefaultFastOffsetTables = $true
    refusedPatchedOffsetHelper = $true
    inspectedWithoutInvokingFactory = $true
    refusedMissingKleiBinding = $true
} | ConvertTo-Json -Compress
