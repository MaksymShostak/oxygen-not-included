[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $CompanionAssembly,
    [Parameter(Mandatory)] [string] $EvidenceDirectory
)

# PowerShell 7 on Windows. Exercise the compiled companion against a genuine current-user-only
# server. The client must derive server identity from the connected pipe and the separate permit.
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This check requires a Windows named pipe.' }
$root = [IO.Path]::GetFullPath($EvidenceDirectory)
if ([IO.Directory]::Exists($root)) { throw 'Select a fresh fixture directory.' }
$folder = [IO.Directory]::CreateDirectory([IO.Path]::Combine($root, 'MaksymShostak', 'OniPlayerTests'))
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path -LiteralPath $CompanionAssembly).Path)
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$read = $assembly.GetType('OniPlayerTests.RunPermit', $true).GetMethod('Read', $flags)
$connect = $assembly.GetType('OniPlayerTests.SmokeConnection', $true).GetMethod('ConnectAuthorized', $flags)
if (!$connect) { throw 'The companion has no independently authorized retail pipe connection entry point.' }
$self = [Diagnostics.Process]::GetCurrentProcess()
$other = $null
try {
    $match = $assembly.GetType('OniPlayerTests.WindowsPipePeer', $true).GetMethod('MatchesProcess', $flags)
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try { $account = $identity.User } finally { $identity.Dispose() }
    $different = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
    if ($different -eq $account) { $different = [Security.Principal.SecurityIdentifier]::new('S-1-5-19') }
    foreach ($trial in 'matching-account','different-account','stale-process') {
        $sid = if ($trial -eq 'different-account') { $different } else { $account }
        $bytes = [byte[]]::new($sid.BinaryLength)
        $sid.GetBinaryForm($bytes, 0)
        $started = [DateTimeOffset]::new($self.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()
        if ($trial -eq 'stale-process') { $started-- }
        $result = $match.Invoke($null, [object[]]@([uint32]$self.Id, [long]$started, $bytes))
        if ($result -ne ($trial -eq 'matching-account')) { throw "Unexpected native process identity in $trial." }
    }
    # Use a separate live process owned by this account as the declared runner for the wrong-PID control.
    $start = [Diagnostics.ProcessStartInfo]::new((Get-Command pwsh -CommandType Application | Select-Object -First 1).Source)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    foreach ($arg in '-NoProfile','-NonInteractive','-Command','[void][Console]::ReadLine()') { $start.ArgumentList.Add($arg) }
    $other = [Diagnostics.Process]::Start($start)
    foreach ($trial in 'matching-server','wrong-server') {
        $attempt = [Guid]::NewGuid().ToString('N')
        $owner = if ($trial -eq 'wrong-server') { $other } else { $self }
        $record = @{
            schemaVersion = 1; state = 'armed'; attemptId = $attempt; nonce = ('b' * 64); sessionId = $self.SessionId
            profileScope = 'shared-profile-smoke'; hostProcessId = $owner.Id
            hostStartedMs = [DateTimeOffset]::new($owner.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()
            deadlineUtc = [DateTime]::UtcNow.AddMinutes(1).ToString('O')
        }
        [IO.File]::WriteAllText([IO.Path]::Combine($folder.FullName, 'active-attempt.json'), ($record | ConvertTo-Json -Compress))
        $permit = $read.Invoke($null, [object[]]@($root))
        if ($null -eq $permit) { throw "Invalid fixture permit for $trial." }
        $options = [IO.Pipes.PipeOptions]::Asynchronous -bor [IO.Pipes.PipeOptions]::CurrentUserOnly
        $server = [IO.Pipes.NamedPipeServerStream]::new("OniPlayerTests.v1.$attempt", 'InOut', 1, 'Byte', $options)
        $client = $null
        try {
            $waiting = $server.WaitForConnectionAsync()
            $client = $connect.Invoke($null, [object[]]@($permit))
            if (!$waiting.Wait(5000)) { throw "No actual pipe connection in $trial." }
            if (($null -ne $client) -ne ($trial -eq 'matching-server')) { throw "Unexpected decision in $trial." }
            if ($client) {
                # PowerShell's CLR implements the managed owner check that throws in retail Mono.
                # Inspect the effective client option so a host-only pass cannot hide that regression.
                $instance = [Reflection.BindingFlags]'Instance,NonPublic'
                $stream = $client.GetType().GetField('pipe', $instance).GetValue($client)
                $managedCheck = [IO.Pipes.PipeStream].GetProperty('IsCurrentUserOnly', $instance)
                if ($managedCheck.GetValue($stream)) { throw 'The client selects the unsupported retail Mono owner check.' }
                if (!$managedCheck.GetValue($server)) { throw 'The current-user-only server ACL is missing.' }
            }
        } finally {
            if ($client) { $client.Dispose() }
            $server.Dispose()
        }
    }
} finally {
    if ($other) { $other.StandardInput.Close(); [void]$other.WaitForExit(5000); $other.Dispose() }
    $self.Dispose()
}
'Native account, process lifetime and both live pipe-server controls passed.'
