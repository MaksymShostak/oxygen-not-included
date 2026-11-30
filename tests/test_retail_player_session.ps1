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
$read = $assembly.GetType('OniPlayerTests.RunPermit', $true).GetMethod('Read', [Reflection.BindingFlags]'Static,NonPublic')
$process = [Diagnostics.Process]::GetCurrentProcess()
try {
    # The independent Windows host supplies the actual process session and start time.
    foreach ($trial in 'matched', 'wrong-session', 'wrong-start') {
        $record = @{
            schemaVersion = 1; state = 'armed'; attemptId = [Guid]::NewGuid().ToString('N'); nonce = ('a' * 64)
            hostProcessId = $process.Id; sessionId = $process.SessionId; profileScope = 'shared-profile-smoke'
            hostStartedMs = [DateTimeOffset]::new($process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds()
            deadlineUtc = [DateTime]::UtcNow.AddMinutes(1).ToString('O')
        }
        if ($trial -eq 'wrong-session') { $record.sessionId++ }
        if ($trial -eq 'wrong-start') { $record.hostStartedMs-- }
        [IO.File]::WriteAllText([IO.Path]::Combine($folder.FullName, 'active-attempt.json'), ($record | ConvertTo-Json -Compress))
        $permit = $read.Invoke($null, [object[]]@($root))
        if (($null -ne $permit) -ne ($trial -eq 'matched')) { throw "Unexpected permit decision for $trial." }
    }
} finally { $process.Dispose() }
'Retail session contract and all three permit decisions passed.'
