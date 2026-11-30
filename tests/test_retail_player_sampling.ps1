[CmdletBinding()]
param([Parameter(Mandatory)] [string] $CompanionAssembly)

# Native callbacks require a licensed player. This probe checks the controller's decisions across
# startup, a modal pause, an ordinary load pause, and a pause arriving just after startup.
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$type = $assembly.GetType('OniPlayerTests.SmokeSamplingStart', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$evaluate = $type.GetMethod('Evaluate', $flags)
function Check($tracker, [bool]$started, [bool]$paused, [bool]$modal, [string]$expected) {
    $actual = $evaluate.Invoke($tracker, [object[]]@($started, $paused, $modal)).ToString()
    if ($actual -ne $expected) { throw "Expected $expected, observed $actual." }
}

$tracker = [Activator]::CreateInstance($type, $true)
Check $tracker $false $false $false 'WaitForColony'
Check $tracker $false $true $false 'WaitForColony'
Check $tracker $true $true $true 'WaitForModal'
Check $tracker $true $true $false 'Resume'
Check $tracker $true $true $false 'WaitForPlay'
Check $tracker $true $false $false 'Observe'

$latePause = [Activator]::CreateInstance($type, $true)
Check $latePause $true $false $false 'Observe'
Check $latePause $true $true $false 'Resume'
Check $latePause $true $true $false 'WaitForPlay'
'Startup, modal, ordinary pause and late-pause controls passed.'
