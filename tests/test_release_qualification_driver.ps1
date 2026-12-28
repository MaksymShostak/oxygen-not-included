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
$admission = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.CommandAst] -and
    $node.GetCommandName() -eq 'Assert-ReleaseFixturePolicy' }, $true)
$suiteWrite = $ast.EndBlock.Statements | Where-Object { $_.Extent.Text.StartsWith('[IO.Directory]::CreateDirectory($qaRoot)') }
if (!$admission -or !$suiteWrite -or $admission.Extent.StartOffset -ge $suiteWrite.Extent.StartOffset) {
    throw 'The driver must validate the candidate fixture policy before opening the suite for writes.'
}
foreach ($name in 'Get-OrdinaryPath', 'Read-Record', 'Enter-ProfileGuard', 'Assert-OptionsAbsent', 'Assert-ProfileReady', 'Initialize-OptionsCustody',
    'New-ConstructionOptions', 'Remove-OwnedOptionsDirectory', 'Remove-ConstructionOptions', 'Invoke-Pipeline',
    'Assert-ReleaseFixturePolicy', 'Get-ResultPath', 'Get-QualificationRoles', 'Read-RoleResult', 'Start-Role') {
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
    $mediaRecord = @{ schemaVersion = 2; state = 'media-recovery'; attemptId = $prior; inventorySha256 = 'a' * 64 } | ConvertTo-Json
    [IO.File]::WriteAllText($leaseRecord, $mediaRecord)
    Expect-Failure { Assert-ProfileReady $prior } 'Unknown QA lease state'
    $script:pendingRecovery = $prior
    try { Expect-Failure { New-ConstructionOptions } 'Unknown QA lease state' }
    finally { $script:pendingRecovery = '' }
    if (Test-Path -LiteralPath $optionsDirectory) { throw 'Qualification staged options during media recovery.' }
    if ([IO.File]::ReadAllText($leaseRecord) -cne $mediaRecord) { throw 'Qualification altered media recovery.' }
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

    $directoryId = [OniQualification.OptionsCustody]::CreateOptionsDirectory($optionsDirectory)
    $failWrite = [Action[IO.FileStream]] {
        param($stream)
        $stream.WriteByte(123)
        $stream.Flush()
        throw [IO.IOException]::new('injected flush failure')
    }
    Expect-Failure { [OniQualification.OptionsCustody]::CreateStaged($optionsPath, $failWrite) } 'injected flush failure'
    if ((Test-Path -LiteralPath $optionsPath) -or [IO.Directory]::GetFileSystemEntries($optionsDirectory).Length -ne 0) {
        throw 'An interrupted write left a live or staging options file.'
    }
    $competingWrite = [Action[IO.FileStream]] {
        param($stream)
        $stream.Write($optionsBytes, 0, $optionsBytes.Length)
        [IO.File]::WriteAllText($optionsPath, 'operator file')
    }
    Expect-Failure { [OniQualification.OptionsCustody]::CreateStaged($optionsPath, $competingWrite) } 'CreateStaged'
    if ([IO.File]::ReadAllText($optionsPath) -cne 'operator file' -or
        [IO.Directory]::GetFileSystemEntries($optionsDirectory).Length -ne 1) {
        throw 'Promotion replaced existing options or left its staging file.'
    }
    [IO.File]::Delete($optionsPath)
    Remove-OwnedOptionsDirectory $optionsDirectory $directoryId
    if (Test-Path -LiteralPath $optionsDirectory) { throw 'The failed creation left its owned empty directory.' }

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
    [IO.File]::Delete($optionsPath)

    $capture = Join-Path $root 'captured arguments.json'
    $fake = Join-Path $root 'fake cli.ps1'
    @'
param($CapturePath, $SyntheticRowPath, $PolicyManifest, $PolicyCandidate, [int] $ChildExit)
@{ Args = $args; Cert = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE; PathGuard = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH } |
    ConvertTo-Json -Compress | Set-Content -LiteralPath $CapturePath
if ($args[1] -eq 'inspect-result') {
    Get-Content -Raw -LiteralPath $SyntheticRowPath
    exit $ChildExit
}
if ($args[1] -eq 'review-log') {
    $row = Get-Content -Raw -LiteralPath $SyntheticRowPath | ConvertFrom-Json
    if ('--for-release' -notin $args -or '--log' -notin $args -or '--result' -notin $args -or !$row.mockReport) { exit 4 }
    $row.mockReport | ConvertTo-Json -Depth 6
    exit 0
}
if ($args[1] -eq 'inspect-inputs') {
    $values = @{}
    for ($i = 2; $i -lt $args.Length; $i += 2) { $values[$args[$i]] = $args[$i + 1] }
    if ($values['--release-fixture-manifest'] -ne $PolicyManifest -or $values['--candidate'] -ne $PolicyCandidate) { exit 2 }
    @{ candidateRunId = [IO.Path]::GetFileName($values['--candidate']); candidateDigest = $values['--candidate-digest'];
       buildProvenanceSha256 = '3' * 64; fixtureSha256 = $values['--fixture-sha256']; fixtureBytes = [IO.FileInfo]::new($values['--fixture']).Length;
       retailFixtureManifestSha256 = (Get-FileHash -LiteralPath $PolicyManifest -Algorithm SHA256).Hash;
       saveReloadTargets = if ($ChildExit -eq 6) { $null } else { @{ binId = 7001; tileId = 8002 } } } | ConvertTo-Json -Compress
    exit 0
}
'fake receipt'
$SyntheticRowPath
exit $ChildExit
'@ | Set-Content -LiteralPath $fake
    $executable = [Environment]::ProcessPath
    $CandidateDigest = 'c' * 64
    $ResultsDirectory = Join-Path $root 'results with spaces'
    $resultPath = Join-Path $ResultsDirectory "$CandidateDigest/22222222222222222222222222222222/result.json"
    $Candidate = Join-Path $root 'candidate has spaces'
    $manifestPath = Join-Path $root 'approved manifest.json'
    $prefix = @('-NoProfile', '-NonInteractive', '-File', $fake, $capture, $resultPath, $manifestPath, $Candidate, '0')
    $GameDirectory = Join-Path $root 'game files'
    $RuntimeAssemblySha256 = 'a' * 64
    $CompanionDirectory = Join-Path $root 'QA bundle'
    $CompanionSha256 = 'b' * 64
    $IsolatedProfile = ''
    $inventoryConsumers = @('bin', 'side-screen', 'construction-disabled', 'construction-enabled')
    $roles = @{
        'save-current' = @{ Command = 'save-reload'; Scope = 'shared-profile-save-reload'; Scenario = 'save-load-temperature-limits'; Fixture = 'proto' }
        inventory = @{ Command = 'inspect-bin-fixture'; Scope = 'shared-profile-storage-bin'; Scenario = 'storage-bin-fixture'; Fixture = 'proto' }
    }
    $fixtures = @{ proto = @{ Path = (Join-Path $root 'fixture copy.sav'); sha256 = 'd' * 64 } }
    $approvedFixture = Join-Path $root 'approved fixture.sav'
    [IO.File]::WriteAllText($approvedFixture, 'approved fixture bytes')
    $fixtures['blueprints-delivery'] = @{
        Path = $approvedFixture; sha256 = (Get-FileHash -LiteralPath $approvedFixture -Algorithm SHA256).Hash;
        bytes = [IO.FileInfo]::new($approvedFixture).Length
    }
    @{ fixtures = @($fixtures['blueprints-delivery']) } | ConvertTo-Json | Set-Content -LiteralPath $manifestPath
    $releaseInputs = Assert-ReleaseFixturePolicy
    $saveReloadTargets = $releaseInputs.saveReloadTargets
    if ($saveReloadTargets.binId -ne 7001 -or $saveReloadTargets.tileId -ne 8002) { throw 'The verified target policy was not retained.' }
    $prefix[-1] = '6'
    Expect-Failure { Assert-ReleaseFixturePolicy; Start-Role 'save-current' @() 900 } 'valid release save reload target IDs'
    $prefix[-1] = '0'
    $approvedManifest = $manifestPath
    $approvedRow = $fixtures['blueprints-delivery']
    $manifestPath = Join-Path $root 'different manifest.json'
    $differentFixture = Join-Path $root 'different fixture.sav'
    [IO.File]::WriteAllText($differentFixture, 'different but internally consistent fixture')
    $fixtures['blueprints-delivery'] = @{
        Path = $differentFixture; sha256 = (Get-FileHash -LiteralPath $differentFixture -Algorithm SHA256).Hash;
        bytes = [IO.FileInfo]::new($differentFixture).Length
    }
    @{ fixtures = @($fixtures['blueprints-delivery']) } | ConvertTo-Json | Set-Content -LiteralPath $manifestPath
    Expect-Failure { Assert-ReleaseFixturePolicy; Start-Role 'save-current' @() 900 } 'before any player was started'
    if ((Get-Content -Raw -LiteralPath $capture | ConvertFrom-Json).Args[1] -ne 'inspect-inputs') { throw 'The rejected manifest reached a player command.' }
    $manifestPath = $approvedManifest
    $fixtures['blueprints-delivery'] = $approvedRow
    $approvedCandidate = $Candidate
    $Candidate = Join-Path $root 'different candidate'
    $approvedCandidateDigest = $CandidateDigest
    $CandidateDigest = 'a' * 64
    Expect-Failure { Assert-ReleaseFixturePolicy; Start-Role 'save-current' @() 900 } 'before any player was started'
    if ((Get-Content -Raw -LiteralPath $capture | ConvertFrom-Json).Args[1] -ne 'inspect-inputs') { throw 'The rejected candidate reached a player command.' }
    $Candidate = $approvedCandidate
    $CandidateDigest = $approvedCandidateDigest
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
    $inventory = Read-RoleResult inventory $resultPath
    if (!$inventory.Qualified -or $inventory.AttemptId -cne $row.attemptId) { throw 'Measured unavailable inventory was rejected.' }
    $row.observedLogMarkers = $false
    $row | ConvertTo-Json | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult inventory $resultPath } 'reconciled shutdown'
    $SavePhaseSeconds = 180
    $fixtures['blueprints-intervening'] = @{ Path = (Join-Path $root 'sentinel.sav'); sha256 = 'f' * 64 }
    $row.savePlan = @{
        kind = 'current'; bin = @{ id = 7001 }; tiles = @(@{ id = 8002 }); sentinelHash = $fixtures['blueprints-intervening'].sha256;
        observationSeconds = $SavePhaseSeconds; boardForSupply = $true; verifyReloadedFilter = $true; prepareRefusalPiles = $true; stageRefusalPiles = $true;
        stageRefusalProtocol = 3; holdRefusalTemperature = $true
    }
    $row.saveEvaluationVersion = 8
    $logDirectory = [IO.Directory]::CreateDirectory((Join-Path $qaRoot "attempts/$($row.attemptId)")).FullName
    $logPath = Join-Path $logDirectory 'Player.log'
    [IO.File]::WriteAllText($logPath, 'captured probe log')
    $row.sessionLog = @{ sha256 = (Get-FileHash -LiteralPath $logPath -Algorithm SHA256).Hash.ToLowerInvariant() }
    $row.status = 'inconclusive'
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath } 'reconciled shutdown'
    $actual = Start-Role 'save-current' @('--fixture-kind', 'current', '--verify-reloaded-filter', '--prepare-refusal-piles', '--stage-refusal-piles', '--hold-refusal-temperature') 900
    if ($actual.Qualified -or $actual.Path -ne $resultPath -or $actual.Log -ne $logPath) {
        throw 'A completed inconclusive role was discarded or accepted as release proof.'
    }
    $row.saveEvaluationVersion = 7
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath 4 } 'Unexpected save/reload controls'
    $row.savePlan.Remove('holdRefusalTemperature')
    $row.savePlan.stageRefusalProtocol = 2
    $row.saveEvaluationVersion = 6
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath 4 } 'Unexpected save/reload controls'
    $row.savePlan.Remove('stageRefusalProtocol')
    $row.saveEvaluationVersion = 5
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath 4 } 'Unexpected save/reload controls'
    $row.saveEvaluationVersion = 4
    $row.savePlan.Remove('stageRefusalPiles')
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath 4 } 'Unexpected save/reload controls'
    $row.status = 'passed'
    $row.observedLogMarkers = $true
    $prefix[-1] = '0'
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    if (!(Read-RoleResult 'save-current' $resultPath).Qualified) { throw 'A qualifying historical version 4 save could not be resumed.' }
    $prefix[-1] = '4'
    $row.status = 'failed'
    $row.buildProvenanceSha256 = '3' * 64
    $row.gameExitCode = -1073741819
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath } 'reconciled shutdown'
    $row.mockReport = @{
        status = 'passed'; candidateDigest = $CandidateDigest; attemptId = $row.attemptId; content = $row.sessionLog
        shutdownException = @{ issue = 'UUM-146676'; eventRecordId = 123; gameExitCode = $row.gameExitCode; scenarioStatus = 'passed' }
    }
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    if (!(Read-RoleResult 'save-current' $resultPath).Qualified) { throw 'Verified shutdown attribution could not be resumed.' }
    $row.mockReport.attemptId = '9' * 32
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath } 'reconciled shutdown'
    $row.mockReport.attemptId = $row.attemptId
    $row.mockReport.shutdownException.scenarioStatus = 'unavailable'
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult 'save-current' $resultPath } 'reconciled shutdown'
    if (!(Read-RoleResult inventory $resultPath 4).Qualified) { throw 'Verified inventory could not be used as a prerequisite.' }
    $row.buildProvenanceSha256 = '4' * 64
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult inventory $resultPath } 'reconciled shutdown'
    $row.buildProvenanceSha256 = '3' * 64
    $row.observersDetached = $false
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Read-RoleResult inventory $resultPath 4 } 'reconciled shutdown'
    $row.observersDetached = $true
    $row.Remove('mockReport')
    $row.gameExitCode = 0
    $row.status = 'inconclusive'
    $row.observedLogMarkers = $false
    $row.saveEvaluationVersion = 8
    $row.savePlan.stageRefusalPiles = $true
    $row.savePlan.stageRefusalProtocol = 3
    $row.savePlan.holdRefusalTemperature = $true
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    & {
        $processRunner = ${function:Invoke-Pipeline}
        function Invoke-Pipeline([string[]] $ArgumentList) {
            $run = & $processRunner $ArgumentList
            if ($ArgumentList[1] -eq 'inspect-result') { [IO.File]::WriteAllText($optionsPath, 'operator file') }
            return $run
        }
        Expect-Failure { Start-Role 'save-current' @() 900 } 'Construction options already exist'
    }
    if ([IO.File]::ReadAllText($optionsPath) -cne 'operator file') { throw 'An unexpected options file was changed.' }
    [IO.File]::Delete($optionsPath)
    $row.operatorRecoveryRequired = $true
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Start-Role 'save-current' @() 900 } 'reconciled shutdown'
    $row.operatorRecoveryRequired = $false
    $row.observersDetached = $null
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Start-Role 'save-current' @() 900 } 'reconciled shutdown'
    $row.observersDetached = $true
    $row.status = 'failed'
    $row | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $resultPath
    Expect-Failure { Start-Role 'save-current' @() 900 } 'reconciled shutdown'
    $prefix[-1] = '0'
    function Read-RoleResult([string] $Role, [string] $Path, [Nullable[int]] $LaunchExitCode) {
        return @{ Path = (Get-ResultPath $Path); Qualified = $true }
    }
    $actual = Start-Role 'save-current' @('--fixture-kind', 'current', '--verify-reloaded-filter', '--prepare-refusal-piles', '--stage-refusal-piles', '--hold-refusal-temperature') 900
    $observed = Get-Content -Raw -LiteralPath $capture | ConvertFrom-Json -AsHashtable
    $expected = @('test-in-game', 'save-reload', '--candidate', $Candidate, '--candidate-digest', $CandidateDigest,
        '--fixture', $fixtures.proto.Path, '--fixture-sha256', $fixtures.proto.sha256, '--game-directory', $GameDirectory,
        '--runtime-assembly-sha256', $RuntimeAssemblySha256, '--companion-directory', $CompanionDirectory,
        '--companion-sha256', $CompanionSha256, '--results-directory', $ResultsDirectory,
        '--launch-mode', 'unattended', '--timeout-seconds', '900', '--shared-profile-save-reload',
        '--fixture-kind', 'current', '--verify-reloaded-filter', '--prepare-refusal-piles', '--stage-refusal-piles', '--hold-refusal-temperature')
    if ($actual.Path -ne [IO.Path]::GetFullPath($resultPath) -or ($observed.Args -join [char]10) -cne ($expected -join [char]10) -or
        $observed.Cert -cne 'false' -or $observed.PathGuard -cne '0') { throw 'Child argv, path or process-only environment differs.' }
    Expect-Failure { Get-ResultPath (Join-Path $root 'unrelated/22222222222222222222222222222222/result.json') } 'outside'
    $prefix[-1] = '2'
    Expect-Failure { Start-Role 'save-current' @() 900 } 'pipeline exit 2'

    # Exercise the driver's actual locked suite with synthetic role results. Its
    # preflight remains outside this probe, so all profile access stays in $root.
    $suiteStatement = $ast.EndBlock.Statements[-1]
    if ($suiteStatement -isnot [System.Management.Automation.Language.TryStatementAst] -or
        $suiteStatement.Finally.Extent.Text -notlike '*$suiteLock.Dispose()*') { throw 'Cannot locate the locked qualification suite.' }
    $suite = [scriptblock]::Create($suiteStatement.Extent.Text)
    $TimeoutSeconds = 300
    $SaveTimeoutSeconds = 900
    $PrivateOutput = Join-Path $root 'private proof'
    $roleNames = @('save-current', 'save-legacy', 'inventory', 'bin', 'side-screen', 'construction-disabled', 'construction-enabled')
    $roles = [ordered]@{}
    foreach ($role in $roleNames) { $roles[$role] = @{} }
    $probe = @{ Started = [Collections.Generic.List[string]]::new(); Records = @{}; Inconclusive = 'save-current'; Proofs = 0 }
    function Start-Role([string] $Role, [string[]] $Controls, [int] $Seconds) {
        $probe.Started.Add($Role)
        if ($Role -like 'save-*' -and (@('--hold-refusal-temperature','--stage-refusal-piles','--prepare-refusal-piles','--verify-reloaded-filter','--prepare-rocket-supply') |
            Where-Object { $_ -cnotin $Controls })) { throw "Missing separate-parcel authorization for $Role." }
        if ($Role -like 'save-*' -and ($Controls[[Array]::IndexOf($Controls, '--bin-id') + 1] -cne '7001' -or
            $Controls[[Array]::IndexOf($Controls, '--tile-id') + 1] -cne '8002')) { throw "Incorrect verified targets for $Role." }
        if ($Role -in $inventoryConsumers -and ($Controls[0] -cne '--inventory-result' -or
            $Controls[1] -cne $roleResults['inventory'].Path)) { throw "Incorrect inventory for $Role." }
        if ($Role -ceq 'construction-enabled' -and !(Test-Path -LiteralPath $optionsPath -PathType Leaf)) {
            throw 'The enabled construction arm ran without temporary options.'
        }
        $path = Join-Path $root ([guid]::NewGuid().ToString('N') + '.json')
        [IO.File]::WriteAllText($path, $Role)
        $comparison = if ($Role -like 'construction-*') { $Controls[[Array]::IndexOf($Controls, '--comparison-id') + 1] } else { $null }
        $record = @{ Path = $path; Qualified = $Role -cne $probe.Inconclusive; ComparisonId = $comparison;
            Sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash; Log = $path + '.log' }
        $probe.Records[$path] = $record
        return $record
    }
    function Read-RoleResult([string] $Role, [string] $Path) {
        if ([IO.File]::ReadAllText($Path) -cne $Role -or !$probe.Records[$Path].Qualified) { throw 'Unexpected resumed evidence.' }
        return $probe.Records[$Path]
    }
    function Invoke-Pipeline([string[]] $ArgumentList) {
        if ($ArgumentList[1] -cne 'qualify-release') { throw 'Unexpected suite command.' }
        $probe.Proofs++
        $manifest = Join-Path $PrivateOutput 'release-gameplay-evidence.json'
        [IO.Directory]::CreateDirectory($PrivateOutput) | Out-Null
        [IO.File]::WriteAllText($manifest, '{}')
        return @{ Code = 0; Output = (@{ manifest = $manifest } | ConvertTo-Json -Compress) }
    }
    $ResumeResults = @{}
    $OnlyRoles = $null
    $selectedRoles = @(Get-QualificationRoles $OnlyRoles)
    $roleResults = [ordered]@{}
    $suiteLock = [IO.MemoryStream]::new()
    $standardError = [Console]::Error
    $capturedError = [IO.StringWriter]::new()
    try {
        [Console]::SetError($capturedError)
        Expect-Failure { & $suite } 'Retry the inconclusive roles: save-current'
        $report = $capturedError.ToString()
    } finally { [Console]::SetError($standardError); $capturedError.Dispose() }
    if (($probe.Started -join ',') -cne ($roleNames -join ',') -or $probe.Proofs -ne 0 -or
        (Test-Path -LiteralPath $PrivateOutput) -or $report.Contains('Reusable save-current result')) {
        throw 'An inconclusive save stopped an independent role or counted as release proof.'
    }
    foreach ($role in $roleNames | Select-Object -Skip 1) {
        $path = $roleResults[$role].Path
        if (!$report.Contains("Reusable $role result: $path")) { throw "Missing reusable result for $role." }
        $ResumeResults[$role] = $path
    }
    $probe.Started.Clear()
    $probe.Inconclusive = ''
    $roleResults = [ordered]@{}
    $suiteLock = [IO.MemoryStream]::new()
    $proof = & $suite | ConvertFrom-Json -AsHashtable
    if (($probe.Started -join ',') -cne 'save-current' -or $probe.Proofs -ne 1 -or $proof.Results.Count -ne 7) {
        throw 'The retry did not reuse the six qualified roles and assemble the complete proof.'
    }
    $probe.Started.Clear()
    $probe.Inconclusive = 'inventory'
    $ResumeResults = @{}
    $roleResults = [ordered]@{}
    $suiteLock = [IO.MemoryStream]::new()
    Expect-Failure { & $suite } 'require a qualified inventory'
    if (($probe.Started -join ',') -cne 'save-current,save-legacy,inventory' -or $probe.Proofs -ne 1) {
        throw 'An unqualified inventory was supplied to a dependent role or the proof command.'
    }
    $probe.Started.Clear()
    $probe.Inconclusive = 'construction-enabled'
    $roleResults = [ordered]@{}
    $suiteLock = [IO.MemoryStream]::new()
    Expect-Failure { & $suite } 'Retry the inconclusive roles: construction-enabled'
    if ($probe.Proofs -ne 1 -or (Test-Path -LiteralPath $optionsPath)) {
        throw 'An inconclusive enabled arm left owned options or produced release proof.'
    }

    $probe.Inconclusive = ''
    $probe.Started.Clear()
    $PrivateOutput = Join-Path $root 'focused run must leave this absent'
    $inventoryPath = $roleResults['inventory'].Path
    $ResumeResults = @{ inventory = $inventoryPath }
    $OnlyRoles = @('construction-enabled', 'construction-disabled')
    $selectedRoles = @(Get-QualificationRoles $OnlyRoles)
    $roleResults = [ordered]@{}
    $suiteLock = [IO.MemoryStream]::new()
    $focused = & $suite | ConvertFrom-Json -AsHashtable
    if (($probe.Started -join ',') -cne 'construction-disabled,construction-enabled' -or
        ($focused.SelectedRoles -join ',') -cne 'inventory,construction-disabled,construction-enabled' -or
        ($focused.Results.Keys -join ',') -cne ($focused.SelectedRoles -join ',') -or $focused.Results.inventory -cne $inventoryPath -or
        $roleResults['construction-disabled'].ComparisonId -cne $roleResults['construction-enabled'].ComparisonId -or
        $focused.Logs.Count -ne 2 -or $focused.BundleManifest -or $focused.Qualification -or $probe.Proofs -ne 1 -or
        (Test-Path -LiteralPath $PrivateOutput) -or (Test-Path -LiteralPath $optionsPath)) {
        throw 'Focused construction failed to reuse the inventory, run its paired arms, or withhold release proof.'
    }

    $AllowTemporaryConstructionOptions = $false
    $OnlyRoles = @('construction-enabled')
    Expect-Failure { Get-QualificationRoles $OnlyRoles } 'requires -AllowTemporaryConstructionOptions'
    $ResumeResults['construction-enabled'] = $focused.Results['construction-enabled']
    $selectedRoles = @(Get-QualificationRoles $OnlyRoles)
    $roleResults = [ordered]@{}
    $probe.Started.Clear()
    $suiteLock = [IO.MemoryStream]::new()
    $reused = & $suite | ConvertFrom-Json -AsHashtable
    if ($probe.Started.Count -ne 0 -or $reused.Results.Count -ne 2 -or $probe.Proofs -ne 1) {
        throw 'Focused reuse of the enabled arm launched a role or created proof.'
    }
    $ResumeResults.Remove('inventory')
    Expect-Failure { Get-QualificationRoles $OnlyRoles } 'also requires the matching inventory'
    Expect-Failure { Get-QualificationRoles @('save-legacy') } 'outside the selection'
    $ResumeResults = @{}
    Expect-Failure { Get-QualificationRoles @('unknown') } 'Unknown qualification role'
    foreach ($case in @(
        @{ Role = 'construction-disabled'; Expected = 'inventory,construction-disabled' }
        @{ Role = 'save-legacy'; Expected = 'save-legacy' }
    )) {
        $OnlyRoles = @($case.Role)
        $selectedRoles = @(Get-QualificationRoles $OnlyRoles)
        $probe.Started.Clear()
        $roleResults = [ordered]@{}
        $suiteLock = [IO.MemoryStream]::new()
        $focused = & $suite | ConvertFrom-Json -AsHashtable
        if (($probe.Started -join ',') -cne $case.Expected -or ($focused.Results.Keys -join ',') -cne $case.Expected -or
            $focused.BundleManifest -or $probe.Proofs -ne 1) { throw "Incorrect focused run for $($case.Role)." }
    }
    'Driver role selection, continuation, resume, proof gating, process arguments, profile lock and options custody passed without launching ONI.'
} finally {
    if ((Get-OrdinaryPath $root) -eq $root -and [IO.Directory]::Exists($root)) { [IO.Directory]::Delete($root, $true) }
}
