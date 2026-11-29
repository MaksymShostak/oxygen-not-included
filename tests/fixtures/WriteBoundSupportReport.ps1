[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ModAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory,
    [Parameter(Mandatory)] [string] $DataDirectory,
    [Parameter(Mandatory)] [ValidateSet('Standard','ExtendedPlayerLog')] [string] $Kind
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
foreach ($name in 'netstandard.dll', 'Newtonsoft.Json.dll') {
    [void][Reflection.Assembly]::LoadFrom((Join-Path $ManagedDirectory $name))
}
$product = [Reflection.Assembly]::LoadFrom($ModAssembly)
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
$dlcs = (ModelType 'SupportActiveDlcSnapshot').GetMethod('Available', $static).Invoke($null, @(,([string[]]@('BASE_GAME'))))
$game = Model 'SupportReportGameSnapshot' @($fact,$fact,$fact,$fact,$fact,$fact,$fact,$dlcs)
$settings = Model 'SupportReportTemperatureLimitSnapshot' @($fact,$fact,$fact,$fact,$true,$false,'Celsius',45,-50)
$runtime = (ModelType 'SupportRuntimeSnapshot').GetMethod('Unavailable', $static).Invoke($null, @('fixture','No game session.'))
$empty = [string[]]@()
$facts = $empty
# Structured padding leaves room for a short tail. Only the final serializer should trim the opted-in log.
if ($Kind -eq 'ExtendedPlayerLog') { $facts = [string[]]@(('p' * (12 * 1024 * 1024 - 12000))) }
$generation = Model 'SupportGenerationSnapshot' @($facts,$empty,$empty,$false)
$privacy = Model 'SupportPrivacySnapshot' @($empty,$empty,$empty,$empty)
$mods = [Array]::CreateInstance((ModelType 'SupportActiveModSnapshot'), 0)
$diagnostics = [Array]::CreateInstance((ModelType 'SupportDiagnosticSnapshot'), 0)
$document = Model 'SupportReportDocument' @([guid]::NewGuid().ToString('N'),[DateTimeOffset]::UtcNow,$reportKind,
    $game,$settings,$runtime,$mods,0,$diagnostics,0,$log,$generation,$privacy)
$arguments = [object[]]@($document, ($Kind + '.json'), $DataDirectory, $null, $null)
$observation.path = (ModelType 'SupportReportJsonFileWriter').GetMethod('Write', $static).Invoke($null, $arguments)
$observation.summary = $arguments[3]
$observation.presentedTruncated = ($null -ne $arguments[4] -and $arguments[4].Truncated)
$observation | ConvertTo-Json -Compress
