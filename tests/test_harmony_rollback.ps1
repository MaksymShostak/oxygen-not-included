[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ModAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory
)

# Run in a fresh Windows PowerShell process. The game's Harmony uses the desktop
# runtime's serializer for its own patch registry. All effects end with this process.
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') { throw 'Use Windows PowerShell 5.1 for the installed ONI Harmony runtime.' }
$modPath = (Resolve-Path -LiteralPath $ModAssembly).Path
$managed = (Resolve-Path -LiteralPath $ManagedDirectory).Path
$harmonyPath = Join-Path $managed '0Harmony.dll'
$harmony = [Reflection.Assembly]::LoadFrom($harmonyPath)
$dotnet = (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = '0'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$sdk = & $dotnet --version
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the checkout SDK.' }
$compiler = Join-Path (Split-Path $dotnet) "sdk/$sdk/Roslyn/bincore/csc.dll"
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("oni-harmony-" + [guid]::NewGuid().ToString('N') + '.dll')
try {
    $references = @('mscorlib.dll', 'System.dll', 'System.Core.dll', '0Harmony.dll') |
        ForEach-Object { '/reference:' + (Join-Path $managed $_) }
    & $dotnet $compiler /nologo /noconfig /nostdlib /target:library "/out:$fixture" $references (Join-Path $PSScriptRoot 'fixtures/HarmonyRollbackProbe.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the isolated Harmony fixture.' }
    [void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes($fixture))
} finally {
    [IO.File]::Delete($fixture)
}
foreach ($name in 'netstandard.dll', 'UnityEngine.CoreModule.dll', 'UnityEngine.dll', 'Assembly-CSharp.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $managed $name))
}
$candidate = [Reflection.Assembly]::LoadFrom($modPath)
[HarmonyRollbackProbe]::Run($candidate)
[pscustomobject]@{
    candidateSha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $modPath).Hash
    harmonyVersion = $harmony.GetName().Version.ToString()
    harmonySha256 = (Get-FileHash -Algorithm SHA256 -LiteralPath $harmonyPath).Hash
    runtime = [Runtime.InteropServices.RuntimeInformation]::FrameworkDescription
    observedPartialBatch = $true
    retainedPrefixes = @('foreign', 'earlier-batch')
    remainingCurrentRegistrations = 0
} | ConvertTo-Json -Compress
