[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ModAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory,
    [Parameter(Mandatory)] [string] $DataDirectory,
    [Parameter(Mandatory)] [ValidateSet('Standard','ExtendedPlayerLog')] [string] $Kind,
    [switch] $RequestHandoff,
    [switch] $LongSummary
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
foreach ($name in 'netstandard.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $ManagedDirectory $name))
}
$product = [Reflection.Assembly]::LoadFrom($ModAssembly)
$gameAssembly = [Reflection.Assembly]::LoadFrom((Join-Path $ManagedDirectory 'Assembly-CSharp.dll'))
$static = [Reflection.BindingFlags]'Static, NonPublic, Public'
$instance = [Reflection.BindingFlags]'Instance, NonPublic, Public'
function ModelType([string]$name) { $product.GetType("DeliveryTemperatureLimit.$name", $true) }
function Model([string]$name, [object[]]$values) {
    $type = ModelType $name
    $ctor = $type.GetConstructors($instance) | Where-Object { $_.GetParameters().Length -eq $values.Count }
    return $ctor.Invoke($values)
}

$reportKind = [Enum]::Parse((ModelType 'SupportReportKind'), $Kind)
$rule = Model 'SupportPathRedactionRule' @('/fixture/home', '<USER_PROFILE>')
$rules = [Array]::CreateInstance((ModelType 'SupportPathRedactionRule'), 1)
$rules.SetValue($rule, 0)
$redactor = Model 'SupportPathRedactor' @($rules, [StringComparison]::Ordinal)
$observation = @{opens=0}
$open = [Func[IO.Stream]]{
    $observation.opens++
    return [IO.File]::OpenRead((Join-Path $DataDirectory 'dummy.log'))
}
$reader = Model 'SupportLogExcerptBuilder' @()
$log = $reader.GetType().GetMethod('ReadIfRequested', $instance).Invoke($reader,
    @($reportKind, $open, $redactor, [Collections.Generic.List[string]]::new()))
$observation.originalTruncated = ($null -ne $log -and $log.Truncated)
$fact = (ModelType 'SupportReportFact').GetMethod('Available', $static).Invoke($null, @('fixture'))
$ids = [string[]]@('BASE_GAME')
if ($LongSummary) {
    # The unescaped summary fits; UTF-8 percent encoding pushes the actual URL over its limit.
    $syntheticPrefix = 'QA_DLC_' + [char]0x96EA + [char]0x51B0 + '_'
    $ids = [string[]](0..47 | ForEach-Object { $syntheticPrefix + ('{0:D3}' -f $_) })
}
$dlcs = (ModelType 'SupportActiveDlcSnapshot').GetMethod('Available', $static).Invoke($null, @(,$ids))
$version = [object[]]@([Collections.Generic.List[string]]::new(), $null, $null)
$null = (ModelType 'KleiSupportReportSnapshotReader').GetMethod('CaptureRuntimeVersion', $static).Invoke($null, $version)
$game = Model 'SupportReportGameSnapshot' @($version[1],$version[2],$fact,$fact,$fact,$fact,$fact,$dlcs)
$klei = $gameAssembly.GetType('KleiVersion', $true)
$observation.runtimeBuild = $klei.GetField('ChangeList').GetRawConstantValue()
$observation.runtimeBranch = $klei.GetField('BuildBranch').GetRawConstantValue()
$settings = Model 'SupportReportTemperatureLimitSnapshot' @($fact,$fact,$fact,$fact,$true,$false,'Celsius',45,-50)
$runtime = (ModelType 'SupportRuntimeSnapshot').GetMethod('Unavailable', $static).Invoke($null, @('fixture','No game session.'))
$empty = [string[]]@()
$facts = $empty
# Structured padding leaves room for a short tail. Only the final serializer should trim the opted-in log.
if ($Kind -eq 'ExtendedPlayerLog') { $facts = [string[]]@(('p' * (12 * 1024 * 1024 - 12000))) }
$generation = Model 'SupportGenerationSnapshot' @($facts,$empty,$empty,$false)
$applied = [Collections.Generic.List[string]]::new()
$mods = [Array]::CreateInstance((ModelType 'SupportActiveModSnapshot'), 2)
$rawVersion = (ModelType 'SupportReportFact').GetMethod('Available', $static).Invoke($null, @('/fixture/home/dev'))
$local = Model 'SupportActiveModSnapshot' @(3, 'Working copy /fixture/home/local-mod', $fact, $rawVersion, [string[]]@('Assembly 1.0'), 'dev')
$ordinary = Model 'SupportActiveModSnapshot' @(9, 'Ordinary Mod', $fact, $fact, [string[]]@('Normal 2.0'), 'platform')
$projectMod = $redactor.GetType().GetMethod('RedactActiveMod', $instance)
$mods.SetValue($projectMod.Invoke($redactor, @($local, $applied)), 0)
$mods.SetValue($projectMod.Invoke($redactor, @($ordinary, $applied)), 1)
$privacy = Model 'SupportPrivacySnapshot' @($empty,$empty,$applied,$empty)
$diagnostics = [Array]::CreateInstance((ModelType 'SupportDiagnosticSnapshot'), 0)
$document = Model 'SupportReportDocument' @([guid]::NewGuid().ToString('N'),[DateTimeOffset]::UtcNow,$reportKind,
    $game,$settings,$runtime,$mods,0,$diagnostics,0,$log,$generation,$privacy)
$writer = (ModelType 'SupportReportJsonFileWriter').GetMethod('Write', $static)
$session = Model 'SupportReportSession' @()
$session.GetType().GetProperty('IncludeGameLog', $instance).SetValue($session, ($Kind -eq 'ExtendedPlayerLog'))
$name = if ($LongSummary) { "$Kind-long.json" } elseif ($RequestHandoff) { "$Kind-handoff.json" } else { "$Kind-local.json" }
$create = $session.GetType().GetMethod('Create', $instance)
$publish = [System.Management.Automation.LanguagePrimitives]::ConvertTo({
    param($requestedKind, $requestedLink)
    if ($requestedKind -ne $reportKind -or $requestedLink -ne $RequestHandoff.IsPresent) { throw 'Incorrect report request.' }
    $result = $writer.Invoke($null, @($document, $name, $DataDirectory, $requestedLink))
    $type = $result.GetType()
    $observation.path = $type.GetProperty('Path', $instance).GetValue($result)
    $observation.summary = $type.GetProperty('Summary', $instance).GetValue($result)
    $included = $type.GetProperty('PlayerLog', $instance).GetValue($result)
    $observation.presentedTruncated = ($null -ne $included -and $included.Truncated)
    return $result
}, $create.GetParameters()[1].ParameterType)
$links = [Collections.Generic.List[string]]::new()
$capture = [Action[string]]{ param([string]$url) $links.Add($url) }
if (!$create.Invoke($session, @($RequestHandoff.IsPresent, $publish, $capture))) { throw 'Report was not created.' }
$observation.browserCalls = $links.Count
if ($links.Count -eq 1) { $observation.url = $links[0] }
$observation | ConvertTo-Json -Compress
