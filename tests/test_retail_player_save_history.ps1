[CmdletBinding()]
param([Parameter(Mandatory)] [string] $CompanionAssembly, [Parameter(Mandatory)] [string] $ManagedDirectory)

# Verify the QA transformation on actual Harmony instructions. The probe never invokes a game save.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ManagedDirectory).Path
$game = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, 'Assembly-CSharp.dll'))
$first = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, 'Assembly-CSharp-firstpass.dll'))
$h = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, '0Harmony.dll'))
$qa = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$flags = [Reflection.BindingFlags]'Static,NonPublic,Public'
$util = $game.GetType('Util')
if ($null -eq $util) { $util = $first.GetType('Util', $true) }
$original = $util.GetMethod('RootFolder', $flags, $null, [Type[]]@(), $null)
$type = $qa.GetType('OniPlayerTests.PrivateSaveHistory', $true)
$replace = $type.GetMethod('ReplaceRoot', $flags)
$route = $type.GetMethod('HistoryRoot', $flags)
$instruction = $h.GetType('HarmonyLib.CodeInstruction', $true)
$constructor = $instruction.GetConstructor([Type[]]@([Reflection.Emit.OpCode], [object]))
$listType = [Collections.Generic.List`1].MakeGenericType($instruction)
$getCode = $h.GetType('HarmonyLib.PatchProcessor', $true).GetMethod('GetOriginalInstructions', [Type[]]@([Reflection.MethodBase], [Reflection.Emit.ILGenerator]))
foreach ($owner in 'RetireColonyUtility','Timelapser') {
    $method = if ($owner -eq 'Timelapser') { 'BuildScreenshotPath' } else { 'SaveColonySummaryData' }
    $target = $game.GetType($owner, $true).GetMethod($method, [Reflection.BindingFlags]'Public,NonPublic,Static,Instance')
    $native = $getCode.Invoke($null, [object[]]@($target, $null))
    $readCount = @($native | Where-Object { $instruction.GetField('operand').GetValue($_) -eq $original }).Count
    if ($readCount -ne 3) { throw "$owner contains $readCount native root accesses." }
}
foreach ($count in 2,3,4) {
    $items = [Activator]::CreateInstance($listType)
    for ($i = 0; $i -lt $count; $i++) {
        $items.Add($constructor.Invoke([object[]]@([Reflection.Emit.OpCodes]::Call, $original)))
    }
    $arguments = [object[]]::new(1); $arguments[0] = $items
    $refused = $false
    try { $changed = $replace.Invoke($null, $arguments) } catch { $refused = $true }
    if ($refused -ne ($count -ne 3)) { throw "Unexpected history rewrite decision for $count root accesses." }
    if (!$refused) {
        foreach ($op in $changed) {
            if ($instruction.GetField('operand').GetValue($op) -ne $route) { throw 'An original shared history root survived the replacement.' }
        }
    }
}
$inactiveRefused = $false
try { $null = $route.Invoke($null, $null) } catch {
    if ($_.Exception.GetBaseException().Message -like '*no longer owns*') { $inactiveRefused = $true } else { throw }
}
if (!$inactiveRefused) { throw 'An inactive route supplied a history path.' }
$owned = $type.GetMethod('OwnedHistory', $flags)
foreach ($row in @(
    @($true,$false,$true,$false,$false,$true),
    @($false,$true,$true,$true,$false,$true),
    @($false,$true,$false,$false,$true,$true),
    @($false,$true,$true,$false,$true,$false),
    @($false,$false,$true,$true,$true,$false),
    @($false,$false,$false,$false,$true,$false))) {
    if ($owned.Invoke($null, [object[]]$row[0..4]) -ne $row[5]) { throw 'Private history ownership was lost or assigned to another save.' }
}
$required = $type.GetMethod('Required', $flags)
foreach ($scope in 'shared-profile-smoke','shared-profile-storage-bin','shared-profile-ui','shared-profile-support','isolated') {
    foreach ($save in $false,$true) {
        if ($required.Invoke($null, [object[]]@($scope,$save)) -ne ($scope -ne 'isolated' -or $save)) { throw "Wrong history requirement for $scope." }
    }
}
'Both installed native history writers have exactly three root reads. The redirect rejects other layouts and inactive calls.'
