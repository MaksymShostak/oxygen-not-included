#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows) { throw 'This probe requires Windows filesystem and process controls.' }

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$driver = Join-Path $repoRoot 'tools/oni-player-tests/Invoke-ReleaseQualification.ps1'
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($driver, [ref]$tokens, [ref]$errors)
if ($errors.Count -ne 0) { throw "Driver parse failure: $errors" }
foreach ($name in 'Get-OrdinaryPath', 'Read-Record', 'Enter-ProfileGuard', 'Assert-OptionsAbsent', 'Initialize-OptionsCustody',
    'New-ConstructionOptions', 'Remove-ConstructionOptions', 'Invoke-Pipeline', 'Get-ResultPath', 'Read-QualifiedRole', 'Start-Role') {
    $definition = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if (!$definition) { throw "Missing driver routine: $name" }
    $parameters = if ($definition.Parameters) { ($definition.Parameters | ForEach-Object { $_.Extent.Text }) -join ',' } else { '' }
    $body = $definition.Body.Extent.Text
    Set-Item -Path "Function:$name" -Value ([scriptblock]::Create("param($parameters)" + [char]10 + $body.Substring(1, $body.Length - 2)))
}

function Assert-NoPlayer {
    if ($script:playerOpen) { throw 'The substitute reports an open player.' }
}

function Expect-Failure([scriptblock] $Action, [string] $Expected) {
    try { & $Action | Out-Null }
    catch {
        if ($_.Exception.Message -like "*$Expected*") { return }
        throw
    }
    throw "Expected a failure containing: $Expected"
}

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$root = [IO.Path]::GetFullPath((Join-Path $temp ('oni-qualification-probe-' + [guid]::NewGuid().ToString('N'))))
if ([IO.Path]::GetDirectoryName($root) -ne [IO.Path]::TrimEndingDirectorySeparator($temp)) { throw 'Fixture escaped the temporary parent.' }
[IO.Directory]::CreateDirectory($root) | Out-Null
try {
    $qaRoot = [IO.Directory]::CreateDirectory((Join-Path $root 'lease')).FullName
    $sharedConfig = [IO.Directory]::CreateDirectory((Join-Path $root 'options')).FullName
    $optionsDirectory = Join-Path $sharedConfig 'DeliveryTemperatureLimit'
    $optionsPath = Join-Path $optionsDirectory 'config.json'
    $optionsBytes = [Text.Encoding]::UTF8.GetBytes('{"SchemaVersion":1,"TemperatureUnit":"kelvin","UnderConstructionLimit":true}')
    $script:pendingRecovery = ''
    $script:playerOpen = $false
    $AllowTemporaryConstructionOptions = $false
    Expect-Failure { New-ConstructionOptions } 'explicit consent'
    if (Test-Path -LiteralPath $optionsPath) { throw 'Options were written without authorization.' }
    $AllowTemporaryConstructionOptions = $true
    $junction = Join-Path $root 'linked'
    New-Item -ItemType Junction -Path $junction -Target $qaRoot | Out-Null
    try { Expect-Failure { Get-OrdinaryPath (Join-Path $junction 'config.json') } 'Linked QA path' }
    finally { [IO.Directory]::Delete($junction, $false) }

    $prior = '11111111111111111111111111111111'
    $leaseRecord = Join-Path $qaRoot 'active-attempt.json'
    [IO.File]::WriteAllText($leaseRecord, ('{"schemaVersion":1,"state":"recovery","attemptId":"' + $prior + '"}'))
    Expect-Failure { New-ConstructionOptions } 'explicit reconciliation'
    if (Test-Path -LiteralPath $optionsPath) { throw 'Options were written with an unresolved lease.' }
    [IO.File]::WriteAllText($leaseRecord, '{"schemaVersion":1,"state":"idle"}')
    $held = Enter-ProfileGuard
    try { Expect-Failure { New-ConstructionOptions } 'profile.lock' }
    finally { $held.Dispose() }
    if (Test-Path -LiteralPath $optionsPath) { throw 'Options were written with a busy lease.' }

    $owned = New-ConstructionOptions
    if ([Convert]::ToHexString([IO.File]::ReadAllBytes($optionsPath)) -cne [Convert]::ToHexString($optionsBytes)) {
        throw 'Temporary options bytes differ from the authorized write.'
    }
    Expect-Failure { New-ConstructionOptions } 'already exist'
    $script:playerOpen = $true
    Expect-Failure { Remove-ConstructionOptions $owned } 'preserved'
    if (!(Test-Path -LiteralPath $optionsPath)) { throw 'The active player lost its options.' }
    $script:playerOpen = $false
    Remove-ConstructionOptions $owned
    if ((Test-Path -LiteralPath $optionsDirectory) -or !(Test-Path -LiteralPath $sharedConfig -PathType Container)) {
        throw 'Cleanup must remove the newly owned empty directory and leave the shared parent.'
    }

    [IO.Directory]::CreateDirectory($optionsDirectory) | Out-Null
    $owned = New-ConstructionOptions
    Remove-ConstructionOptions $owned
    if ((Test-Path -LiteralPath $optionsPath) -or !(Test-Path -LiteralPath $optionsDirectory -PathType Container)) {
        throw 'The preexisting options directory was removed or its temporary file was left behind.'
    }
    [IO.Directory]::Delete($optionsDirectory, $false)

    $owned = New-ConstructionOptions
    $unrelated = Join-Path $optionsDirectory 'other.json'
    [IO.File]::WriteAllText($unrelated, 'operator file')
    Remove-ConstructionOptions $owned
    if ((Test-Path -LiteralPath $optionsPath) -or [IO.File]::ReadAllText($unrelated) -cne 'operator file') {
        throw 'The options cleanup changed a nonempty directory.'
    }
    [IO.File]::Delete($unrelated)
    [IO.Directory]::Delete($optionsDirectory, $false)

    $owned = New-ConstructionOptions
    $moved = $optionsDirectory + '.moved'
    [IO.Directory]::Move($optionsDirectory, $moved)
    [IO.Directory]::CreateDirectory($optionsDirectory) | Out-Null
    Remove-ConstructionOptions $owned
    if (!(Test-Path -LiteralPath $optionsDirectory -PathType Container) -or
        !(Test-Path -LiteralPath (Join-Path $moved 'config.json') -PathType Leaf)) {
        throw 'Cleanup changed a replacement directory or followed the moved owned file.'
    }
    [IO.Directory]::Delete($optionsDirectory, $false)

    $owned = New-ConstructionOptions
    [IO.File]::WriteAllText($optionsPath, 'operator edit')
    Expect-Failure { Remove-ConstructionOptions $owned } 'preserved'
    if ([IO.File]::ReadAllText($optionsPath) -cne 'operator edit') { throw 'An intervening edit was not preserved.' }
    [IO.File]::Delete($optionsPath)
    $owned = New-ConstructionOptions
    $original = $optionsPath + '.old'
    [IO.File]::Move($optionsPath, $original)
    [IO.File]::WriteAllBytes($optionsPath, $optionsBytes)
    Expect-Failure { Remove-ConstructionOptions $owned } 'preserved'
    if (!(Test-Path -LiteralPath $optionsPath)) { throw 'A replacement with identical bytes was removed.' }

    $capture = Join-Path $root 'captured arguments.json'
    $fake = Join-Path $root 'fake cli.ps1'
    @'
param($CapturePath, $SyntheticRowPath, [int] $ChildExit)
@{ Args = $args; Cert = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE; PathGuard = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH } |
    ConvertTo-Json -Compress | Set-Content -LiteralPath $CapturePath
if ($args[1] -eq 'inspect-result') {
    Get-Content -Raw -LiteralPath $SyntheticRowPath
    exit $ChildExit
}
'fake receipt'
$SyntheticRowPath
exit $ChildExit
'@ | Set-Content -LiteralPath $fake
    $executable = [Environment]::ProcessPath
    $CandidateDigest = 'c' * 64
    $ResultsDirectory = Join-Path $root 'results with spaces'
    $resultPath = Join-Path $ResultsDirectory "$CandidateDigest/22222222222222222222222222222222/result.json"
    $prefix = @('-NoProfile', '-NonInteractive', '-File', $fake, $capture, $resultPath, '0')
    $Candidate = Join-Path $root 'candidate has spaces'
    $GameDirectory = Join-Path $root 'game files'
    $RuntimeAssemblySha256 = 'a' * 64
    $CompanionDirectory = Join-Path $root 'QA bundle'
    $CompanionSha256 = 'b' * 64
    $IsolatedProfile = ''
    $roles = @{
        'save-current' = @{ Command = 'save-reload'; Scope = 'shared-profile-save-reload'; Fixture = 'proto' }
        inventory = @{ Command = 'inspect-bin-fixture'; Scope = 'shared-profile-storage-bin'; Scenario = 'storage-bin-fixture'; Fixture = 'proto' }
    }
    $fixtures = @{ proto = @{ Path = (Join-Path $root 'fixture copy.sav'); sha256 = 'd' * 64 } }
    $productSha = 'e' * 64
    $row = @{
        attemptId = '2' * 32; status = 'unavailable'; phase = 'complete'; candidateRunId = [IO.Path]::GetFileName($Candidate)
        expectedProductSha256 = $productSha; expectedCompanionSha256 = $CompanionSha256; observedGameSha256 = $RuntimeAssemblySha256
        terminalEvidenceVersion = 2; terminalAcknowledged = $true; operatorRecoveryRequired = $false
        gameExitCode = 0; workingCopyVerified = $true; observersDetached = $true; fixtureIdentityMatched = $true; observedLogMarkers = $true
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($resultPath)) | Out-Null
    $row | ConvertTo-Json | Set-Content -LiteralPath $resultPath
    $prefix[-1] = '4'
    $inventory = Read-QualifiedRole inventory $resultPath
    if ($inventory.AttemptId -cne $row.attemptId) { throw 'Measured unavailable inventory was rejected.' }
    $row.observedLogMarkers = $false
    $row | ConvertTo-Json | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-QualifiedRole inventory $resultPath } 'reconciled shutdown'
    $prefix[-1] = '0'
    function Read-QualifiedRole([string] $Role, [string] $Path) { return Get-ResultPath $Path }
    $actual = Start-Role 'save-current' @('--fixture-kind', 'current', '--verify-reloaded-filter', '--prepare-refusal-piles') 900
    $observed = Get-Content -Raw -LiteralPath $capture | ConvertFrom-Json -AsHashtable
    $expected = @('test-in-game', 'save-reload', '--candidate', $Candidate, '--candidate-digest', $CandidateDigest,
        '--fixture', $fixtures.proto.Path, '--fixture-sha256', $fixtures.proto.sha256, '--game-directory', $GameDirectory,
        '--runtime-assembly-sha256', $RuntimeAssemblySha256, '--companion-directory', $CompanionDirectory,
        '--companion-sha256', $CompanionSha256, '--results-directory', $ResultsDirectory,
        '--launch-mode', 'unattended', '--timeout-seconds', '900', '--shared-profile-save-reload',
        '--fixture-kind', 'current', '--verify-reloaded-filter', '--prepare-refusal-piles')
    if ($actual -ne [IO.Path]::GetFullPath($resultPath) -or ($observed.Args -join [char]10) -cne ($expected -join [char]10) -or
        $observed.Cert -cne 'false' -or $observed.PathGuard -cne '0') { throw 'Child argv, path or process-only environment differs.' }
    Expect-Failure { Get-ResultPath (Join-Path $root 'unrelated/22222222222222222222222222222222/result.json') } 'outside'
    $prefix[-1] = '4'
    $standardError = [Console]::Error
    $capturedError = [IO.StringWriter]::new()
    try {
        [Console]::SetError($capturedError)
        Expect-Failure { Start-Role 'save-current' @('--fixture-kind', 'current') 900 } 'pipeline exit 4'
        if (!$capturedError.ToString().Contains($resultPath)) { throw 'The inconclusive result path was lost.' }
    } finally {
        [Console]::SetError($standardError)
        $capturedError.Dispose()
    }
    'Qualified driver argv, foreign result refusal, lock, and exact options ownership passed without launching ONI.'
} finally {
    if ((Get-OrdinaryPath $root) -eq $root -and [IO.Directory]::Exists($root)) { [IO.Directory]::Delete($root, $true) }
}
