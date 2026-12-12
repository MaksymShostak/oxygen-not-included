#Requires -Version 7.0
<#
.SYNOPSIS
Run the seven windowed release checks against the committed retail fixtures.
.DESCRIPTION
Supply independently measured hashes and select the active QA profile explicitly.
ResumeResults accepts role-to-result.json mappings from this candidate and results root.
The inventory is also required when resuming bin, side-screen or construction results.
After a fully reconciled inconclusive attempt, the script continues with independent
roles and reports the qualified results that can be supplied on the next invocation.
OnlyRoles runs the selected roles and their inventory prerequisite. It returns reusable
result paths without creating a release bundle. Omit OnlyRoles to qualify a release.
If an interruption leaves temporary options in the profile, a new invocation stops
for operator review because it does not own the original file handle identity.
#>
[CmdletBinding(DefaultParameterSetName = 'Shared')]
param(
    [Parameter(Mandatory)] [string] $PipelinePath,
    [Parameter(Mandatory)] [string] $Candidate,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $CandidateDigest,
    [Parameter(Mandatory)] [string] $GameDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $RuntimeAssemblySha256,
    [Parameter(Mandatory)] [string] $CompanionDirectory,
    [Parameter(Mandatory)] [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $CompanionSha256,
    [Parameter(Mandatory)] [string] $ResultsDirectory,
    [string] $PrivateOutput,
    [Parameter(Mandatory, ParameterSetName = 'Shared')] [switch] $SharedProfile,
    [Parameter(Mandatory, ParameterSetName = 'Isolated')] [string] $IsolatedProfile,
    [ValidateNotNullOrEmpty()] [string[]] $OnlyRoles,
    [switch] $AllowTemporaryConstructionOptions,
    [hashtable] $ResumeResults = @{},
    [ValidatePattern('^[0-9a-f]{32}$')] [string] $ReconcileAttempt,
    [ValidateRange(1, 3600)] [int] $TimeoutSeconds = 300,
    [ValidateRange(1, 3600)] [int] $SaveTimeoutSeconds = 900,
    [ValidateRange(1, 900)] [int] $SavePhaseSeconds = 180
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or ($PSCmdlet.ParameterSetName -eq 'Shared' -and !$SharedProfile)) {
    throw 'Select Windows and explicitly authorize the shared or isolated QA profile.'
}

function Get-OrdinaryPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if ($full -notmatch '^[A-Za-z]:[\\/]' -or $full.Substring(2).Contains(':')) { throw 'A local drive path is required.' }
    for ($entry = $full; $null -ne $entry; $entry = [IO.Path]::GetDirectoryName($entry)) {
        try {
            if ([IO.File]::GetAttributes($entry) -band [IO.FileAttributes]::ReparsePoint) { throw "Linked QA path: $entry" }
        } catch [IO.FileNotFoundException] {
        } catch [IO.DirectoryNotFoundException] {
        }
    }
    return [IO.Path]::TrimEndingDirectorySeparator($full)
}

function Test-Within([string] $Path, [string] $Root) {
    $relative = [IO.Path]::GetRelativePath($Root, $Path)
    return ![IO.Path]::IsPathRooted($relative) -and $relative -ne '..' -and !$relative.StartsWith('..\')
}

function Read-Record([string] $Path, [int] $MaxBytes = 4194304) {
    $path = Get-OrdinaryPath $Path
    $file = [IO.FileInfo]::new($path)
    if (!$file.Exists -or $file.Length -le 0 -or $file.Length -gt $MaxBytes) { throw "Missing or oversized QA record: $path" }
    return Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
}

function Assert-NoPlayer {
    if (Get-Process -Name OxygenNotIncluded -ErrorAction SilentlyContinue) { throw 'Close ONI before continuing the QA sequence.' }
}

function Enter-ProfileGuard([string] $ConfirmedAttempt = '') {
    Assert-NoPlayer
    $lockPath = Get-OrdinaryPath (Join-Path $qaRoot 'profile.lock')
    $lease = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        Assert-NoPlayer
        $registration = Get-OrdinaryPath (Join-Path $qaRoot 'active-attempt.json')
        if ([IO.File]::Exists($registration)) {
            $record = Read-Record $registration 4096
            if ($record.schemaVersion -ne 1 -or $record.state -notin 'idle', 'armed', 'recovery') { throw 'Unknown QA lease state.' }
            if ($record.state -ne 'idle' -and (!$ConfirmedAttempt -or $record.attemptId -cne $ConfirmedAttempt)) {
                throw 'The prior QA attempt needs explicit reconciliation before continuing.'
            }
            if ($record.state -eq 'idle' -and $ConfirmedAttempt) { throw 'There is no active QA attempt to reconcile.' }
        } elseif ($lease.Length -ne 0 -or $ConfirmedAttempt) {
            throw 'The QA lease cannot be safely reconciled by this driver.'
        }
        return $lease
    } catch {
        $lease.Dispose()
        throw
    }
}

function Assert-OptionsAbsent {
    $path = Get-OrdinaryPath $optionsPath
    if ([IO.File]::Exists($path) -or [IO.Directory]::Exists($path)) {
        throw "Construction options already exist. Preserve and inspect them before retrying: $path"
    }
}

function Assert-ProfileReady([string] $ConfirmedAttempt, [switch] $RequireAbsentOptions) {
    $guard = Enter-ProfileGuard $ConfirmedAttempt
    try { if ($RequireAbsentOptions) { Assert-OptionsAbsent } }
    finally { $guard.Dispose() }
}

# Verify the same file and exact bytes on the handle used to delete it. An
# intervening replacement cannot acquire the creation handle's ownership.
function Initialize-OptionsCustody {
    if ('OniQualification.OptionsCustody' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OniQualification
{
    public static class OptionsCustody
    {
        private const uint openExisting = 3, openReparsePoint = 0x00200000, backupSemantics = 0x02000000;

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdentity
        {
            public ulong Volume;
            public Guid FileId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AttributeTag
        {
            public FileAttributes Attributes;
            public uint Tag;
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle Open(string path, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectory(string path, IntPtr security);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint FinalPath(SafeFileHandle file, StringBuilder name, uint capacity, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, out FileIdentity id, uint size);

        [DllImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
        private static extern bool GetAttributes(SafeFileHandle file, int kind, out AttributeTag tag, uint size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, ref byte delete, uint size);

        private static string Identify(SafeFileHandle file, string path)
        {
            var actual = new StringBuilder(32768);
            uint length = FinalPath(file, actual, (uint)actual.Capacity, 0);
            if (length == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (length >= actual.Capacity || !string.Equals(actual.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The options handle resolved to a different path.");
            if (!GetFileInformationByHandleEx(file, 18, out FileIdentity id, (uint)Marshal.SizeOf<FileIdentity>()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return id.Volume.ToString("x16") + id.FileId.ToString("N");
        }

        private static bool IsOrdinaryDirectory(SafeFileHandle handle)
        {
            if (!GetAttributes(handle, 9, out AttributeTag tag, (uint)Marshal.SizeOf<AttributeTag>()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return (tag.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
        }

        public static string CreateOptionsDirectory(string path)
        {
            if (Directory.Exists(path)) return null;
            // Identify a unique new directory before moving it into the canonical slot.
            // A concurrent creator of the canonical directory never supplies its identity.
            string staging = Path.Combine(Path.GetDirectoryName(path), ".oni-qualification-" + Guid.NewGuid().ToString("N"));
            if (!CreateDirectory(staging, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            string identity;
            using (var handle = Open(staging, 0x80, 7, IntPtr.Zero, openExisting, openReparsePoint | backupSemantics, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!IsOrdinaryDirectory(handle)) throw new IOException("The new options directory is not ordinary.");
                identity = Identify(handle, staging);
            }
            try { Directory.Move(staging, path); }
            finally
            {
                if (Directory.Exists(staging) && !RemoveEmptyDirectory(staging, identity))
                    throw new IOException("The temporary options directory changed before creation completed.");
            }
            return identity;
        }

        public static bool RemoveEmptyDirectory(string path, string identity)
        {
            const uint deleteAndReadAttributes = 0x10080;
            using (var handle = Open(path, deleteAndReadAttributes, 0, IntPtr.Zero, openExisting, openReparsePoint | backupSemantics, IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 2 || error == 3) return true;
                    throw new Win32Exception(error);
                }
                if (!IsOrdinaryDirectory(handle) || Identify(handle, path) != identity) return false;
                byte delete = 1;
                if (SetFileInformationByHandle(handle, 4, ref delete, 1)) return true;
                int failure = Marshal.GetLastWin32Error();
                if (failure == 145) return false; // The filesystem refuses nonempty directory deletion.
                throw new Win32Exception(failure);
            }
        }

        public static string Create(string path, byte[] bytes)
        {
            return CreateStaged(path, file => file.Write(bytes, 0, bytes.Length));
        }

        public static string CreateStaged(string path, Action<FileStream> write)
        {
            string staging = Path.Combine(Path.GetDirectoryName(path), ".oni-qualification-" + Guid.NewGuid().ToString("N") + ".tmp");
            string identity = null;
            try
            {
                using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.Delete))
                {
                    identity = Identify(file.SafeFileHandle, staging);
                    write(file);
                    file.Flush(true);
                    File.Move(staging, path);
                }
                return identity;
            }
            finally
            {
                if (identity != null && File.Exists(staging) && !RemoveOwnedFile(staging, identity, null))
                    throw new IOException("The temporary options staging file was replaced.");
            }
        }

        public static bool RemoveExact(string path, string identity, byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            return RemoveOwnedFile(path, identity, bytes);
        }

        private static bool RemoveOwnedFile(string path, string identity, byte[] bytes)
        {
            const uint readAndDelete = 0x80010000;
            using (var handle = Open(path, readAndDelete, 0, IntPtr.Zero, openExisting, openReparsePoint, IntPtr.Zero))
            {
                if (handle.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 2 || error == 3) return true;
                    throw new Win32Exception(error);
                }
                if (Identify(handle, path) != identity) return false;
                if (bytes == null)
                {
                    byte discard = 1;
                    if (!SetFileInformationByHandle(handle, 4, ref discard, 1))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    return true;
                }
                using (var file = new FileStream(handle, FileAccess.Read))
                {
                    if (file.Length != bytes.Length) return false;
                    foreach (byte value in bytes)
                        if (file.ReadByte() != value) return false;
                    byte delete = 1;
                    if (!SetFileInformationByHandle(handle, 4, ref delete, 1))
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                    return true;
                }
            }
        }
    }
}
'@
}

function New-ConstructionOptions {
    if (!$AllowTemporaryConstructionOptions) { throw 'Temporary construction options require explicit consent.' }
    Initialize-OptionsCustody
    $guard = Enter-ProfileGuard $script:pendingRecovery
    try {
        Assert-OptionsAbsent
        $directory = Get-OrdinaryPath ([IO.Path]::GetDirectoryName($optionsPath))
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($directory)) | Out-Null
        $directoryIdentity = [OniQualification.OptionsCustody]::CreateOptionsDirectory($directory)
        try {
            Assert-OptionsAbsent
            Assert-NoPlayer
            return @{ File = [OniQualification.OptionsCustody]::Create($optionsPath, $optionsBytes); Directory = $directoryIdentity }
        } catch {
            if ($directoryIdentity) { Remove-OwnedOptionsDirectory $directory $directoryIdentity }
            throw
        }
    } finally { $guard.Dispose() }
}

function Remove-OwnedOptionsDirectory([string] $Directory, [string] $Identity) {
    try {
        $directory = Get-OrdinaryPath $Directory
        Assert-NoPlayer
        if (![OniQualification.OptionsCustody]::RemoveEmptyDirectory($directory, $Identity)) {
            Write-Warning "The options directory was changed or is nonempty and was preserved: $directory"
        }
    } catch { Write-Warning "The options directory was preserved: $($_.Exception.Message)" }
}

function Remove-ConstructionOptions([hashtable] $Identity) {
    try {
        $guard = Enter-ProfileGuard
        try {
            $path = Get-OrdinaryPath $optionsPath
            Assert-NoPlayer
            if (![OniQualification.OptionsCustody]::RemoveExact($path, $Identity.File, $optionsBytes)) {
                throw 'The options file changed or was replaced during the attempt.'
            }
            if ($Identity.Directory) {
                Remove-OwnedOptionsDirectory ([IO.Path]::GetDirectoryName($path)) $Identity.Directory
            }
            Assert-OptionsAbsent
        } finally { $guard.Dispose() }
    } catch { throw "Temporary options were preserved. Inspect $optionsPath before retrying. $($_.Exception.Message)" }
}

function Invoke-Pipeline([string[]] $ArgumentList) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $executable
    $start.WorkingDirectory = $repoRoot
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.Environment['DOTNET_GENERATE_ASPNET_CERTIFICATE'] = 'false'
    $start.Environment['DOTNET_ADD_GLOBAL_TOOLS_TO_PATH'] = '0'
    $start.Environment['DOTNET_CLI_TELEMETRY_OPTOUT'] = '1'
    foreach ($arg in $prefix + $ArgumentList) { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEnd()
        $process.WaitForExit()
        return @{ Code = $process.ExitCode; Output = $output }
    } finally { $process.Dispose() }
}

function Assert-ReleaseFixturePolicy {
    $fixture = $fixtures['blueprints-delivery']
    $inspection = Invoke-Pipeline @('test-in-game', 'inspect-inputs', '--release-fixture-manifest', $manifestPath,
        '--candidate', $Candidate, '--candidate-digest', $CandidateDigest, '--fixture', $fixture.Path, '--fixture-sha256', $fixture.sha256)
    if ($inspection.Code -ne 0) { throw 'The pipeline rejected the candidate release fixture policy before any player was started.' }
    $verified = $inspection.Output | ConvertFrom-Json -AsHashtable
    $manifestSha = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash
    if ($verified.candidateRunId -cne [IO.Path]::GetFileName($Candidate) -or $verified.candidateDigest -ne $CandidateDigest -or
        $verified.fixtureSha256 -ne $fixture.sha256 -or $verified.fixtureBytes -ne $fixture.bytes -or
        $verified.retailFixtureManifestSha256 -ne $manifestSha -or $verified['buildProvenanceSha256'] -cnotmatch '^[0-9a-f]{64}$') {
        throw 'The pipeline inspected a different candidate, fixture or release manifest.'
    }
    $targets = $verified['saveReloadTargets']
    if ($targets -isnot [Collections.IDictionary] -or $targets['binId'] -isnot [long] -or $targets['tileId'] -isnot [long] -or
        $targets['binId'] -lt 0 -or $targets['binId'] -gt [int]::MaxValue -or
        $targets['tileId'] -lt 0 -or $targets['tileId'] -gt [int]::MaxValue -or $targets['binId'] -eq $targets['tileId']) {
        throw 'The approved pipeline did not return valid release save reload target IDs. Build it from this checkout.'
    }
    return $verified
}

function Get-ResultPath([string] $Path) {
    $path = Get-OrdinaryPath $Path
    $attempt = [IO.Path]::GetDirectoryName($path)
    if ([IO.Path]::GetFileName($path) -cne 'result.json' -or
        [IO.Path]::GetFileName($attempt) -cnotmatch '^[0-9a-f]{32}$' -or
        [IO.Path]::GetDirectoryName($attempt) -ne (Join-Path $ResultsDirectory $CandidateDigest)) {
        throw 'The result is outside the declared candidate result tree.'
    }
    return $path
}

function Get-QualificationRoles([string[]] $Requested) {
    $selected = @($roles.Keys)
    if ($null -ne $Requested) {
        foreach ($role in $Requested) {
            if (!$roles.Contains($role)) { throw "Unknown qualification role: $role" }
        }
        $needed = @($Requested)
        if ($Requested | Where-Object { $_ -in $inventoryConsumers }) { $needed += 'inventory' }
        $selected = @($roles.Keys | Where-Object { $_ -in $needed })
    }
    foreach ($role in $ResumeResults.Keys) {
        if (!$roles.Contains($role)) { throw "Unknown resume role: $role" }
        if ($role -notin $selected) { throw "The resume role is outside the selection: $role" }
        if ($role -in $inventoryConsumers -and !$ResumeResults.ContainsKey('inventory')) {
            throw "Resuming $role also requires the matching inventory result."
        }
    }
    if ('construction-enabled' -in $selected -and !$ResumeResults.ContainsKey('construction-enabled') -and !$AllowTemporaryConstructionOptions) {
        throw 'The enabled construction arm requires -AllowTemporaryConstructionOptions.'
    }
    return $selected
}

function Read-RoleResult([string] $Role, [string] $Path, [Nullable[int]] $LaunchExitCode) {
    $spec = $roles[$Role]
    $fixture = $fixtures[$spec.Fixture]
    $path = Get-ResultPath $Path
    $sha = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $identity = @('--result', $path, '--candidate-digest', $CandidateDigest,
        '--fixture-sha256', $fixture.sha256, '--launch-mode', 'unattended', '--profile-scope', $spec.Scope, '--scenario', $spec.Scenario)
    $read = Invoke-Pipeline (@('test-in-game', 'inspect-result') + $identity)
    if ($read.Code -notin 0, 4 -or ($null -ne $LaunchExitCode -and $read.Code -ne $LaunchExitCode)) {
        throw "The pipeline did not confirm the $Role outcome."
    }
    $row = $read.Output | ConvertFrom-Json -AsHashtable
    $approvedShutdown = $false
    if ($read.Code -eq 4 -and $row.status -ceq 'failed' -and $row.gameExitCode -eq -1073741819 -and
        $row.attemptId -cmatch '^[0-9a-f]{32}$' -and $row.phase -ceq 'complete' -and
        $row['buildProvenanceSha256'] -ceq $releaseInputs.buildProvenanceSha256) {
        $logPath = Get-OrdinaryPath (Join-Path $qaRoot "attempts/$($row.attemptId)/Player.log")
        $review = Invoke-Pipeline (@('test-in-game', 'review-log', '--for-release', '--log', $logPath) + $identity)
        if ($review.Code -eq 0) {
            $report = $review.Output | ConvertFrom-Json -AsHashtable
            $fault = $report['shutdownException']
            $approvedShutdown = $null -ne $fault -and $report.status -ceq 'passed' -and
                $report.candidateDigest -ceq $CandidateDigest -and $report.attemptId -ceq $row.attemptId -and
                $report.content.sha256 -ceq $row.sessionLog.sha256 -and $fault.issue -ceq 'UUM-146676' -and
                $fault.eventRecordId -gt 0 -and $fault.gameExitCode -eq $row.gameExitCode -and
                ($fault.scenarioStatus -ceq 'passed' -or ($Role -eq 'inventory' -and $fault.scenarioStatus -ceq 'unavailable'))
        }
    }
    $accepted = $approvedShutdown -or ($read.Code -eq 0 -and $row.status -eq 'passed') -or
        ($Role -eq 'inventory' -and $read.Code -eq 4 -and $row.status -eq 'unavailable')
    $inconclusive = $LaunchExitCode -eq 4 -and $row.status -ceq 'inconclusive'
    if ((!$accepted -and !$inconclusive) -or $row.candidateRunId -cne [IO.Path]::GetFileName($Candidate) -or $row.phase -cne 'complete' -or
        $row.expectedProductSha256 -ne $productSha -or $row.expectedCompanionSha256 -ne $CompanionSha256 -or
        $row.observedGameSha256 -ne $RuntimeAssemblySha256 -or $row.terminalEvidenceVersion -ne 2 -or
        $row.terminalAcknowledged -ne $true -or $row.operatorRecoveryRequired -ne $false -or
        ($row.gameExitCode -ne 0 -and !$approvedShutdown) -or $row.workingCopyVerified -ne $true -or $row.observersDetached -ne $true -or
        $row.fixtureIdentityMatched -ne $true -or
        (!$inconclusive -and $row.observedLogMarkers -ne $true)) {
        throw "The $Role result does not qualify for these exact inputs or lacks reconciled shutdown: $path"
    }
    switch ($Role) {
        { $_ -in 'bin', 'side-screen' } {
            $plan = $row.binPlan
            $low, $high = if ($Role -eq 'bin') { 250, 295 } else { 0, 303 }
            if ($plan.cell -ne 137495 -or $plan.lowK -ne $low -or $plan.highK -ne $high -or
                $plan.phaseSeconds -ne 90 -or $plan.enableCeramic -ne $true) { throw "Unexpected bin controls for $Role." }
        }
        { $_ -like 'construction-*' } {
            $plan = $row.constructionPlan
            if ($plan.cell -ne 137496 -or $plan.phaseSeconds -ne 45 -or $plan.comparisonId -cnotmatch '^[0-9a-f]{32}$' -or
                $plan.enabled -ne ($Role -eq 'construction-enabled')) { throw "Unexpected construction controls for $Role." }
        }
        { $_ -like 'save-*' } {
            $plan = $row.savePlan
            if ($plan.ContainsKey('stageRefusalPiles') -and $plan.stageRefusalPiles -isnot [bool]) { throw "Unexpected save/reload controls for $Role." }
            $staged = $plan.ContainsKey('stageRefusalPiles') -and $plan.stageRefusalPiles -is [bool] -and $plan.stageRefusalPiles
            $hasProtocol = $plan.ContainsKey('stageRefusalProtocol')
            $numbered = $hasProtocol -and ($plan.stageRefusalProtocol -is [int] -or $plan.stageRefusalProtocol -is [long])
            $hold = $plan.ContainsKey('holdRefusalTemperature') -and $plan.holdRefusalTemperature -is [bool] -and $plan.holdRefusalTemperature
            $supported = (($row.saveEvaluationVersion -eq 8 -or ($null -eq $LaunchExitCode -and $row.saveEvaluationVersion -eq 7)) -and
                $staged -and $numbered -and $plan.stageRefusalProtocol -eq 3 -and $hold) -or
                ($null -eq $LaunchExitCode -and !$plan.ContainsKey('holdRefusalTemperature') -and (
                    ($row.saveEvaluationVersion -eq 6 -and $staged -and $numbered -and $plan.stageRefusalProtocol -eq 2) -or
                    (!$hasProtocol -and (($row.saveEvaluationVersion -eq 5 -and $staged) -or ($row.saveEvaluationVersion -eq 4 -and !$staged)))))
            if (!$supported -or $plan.kind -cne $Role.Substring(5) -or $plan.bin.id -ne $saveReloadTargets.binId -or
                @($plan.tiles).Count -ne 1 -or $plan.tiles[0].id -ne $saveReloadTargets.tileId -or $plan.sentinelHash -ne $fixtures['blueprints-intervening'].sha256 -or
                $plan.observationSeconds -ne $SavePhaseSeconds -or $plan.boardForSupply -ne $true -or
                $plan.verifyReloadedFilter -ne $true -or $plan.prepareRefusalPiles -ne $true) { throw "Unexpected save/reload controls for $Role." }
        }
    }
    if ($Role -in $inventoryConsumers -and
        $row.inventoryAttemptId -cne $roleResults['inventory'].AttemptId) {
        throw "The $Role result belongs to a different inventory attempt."
    }
    $comparison = if ($Role -like 'construction-*') { $row.constructionPlan.comparisonId } else { $null }
    $log = if ($Role -ne 'inventory' -or $approvedShutdown) {
        $logPath = Get-OrdinaryPath (Join-Path $qaRoot "attempts/$($row.attemptId)/Player.log")
        if ($row.sessionLog.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
            (Get-FileHash -LiteralPath $logPath -Algorithm SHA256).Hash -ne $row.sessionLog.sha256) {
            throw "The $Role exit-captured log cannot be verified."
        }
        $logPath
    } else { $null }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $sha) { throw "The $Role result changed during inspection." }
    if ($approvedShutdown) {
        Write-Warning "$Role retained exit $($row.gameExitCode). Windows event $($fault.eventRecordId) matched the approved Unity shutdown exception ($($fault.issue))."
    }
    return @{ Path = $path; AttemptId = $row.attemptId; ComparisonId = $comparison; Sha256 = $sha; Log = $log; Qualified = $accepted }
}

function Start-Role([string] $Role, [string[]] $Controls, [int] $Seconds) {
    Assert-ProfileReady $script:pendingRecovery -RequireAbsentOptions:($Role -ne 'construction-enabled')
    $spec = $roles[$Role]
    $fixture = $fixtures[$spec.Fixture]
    $profile = if ($IsolatedProfile) { @('--isolated-profile', $IsolatedProfile) } else { @('--' + $spec.Scope) }
    $recovery = if ($script:pendingRecovery) { @('--reconcile-attempt', $script:pendingRecovery) } else { @() }
    $result = Invoke-Pipeline (@('test-in-game', $spec.Command, '--candidate', $Candidate, '--candidate-digest', $CandidateDigest,
        '--fixture', $fixture.Path, '--fixture-sha256', $fixture.sha256, '--game-directory', $GameDirectory,
        '--runtime-assembly-sha256', $RuntimeAssemblySha256, '--companion-directory', $CompanionDirectory,
        '--companion-sha256', $CompanionSha256, '--results-directory', $ResultsDirectory,
        '--launch-mode', 'unattended', '--timeout-seconds', [string]$Seconds) + $profile + $recovery + $Controls)
    $script:pendingRecovery = ''
    $paths = @($result.Output -split '\r?\n' | Where-Object { $_ -match '^[A-Za-z]:[\\/].+[\\/]result\.json$' })
    if ($paths.Count -eq 1) { [Console]::Error.WriteLine("$Role result: $($paths[0])") }
    if ($paths.Count -ne 1 -or $result.Code -notin 0, 4) {
        throw "$Role did not qualify (pipeline exit $($result.Code)). $($result.Output.Trim())"
    }
    $observed = Read-RoleResult $Role $paths[0] $result.Code
    if (!$observed.Qualified) {
        # The enabled arm retains its owned options until its caller's finally block.
        Assert-ProfileReady -RequireAbsentOptions:($Role -ne 'construction-enabled')
        [Console]::Error.WriteLine("Inconclusive $Role result: $($observed.Path)")
    }
    return $observed
}

$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$PipelinePath = Get-OrdinaryPath $PipelinePath
$Candidate = Get-OrdinaryPath $Candidate
$GameDirectory = Get-OrdinaryPath $GameDirectory
$CompanionDirectory = Get-OrdinaryPath $CompanionDirectory
$ResultsDirectory = Get-OrdinaryPath $ResultsDirectory
if ($null -eq $OnlyRoles) {
    $PrivateOutput = if ($PrivateOutput) { Get-OrdinaryPath $PrivateOutput } else {
        Get-OrdinaryPath (Join-Path $ResultsDirectory ('qualification-' + [guid]::NewGuid().ToString('N')))
    }
    if ([IO.File]::Exists($PrivateOutput) -or [IO.Directory]::Exists($PrivateOutput)) { throw 'PrivateOutput must be a fresh directory.' }
} else {
    $PrivateOutput = $null
}
if ($IsolatedProfile) { $IsolatedProfile = Get-OrdinaryPath $IsolatedProfile }
$CandidateDigest = $CandidateDigest.ToLowerInvariant()
$RuntimeAssemblySha256 = $RuntimeAssemblySha256.ToLowerInvariant()
$CompanionSha256 = $CompanionSha256.ToLowerInvariant()
$prefix = @()
switch ([IO.Path]::GetExtension($PipelinePath)) {
    '.dll' { $executable = (Get-Command dotnet -CommandType Application).Source; $prefix = @($PipelinePath) }
    '.exe' { $executable = $PipelinePath }
    default { throw 'PipelinePath must name the built CLI DLL or Windows executable.' }
}
if (![IO.File]::Exists($PipelinePath)) { throw 'The selected pipeline binary is missing.' }
foreach ($directory in $Candidate, $GameDirectory, $CompanionDirectory) {
    if (![IO.Directory]::Exists($directory)) { throw "Missing QA directory: $directory" }
}
$runtimePath = Get-OrdinaryPath (Join-Path $GameDirectory 'OxygenNotIncluded_Data/Managed/Assembly-CSharp.dll')
$companionPath = Get-OrdinaryPath (Join-Path $CompanionDirectory 'OniPlayerTests.dll')
$productPath = Get-OrdinaryPath (Join-Path $Candidate 'workshop-content/DeliveryTemperatureLimit.dll')
if ((Get-FileHash -LiteralPath $runtimePath -Algorithm SHA256).Hash -ne $RuntimeAssemblySha256 -or
    (Get-FileHash -LiteralPath $companionPath -Algorithm SHA256).Hash -ne $CompanionSha256) {
    throw 'The selected game and companion files must match the independent hashes.'
}
$productSha = (Get-FileHash -LiteralPath $productPath -Algorithm SHA256).Hash
$fixtureRoot = Get-OrdinaryPath (Join-Path $repoRoot 'tests/fixtures/retail-player')
$kleiRoot = Get-OrdinaryPath (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Klei/OxygenNotIncluded')
$qaRoot = Get-OrdinaryPath (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'MaksymShostak/OniPlayerTests')
$unityRoot = Get-OrdinaryPath (Join-Path ([Environment]::GetFolderPath('UserProfile')) 'AppData/LocalLow/Klei/Oxygen Not Included')
foreach ($protected in $Candidate, $GameDirectory, $CompanionDirectory, $fixtureRoot, $kleiRoot, $qaRoot, $unityRoot) {
    if ((Test-Within $ResultsDirectory $protected) -or (Test-Within $protected $ResultsDirectory) -or
        ($PrivateOutput -and ((Test-Within $PrivateOutput $protected) -or (Test-Within $protected $PrivateOutput)))) {
        throw 'The results directory overlaps protected QA inputs or profile data.'
    }
}
$optionsPath = Get-OrdinaryPath (Join-Path $kleiRoot 'mods/config/DeliveryTemperatureLimit/config.json')
$optionsBytes = [Text.Encoding]::UTF8.GetBytes('{"SchemaVersion":1,"TemperatureUnit":"kelvin","UnderConstructionLimit":true}')
$manifestPath = Get-OrdinaryPath (Join-Path $fixtureRoot 'manifest.json')
$fixtures = @{}
$manifestLease = [IO.File]::OpenRead($manifestPath)
try {
    $manifest = Read-Record $manifestPath 65536
    foreach ($id in 'blueprints-delivery', 'blueprints-intervening', 'proto-current', 'proto-legacy') {
        $selected = @($manifest.fixtures | Where-Object id -CEQ $id)
        if ($selected.Count -ne 1 -or $selected[0].file -cne [IO.Path]::GetFileName($selected[0].file) -or
            $selected[0].sha256 -cnotmatch '^[0-9a-f]{64}$') { throw "Invalid fixture manifest entry: $id" }
        $entry = $selected[0]
        $entry.Path = Get-OrdinaryPath (Join-Path $fixtureRoot $entry.file)
        if ([IO.FileInfo]::new($entry.Path).Length -ne $entry.bytes -or (Get-FileHash -LiteralPath $entry.Path -Algorithm SHA256).Hash -ne $entry.sha256) {
            throw "Fixture bytes differ from the committed manifest: $id"
        }
        $fixtures[$id] = $entry
    }
    $releaseInputs = Assert-ReleaseFixturePolicy
    $saveReloadTargets = $releaseInputs.saveReloadTargets
} finally { $manifestLease.Dispose() }

$roles = [ordered]@{
    'save-current' = @{ Command = 'save-reload'; Scenario = 'save-load-temperature-limits'; Scope = 'shared-profile-save-reload'; Fixture = 'proto-current' }
    'save-legacy' = @{ Command = 'save-reload'; Scenario = 'save-load-temperature-limits'; Scope = 'shared-profile-save-reload'; Fixture = 'proto-legacy' }
    inventory = @{ Command = 'inspect-bin-fixture'; Scenario = 'storage-bin-fixture'; Scope = 'shared-profile-storage-bin'; Fixture = 'blueprints-delivery' }
    bin = @{ Command = 'storage-bin'; Scenario = 'storage-bin-temperature-filter'; Scope = 'shared-profile-storage-bin'; Fixture = 'blueprints-delivery' }
    'side-screen' = @{ Command = 'side-screen'; Scenario = 'temperature-side-screen'; Scope = 'shared-profile-ui'; Fixture = 'blueprints-delivery' }
    'construction-disabled' = @{ Command = 'construction'; Scenario = 'construction-temperature-filter'; Scope = 'shared-profile-construction'; Fixture = 'blueprints-delivery' }
    'construction-enabled' = @{ Command = 'construction'; Scenario = 'construction-temperature-filter'; Scope = 'shared-profile-construction'; Fixture = 'blueprints-delivery' }
}
if ($IsolatedProfile) { foreach ($role in $roles.Values) { $role.Scope = 'isolated' } }
$inventoryConsumers = @('bin', 'side-screen', 'construction-disabled', 'construction-enabled')
$selectedRoles = @(Get-QualificationRoles $OnlyRoles)

$roleResults = [ordered]@{}
$script:pendingRecovery = $ReconcileAttempt
[IO.Directory]::CreateDirectory($qaRoot) | Out-Null
$suitePath = Get-OrdinaryPath (Join-Path $qaRoot 'release-qualification.lock')
$suiteLock = [IO.File]::Open($suitePath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try {
    foreach ($role in $selectedRoles) {
        if ($ResumeResults.ContainsKey($role)) { $roleResults[$role] = Read-RoleResult $role $ResumeResults[$role] }
    }
    $requiresLaunch = $roleResults.Count -lt $selectedRoles.Count
    if ($requiresLaunch) { Assert-OptionsAbsent }
    $comparisons = @($roleResults.Values | Where-Object { $_.ComparisonId } | ForEach-Object { $_.ComparisonId } | Select-Object -Unique)
    if ($comparisons.Count -gt 1) { throw 'The resumed construction arms belong to different comparisons.' }
    $comparisonId = if ($comparisons.Count -eq 1) { $comparisons[0] } else { [guid]::NewGuid().ToString('N') }

    foreach ($role in $selectedRoles) {
        if ($roleResults.Contains($role)) { continue }
        if ($role -like 'save-*') {
            $sentinel = $fixtures['blueprints-intervening']
            $roleResults[$role] = Start-Role $role @('--fixture-kind', $role.Substring(5), '--bin-id', [string]$saveReloadTargets.binId, '--tile-id', [string]$saveReloadTargets.tileId,
                '--intervening-save', $sentinel.Path, '--intervening-sha256', $sentinel.sha256, '--phase-seconds', [string]$SavePhaseSeconds,
                '--acknowledge-saved-mod-notice', '--prepare-rocket-supply', '--verify-reloaded-filter', '--prepare-refusal-piles', '--stage-refusal-piles', '--hold-refusal-temperature') $SaveTimeoutSeconds
            continue
        }
        if ($role -eq 'inventory') {
            $roleResults[$role] = Start-Role $role @() $TimeoutSeconds
            continue
        }
        if (!$roleResults['inventory'].Qualified) {
            throw 'Release qualification is incomplete. Bin, side-screen and construction roles require a qualified inventory.'
        }
        $basis = @('--inventory-result', $roleResults['inventory'].Path)
        if ($role -in 'bin', 'side-screen') {
            $controls = $basis + @('--bin-cell', '137495', '--phase-seconds', '90', '--enable-ceramic-in-copy')
            if ($role -eq 'bin') { $controls += @('--minimum-kelvin', '250', '--below-kelvin', '295') }
            $roleResults[$role] = Start-Role $role $controls $TimeoutSeconds
            continue
        }
        $site = $basis + @('--site-cell', '137496', '--comparison-id', $comparisonId, '--phase-seconds', '45')
        if ($role -eq 'construction-disabled') {
            Assert-OptionsAbsent
            $roleResults[$role] = Start-Role $role ($site + @('--arm', 'disabled')) $TimeoutSeconds
        } elseif ($role -eq 'construction-enabled') {
            $owned = New-ConstructionOptions
            try {
                $enabled = Start-Role $role ($site + @('--arm', 'enabled')) $TimeoutSeconds
            } finally { Remove-ConstructionOptions $owned }
            $roleResults[$role] = $enabled
        }
    }
    $resultPaths = [ordered]@{}
    $qualifiedResults = @()
    $qualifiedLogs = @()
    foreach ($role in $selectedRoles) {
        if (!$roleResults[$role].Qualified) { continue }
        if ((Get-FileHash -LiteralPath $roleResults[$role].Path -Algorithm SHA256).Hash -ne $roleResults[$role].Sha256) {
            throw "A verified result changed during the suite: $role"
        }
        $resultPaths[$role] = $roleResults[$role].Path
        if ($role -ne 'inventory') {
            $qualifiedResults += $roleResults[$role].Path
            $qualifiedLogs += $roleResults[$role].Log
        }
    }
    Assert-ProfileReady -RequireAbsentOptions:$requiresLaunch
    $inconclusiveRoles = @($roleResults.Keys | Where-Object { !$roleResults[$_].Qualified })
    if ($inconclusiveRoles.Count) {
        throw "Release qualification is incomplete. Retry the inconclusive roles: $($inconclusiveRoles -join ', ')."
    }
    if ($null -ne $OnlyRoles) {
        [ordered]@{ Candidate = $Candidate; CandidateDigest = $CandidateDigest; SelectedRoles = $selectedRoles;
            Results = $resultPaths; Logs = $qualifiedLogs; BundleManifest = $null; Qualification = $null } | ConvertTo-Json -Depth 8
        return
    }
    $qualification = Invoke-Pipeline (@('test-in-game', 'qualify-release', '--candidate', $Candidate, '--candidate-digest', $CandidateDigest,
        '--fixture-manifest', $manifestPath, '--result') + $qualifiedResults + @('--log') + $qualifiedLogs + @('--private-output', $PrivateOutput))
    if ($qualification.Code -ne 0) { throw "Release qualification did not pass (pipeline exit $($qualification.Code)). $($qualification.Output.Trim())" }
    $proof = $qualification.Output | ConvertFrom-Json -AsHashtable
    $bundleManifest = Get-OrdinaryPath $proof.manifest
    if (![IO.File]::Exists($bundleManifest) -or [IO.Path]::GetDirectoryName($bundleManifest) -ne $PrivateOutput -or
        [IO.Path]::GetFileName($bundleManifest) -cne 'release-gameplay-evidence.json') {
        throw 'The qualifier did not produce its manifest in the declared private output directory.'
    }
    [ordered]@{ Candidate = $Candidate; CandidateDigest = $CandidateDigest; Results = $resultPaths; Logs = $qualifiedLogs;
        PrivateOutput = $PrivateOutput; BundleManifest = $bundleManifest; Qualification = $proof } | ConvertTo-Json -Depth 8
} catch {
    foreach ($role in $roleResults.Keys) {
        if ($roleResults[$role].Qualified) {
            [Console]::Error.WriteLine("Reusable $role result: $($roleResults[$role].Path)")
        }
    }
    throw
} finally { $suiteLock.Dispose() }
