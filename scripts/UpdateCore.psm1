Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ApprovedRelease {
    param([string]$CurrentVersion, [scriptblock]$Fetch)
    if (!$Fetch) { $Fetch = { Invoke-RestMethod -Uri 'https://api.github.com/repos/lyzbcy/AirPods-Windows/releases/latest' -Headers @{'User-Agent'='AirPodsBuddy'} -TimeoutSec 20 -MaximumRedirection 0 } }
    $release = & $Fetch
    if ($release.draft -or $release.prerelease -or $release.tag_name -notmatch '^v?(\d+\.\d+\.\d+)$') { throw 'Invalid release metadata' }
    $version = $Matches[1]
    if ([version]$version -le [version]$CurrentVersion) { return $null }
    $assets = @($release.assets | Where-Object name -CEQ 'AirPodsBuddy-Windows.zip')
    if ($assets.Count -ne 1) { throw 'Release must contain exactly one Windows archive' }
    $asset = $assets[0]
    if ($asset.browser_download_url -cnotmatch '^https://github\.com/lyzbcy/AirPods-Windows/releases/download/v?[0-9]+\.[0-9]+\.[0-9]+/AirPodsBuddy-Windows\.zip$') { throw 'Unapproved asset URL' }
    if ($asset.browser_download_url.Split('/')[-2] -cne $release.tag_name) { throw 'Release tag mismatch' }
    if (!$asset.PSObject.Properties['digest'] -or $asset.digest -notmatch '^sha256:([a-fA-F0-9]{64})$') { throw 'Release has no authoritative SHA256 digest; automatic installation withheld' }
    $digest=$Matches[1].ToUpperInvariant()
    $size=0L
    if (!$asset.PSObject.Properties['size'] -or [string]$asset.size -notmatch '^[1-9][0-9]*$' -or
        ![long]::TryParse([string]$asset.size,[ref]$size) -or $size -gt 100MB) { throw 'Invalid release archive size' }
    return @{Version=$version;Url=[string]$asset.browser_download_url;Sha256=$digest;Size=$size}
}

# The official metadata fixes the asset, size and hash. Public mirrors only
# carry bytes; neither user content nor a mirror determines the update target.
function Get-UpdateDownloadLines($Release) {
    $size=0L
    if ($Release.Url -cnotmatch '^https://github\.com/lyzbcy/AirPods-Windows/releases/download/v?[0-9]+\.[0-9]+\.[0-9]+/AirPodsBuddy-Windows\.zip$' -or
        $Release.Sha256 -notmatch '^[a-fA-F0-9]{64}$' -or ![long]::TryParse([string]$Release.Size,[ref]$size) -or
        $size -lt 1 -or $size -gt 100MB) { throw 'Invalid approved archive' }
    @(
        @{Id='direct';Url=[string]$Release.Url}
        @{Id='ghproxy';Url='https://gh-proxy.com/'+[string]$Release.Url}
        @{Id='ghfast';Url='https://ghfast.top/'+[string]$Release.Url}
    )
}

function Get-UpdateWaitMs($Clock,[double]$Deadline,[int]$Maximum) {
    $remaining=[Math]::Floor(($Deadline-$Clock.Elapsed.TotalSeconds)*1000)
    if ($remaining -le 0) { throw 'Archive download deadline exceeded' }
    return [int][Math]::Min($remaining,$Maximum)
}

function Test-UpdateTransferUri([uri]$Uri) {
    return $Uri.IsAbsoluteUri -and $Uri.Scheme -ceq 'https' -and $Uri.Port -eq 443 -and
        !$Uri.UserInfo -and $Uri.Host -in @('github.com','release-assets.githubusercontent.com','objects.githubusercontent.com','gh-proxy.com','ghfast.top')
}

function Open-UpdateTransfer([string]$Url,$Clock,[double]$Deadline,[int]$PrefixBytes=0) {
    $uri=[uri]$Url
    for ($redirect=0;$redirect -le 5;$redirect++) {
        if (!(Test-UpdateTransferUri $uri)) { throw 'Unapproved download transport' }
        $request=[Net.HttpWebRequest]::Create($uri)
        $request.UserAgent='AirPodsBuddy'
        $request.AllowAutoRedirect=$false
        $request.UseDefaultCredentials=$false
        $request.Timeout=Get-UpdateWaitMs $Clock $Deadline 8000
        $request.ReadWriteTimeout=Get-UpdateWaitMs $Clock $Deadline 5000
        if ($PrefixBytes -gt 0) { $request.AddRange(0,$PrefixBytes-1) }
        try { $response=$request.GetResponse() }
        catch [Net.WebException] {
            if ($_.Exception.Response) { $_.Exception.Response.Dispose() }
            throw
        }
        if ([int]$response.StatusCode -in @(301,302,303,307,308)) {
            try {
                $location=$response.Headers['Location']
                if (!$location) { throw 'Missing download redirect' }
                $uri=[uri]::new($uri,$location)
            } finally { $response.Dispose() }
            continue
        }
        return $response
    }
    throw 'Too many download redirects'
}

function Probe-UpdateTransfer([string]$Url,[long]$Size,$Clock,[double]$Deadline,
    [scriptblock]$Open={param($u,$c,$d,$n) Open-UpdateTransfer $u $c $d $n}) {
    $started=$Clock.Elapsed.TotalSeconds
    $count=[int][Math]::Min(65536,$Size)
    $response=& $Open $Url $Clock $Deadline $count
    $stream=$null
    try {
        $code=[int]$response.StatusCode
        if ($code -eq 206) {
            if ($response.Headers['Content-Range'] -cne "bytes 0-$($count-1)/$Size" -or
                ($response.ContentLength -ge 0 -and $response.ContentLength -ne $count)) { throw 'Unexpected probe range' }
        } elseif ($code -ne 200 -or ($response.ContentLength -ge 0 -and $response.ContentLength -ne $Size)) {
            throw 'Unexpected probe response'
        }
        $stream=$response.GetResponseStream()
        $buffer=New-Object byte[] $count
        $have=0
        while ($have -lt $count) {
            $wait=Get-UpdateWaitMs $Clock $Deadline 5000
            if ($stream.CanTimeout) { $stream.ReadTimeout=$wait }
            $read=$stream.Read($buffer,$have,$count-$have)
            if ($read -le 0) { throw 'Truncated probe response' }
            $have+=$read
        }
        return [Math]::Max(0.001,$Clock.Elapsed.TotalSeconds-$started)
    } finally {
        if ($stream) { $stream.Dispose() }
        $response.Dispose()
    }
}

function Write-UpdateProgress([string]$Path,[string]$Phase,[string]$Line,[long]$Bytes,[long]$Total,[long]$Speed=0) {
    if (!$Path) { return }
    try {
        $tmp=$Path+'.tmp'
        [IO.File]::WriteAllLines($tmp,[string[]]@("phase=$Phase","line=$Line","bytes=$Bytes","total=$Total","speed=$Speed"),[Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($Path)) { [IO.File]::Delete($Path) }
        [IO.File]::Move($tmp,$Path)
    } catch { } # Presentation cannot change download acceptance.
}

function Copy-UpdateTransfer([string]$Url,[string]$Part,[long]$Size,$Clock,[double]$Deadline,[string]$Line,[string]$ProgressFile,[bool]$HasFallback,
    [scriptblock]$Open={param($u,$c,$d) Open-UpdateTransfer $u $c $d}) {
    $response=& $Open $Url $Clock $Deadline
    $stream=$null;$file=$null
    try {
        if ([int]$response.StatusCode -ne 200 -or ($response.ContentLength -ge 0 -and $response.ContentLength -ne $Size)) { throw 'Unexpected archive response' }
        $stream=$response.GetResponseStream()
        $file=[IO.File]::Open($Part,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
        $buffer=New-Object byte[] 65536
        $have=0L;$started=$Clock.Elapsed.TotalSeconds;$reported=$started-1
        while ($true) {
            $wait=Get-UpdateWaitMs $Clock $Deadline 5000
            if ($stream.CanTimeout) { $stream.ReadTimeout=$wait }
            $read=$stream.Read($buffer,0,$buffer.Length)
            if ($read -le 0) { break }
            if ($have+$read -gt $Size) { throw 'Archive exceeds approved size' }
            $file.Write($buffer,0,$read);$have+=$read
            $now=$Clock.Elapsed.TotalSeconds;$elapsed=$now-$started
            $speed=$have/[Math]::Max(0.01,$elapsed)
            if ($HasFallback -and $elapsed -ge 5 -and $have -lt $Size -and
                $speed -lt (($Size-$have)/[Math]::Max(1,$Deadline-$now))) { throw 'Download line too slow for remaining budget' }
            if ($now-$reported -ge 0.4) {
                Write-UpdateProgress $ProgressFile 'download' $Line $have $Size ([long]$speed)
                $reported=$now
            }
        }
        if ($have -ne $Size) { throw 'Truncated archive' }
    } finally {
        if ($file) { $file.Dispose() }
        if ($stream) { $stream.Dispose() }
        $response.Dispose()
    }
}

function Receive-VerifiedUpdateArchive {
    param([Parameter(Mandatory)]$Release,[Parameter(Mandatory)][string]$OutFile,[string]$ProgressFile='',
        [ValidateRange(10,90)][int]$MaxTotalSeconds=88,
        [scriptblock]$Probe={param($u,$s,$c,$d) Probe-UpdateTransfer $u $s $c $d},
        [scriptblock]$Transfer={param($u,$p,$s,$c,$d,$l,$f,$more) Copy-UpdateTransfer $u $p $s $c $d $l $f $more})
    $lines=@(Get-UpdateDownloadLines $Release)
    if ([IO.File]::Exists($OutFile) -or [IO.Directory]::Exists($OutFile)) { throw 'Archive destination already exists' }
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $ranked=@()
    foreach ($line in $lines) {
        $elapsed=[double]::MaxValue
        Write-UpdateProgress $ProgressFile 'probe' $line.Id 0 $Release.Size
        try {
            $probeDeadline=[Math]::Min($MaxTotalSeconds,$clock.Elapsed.TotalSeconds+4)
            $measured=& $Probe $line.Url $Release.Size $clock $probeDeadline
            if ($measured -is [double] -and $measured -gt 0 -and ![double]::IsNaN($measured) -and ![double]::IsInfinity($measured)) { $elapsed=$measured }
        } catch { }
        $ranked+=@{Id=$line.Id;Url=$line.Url;Elapsed=$elapsed}
    }
    $ordered=@($ranked | Sort-Object { $_.Elapsed })
    for ($i=0;$i -lt $ordered.Count;$i++) {
        if ($clock.Elapsed.TotalSeconds -ge $MaxTotalSeconds) { break }
        $line=$ordered[$i]
        $part=$OutFile+'.part-'+[guid]::NewGuid().ToString('N')
        Write-UpdateProgress $ProgressFile 'download' $line.Id 0 $Release.Size
        try {
            & $Transfer $line.Url $part $Release.Size $clock $MaxTotalSeconds $line.Id $ProgressFile ($i -lt $ordered.Count-1)
            $null=Get-UpdateWaitMs $clock $MaxTotalSeconds 1000
            Write-UpdateProgress $ProgressFile 'verify' $line.Id $Release.Size $Release.Size
            if (!(Test-Path -LiteralPath $part -PathType Leaf) -or
                (Get-Item -LiteralPath $part).Length -ne $Release.Size -or
                (Get-FileHash -LiteralPath $part -Algorithm SHA256).Hash -ne $Release.Sha256) { throw 'Archive verification failed' }
            $null=Get-UpdateWaitMs $clock $MaxTotalSeconds 1000
            [IO.File]::Move($part,$OutFile)
            return @{Line=$line.Id;Bytes=$Release.Size}
        } catch { } finally {
            if ([IO.File]::Exists($part)) { try { [IO.File]::Delete($part) } catch { } }
        }
    }
    throw 'No verified update archive could be downloaded'
}

function Expand-VerifiedUpdate {
    param([string]$Zip, [string]$Sha256, [string]$Destination)
    if ((Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash -ne $Sha256) { throw 'Archive SHA256 mismatch' }
    if (Test-Path -LiteralPath $Destination) { throw 'Staging destination already exists' }
    New-Item -ItemType Directory -Path $Destination | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        $root = [IO.Path]::GetFullPath($Destination).TrimEnd('\') + '\'
        $total = 0L
        foreach ($entry in $archive.Entries) {
            $total += $entry.Length
            if ($total -gt 100MB) { throw 'Archive exceeds expanded size limit' }
            $path = [IO.Path]::GetFullPath((Join-Path $root $entry.FullName))
            if (!$path.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) -or $entry.FullName.Contains(':')) { throw 'Archive path traversal' }
            if (($entry.ExternalAttributes -shr 16 -band 0xF000) -eq 0xA000) { throw 'Archive symlink rejected' }
        }
        $files = @($archive.Entries | Where-Object FullName -CEQ 'AirPodsBuddy.exe')
        if ($files.Count -ne 1) { throw 'Expected root AirPodsBuddy.exe' }
        $exe = Join-Path $root 'AirPodsBuddy.exe'
        [IO.Compression.ZipFileExtensions]::ExtractToFile($files[0],$exe,$false)
        $stream=[IO.File]::OpenRead($exe)
        try { if ($stream.ReadByte() -ne 77 -or $stream.ReadByte() -ne 90) { throw 'Candidate is not a PE executable' } } finally { $stream.Dispose() }
        return $exe
    } finally { $archive.Dispose() }
}

function Invoke-UpdateTransaction {
    param([string]$Candidate,[string]$Destination,[string]$ExpectedHash,[scriptblock]$HealthCheck)
    if ((Get-FileHash -LiteralPath $Candidate -Algorithm SHA256).Hash -ne $ExpectedHash) { throw 'Candidate hash mismatch' }
    if (!(Test-Path -LiteralPath $Destination -PathType Leaf)) { throw 'Installed executable missing' }
    $originalHash=(Get-FileHash -LiteralPath $Destination -Algorithm SHA256).Hash
    $token=[guid]::NewGuid().ToString('N')
    $backup=$Destination+'.backup-'+$token
    $stage=$Destination+'.stage-'+$token
    Copy-Item -LiteralPath $Candidate -Destination $stage -ErrorAction Stop
    if ((Get-FileHash -LiteralPath $stage).Hash -ne $ExpectedHash) { throw 'Staged copy hash mismatch' }
    $replaced=$false
    try {
        [IO.File]::Replace($stage,$Destination,$backup,$true)
        $replaced=$true
        if ((Get-FileHash -LiteralPath $backup).Hash -ne $originalHash) { throw 'Original backup hash mismatch' }
        if (!(& $HealthCheck $Destination)) { throw 'New application health check failed' }
        return @{Status='ok';Backup=$backup;Hash=$ExpectedHash}
    } catch {
        $reason=$_.Exception.Message
        if ($replaced) {
            if ((Get-FileHash -LiteralPath $backup).Hash -ne $originalHash) { throw 'ROLLBACK_FAILED: backup does not match original executable; no restart authorized' }
            Copy-Item -LiteralPath $backup -Destination $Destination -Force -ErrorAction Stop
            if ((Get-FileHash -LiteralPath $Destination).Hash -ne $originalHash) { throw 'ROLLBACK_FAILED: restored executable hash mismatch; no restart authorized' }
        }
        throw "Update rolled back: $reason"
    } finally {
        if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Force }
    }
}

# Keeps only the newest rollback copies written by Invoke-UpdateTransaction.
# Only files this module created are eligible: <exe>.backup-<32 hex>. Call it after
# a healthy swap, never on a failure path, because the newest copy is the way back.
function Remove-UpdateBackups {
    param([Parameter(Mandatory)][string]$Destination,[ValidateRange(1,10)][int]$Keep=2)
    $full=[IO.Path]::GetFullPath($Destination)
    $pattern='^'+[regex]::Escape([IO.Path]::GetFileName($full))+'\.backup-[0-9a-f]{32}$'
    $removed=@()
    # Housekeeping must never turn a completed update into a reported failure.
    try {
        $backups=@(Get-ChildItem -LiteralPath (Split-Path -Parent $full) -File |
            Where-Object { $_.Name -cmatch $pattern } |
            Sort-Object LastWriteTimeUtc,Name -Descending)
        foreach($old in @($backups | Select-Object -Skip $Keep)) {
            try { Remove-Item -LiteralPath $old.FullName -Force -ErrorAction Stop; $removed+=$old.Name }
            catch { Write-Warning ('Old update backup kept: '+$_.Exception.Message) }
        }
    } catch { Write-Warning ('Old update backups left in place: '+$_.Exception.Message) }
    return ,$removed
}
Export-ModuleMember -Function Get-ApprovedRelease,Receive-VerifiedUpdateArchive,Expand-VerifiedUpdate,Invoke-UpdateTransaction,Remove-UpdateBackups
