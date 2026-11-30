[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $CompanionAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory
)

# Use the installed game's own KMod event and label types; identical titles must not admit another mod.
$ErrorActionPreference = 'Stop'
$game = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine((Resolve-Path -LiteralPath $ManagedDirectory).Path, 'Assembly-CSharp.dll'))
$qa = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$labelType = $game.GetType('KMod.Label', $true)
$eventType = $game.GetType('KMod.Event', $true)
$kind = $game.GetType('KMod.EventType', $true)
$platform = $labelType.GetNestedType('DistributionPlatform')
$policy = $qa.GetType('OniPlayerTests.FixtureNoticePolicy', $true).GetMethod('IsOnlyNewCompanion', [Reflection.BindingFlags]'NonPublic,Static')
$listType = [Collections.Generic.List`1].MakeGenericType($eventType)

function Label([string]$id, [string]$source) {
    $value = [Activator]::CreateInstance($labelType)
    $labelType.GetField('id').SetValue($value, $id)
    $labelType.GetField('title').SetValue($value, 'ONI Player Tests')
    $labelType.GetField('distribution_platform').SetValue($value, [Enum]::Parse($platform, $source))
    return $value
}
$expected = Label 'OniPlayerTests' 'Local'
foreach ($trial in 'companion-only','similar-title','steam-copy','missing-mod','additional-change','no-event') {
    $list = [Activator]::CreateInstance($listType)
    $label = switch ($trial) {
        'similar-title' { Label 'OtherMod' 'Local' }
        'steam-copy'    { Label 'OniPlayerTests' 'Steam' }
        default         { $expected }
    }
    $event = [Activator]::CreateInstance($eventType)
    $eventType.GetField('mod').SetValue($event, $label)
    $name = if ($trial -eq 'missing-mod') { 'ExpectedActive' } else { 'ExpectedInactive' }
    $eventType.GetField('event_type').SetValue($event, [Enum]::Parse($kind, $name))
    if ($trial -ne 'no-event') { $list.Add($event) }
    if ($trial -eq 'additional-change') { $list.Add($event) }
    $arguments = [object[]]::new(2)
    $arguments[0] = $list
    $arguments[1] = $expected
    $accepted = $policy.Invoke($null, $arguments)
    if ($accepted -ne ($trial -eq 'companion-only')) { throw "Unexpected acknowledgement decision for $trial." }
}
'Only the single newly enabled Local QA event was admitted.'
$savedPolicy = $qa.GetType('OniPlayerTests.FixtureNoticePolicy', $true).GetMethod('IsSavedModAdvisory', [Reflection.BindingFlags]'NonPublic,Static')
foreach ($change in 'ExpectedActive','ExpectedInactive','NotFound','OutOfOrder','LoadError','RestartRequested','InstallFailed') {
    $events = [Activator]::CreateInstance($listType)
    $entry = [Activator]::CreateInstance($eventType)
    $eventType.GetField('mod').SetValue($entry, $expected)
    $eventType.GetField('event_type').SetValue($entry, [Enum]::Parse($kind, $change))
    $events.Add($entry)
    $arguments = [object[]]::new(1); $arguments[0] = $events
    if ($savedPolicy.Invoke($null, $arguments) -ne ($change -in 'ExpectedActive','ExpectedInactive','NotFound','OutOfOrder')) { throw "Unexpected saved-mod advisory decision for $change." }
}
'Only expected loadout differences, missing saved entries and saved order differences qualified for the scoped notice.'
