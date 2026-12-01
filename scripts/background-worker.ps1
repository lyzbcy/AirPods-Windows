param([Parameter(Mandatory)][string]$Request)
$ErrorActionPreference='Stop'
$r=Get-Content -LiteralPath $Request -Raw -Encoding UTF8 | ConvertFrom-Json
$a=$r.args
$result=@{status='fail'}
function Send-Webhook([string]$Url,[string]$Json) {
    if ($Url -notmatch '^https://qyapi\.weixin\.qq\.com/cgi-bin/webhook/send\?key=[a-zA-Z0-9-]+$') { throw 'Invalid feedback endpoint' }
    $response=Invoke-RestMethod -Uri $Url -Method Post -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($Json)) -TimeoutSec 15
    if (!$response.PSObject.Properties['errcode'] -or [int]$response.errcode -ne 0) { throw ('Business response rejected: '+$response.errcode) }
    return $response
}
# Production relay is fixed; no destination supplied by UI or user content.
function Send-Relay([string]$Url,$PayloadArgs,[bool]$WantFile) {
    if ($Url -cne 'https://111.231.25.152:8443/airpods-feedback/feedback') { throw 'Invalid relay endpoint' }
    $request=@{content=[string]$PayloadArgs.payload.markdown.content}
    $missing=$false
    if ($WantFile) {
        try {
            if (!$PayloadArgs.logPath -or !(Test-Path -LiteralPath $PayloadArgs.logPath -PathType Leaf)) { throw 'No log attachment' }
            $request.attachment=[IO.File]::ReadAllText($PayloadArgs.logPath,[Text.Encoding]::UTF8)+"`r`n"+(Get-AdapterTimeoutSummary)+"`r`n"
            if ([Text.Encoding]::UTF8.GetByteCount($request.attachment) -gt 131072) { $request.Remove('attachment'); $missing=$true }
        } catch { $request.Remove('attachment'); $missing=$true }
    }
    $json=$request | ConvertTo-Json -Depth 4 -Compress
    $bytes=[Text.Encoding]::UTF8.GetBytes($json)
    if ($bytes.Length -gt 262144) { $request.Remove('attachment'); $missing=$true; $bytes=[Text.Encoding]::UTF8.GetBytes(($request|ConvertTo-Json -Depth 4 -Compress)) }
    [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
    $reply=Invoke-RestMethod -Uri $Url -Method Post -ContentType 'application/json; charset=utf-8' -Body $bytes -TimeoutSec 45 -MaximumRedirection 0
    if ($reply.status -notin 'ok','nofile') { throw 'Relay did not confirm delivery' }
    if ($missing -and $reply.status -eq 'ok') { return 'nofile' }
    return [string]$reply.status
}
# Only run for explicitly consented issue attachments. Never read Message,
# Properties, machine name, event XML or other event providers.
function Get-AdapterTimeoutSummary {
    param([datetime]$Now=(Get-Date),[scriptblock]$Query={
        param($Filter,$Limit)
        Get-WinEvent -FilterHashtable $Filter -MaxEvents $Limit -ErrorAction Stop
    })
    $limit=20
    $prefix='bluetoothAdapterEvents provider=BTHUSB id=3 windowHours=24 notRootCause=true'
    try {
        $events=@(& $Query @{LogName='System';ProviderName='BTHUSB';Id=3;StartTime=$Now.AddHours(-24);EndTime=$Now} $limit)
        if (!$events.Count) { return "$prefix status=ok count=0 capped=false latestAgeMinutes=none" }
        $latest=($events | ForEach-Object { $_.TimeCreated } | Sort-Object -Descending | Select-Object -First 1)
        $age='unknown'
        if ($latest -is [datetime]) { $age=[int][Math]::Max(0,[Math]::Floor(($Now-$latest).TotalMinutes)) }
        $count=[Math]::Min($limit,$events.Count)
        $capped=($events.Count -ge $limit).ToString().ToLowerInvariant()
        return "$prefix status=ok count=$count capped=$capped latestAgeMinutes=$age"
    } catch {
        if ($_.FullyQualifiedErrorId -like 'NoMatchingEventsFound*') {
            return "$prefix status=ok count=0 capped=false latestAgeMinutes=none"
        }
        return "$prefix status=unavailable"
    }
}
try {
    switch ($r.kind) {
        {$_ -in 'checkupdate','stageupdate'} {
            Import-Module (Join-Path $PSScriptRoot 'UpdateCore.psm1') -Force
            $release=Get-ApprovedRelease -CurrentVersion $a.version
            if (!$release) { $result.status='current';break }
            $result.version=$release.Version
            if ($r.kind -eq 'checkupdate') { $result.status='available';break }
            # Metadata and digest are fetched again here; no URL from the web page.
            $zip=Join-Path (Split-Path $Request) 'update.zip'
            $null=Receive-VerifiedUpdateArchive -Release $release -OutFile $zip -ProgressFile (Join-Path (Split-Path $Request) 'update-progress.txt')
            $exe=Expand-VerifiedUpdate -Zip $zip -Sha256 $release.Sha256 -Destination (Join-Path (Split-Path $Request) 'unpacked')
            $result.candidate=$exe; $result.hash=(Get-FileHash -LiteralPath $exe).Hash; $result.status='ready'
        }
        'feedback' {
            if ($a.relay) { $result.status=Send-Relay $a.relay $a $false; break }
            $null=Send-Webhook $a.webhook ($a.payload | ConvertTo-Json -Compress -Depth 8)
            $result.status='ok'
        }
        'issue' {
            if ($a.relay) { $result.status=Send-Relay $a.relay $a ([bool]$a.wantFile); break }
            $null=Send-Webhook $a.webhook ($a.payload | ConvertTo-Json -Compress -Depth 8)
            $result.status='ok'
            if ($a.wantFile) {
                try {
                    if (!$a.logPath -or !(Test-Path -LiteralPath $a.logPath -PathType Leaf)) { throw 'No log attachment' }
                    Add-Type -AssemblyName System.Net.Http
                    $client=New-Object Net.Http.HttpClient
                    $client.Timeout=[TimeSpan]::FromSeconds(15)
                    $boundary='----apb'+[guid]::NewGuid().ToString('N')
                    $header='--'+$boundary+"`r`n"+'Content-Disposition: form-data; name="media"; filename="AirPodsBuddy-log.txt"'+"`r`nContent-Type: text/plain`r`n`r`n"
                    $adapterSummary=Get-AdapterTimeoutSummary
                    $bytes=[Text.Encoding]::UTF8.GetBytes($header)+[IO.File]::ReadAllBytes($a.logPath)+[Text.Encoding]::UTF8.GetBytes("`r`n"+$adapterSummary+"`r`n")+[Text.Encoding]::UTF8.GetBytes("`r`n--$boundary--`r`n")
                    $body=New-Object Net.Http.ByteArrayContent(,$bytes)
                    $body.Headers.TryAddWithoutValidation('Content-Type','multipart/form-data; boundary='+$boundary)|Out-Null
                    try {
                        $response=$client.PostAsync(($a.webhook.Replace('/send?','/upload_media?')+'&type=file'),$body).Result
                        $response.EnsureSuccessStatusCode()|Out-Null
                        $upload=$response.Content.ReadAsStringAsync().Result | ConvertFrom-Json
                        if ($upload.errcode -ne 0 -or !$upload.media_id) { throw 'Attachment upload rejected' }
                        $null=Send-Webhook $a.webhook (@{msgtype='file';file=@{media_id=$upload.media_id}}|ConvertTo-Json -Compress)
                    } finally { $body.Dispose();$client.Dispose() }
                } catch { $result.status='nofile' }
            }
        }
        'bluetooth' {
            Import-Module (Join-Path $PSScriptRoot 'KsBluetooth.psm1') -Force
            $ks=Invoke-KsBluetooth -Address ([string]$a.address) -Action ([string]$a.action) -Microphone ([bool]$a.mic) -MicRestore ([bool]$a.micRestore) -PreferHfp ([bool]$a.preferHfp)
            foreach($key in $ks.Keys){if($null -ne $ks[$key]){$result[$key]=$ks[$key]}}
        }
        'usbipsetup' {
            Import-Module (Join-Path $PSScriptRoot 'UsbIpSetup.psm1') -Force
            $result=Invoke-UsbIpSetup -Executable ([string]$a.executable) -Directory (Join-Path $env:LOCALAPPDATA 'AirPodsBuddy\usbip')
        }
        'usbipstatus' {
            Import-Module (Join-Path $PSScriptRoot 'UsbIpSetup.psm1') -Force
            $result.driver = Get-UsbIpInstallState
            $result.recovery = Get-UsbIpRecoveryRecordState
            $result.status = 'ok'
        }
        default { throw 'Unknown worker task' }
    }
} catch { $result.status='fail'; if ($r.kind -in 'feedback','issue') { $result.error='Feedback transport failed' } else { $result.error=$_.Exception.Message.Replace("`r",' ').Replace("`n",' ') } }
finally {
    $lines=@($result.GetEnumerator() | ForEach-Object { $_.Key+'='+[string]$_.Value })
    [IO.File]::WriteAllLines($r.result+'.tmp',$lines,(New-Object Text.UTF8Encoding $false))
    [IO.File]::Move($r.result+'.tmp',$r.result)
}
if ($result.status -eq 'fail') {exit 1}
