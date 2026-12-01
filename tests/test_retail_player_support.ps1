[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $CompanionAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory,
    [Parameter(Mandatory)] [string] $ProductAssembly
)

# Transform the real presenter's callback instructions without invoking it or opening a URL.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $ManagedDirectory).Path
foreach ($dependency in 'netstandard.dll','Assembly-CSharp-firstpass.dll','Assembly-CSharp.dll','Newtonsoft.Json.dll') {
    $null = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, $dependency))
}
$harmony = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, '0Harmony.dll'))
$unity = [Reflection.Assembly]::LoadFrom([IO.Path]::Combine($root, 'UnityEngine.CoreModule.dll'))
$product = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $ProductAssembly).Path)
$qa = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$flags = [Reflection.BindingFlags]'Public,NonPublic,Static,Instance'
$presenter = $product.GetType('DeliveryTemperatureLimit.SupportReportPlayerPresenter', $true)
$hooks = $qa.GetType('OniPlayerTests.SupportTrialHooks', $true)
$open = $unity.GetType('UnityEngine.Application', $true).GetMethod('OpenURL', [type[]]@([string]))
$capture = $hooks.GetMethod('CaptureUrl', $flags)
$read = $harmony.GetType('HarmonyLib.PatchProcessor', $true).GetMethod('GetOriginalInstructions', [type[]]@([Reflection.MethodBase], [Reflection.Emit.ILGenerator]))
$instruction = $harmony.GetType('HarmonyLib.CodeInstruction', $true)
$operand = $instruction.GetField('operand')
$operation = $instruction.GetField('opcode')
$parent = $read.Invoke($null, [object[]]@($presenter.GetMethod('OpenIssueForm', $flags), $null))
$closures = @($parent | Where-Object { $operation.GetValue($_) -eq [Reflection.Emit.OpCodes]::Ldftn } | ForEach-Object { $operand.GetValue($_) })
if ($closures.Count -ne 1 -or $closures[0].Name -notlike '<OpenIssueForm>*') { throw 'Unexpected final presenter callback.' }
$native = $read.Invoke($null, [object[]]@($closures[0], $null))
$transpile = $hooks.GetMethod('CaptureInsteadOfOpening', $flags)
$list = [Collections.Generic.List`1].MakeGenericType($instruction)
foreach ($count in 0,1,2) {
    $fixture = [Activator]::CreateInstance($list)
    foreach ($item in $native) {
        if ($operand.GetValue($item) -eq $open) {
            for ($n = 0; $n -lt $count; $n++) { $fixture.Add($item.Clone()) }
        } else { $fixture.Add($item.Clone()) }
    }
    $arguments = [object[]]::new(1); $arguments[0] = $fixture
    $refused = $false
    try { $changed = $transpile.Invoke($null, $arguments) } catch { $refused = $true }
    if ($refused -ne ($count -ne 1)) { throw "Unexpected browser rewrite for $count native calls." }
    if (!$refused) {
        $targets = @($changed | ForEach-Object { $operand.GetValue($_) })
        if ($targets -contains $open -or @($targets | Where-Object { $_ -eq $capture }).Count -ne 1) {
            throw 'The verified presenter callback must contain only one captured browser call.'
        }
    }
}
'The real issue-form callback has one native browser call. The private replacement handles it and rejects missing or duplicate calls.'
