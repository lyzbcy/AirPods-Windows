# WPods one-click setup: fetch the pinned official release, verify it, run its own installer.
# The page never supplies a URL, a path or a hash. A public mirror may carry the bytes; only the
# SHA-256 that GitHub publishes for the asset decides whether a file is allowed to run, and it is
# checked again right before elevation. The installer stays interactive on purpose: its own terms
# explain the Bluetooth adapter takeover, and the user accepts them in the installer's window.
# ASCII only: Windows PowerShell 5.1 reads BOM-less files as ANSI.

$script:Release = @{
    Version = '0.4.4'
    FileName = 'WPods-Setup-0.4.4.exe'
    Size    = [long]99220852
    Sha256  = 'abce60c00977c320155268553456497b1207085cad167b6aa33bb6358b4d529a'
    Url     = 'https://github.com/FPNDev/wpods/releases/download/v0.4.4/WPods-Setup.exe'
    Service = 'WPodsService'
}

# The same public lines the software centre offers. Direct GitHub is last: measured at ~9 KB/s
# on the reference network, while the mirrors finished the whole file in seconds.
$script:Lines = @(
    @{ Id = 'ghproxy'; Prefix = 'https://gh-proxy.com/' },
    @{ Id = 'ghfast';  Prefix = 'https://ghfast.top/' },
    @{ Id = 'direct';  Prefix = '' }
)

$script:ProgressKeys = 'phase', 'bytes', 'total', 'speed', 'line', 'detail', 'service', 'elapsed'

function Get-WPodsRelease { return $script:Release.Clone() }

# A line may carry its own Url (offline fixtures); production lines only carry a Prefix.
function Get-WPodsLineUrls([string]$Preferred = '', $Release = $script:Release, $Lines = $script:Lines) {
    $ordered = @($Lines)
    if ($Preferred) {
        $ordered = @($Lines | Where-Object { $_.Id -eq $Preferred }) + @($Lines | Where-Object { $_.Id -ne $Preferred })
    }
    foreach ($line in $ordered) {
        $url = if ($line.ContainsKey('Url')) { [string]$line.Url } else { [string]$line.Prefix + [string]$Release.Url }
        @{ Id = $line.Id; Url = $url }
    }
}

function Write-SetupProgress([string]$Path, [hashtable]$Fields) {
    if (!$Path) { return }
    $lines = @(foreach ($key in $script:ProgressKeys) {
        if ($Fields.ContainsKey($key) -and $null -ne $Fields[$key]) { '{0}={1}' -f $key, [string]$Fields[$key] }
    })
    $utf8 = New-Object Text.UTF8Encoding $false
    $tmp = "$Path.tmp"
    try {
        [IO.File]::WriteAllLines($tmp, [string[]]$lines, $utf8)
        if ([IO.File]::Exists($Path)) { [IO.File]::Delete($Path) }
        [IO.File]::Move($tmp, $Path)
    } catch {
        try { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } } catch {}
        try { [IO.File]::WriteAllLines($Path, [string[]]$lines, $utf8) } catch {}
    }
}

function Get-FileSha256([string]$Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $stream = [IO.File]::OpenRead($Path)
    try { return ([BitConverter]::ToString($sha.ComputeHash($stream))).Replace('-', '').ToLowerInvariant() }
    finally { $stream.Dispose(); $sha.Dispose() }
}

function Test-PinnedFile([string]$Path, $Release) {
    if (![IO.File]::Exists($Path)) { return $false }
    try {
        if ((Get-Item -LiteralPath $Path).Length -ne [long]$Release.Size) { return $false }
        return (Get-FileSha256 $Path) -eq ([string]$Release.Sha256).ToLowerInvariant()
    } catch { return $false }
}

function Remove-Quiet([string]$Path) {
    foreach ($candidate in $Path, "$Path.tmp") {
        try { if ([IO.File]::Exists($candidate)) { [IO.File]::Delete($candidate) } } catch {}
    }
}

# Resumable download across the configured lines. A line that cannot connect, stalls, or stays
# under MinBytesPerSec after ProbeSeconds is abandoned; the bytes already received are kept and
# the next line resumes with a Range request. The whole file is hash-checked before it is used.
function Receive-PinnedFile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]$Release,
        [Parameter(Mandatory)][string]$OutFile,
        [Parameter(Mandatory)][string]$ProgressFile,
        [Parameter(Mandatory)][object[]]$Lines,
        [int]$MinBytesPerSec = 30720,
        [int]$ProbeSeconds = 6,
        [int]$StallSeconds = 25,
        [int]$MaxTotalSeconds = 1500
    )
    if (Test-PinnedFile $OutFile $Release) { return @{ ok = $true; Cached = $true; Line = '' } }
    $part = "$OutFile.part"
    $parent = Split-Path -Parent $OutFile
    if ($parent -and ![IO.Directory]::Exists($parent)) { $null = [IO.Directory]::CreateDirectory($parent) }
    if (Test-PinnedFile $part $Release) {
        Move-Item -LiteralPath $part -Destination $OutFile -Force
        return @{ ok = $true; Cached = $true; Line = '' }
    }
    $notes = @()
    Add-Type -AssemblyName System.Net.Http
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $size = [long]$Release.Size
    foreach ($line in $Lines) {
        $have = 0
        if ([IO.File]::Exists($part)) { $have = (Get-Item -LiteralPath $part).Length }
        if ($have -ge $size) { break }
        $client = New-Object Net.Http.HttpClient
        $response = $null; $stream = $null; $file = $null
        try {
            $client.Timeout = [TimeSpan]::FromSeconds(15)
            $request = New-Object Net.Http.HttpRequestMessage([Net.Http.HttpMethod]::Get, [string]$line.Url)
            if ($have -gt 0) { $request.Headers.Range = New-Object Net.Http.Headers.RangeHeaderValue([long]$have, $null) }
            $response = $client.SendAsync($request, [Net.Http.HttpCompletionOption]::ResponseHeadersRead).Result
            $code = [int]$response.StatusCode
            if ($code -ne 200 -and $code -ne 206) { throw ('HTTP ' + $code) }
            if ($have -gt 0 -and $code -ne 206) { $have = 0 }   # this line ignored Range: start over here
            $remaining = $response.Content.Headers.ContentLength
            if ($null -eq $remaining) { throw 'unknown content length' }
            if ($have + [long]$remaining -ne $size) { throw 'unexpected content length' }
            $stream = $response.Content.ReadAsStreamAsync().Result
            $mode = if ($have -gt 0 -and $code -eq 206) { [IO.FileMode]::Append } else { [IO.FileMode]::Create }
            $file = New-Object IO.FileStream($part, $mode, [IO.FileAccess]::Write, [IO.FileShare]::Read)
            $buffer = New-Object byte[] 65536
            $probeAt = $clock.Elapsed.TotalSeconds; $probeBytes = [long]0; $probed = $false
            $speed = [double]0; $reported = -10.0
            while ($true) {
                $task = $stream.ReadAsync($buffer, 0, $buffer.Length)
                if (!$task.Wait($StallSeconds * 1000)) { throw 'stalled' }
                $read = $task.Result
                if ($read -le 0) { break }
                $file.Write($buffer, 0, $read)
                $have += $read; $probeBytes += $read
                $now = $clock.Elapsed.TotalSeconds
                if ($now -gt $MaxTotalSeconds) { throw 'download timeout' }
                if (!$probed -and $now - $probeAt -ge $ProbeSeconds) {
                    $speed = $probeBytes / [Math]::Max(0.001, $now - $probeAt)
                    if ($speed -lt $MinBytesPerSec) { throw ('slow line (' + [int]$speed + ' B/s)') }
                    $probed = $true
                }
                if ($now - $reported -ge 0.35) {
                    if (!$probed) { $speed = $probeBytes / [Math]::Max(0.25, $now - $probeAt) }
                    Write-SetupProgress $ProgressFile @{ phase = 'download'; bytes = $have; total = $size; speed = [int]$speed; line = [string]$line.Id }
                    $reported = $now
                }
            }
            $file.Dispose(); $file = $null
            if ($have -ne $size) { throw ('truncated at ' + $have) }
            # A fast line can finish between two periodic reports: always land on 100%.
            Write-SetupProgress $ProgressFile @{ phase = 'download'; bytes = $have; total = $size; speed = 0; line = [string]$line.Id }
            $notes += ($line.Id + ': complete')
            break
        } catch {
            $notes += ($line.Id + ': ' + $_.Exception.Message)
        } finally {
            if ($file) { $file.Dispose() }
            if ($stream) { $stream.Dispose() }
            if ($response) { $response.Dispose() }
            $client.Dispose()
        }
    }
    if (![IO.File]::Exists($part) -or (Get-Item -LiteralPath $part).Length -ne $size) {
        Remove-Quiet $part
        return @{ ok = $false; Code = 'download'; Line = [string]$Lines[0].Id; Notes = ($notes -join '; ') }
    }
    if ((Get-FileSha256 $part) -ne ([string]$Release.Sha256).ToLowerInvariant()) {
        Remove-Quiet $part
        return @{ ok = $false; Code = 'hash'; Line = ''; Notes = ($notes -join '; ') }
    }
    Move-Item -LiteralPath $part -Destination $OutFile -Force
    $used = @($notes | Where-Object { $_ -like '*: complete' })
    return @{ ok = $true; Cached = $false; Line = ($used[-1] -replace ':.*', ''); Notes = ($notes -join '; ') }
}

# -Verb RunAs is the standard UAC consent. The unsigned open-source installer shows up there as
# an unknown publisher; the page explains that beforehand.
function Start-ElevatedInstaller([string]$Path) {
    return (Start-Process -FilePath $Path -WorkingDirectory (Split-Path -Parent $Path) -Verb RunAs -PassThru)
}

function Get-SetupServiceState([string]$Name) {
    $service = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (!$service) { return 'absent' }
    if ($service.Status -eq 'Running') { return 'running' }
    return 'stopped'
}

# Waits for the installer window to close and reports the service milestones it can observe.
# It never estimates the installer's own progress.
function Wait-SetupInstaller($Process, [string]$ServiceName, [string]$ProgressFile, [int]$MaxSeconds = 1800, $StateReader = ${function:Get-SetupServiceState}) {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $seen = ''; $reported = -5; $id = 0
    try { $id = $Process.Id } catch {}
    while ($true) {
        $exited = $true
        try { $exited = $Process.WaitForExit(1000) }
        catch { Start-Sleep -Seconds 1; $exited = -not [bool](Get-Process -Id $id -ErrorAction SilentlyContinue) }
        if ($exited) { break }
        $elapsed = [int]$clock.Elapsed.TotalSeconds
        $state = [string](& $StateReader $ServiceName)
        if ($state -ne $seen -or $elapsed - $reported -ge 3) {
            $seen = $state; $reported = $elapsed
            Write-SetupProgress $ProgressFile @{ phase = 'install'; detail = 'installer'; service = $state; elapsed = $elapsed }
        }
        if ($elapsed -gt $MaxSeconds) { return @{ Status = 'timeout' } }
    }
    $code = $null
    try { $code = $Process.ExitCode } catch { $code = $null }
    return @{ Status = 'ok'; Exit = $code }
}

function Invoke-WPodsSetup {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$ProgressFile,
        [string]$Directory = (Join-Path $env:LOCALAPPDATA 'AirPodsBuddy\wpods'),
        [string]$PreferredLine = '',
        $Release = $script:Release,
        $Lines = $script:Lines,
        [scriptblock]$Downloader = { param($r, $t, $p, $l) Receive-PinnedFile -Release $r -OutFile $t -ProgressFile $p -Lines $l },
        [scriptblock]$Launcher = { param($t) Start-ElevatedInstaller $t },
        [scriptblock]$Waiter = { param($proc, $name, $p) Wait-SetupInstaller $proc $name $p },
        [scriptblock]$StateReader = { param($name) Get-SetupServiceState $name },
        [scriptblock]$Hasher = { param($t) Get-FileSha256 $t }
    )
    $null = New-Item -ItemType Directory -Force -Path $Directory
    $target = Join-Path $Directory ([string]$Release.FileName)
    Write-SetupProgress $ProgressFile @{ phase = 'download'; bytes = 0; total = [long]$Release.Size; speed = 0; line = '' }
    $urls = @(Get-WPodsLineUrls -Preferred $PreferredLine -Release $Release -Lines $Lines)
    $download = & $Downloader $Release $target $ProgressFile $urls
    if (!$download -or !$download.ok) {
        return @{ Status = 'fail'; Phase = 'download'; Code = [string]$download.Code; Line = [string]$download.Line }
    }
    if ($download.Cached) { Write-SetupProgress $ProgressFile @{ phase = 'download'; bytes = [long]$Release.Size; total = [long]$Release.Size; speed = 0; line = '' } }
    Write-SetupProgress $ProgressFile @{ phase = 'install'; detail = 'uac'; service = [string](& $StateReader ([string]$Release.Service)); elapsed = 0 }
    # The file sat on disk since it was fetched: verify it again right before asking for elevation.
    $size = 0
    try { $size = (Get-Item -LiteralPath $target).Length } catch {}
    if ($size -ne [long]$Release.Size -or ([string](& $Hasher $target)) -ne ([string]$Release.Sha256).ToLowerInvariant()) {
        Remove-Quiet $target
        return @{ Status = 'fail'; Phase = 'install'; Code = 'hash'; Line = '' }
    }
    try { $process = & $Launcher $target }
    catch { return @{ Status = 'cancelled'; Phase = 'install'; Line = [string]$download.Line } }
    $wait = & $Waiter $process ([string]$Release.Service) $ProgressFile
    if ($wait.Status -eq 'timeout') { return @{ Status = 'fail'; Phase = 'install'; Code = 'timeout'; Line = [string]$download.Line } }
    $state = [string](& $StateReader ([string]$Release.Service))
    # A non-zero exit code is the installer saying the user backed out of its wizard.
    if ($null -ne $wait.Exit -and [int]$wait.Exit -ne 0 -and $state -eq 'absent') {
        return @{ Status = 'cancelled'; Phase = 'install'; Exit = [int]$wait.Exit; Service = $state; Line = [string]$download.Line }
    }
    return @{ Status = 'ok'; Phase = 'install'; Exit = $wait.Exit; Service = $state; Line = [string]$download.Line }
}

Export-ModuleMember -Function Get-WPodsRelease, Get-WPodsLineUrls, Write-SetupProgress, Get-FileSha256, Test-PinnedFile, Receive-PinnedFile, Get-SetupServiceState, Wait-SetupInstaller, Invoke-WPodsSetup
