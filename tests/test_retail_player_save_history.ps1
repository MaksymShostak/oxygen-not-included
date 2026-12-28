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
$ownership = $qa.GetType('OniPlayerTests.HistoryOwnership', $true)
$instanceFlags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$bind = $ownership.GetMethod('Bind', $instanceFlags)
$owned = $ownership.GetMethod('OwnedHistory', $instanceFlags)
$scene = [object]::new()
$saveActor = [object]::new()
$foreignScene = [object]::new()
$foreignSave = [object]::new()
$ordinary = [Activator]::CreateInstance($ownership, [object[]]@($false))
foreach ($row in @(
    @($true,$false,$true,$false,$false,$true),
    @($false,$true,$true,$true,$false,$true),
    @($false,$true,$false,$false,$true,$true),
    @($false,$true,$true,$false,$true,$false),
    @($false,$false,$true,$true,$true,$false),
    @($false,$false,$false,$false,$true,$false))) {
    $null = $bind.Invoke($ordinary, [object[]]@($scene,$saveActor,$null))
    # A branch with no output can leave AutomationNull.Value in the reflection arguments.
    $currentGame = if ($row[3]) { $scene } elseif ($row[2]) { $foreignScene } else { $null }
    $currentSave = if ($row[4]) { $saveActor } else { $foreignSave }
    $ownershipArguments = [object[]]@($row[0],$row[1],$currentGame,$currentSave,$null)
    if (!$row[2] -and !$row[3] -and [Array]::IndexOf($ownershipArguments, $null, 2, 1) -ne 2) {
        throw 'Ordinary history fixture expected CLR null for the missing game in OwnedHistory argument 3.'
    }
    if ($owned.Invoke($ordinary, $ownershipArguments) -ne $row[5]) { throw 'Private history ownership was lost or assigned to another save.' }
}
# Native writers may run before Load(string) returns and before the observer sees the scene.
$loader = [object]::new()
$otherLoader = [object]::new()
foreach ($gameAtSpawn in $true,$false) {
    $loading = [Activator]::CreateInstance($ownership, [object[]]@($true))
    $initial = if ($gameAtSpawn) { $scene } else { $null }
    $bindArguments = [object[]]@($initial,$null,$loader)
    if (!$gameAtSpawn -and [Array]::IndexOf($bindArguments, $null, 0, 1) -ne 0) {
        throw 'Media loader fixture expected CLR null for the missing game in Bind argument 1.'
    }
    if (!$bind.Invoke($loading, $bindArguments)) { throw 'Could not register the spawning media loader.' }
    if ($owned.Invoke($loading, [object[]]@($true,$false,$foreignScene,$foreignSave,$otherLoader))) { throw 'A different live scene acquired private history during load.' }
    foreach ($actors in @(
        @($true,$false,$null,$saveActor,$loader),
        @($false,$false,$scene,$saveActor,$loader))) {
        $ambiguous = $false
        try { $null = $owned.Invoke($loading, [object[]]$actors) } catch {
            if ($_.Exception.GetBaseException().Message -like '*ambiguous*') { $ambiguous = $true } else { throw }
        }
        if (!$ambiguous) { throw 'An unidentified save on the media loader received a history path.' }
    }
    if (!$owned.Invoke($loading, [object[]]@($true,$false,$scene,$saveActor,$loader)) -or
        !$owned.Invoke($loading, [object[]]@($false,$false,$null,$saveActor,$null))) {
        throw 'A writer during native load escaped or lost its late save actor.'
    }
    if ($owned.Invoke($loading, [object[]]@($true,$false,$foreignScene,$foreignSave,$otherLoader))) { throw 'A new scene inherited late-bound media history.' }
}
# The media guard remains bound after disconnect. A new selection cannot transfer a departing writer.
$media = [Activator]::CreateInstance($ownership, [object[]]@($true))
if ($owned.Invoke($media, [object[]]@($true,$false,$foreignScene,$foreignSave,$otherLoader))) { throw 'A filename acquired an unbound media scene.' }
if (!$bind.Invoke($media, [object[]]@($scene,$null,$loader)) -or !$bind.Invoke($media, [object[]]@($scene,$saveActor,$loader))) { throw 'Media load could not complete its actor binding.' }
foreach ($row in @(
    @($false,$false,$scene,$saveActor,$true,'foreign selection during departure'),
    @($false,$false,$null,$saveActor,$true,'departing save alone'),
    @($false,$false,$scene,$null,$true,'departing game alone'),
    @($false,$true,$scene,$saveActor,$true,'selection cleared'),
    @($false,$false,$foreignScene,$saveActor,$false,'game replaced'),
    @($false,$false,$scene,$foreignSave,$false,'save replaced'),
    @($false,$false,$foreignScene,$foreignSave,$false,'new scene'),
    @($true,$false,$foreignScene,$foreignSave,$false,'stale private selection'),
    @($true,$false,$null,$null,$false,'teardown complete'),
    @($true,$false,$scene,$saveActor,$true,'original selection restored'))) {
    if ($owned.Invoke($media, [object[]]@($row[0],$row[1],$row[2],$row[3],$otherLoader)) -ne $row[4]) { throw "Incorrect media history route for $($row[5])." }
}
if ($bind.Invoke($media, [object[]]@($scene,$foreignSave,$loader)) -or $bind.Invoke($media, [object[]]@($foreignScene,$saveActor,$loader)) -or
    !$owned.Invoke($media, [object[]]@($false,$false,$scene,$saveActor,$null))) {
    throw 'A repeated media bind displaced the departing scene.'
}
$required = $type.GetMethod('Required', $flags)
foreach ($scope in 'shared-profile-smoke','shared-profile-storage-bin','shared-profile-ui','shared-profile-support','isolated') {
    foreach ($save in $false,$true) {
        if ($required.Invoke($null, [object[]]@($scope,$save)) -ne ($scope -ne 'isolated' -or $save)) { throw "Wrong history requirement for $scope." }
    }
}
'Both installed native history writers have exactly three root reads. The redirect rejects other layouts and inactive calls.'
