[CmdletBinding()]
param([Parameter(Mandatory)] [string] $CompanionAssembly)

# Native callbacks require a licensed player. This probe checks the controller's decisions across
# startup, a modal pause, an ordinary load pause, and a pause arriving just after startup.
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$type = $assembly.GetType('OniPlayerTests.SmokeSamplingStart', $true)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$evaluate = $type.GetMethod('Evaluate', $flags)
function Check($tracker, [bool]$started, [bool]$paused, [bool]$modal, [bool]$loadOwnsPause, [string]$expected) {
    $actual = $evaluate.Invoke($tracker, [object[]]@($started, $paused, $modal, $loadOwnsPause)).ToString()
    if ($actual -ne $expected) { throw "Expected $expected, observed $actual." }
}

$tracker = [Activator]::CreateInstance($type, $true)
Check $tracker $false $false $false $false 'WaitForColony'
Check $tracker $false $true $false $true 'WaitForColony'
Check $tracker $true $true $true $true 'WaitForModal'
Check $tracker $true $true $false $false 'WaitForPauseOwner'
Check $tracker $true $true $false $true 'Resume'
Check $tracker $true $true $false $true 'WaitForPlay'
Check $tracker $true $false $false $false 'Observe'

$latePause = [Activator]::CreateInstance($type, $true)
Check $latePause $true $false $false $false 'Observe'
Check $latePause $true $true $false $false 'WaitForPauseOwner'

$ledgerType = $assembly.GetType('OniPlayerTests.LoadPauseOwnership', $true)
$change = $ledgerType.GetMethod('Record', $flags)
$owns = $ledgerType.GetMethod('Owns', $flags)
$origin = $change.GetParameters()[2].ParameterType
function Record($ledger, [int]$before, [int]$after, [string]$source, $owner = $null) {
    $change.Invoke($ledger, [object[]]@($before, $after, [Enum]::Parse($origin, $source), $owner))
}
$ledger = [Activator]::CreateInstance($ledgerType, $true)
$notice = [object]::new()
$otherModal = [object]::new()
Record $ledger 0 1 'Load'
Record $ledger 1 2 'ModalOpened' $notice
if ($owns.Invoke($ledger, [object[]]@(2))) { throw 'Nested modal pause cannot be consumed.' }
Record $ledger 2 3 'ModalOpened' $otherModal
Record $ledger 3 2 'ModalClosed' $otherModal
Record $ledger 2 1 'ModalClosed' $notice
if (!$owns.Invoke($ledger, [object[]]@(1))) { throw 'The original single load pause was lost.' }
Record $ledger 1 2 'Other'
Record $ledger 2 1 'Other'
if ($owns.Invoke($ledger, [object[]]@(1))) { throw 'A later alarm or unrelated pause cannot be consumed.' }
Record $ledger 0 1 'Load'
Record $ledger 1 2 'ModalOpened' $notice
Record $ledger 2 1 'ModalClosed' $otherModal
if ($owns.Invoke($ledger, [object[]]@(1))) { throw 'A different modal cannot release the original pause owner.' }
'Startup, modal, ordinary load pause and unrelated pause controls passed.'
