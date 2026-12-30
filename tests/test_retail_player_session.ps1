[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $CompanionAssembly,
    [Parameter(Mandatory)] [string] $ManagedDirectory,
    [Parameter(Mandatory)] [string] $EvidenceDirectory
)

# Run with PowerShell 7 on Windows. Inspect the actual retail Mono assembly:
# a test on the host CLR alone cannot detect its constant-zero session getter.
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This test exercises Windows session identity.' }
$systemFile = [IO.File]::OpenRead((Join-Path $ManagedDirectory 'System.dll'))
$companionFile = [IO.File]::OpenRead((Resolve-Path -LiteralPath $CompanionAssembly).Path)
try {
    $systemPE = [Reflection.PortableExecutable.PEReader]::new($systemFile)
    $system = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($systemPE)
    $getter = foreach ($handle in $system.TypeDefinitions) {
        $type = $system.GetTypeDefinition($handle)
        if ($system.GetString($type.Name) -ne 'Process' -or $system.GetString($type.Namespace) -ne 'System.Diagnostics') { continue }
        foreach ($id in $type.GetMethods()) {
            $method = $system.GetMethodDefinition($id)
            if ($system.GetString($method.Name) -eq 'get_SessionId') {
                [Reflection.Metadata.PEReaderExtensions]::GetMethodBody($systemPE, $method.RelativeVirtualAddress)
            }
        }
    }
    if ($null -eq $getter) { throw 'The supplied retail System.dll has no Process.SessionId getter.' }
    $stub = [Convert]::ToHexString($getter.GetILBytes()) -eq '162A' # ldc.i4.0; ret
    $companionPE = [Reflection.PortableExecutable.PEReader]::new($companionFile)
    $metadata = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($companionPE)
    foreach ($handle in $metadata.MemberReferences) {
        $member = $metadata.GetMemberReference($handle)
        if (!$stub -or $metadata.GetString($member.Name) -ne 'get_SessionId' -or $member.Parent.Kind -ne 'TypeReference') { continue }
        $parent = $metadata.GetTypeReference([Reflection.Metadata.TypeReferenceHandle] $member.Parent)
        if ($metadata.GetString($parent.Name) -eq 'Process' -and $metadata.GetString($parent.Namespace) -eq 'System.Diagnostics') {
            throw 'The compiled companion calls the constant-zero retail Process.SessionId getter.'
        }
    }
} finally {
    $systemFile.Dispose()
    $companionFile.Dispose()
}

$root = [IO.Path]::GetFullPath($EvidenceDirectory)
if ([IO.Directory]::Exists($root)) { throw 'Select a fresh fixture directory.' }
$folder = [IO.Directory]::CreateDirectory([IO.Path]::Combine($root, 'MaksymShostak', 'OniPlayerTests'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
# Exercise the compiled frame gate without loading Unity or starting a player.
$frameType = $assembly.GetType('OniPlayerTests.WorkshopFrame', $true)
$pixels = $frameType.GetMethod('Pixels', [Reflection.BindingFlags]'Static,NonPublic')
$sample = $frameType.GetMethod('Sample', [Reflection.BindingFlags]'Instance,NonPublic')
$same = $frameType.GetMethod('RequireSame', [Reflection.BindingFlags]'Instance,NonPublic')
$pendingLayout = $assembly.GetType('OniPlayerTests.WorkshopLayoutPending', $true)
function Assert-FrameRejected([scriptblock] $operation, [type] $expected = [InvalidOperationException]) {
    try { & $operation }
    catch {
        if ($_.Exception.GetBaseException().GetType() -eq $expected) { return }
        throw
    }
    throw 'Invalid Workshop frame was accepted.'
}
$crop = $pixels.Invoke($null, @([float]10.2, [float]4.7, [float]81.9, [float]19.1, 100, 60))
if ($crop.Item1 -ne 10 -or $crop.Item2 -ne 40 -or $crop.Item3 -ne 72 -or $crop.Item4 -ne 16) {
    throw 'Crop must enclose each field in top-left client coordinates.'
}
foreach ($bounds in @(-0.2, 1, 50, 5), @(10, 4, 50, 60.2), @(10, 4, 10, 5)) {
    Assert-FrameRejected { $pixels.Invoke($null, @([float]$bounds[0], [float]$bounds[1], [float]$bounds[2], [float]$bounds[3], 100, 60)) } $pendingLayout
}
Assert-FrameRejected { $pixels.Invoke($null, @([float]::NaN, [float]4, [float]30, [float]5, 100, 60)) }
$early = [Activator]::CreateInstance($frameType, $true)
Assert-FrameRejected { $same.Invoke($early, @('ready')) }
$hold = [Activator]::CreateInstance($frameType, $true)
if ($sample.Invoke($hold, @(10, 'moving')) -or $sample.Invoke($hold, @(11, 'ready')) -or
    $sample.Invoke($hold, @(11, 'ready')) -or !$sample.Invoke($hold, @(12, 'ready'))) {
    throw 'Stable facts must span a completed render.'
}
$same.Invoke($hold, @('ready'))
Assert-FrameRejected { $same.Invoke($hold, @('different')) }
Assert-FrameRejected { $same.Invoke($hold, @('ready')) }
Assert-FrameRejected { $sample.Invoke($hold, @(13, 'ready')) }

# An unready render breaks continuity even if the next complete facts match the last valid view.
$settling = [Activator]::CreateInstance($frameType, $true)
if ($sample.Invoke($settling, @(10, 'ready')) -or $sample.Invoke($settling, @(11, $null)) -or
    $sample.Invoke($settling, @(12, 'ready')) -or !$sample.Invoke($settling, @(13, 'ready'))) {
    throw 'The hold must start only on the second ready render after layout settles.'
}
Assert-FrameRejected { $sample.Invoke($settling, @(14, $null)) }
Assert-FrameRejected { $same.Invoke($settling, @('ready')) }
$waiting = [Activator]::CreateInstance($frameType, $true)
if ($sample.Invoke($waiting, @(10, $null)) -or $sample.Invoke($waiting, @(11, $null))) {
    throw 'Two unfinished layouts cannot establish a hold.'
}
Assert-FrameRejected { $sample.Invoke($waiting, @(10, 'ready')) }

$range = $frameType.GetMethod('RequireRange', [Reflection.BindingFlags]'Static,NonPublic')
$textClaim = $frameType.GetMethod('RequireText', [Reflection.BindingFlags]'Static,NonPublic')
$range.Invoke($null, @($false, 243, 293, '-30', '20', $false))
$range.Invoke($null, @($true, 223, 278, '-50', '5', $false))
Assert-FrameRejected { $range.Invoke($null, @($true, 243, 293, '-50', '5', $false)) }
Assert-FrameRejected { $range.Invoke($null, @($true, 223, 278, '-30', '20', $false)) }
$range.Invoke($null, @($false, 243, 298, '-30', '25', $true))
$range.Invoke($null, @($true, 223, 293, '-50', '20', $true))
Assert-FrameRejected { $range.Invoke($null, @($false, 243, 297, '-30', '24', $true)) }
Assert-FrameRejected { $range.Invoke($null, @($true, 223, 278, '-50', '5', $true)) }
$textClaim.Invoke($null, @("5`u{200B}", '5'))
Assert-FrameRejected { $textClaim.Invoke($null, @('Below', 'At least')) }
Assert-FrameRejected { $textClaim.Invoke($null, @('20', '5')) }

# Exercise the compiled collector's raw DLL decision before any file paths or hashes are read.
$inventoryType = $assembly.GetType('OniPlayerTests.MediaModuleInventory', $true)
$productDll = [Reflection.Emit.AssemblyBuilder]::DefineDynamicAssembly(
    [Reflection.AssemblyName]::new('DeliveryTemperatureLimit'), [Reflection.Emit.AssemblyBuilderAccess]::Run)
$otherReporter = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($assembly.Location))
if ([object]::ReferenceEquals($assembly, $otherReporter) -or $assembly.FullName -cne $otherReporter.FullName) {
    throw 'The substitute reporter must be a distinct instance of the same assembly.'
}
foreach ($trial in 'pair', 'disabled-loaded', 'disabled-empty', 'disabled-absent', 'disabled-product',
    'extra-product', 'extra-companion', 'duplicate-dll', 'duplicate-mod', 'missing-mod',
    'missing-dll', 'wrong-product', 'wrong-reporter', 'nonlocal-product', 'nonlocal-companion') {
    $inventory = [Activator]::CreateInstance($inventoryType, $true)
    $productDlls = @($productDll)
    $companionDlls = @($assembly)
    switch ($trial) {
        'extra-product' { $productDlls += [string].Assembly }
        'extra-companion' { $companionDlls += [string].Assembly }
        'duplicate-dll' { $productDlls += $productDll }
        'missing-dll' { $productDlls = @() }
        'wrong-product' { $productDlls = @($assembly) }
        'wrong-reporter' { $companionDlls = @($otherReporter) }
    }
    $inventory.Observe($trial -ne 'disabled-product', 'MaksymShostak.DeliveryTemperatureLimit', $trial -ne 'nonlocal-product', $productDlls)
    if ($trial -eq 'duplicate-mod') { $inventory.Observe($true, 'MaksymShostak.DeliveryTemperatureLimit', $true, $productDlls) }
    if ($trial -ne 'missing-mod') { $inventory.Observe($true, 'MaksymShostak.OniPlayerTests', $trial -ne 'nonlocal-companion', $companionDlls) }
    # A complete Local pair must remain eligible only if the inactive entry has no loaded code.
    switch ($trial) {
        'disabled-loaded' { $inventory.Observe($false, 'Other.Mod', $false, @([string].Assembly)) }
        'disabled-empty' { $inventory.Observe($false, 'Other.Mod', $false, @()) }
        'disabled-absent' { $inventory.Observe($false, 'Other.Mod', $false, $null) }
    }
    if ($inventory.Eligible -ne ($trial -in 'pair', 'disabled-empty', 'disabled-absent')) { throw "Unexpected media module decision for $trial." }
}
$shutdownType = $assembly.GetType('OniPlayerTests.MediaShutdown', $true)
foreach ($trial in 'completed', 'veto', 'pending', 'faulted', 'cancelled', 'expired', 'late', 'unsolicited') {
    $shutdown = [Activator]::CreateInstance($shutdownType, $true)
    if (!$shutdown.ContinueUpdate()) { throw 'A normal rehearsal update was refused.' }
    $write = [Threading.Tasks.TaskCompletionSource[bool]]::new()
    if ($trial -eq 'faulted') { $write.SetException([IO.IOException]::new('Lost pipe')) }
    elseif ($trial -eq 'cancelled') { $write.SetCanceled() }
    elseif ($trial -ne 'pending') { $write.SetResult($true) }
    if ($trial -ne 'unsolicited' -and !$shutdown.Request($write.Task)) { throw 'First quit request refused.' }
    if ($trial -eq 'veto' -and ($shutdown.ContinueUpdate() -or $shutdown.Request($write.Task))) {
        throw 'Continued gameplay after a veto allowed another automatic quit.'
    }
    # A frozen clock and a real unfinished Task distinguish Wait returning false from deadline expiry.
    $deadline = [DateTime]::UtcNow
    $times = [Collections.Generic.Queue[DateTime]]::new()
    if ($trial -eq 'expired') { $times.Enqueue($deadline) } else { $times.Enqueue($deadline.AddMilliseconds(-1)) }
    if ($trial -eq 'late') { $times.Enqueue($deadline) } else { $times.Enqueue($deadline.AddMilliseconds(-1)) }
    $clock = [Func[DateTime]] { $times.Dequeue() }
    if ($shutdown.TryComplete($deadline, $clock) -ne ($trial -eq 'completed')) {
        throw "Unexpected media quit outcome for $trial."
    }
    if ($trial -eq 'pending') { $write.SetResult($true) }
    if ($shutdown.TryComplete($deadline, [Func[DateTime]] { $deadline.AddSeconds(-1) })) {
        throw "A late or repeated quit gained credit for $trial."
    }
}
$displayType = $assembly.GetType('OniPlayerTests.MediaDisplay', $true)
foreach ($mode in 'Windowed', 'FullScreenWindow', 'ExclusiveFullScreen', 'MaximizedWindow') {
    if ($displayType::IsWindowed($mode, 'Direct3D11', $false) -ne ($mode -eq 'Windowed')) {
        throw "Unexpected media display decision for $mode."
    }
}
if ($displayType::IsWindowed('Windowed', 'Null', $false) -or $displayType::IsWindowed('Windowed', 'Direct3D11', $true)) {
    throw 'Headless or batch graphics were accepted as a windowed media player.'
}
$proofType = $assembly.GetType('OniPlayerTests.MediaLoadProof', $true)
$loader = [object]::new()
$copyPath = 'attempt\colony.sav'
if (!$proofType::PinnedProbe($copyPath, $copyPath, [IO.FileMode]::Open, $loader, $loader) -or
    $proofType::PinnedProbe($copyPath, 'other\colony.sav', [IO.FileMode]::Open, $loader, $loader) -or
    $proofType::PinnedProbe($copyPath, $copyPath, [IO.FileMode]::OpenOrCreate, $loader, $loader) -or
    $proofType::PinnedProbe($copyPath, $copyPath, [IO.FileMode]::Open, $loader, [object]::new()) -or
    $proofType::PinnedProbe($copyPath, $copyPath, [IO.FileMode]::Open, $null, $null)) {
    throw 'The read-only media probe must match the pinned path, open mode and bound loader.'
}
# A balanced initialization dialog interrupts the clean frame, even between samples.
$proof = [Activator]::CreateInstance($proofType, $true)
$owner = [object]::new()
$proof.Read($true)
$proof.Complete($true)
if ($proof.EndLoadFrame(10, $true)) { throw 'The initialization frame armed the hold.' }
$proof.ObserveTransition()
$proof.ObserveTransition()
if ($proof.EndLoadFrame(11, $true) -or !$proof.EndLoadFrame(12, $true)) {
    throw 'Expected a full clean frame after the balanced load dialog.'
}
$proof.WatchPause($owner)
if (!$proof.HoldsPause($owner)) { throw 'The settled load pause was refused.' }
$proof.ObserveTransition()
$proof.ObserveTransition()
if ($proof.Loaded -or $proof.EndLoadFrame(13, $true) -or $proof.EndLoadFrame(14, $true)) {
    throw 'A balanced dialog after arming must permanently refuse the hold.'
}
# Only delivery may release/reacquire the same single pause twice, synchronously.
foreach ($trial in 'complete', 'legacy', 'nested', 'modal', 'foreign', 'wrong-direction', 'missing',
                    'bad-count', 'double-start', 'third', 'late') {
    $proof = [Activator]::CreateInstance($proofType, $true)
    $owner = [object]::new()
    $proof.Read($true)
    $proof.Complete($true)
    $proof.WatchPause($owner, ($trial -ne 'legacy'))
    if ($trial -eq 'legacy') {
        if (!$proof.CanQuit($owner) -or $proof.Expect($owner, $true, 1) -or $proof.Loaded) {
            throw 'Legacy media gained permission to run.'
        }
        continue
    }
    foreach ($run in 1, 2) {
        $heldStep = if ($run -eq 1) { 7 } else { 15 }
        if (!$proof.CanSettleQuit($owner, $heldStep) -or $proof.CanSettleQuit([object]::new(), $heldStep) -or
            $proof.CanSettleQuit($owner, 19) -or $proof.CanSettleQuit($owner, 14)) {
            throw "Unexpected early quit decision before haul $run."
        }
        if ($proof.CanQuit($owner) -or !$proof.Expect($owner, $true, 1)) { throw "Invalid haul start for $trial." }
        if ($proof.CanSettleQuit($owner, $heldStep)) { throw 'Quit accepted during a pending transition.' }
        if ($trial -ne 'missing') {
            $source = if ($trial -eq 'foreign') { [object]::new() } else { $owner }
            $proof.ObserveOwned($source, ($trial -ne 'wrong-direction'), 1)
        }
        if ($trial -eq 'nested') { $proof.ObserveOwned($owner, $true, 1) }
        if ($trial -eq 'modal') { $proof.ObserveTransition() }
        if (!$proof.Confirm($owner, [int]($trial -eq 'bad-count'))) { break }
        if (!$proof.Hauling -or $proof.HaulRuns -ne $run -or $proof.CanQuit($owner)) { throw "Invalid haul for $trial." }
        if ($proof.CanSettleQuit($owner, 15)) { throw 'Quit accepted during an active haul.' }
        if ($trial -eq 'double-start') { [void]$proof.Expect($owner, $true, 0); break }
        if (!$proof.Expect($owner, $false, 0)) { throw "Pause refused for $trial." }
        $proof.ObserveOwned($owner, $false, 0)
        if (!$proof.Confirm($owner, 1) -or !$proof.HoldsPause($owner)) { throw "Pause lost for $trial." }
    }
    if ($trial -eq 'third') { [void]$proof.Expect($owner, $true, 1) }
    if ($trial -eq 'late') { $proof.ObserveTransition() }
    if ($proof.Loaded -ne ($trial -eq 'complete') -or $proof.CanQuit($owner) -ne ($trial -eq 'complete') -or
        $proof.CanSettleQuit($owner, 19) -ne ($trial -eq 'complete') -or $proof.CanSettleQuit($owner, 15)) {
        throw "Unexpected delivery pause proof for $trial."
    }
}
# Deliver the final reply and go straight to native quit, with no Update or clock change.
# Both transient pairs restore the sampled state before the final pause proof is read.
foreach ($trial in 'unchanged', 'release-reacquire', 'modal-open-close', 'replacement-owner') {
    $proof = [Activator]::CreateInstance($proofType, $true)
    $shutdown = [Activator]::CreateInstance($shutdownType, $true)
    $owner = [object]::new()
    $proof.Read($true)
    $proof.Complete($true)
    $proof.ObserveTransition() # Native load pause before the hold starts.
    $proof.WatchPause($owner)
    if (!$proof.HoldsPause($owner) -or !$shutdown.Request([Threading.Tasks.Task]::CompletedTask)) {
        throw "Failed to establish the held scene for $trial."
    }
    $count = 1
    $modal = $false
    switch ($trial) {
        'release-reacquire' {
            $proof.ObserveTransition()
            $count--
            $proof.ObserveTransition()
            $count++
        }
        'modal-open-close' {
            $proof.ObserveTransition()
            $modal = $true
            $proof.ObserveTransition()
            $modal = $false
        }
        'replacement-owner' { $owner = [object]::new() }
    }
    $now = [DateTime]::UtcNow
    if ($count -ne 1 -or $modal -or !$shutdown.TryComplete($now.AddSeconds(1), [Func[DateTime]] { $now })) {
        throw "Invalid native quit control for $trial."
    }
    if ($proof.HoldsPause($owner) -ne ($trial -eq 'unchanged')) { throw "Unexpected quit pause proof for $trial." }
}
foreach ($trial in 'held', 'rejected-read', 'missing-read', 'repeated-read', 'fallback', 'transient-drift', 'late-save') {
    $proof = [Activator]::CreateInstance($proofType, $true)
    if ($trial -ne 'missing-read') { $proof.Read($trial -ne 'rejected-read') }
    if ($trial -eq 'repeated-read') { $proof.Read($true) }
    if ($trial -eq 'fallback') { $proof.Refuse() }
    $proof.Complete($true)
    if ($trial -eq 'transient-drift') { $proof.Refuse() }
    if ($trial -eq 'late-save') {
        if (!$proof.Loaded) { throw 'Expected a successful native read before the save attempt.' }
        $proof.Refuse()
    }
    if ($proof.Loaded -ne ($trial -eq 'held')) { throw "Unexpected media load proof for $trial." }
}
$read = $assembly.GetType('OniPlayerTests.RunPermit', $true).GetMethod('Read', [Reflection.BindingFlags]'Static,NonPublic')
$process = [Diagnostics.Process]::GetCurrentProcess()
try {
    # A live owner from another session isolates the runner check: the player session and the owner's
    # PID and start time all match the record, so only the independent owner-session lookup can refuse it.
    # Win32_Process supplies creation time without opening a service process for synchronization.
    # Ordinary interactive accounts may lack that additional right on every other session.
    $session = $process.SessionId
    $foreign = Get-CimInstance Win32_Process -Filter "SessionId <> $session" -Property ProcessId,SessionId,CreationDate |
        Where-Object { $_.ProcessId -gt 0 -and $_.CreationDate.Year -gt 1970 } | Select-Object -First 1
    if ($null -eq $foreign) { throw 'The owner-session control requires a readable live process in another Windows session.' }
    foreach ($trial in 'matched', 'wrong-session', 'wrong-start', 'wrong-owner-session', 'bin-inventory', 'bin-with-smoke-approval',
        'two-bin', 'two-bin-with-one-bin-approval', 'extra-placement-in-one-bin', 'ordinary-tile', 'tile-with-bin-approval',
        'tile-flag-in-bin', 'tile-with-extra-bin', 'reduced-cold-tile', 'reduced-cold-in-bin', 'growing-cold-control',
        'construction', 'construction-with-bin-scope', 'construction-with-bin-plan', 'side-screen', 'side-screen-with-bin-scope', 'side-screen-placement',
        'save-reload', 'save-with-bin-scope', 'save-with-same-colony', 'save-filter', 'save-filter-without-boarding',
        'save-piles-without-filter', 'save-filter-string', 'save-piles', 'save-staged', 'save-staged-without-prepare', 'save-staged-string',
        'save-staged-without-protocol', 'save-staged-unknown-protocol', 'save-protocol-without-staged',
        'save-hold', 'save-hold-without-staged', 'save-hold-string',
        'support', 'support-with-smoke-scope', 'support-with-save-plan',
        'batch-isolated','batch-shared','batch-ui','batch-invalid') {
        $record = @{
            schemaVersion = 1; state = 'armed'; attemptId = [Guid]::NewGuid().ToString('N'); nonce = ('a' * 64)
            hostProcessId = $process.Id; sessionId = $session; profileScope = 'shared-profile-smoke'
            hostStartedMs = [DateTimeOffset]::new($process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()
            deadlineUtc = [DateTime]::UtcNow.AddMinutes(1).ToString('O')
        }
        if ($trial -eq 'wrong-session') { $record.sessionId++ }
        if ($trial -eq 'wrong-start') { $record.hostStartedMs-- }
        if ($trial -in 'bin-inventory', 'bin-with-smoke-approval') { $record.scenario = 'storage-bin-fixture' }
        if ($trial -eq 'bin-inventory') { $record.profileScope = 'shared-profile-storage-bin' }
        if ($trial -like 'save-*') {
            $record.scenario = 'save-load-temperature-limits'
            $record.profileScope = if ($trial -eq 'save-with-bin-scope') { 'shared-profile-storage-bin' } else { 'shared-profile-save-reload' }
            $sentinel = if ($trial -eq 'save-with-same-colony') { 'a' * 64 } else { 'b' * 64 }
            $record.savePlan = @{ kind='legacy'; historyProtocol=2; sourceBuild=679336; sourceHash=('f' * 64); colony=('a' * 64); sentinelColony=$sentinel; sentinelHash=('c' * 64);
                bin=@{id=10;x=11;y=12;stored=$true;lowK=0;highK=303}; tiles=@(@{id=11;x=21;y=22;stored=$false;lowK=$null;highK=$null}); observationSeconds=45 }
        }
        if ($trial -in 'save-filter','save-piles','save-filter-without-boarding','save-piles-without-filter','save-filter-string',
            'save-staged','save-staged-without-prepare','save-staged-string','save-staged-without-protocol','save-staged-unknown-protocol',
            'save-protocol-without-staged','save-hold','save-hold-without-staged','save-hold-string') {
            $record.savePlan.boardForSupply = $trial -ne 'save-filter-without-boarding'
            $record.savePlan.verifyReloadedFilter = $trial -ne 'save-piles-without-filter'
            $record.savePlan.prepareRefusalPiles = $trial -in 'save-piles','save-piles-without-filter','save-staged','save-staged-string',
                'save-staged-without-protocol','save-staged-unknown-protocol','save-protocol-without-staged','save-hold','save-hold-without-staged','save-hold-string'
            if ($trial -in 'save-staged','save-staged-without-prepare','save-staged-without-protocol','save-staged-unknown-protocol','save-hold','save-hold-string') { $record.savePlan.stageRefusalPiles = $true }
            if ($trial -eq 'save-staged-string') { $record.savePlan.stageRefusalPiles = 'true' }
            if ($trial -in 'save-staged','save-staged-without-prepare','save-staged-string','save-protocol-without-staged','save-hold','save-hold-string') { $record.savePlan.stageRefusalProtocol = 3 }
            if ($trial -eq 'save-staged-unknown-protocol') { $record.savePlan.stageRefusalProtocol = 99 }
            if ($trial -in 'save-hold','save-hold-without-staged') { $record.savePlan.holdRefusalTemperature = $true }
            if ($trial -eq 'save-hold-string') { $record.savePlan.holdRefusalTemperature = 'true' }
            if ($trial -eq 'save-filter-string') { $record.savePlan.verifyReloadedFilter = 'true' }
        }
        if ($trial -like 'batch-*') {
            $record.playerMode = if ($trial -eq 'batch-invalid') { 'unexpected' } else { 'batch-nographics' }
            $record.profileScope = if ($trial -eq 'batch-shared') { 'shared-profile-smoke' } else { 'isolated' }
            if ($trial -eq 'batch-ui') { $record.scenario = 'temperature-side-screen' }
        }
        if ($trial -like 'support*') {
            $record.scenario = 'live-support-report'
            $record.profileScope = if ($trial -eq 'support-with-smoke-scope') { 'shared-profile-smoke' } else { 'shared-profile-support' }
            if ($trial -eq 'support-with-save-plan') { $record.savePlan = @{ kind='current' } }
        }
        if ($trial -like 'side-screen*') {
            $record.scenario = 'temperature-side-screen'
            $record.profileScope = if ($trial -eq 'side-screen-with-bin-scope') { 'shared-profile-storage-bin' } else { 'shared-profile-ui' }
            $record.storageBinPlan = @{ world = 0; binId = 9; cell = 137495; coldId = 11; hotId = 13; coldCell = 20; hotCell = 22;
                lowK = 0; highK = 303; phaseSeconds = 45; enableCeramic = $true; placeTile = ($trial -eq 'side-screen-placement') }
        }
        if ($trial -like 'construction*') {
            $record.scenario = 'construction-temperature-filter'
            $record.profileScope = if ($trial -eq 'construction-with-bin-scope') { 'shared-profile-storage-bin' } else { 'shared-profile-construction' }
            $record.constructionPlan = @{ comparisonId = 'c0ffee00000000000000000000000001'; enabled = $false; world = 0; cell = 137496;
                coldId = 11; coldCell = 20; middleId = 12; middleCell = 21; hotId = 13; hotCell = 22; phaseSeconds = 45 }
            if ($trial -eq 'construction-with-bin-plan') { $record.storageBinPlan = @{ cell = 137495 } }
        }
        if ($trial -in 'ordinary-tile', 'tile-with-bin-approval', 'tile-flag-in-bin', 'tile-with-extra-bin') {
            $record.scenario = if ($trial -eq 'tile-flag-in-bin') { 'storage-bin-temperature-filter' } else { 'storage-tile-temperature-filter' }
            $record.profileScope = if ($trial -in 'tile-with-bin-approval', 'tile-flag-in-bin') { 'shared-profile-storage-bin' } else { 'shared-profile-storage-tile' }
            $record.storageBinPlan = @{ isStorageTile = $true; placeTile = $true; addFallback = ($trial -eq 'tile-with-extra-bin'); cell = 137496 }
        }
        if ($trial -in 'two-bin', 'two-bin-with-one-bin-approval', 'extra-placement-in-one-bin') {
            $record.scenario = if ($trial -eq 'extra-placement-in-one-bin') { 'storage-bin-temperature-filter' } else { 'storage-bin-fallback-copy' }
            $record.profileScope = if ($trial -eq 'two-bin') { 'shared-profile-storage-bin-fallback' } else { 'shared-profile-storage-bin' }
            $record.storageBinPlan = @{ addFallback = $true; cell = 137495 }
        }
        if ($trial -in 'reduced-cold-tile', 'reduced-cold-in-bin', 'growing-cold-control') {
            $isTile = $trial -ne 'reduced-cold-in-bin'
            $record.scenario = if ($isTile) { 'storage-tile-temperature-filter' } else { 'storage-bin-temperature-filter' }
            $record.profileScope = if ($isTile) { 'shared-profile-storage-tile' } else { 'shared-profile-storage-bin' }
            $afterKg = if ($trial -eq 'growing-cold-control') { 1200 } else { 200 }
            $record.storageBinPlan = @{ isStorageTile = $isTile; tileEvidenceVersion = 3; coldControl = @{ beforeKg = 1000; afterKg = $afterKg } }
        }
        if ($trial -eq 'wrong-owner-session') {
            $record.hostProcessId = $foreign.ProcessId
            $record.hostStartedMs = [DateTimeOffset]::new($foreign.CreationDate.ToUniversalTime()).ToUnixTimeMilliseconds()
        }
        [IO.File]::WriteAllText([IO.Path]::Combine($folder.FullName, 'active-attempt.json'), ($record | ConvertTo-Json -Depth 6 -Compress))
        $permit = $read.Invoke($null, [object[]]@($root))
        if (($null -ne $permit) -ne ($trial -in 'matched', 'bin-inventory', 'two-bin', 'ordinary-tile', 'reduced-cold-tile', 'construction', 'side-screen', 'save-reload', 'save-filter', 'save-piles', 'save-staged', 'save-hold', 'support','batch-isolated')) { throw "Unexpected permit decision for $trial." }
        if ($trial -eq 'wrong-owner-session') {
            $query = 'ProcessId=' + $foreign.ProcessId
            $stillLive = Get-CimInstance Win32_Process -Filter $query -Property ProcessId,SessionId,CreationDate
            if ($null -eq $stillLive -or $stillLive.CreationDate -ne $foreign.CreationDate -or $stillLive.SessionId -eq $session) {
                throw 'The cross-session control process changed during verification.'
            }
        }
    }
    foreach ($trial in 'inert','armed','armed-cold','armed-haul','armed-rocket','armed-construction','rocket-v7','construction-v6',
        'haul-v4','cold-v5','cold-v3','delivery-v4','legacy','wrong-attempt','wrong-inventory','wrong-session','wrong-start',
        'wrong-scope','missing-scope','isolated','wrong-mode','qa-plan','wrong-protocol','wrong-scene','wrong-scenario',
        'bad-digest','expired','fallback') {
        $id = [Guid]::NewGuid().ToString('N')
        $media = @{
            state = 'armed'; attemptId = $id; inventorySha256 = 'B' * 64; nonce = 'a' * 64
            scenario = 'workshop-media'; scene = 'blueprints-delivery'; profileScope = 'shared-profile-workshop-media'
            playerMode = 'windowed'; mediaProtocol = 3; fixtureSha256 = 'c' * 64
            hostProcessId = $process.Id; sessionId = $session
            hostStartedMs = [DateTimeOffset]::new($process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()
            deadlineUtc = [DateTime]::UtcNow.AddMinutes(1).ToString('O')
        }
        $record = @{ schemaVersion = 2; state = 'media-recovery'; attemptId = $id; inventorySha256 = 'B' * 64 }
        if ($trial -ne 'inert') { $record.mediaPermit = $media }
        switch ($trial) {
            'armed-cold' { $media.mediaProtocol = 4; $media.scene = 'blueprints-cold' }
            'armed-haul' { $media.mediaProtocol = 5; $media.scene = 'blueprints-haul' }
            'armed-rocket' { $media.mediaProtocol = 6; $media.scene = 'proto-rocket' }
            'armed-construction' { $media.mediaProtocol = 7; $media.scene = 'blueprints-construction' }
            'rocket-v7' { $media.mediaProtocol = 7; $media.scene = 'proto-rocket' }
            'construction-v6' { $media.mediaProtocol = 6; $media.scene = 'blueprints-construction' }
            'haul-v4' { $media.mediaProtocol = 4; $media.scene = 'blueprints-haul' }
            'cold-v5' { $media.mediaProtocol = 5; $media.scene = 'blueprints-cold' }
            'cold-v3' { $media.scene = 'blueprints-cold' }
            'delivery-v4' { $media.mediaProtocol = 4 }
            'legacy' { $record = $media; $record.schemaVersion = 1 }
            'wrong-attempt' { $media.attemptId = [Guid]::NewGuid().ToString('N') }
            'wrong-inventory' { $media.inventorySha256 = 'D' * 64 }
            'wrong-session' { $media.sessionId++ }
            'wrong-start' { $media.hostStartedMs-- }
            'wrong-scope' { $media.profileScope = 'shared-profile-storage-bin' }
            'missing-scope' { $media.Remove('profileScope') }
            'isolated' { $media.profileScope = 'isolated' }
            'wrong-mode' { $media.playerMode = 'batch' }
            'qa-plan' { $media.storageBinPlan = @{} }
            'wrong-protocol' { $media.mediaProtocol = 2 }
            'wrong-scene' { $media.scene = 'blueprints-intervening' }
            'wrong-scenario' { $media.scenario = 'smoke' }
            'bad-digest' { $media.fixtureSha256 = 'x' * 64 }
            'expired' { $media.deadlineUtc = [DateTime]::UtcNow.AddMinutes(-1).ToString('O') }
            'fallback' { $media.Remove('scenario'); $media.profileScope = 'shared-profile-smoke' }
        }
        [IO.File]::WriteAllText([IO.Path]::Combine($folder.FullName, 'active-attempt.json'), ($record | ConvertTo-Json -Depth 6 -Compress))
        $permit = $read.Invoke($null, [object[]]@($root))
        if (($null -ne $permit) -ne ($trial -in 'armed','armed-cold','armed-haul','armed-rocket','armed-construction')) { throw "Unexpected media decision for $trial." }
        if ($null -eq $permit) { continue }
        $check = $permit.GetType().GetMethod('MatchesMediaRequest', [Reflection.BindingFlags]'Instance,NonPublic')
        $request = @{
            schemaVersion = 1; kind = 'media-identify'; step = 1; mediaProtocol = $media.mediaProtocol; scenario = 'workshop-media'
            scene = $media.scene; attemptId = $id; nonce = 'a' * 64; fixtureSha256 = 'c' * 64
            profileScope = 'shared-profile-workshop-media'; playerMode = 'windowed'
        }
        $otherProtocol = if ($trial -eq 'armed-cold') { 3 } else { 4 }
        $otherScene = if ($trial -eq 'armed-cold') { 'blueprints-delivery' } else { 'blueprints-cold' }
        if ($trial -eq 'armed-rocket') { $otherProtocol = 7; $otherScene = 'blueprints-construction' }
        if ($trial -eq 'armed-construction') { $otherProtocol = 6; $otherScene = 'proto-rocket' }
        foreach ($change in @{}, @{mediaProtocol=$otherProtocol}, @{scene=$otherScene},
            @{step=2}, @{kind='load'}, @{mediaProtocol=2}, @{mediaProtocol=1}, @{fixtureSha256='d' * 64},
            @{nonce='e' * 64}, @{attemptId='stale'}, @{scene='other'}, @{savePlan=@{}}) {
            $frame = $request.Clone()
            foreach ($key in $change.Keys) { $frame[$key] = $change[$key] }
            $json = [Newtonsoft.Json.Linq.JObject]::Parse(($frame | ConvertTo-Json -Compress))
            if ($check.Invoke($permit, [object[]]@(,$json)) -ne ($change.Count -eq 0)) { throw 'Unexpected media request decision.' }
        }
        $command = $permit.GetType().GetMethod('MatchesMediaCommand', [Reflection.BindingFlags]'Instance,NonPublic')
        $request.session = [Guid]::NewGuid().ToString('N')
        $steps = 3, 5, 7, 9, 11, 13
        if ($trial -eq 'armed-haul') { $steps += 15, 17, 19 }
        foreach ($step in $steps) {
            $request.step = $step
            $request.kind = switch ($step) {
                3 { 'media-load' }
                13 { if ($trial -eq 'armed-haul') { 'media-haul' } else { 'media-quit' } }
                15 { 'media-check-haul' }
                17 { 'media-clear' }
                19 { 'media-quit' }
                { $_ -in 5, 9 } { 'media-prepare' }
                { $_ -in 7, 11 } { 'media-confirm' }
            }
            if ($step -in 5, 7, 9, 11) {
                $request.shot = if ($step -lt 9) { 'before' } else { 'after' }
            } else { $request.Remove('shot') }
            $wrongKind = if ($step -eq 13 -and $trial -eq 'armed-haul') { 'media-clear' } else { 'media-haul' }
            foreach ($change in @{}, @{mediaProtocol=$otherProtocol}, @{scene=$otherScene}, @{kind=$wrongKind},
                @{session=''}, @{session=$id}, @{kind='quit'}, @{step=4}, @{step="$step"},
                @{shot='foreign'}, @{mediaProtocol=2}, @{mediaProtocol=1}, @{scenario='smoke'}, @{scene='other'}, @{nonce='wrong'}, @{path='foreign.sav'}) {
                $frame = $request.Clone()
                foreach ($key in $change.Keys) { $frame[$key] = $change[$key] }
                $json = [Newtonsoft.Json.Linq.JObject]::Parse(($frame | ConvertTo-Json -Compress))
                $expectedSession = if ($step -gt 3) { $request.session } else { $null }
                $argsForCheck = [object[]]::new(3)
                $argsForCheck[2] = $step
                $argsForCheck[0] = $json
                $argsForCheck[1] = $expectedSession
                if ($command.Invoke($permit, $argsForCheck) -ne ($change.Count -eq 0)) { throw 'Unexpected media command decision.' }
            }
            if ($step -gt 3 -and $request.kind -ne 'media-quit') {
                $abort = $request.Clone()
                $abort.Remove('shot')
                $abort.kind = 'media-quit'
                $argsForCheck[0] = [Newtonsoft.Json.Linq.JObject]::Parse(($abort | ConvertTo-Json -Compress))
                if (!$command.Invoke($permit, $argsForCheck)) { throw 'Owned media cleanup was refused.' }
                $argsForCheck[2] = $step + 2
                if ($command.Invoke($permit, $argsForCheck)) { throw 'Stale media cleanup was accepted.' }
            }
        }
    }
} finally {
    $process.Dispose()
}
'Retail session identity and scenario-scoped permit decisions passed.'
