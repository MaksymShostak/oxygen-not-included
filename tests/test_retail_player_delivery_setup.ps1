[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $CompanionAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory
)

# Exercise the compiled stage selection and reflection calls without creating Unity objects.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ManagedDirectory).Path
foreach ($dependency in 'Assembly-CSharp-firstpass.dll','Assembly-CSharp.dll','UnityEngine.CoreModule.dll') {
    $null = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, $dependency))
}
$qa = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$setup = $qa.GetType('OniPlayerTests.StorageDeliverySetup', $true)
$flags = [Reflection.BindingFlags]'NonPublic,Static,Instance'
$select = $setup.GetMethod('ForMoono', $flags)
$prepare = $setup.GetMethod('Prepare', $flags)
$observe = $setup.GetProperty('ObserveAssignment', $flags)
$callbackType = $observe.PropertyType

Add-Type -TypeDefinition @'
using System.Collections.Generic;
public sealed class PrivateBin {
    public readonly List<string> Calls = new List<string>();
    public int Low = 250, High = 295;
    public int LowLimit { get { Calls.Add("readLow"); return Low; } }
    public int HighLimit { get { Calls.Add("readHigh"); return High; } }
    public void SetLowLimit(int value) { Calls.Add("low=" + value); Low = value; }
    public void SetHighLimit(int value) { Calls.Add("high=" + value); High = value; }
}
'@

function Test-DeliverySetup {
    param([string] $Stage, [bool] $Observed, [string] $Expected, [string] $Plan = '{}',
        [bool] $Accepted = $true, [int] $Low = 250, [int] $High = 295,
        [switch] $Copy, [switch] $Tile, [string] $Refusal = '')
    $bin = [PrivateBin]::new()
    $bin.Low = $Low
    $bin.High = $High
    $assignments = [Collections.Generic.List[string]]::new()
    $callback = $null
    if ($Observed) {
        $callback = { $assignments.Add("$($args[3])/$($args[4])/$($args[5])") } -as $callbackType
        if (!$callback) { throw 'Could not bind the assignment observer.' }
    }
    $choice = $select.Invoke($null, @($Stage, $callback))
    $settings = [Newtonsoft.Json.Linq.JObject]::Parse($Plan)
    $settings['lowK'] = [Newtonsoft.Json.Linq.JValue]::new([long]250)
    $settings['highK'] = [Newtonsoft.Json.Linq.JValue]::new([long]295)
    $add = [System.Action]{ $bin.Calls.Add('addCeramic') }
    $recv = [System.Action]{ $bin.Calls.Add('configured') }
    $failure = $null
    try {
        $apply = $prepare.Invoke($choice, @($settings, [bool]$Copy, [bool]$Tile, $Accepted, $bin, $recv, $add))
        if ($null -ne $apply) { $apply.Invoke() }
    } catch { $failure = $_.Exception.GetBaseException().Message }
    if ("$failure" -cne $Refusal -or ($bin.Calls -join ',') -cne $Expected) {
        throw "Unexpected $Stage setup (observer=$Observed, plan=$Plan): $failure [$($bin.Calls -join ',')]"
    }
    if ($Refusal) { return }
    $observer = $observe.GetValue($choice)
    if ($null -ne $observer) {
        # A refusal later at the same timestamp must not change the first observation.
        foreach ($refused in $false, $true) {
            $observer.DynamicInvoke([object[]]@($null, $null, $null, 42, [double]5, $refused))
        }
    }
    $expectedAssignments = if ($Observed) { '42/5/False,42/5/True' } else { '' }
    if (($assignments -join ',') -cne $expectedAssignments -or ($null -ne $observer) -ne $Observed) {
        throw "Unexpected assignment observations for $Stage."
    }
}

foreach ($observed in $false, $true) {
    Test-DeliverySetup delivery $observed 'low=250,high=295,readLow,readHigh,configured' '{"enableCeramic":true}'
    Test-DeliverySetup delivery $observed 'low=250,high=295,readLow,readHigh,configured,addCeramic' '{"enableCeramic":true}' -Accepted $false
    Test-DeliverySetup reload $observed 'readLow,readHigh'
    Test-DeliverySetup reload $observed 'readLow' -Low 249 -Refusal 'The building did not apply the bounded range.'
    Test-DeliverySetup reload $observed 'readLow,readHigh' -High 296 -Refusal 'The building did not apply the bounded range.'
    Test-DeliverySetup reload $observed '' -Accepted $false -Refusal 'The destination excludes ceramic.'
    Test-DeliverySetup delivery $observed '' -Accepted $false -Refusal 'The destination excludes ceramic.'
}
$reason = 'A restored bin cannot request setup changes.'
foreach ($plan in '{"enableCeramic":true}', '{"addFallback":true}', '{"isStorageTile":true}', '{"placeTile":true}',
    '{"coldControl":{}}', '{"fallbackSourceId":17}') {
    Test-DeliverySetup reload $false '' $plan -Refusal $reason
}
Test-DeliverySetup reload $false '' -Copy -Refusal $reason
Test-DeliverySetup reload $false '' -Tile -Refusal $reason
'First delivery configures both bounds in order. Reload only reads them, with or without assignment observation.'
