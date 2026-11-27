$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSScriptRoot '..\scripts\WPodsSetup.psm1') -Force
$count=0
function Check([string]$Name,[bool]$Ok){
    if(!$Ok){throw "FAIL $Name"}
    $script:count++
    Write-Output "PASS $Name"
}

# A loopback TCP server stands in for the download lines and a scriptblock stands in for the
# installer: nothing leaves this machine and no installer is ever started.
$work=Join-Path ([IO.Path]::GetTempPath()) ('AirPodsBuddy_wpods_test_'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work|Out-Null
$bytes=New-Object byte[] 262144
(New-Object Random 20261127).NextBytes($bytes)
$corrupt=$bytes.Clone();$corrupt[131072]=$corrupt[131072] -bxor 0xFF
$asset=Join-Path $work 'fixture-asset.bin'
[IO.File]::WriteAllBytes($asset,$bytes)
$sha=Get-FileSha256 $asset
$probe=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,0);$probe.Start();$port=$probe.LocalEndpoint.Port;$probe.Stop()
$log=Join-Path $work 'requests.log'
$server=Start-Job -ArgumentList $port,$bytes,$corrupt,$log -ScriptBlock {
    param($port,$bytes,$corrupt,$log)
    $listener=New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback,$port)
    $listener.Start()
    $utf8=New-Object Text.UTF8Encoding $false
    while($true){
        if(!$listener.Pending()){Start-Sleep -Milliseconds 15;continue}
        $client=$listener.AcceptTcpClient()
        try {
            $stream=$client.GetStream()
            $reader=New-Object IO.StreamReader($stream,[Text.Encoding]::ASCII)
            $line=$reader.ReadLine()
            $headers=@{}
            while($null -ne ($h=$reader.ReadLine()) -and $h -ne ''){
                $i=$h.IndexOf(':');if($i -gt 0){$headers[$h.Substring(0,$i).Trim().ToLower()]=$h.Substring($i+1).Trim()}
            }
            [IO.File]::AppendAllText($log,$line+' range='+[string]$headers['range']+"`n",$utf8)
            $path=$line.Split(' ')[1]
            if($path -eq '/missing'){
                $hb=[Text.Encoding]::ASCII.GetBytes("HTTP/1.1 404 Not Found`r`nContent-Length: 0`r`nConnection: close`r`n`r`n")
                $stream.Write($hb,0,$hb.Length);continue
            }
            $body=$bytes;if($path -eq '/corrupt'){$body=$corrupt}
            $from=0;$status='200 OK';$extra=''
            if([string]$headers['range'] -match '^bytes=(\d+)-$'){
                $from=[int]$Matches[1];$status='206 Partial Content'
                $extra="Content-Range: bytes $from-$($body.Length-1)/$($body.Length)`r`n"
            }
            $hb=[Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $status`r`nContent-Length: $($body.Length-$from)`r`nAccept-Ranges: bytes`r`n$extra`Connection: close`r`n`r`n")
            $stream.Write($hb,0,$hb.Length)
            if($path -eq '/stall'){
                $stream.Write($body,$from,[Math]::Min(65536,$body.Length-$from));Start-Sleep -Seconds 5
            } elseif($path -eq '/slow') {
                # A few bytes a second, then a long pause: slower than any real line would ever be.
                for($i=$from;$i -lt [Math]::Min($from+30,$body.Length);$i++){$stream.Write($body,$i,1);Start-Sleep -Milliseconds 150}
                Start-Sleep -Seconds 5
            } else { $stream.Write($body,$from,$body.Length-$from) }
        } catch {} finally { try{$client.Close()}catch{} }
    }
}
try {
    # The fixture must not depend on whatever proxy the machine happens to use.
    [System.Net.WebRequest]::DefaultWebProxy=New-Object System.Net.WebProxy
    $base="http://127.0.0.1:$port"
    $ready=$false
    foreach($i in 1..100){
        try{$c=New-Object Net.Sockets.TcpClient;$c.Connect('127.0.0.1',$port);$c.Close();$ready=$true;break}catch{Start-Sleep -Milliseconds 100}
    }
    if(!$ready){throw 'fixture server did not start'}
    $release=@{Version='0.0.0';FileName='Fixture-Setup.exe';Size=[long]$bytes.Length;Sha256=$sha;Url="$base/ok";Service='FixtureService'}
    # Each line is an Id plus a path on the fixture server.
    function Lines([object[]]$Spec){ @(foreach($s in $Spec){ @{Id=$s.Id;Url="$base$($s.Path)"} }) }
    # True when nothing of the download is left behind: neither the finished file nor its staging part.
    function Nothing-Left([string]$Path){ -not ([IO.File]::Exists($Path) -or [IO.File]::Exists("$Path.part")) }

    $target=Join-Path $work 'ok\Fixture-Setup.exe';$progress=Join-Path $work 'ok-progress.txt'
    $r=Receive-PinnedFile -Release $release -OutFile $target -ProgressFile $progress -Lines @(Lines @{Id='only';Path='/ok'})
    Check 'downloads_and_keeps_only_the_verified_file' ($r.ok -and !$r.Cached -and (Test-Path -LiteralPath $target) -and ![IO.File]::Exists("$target.part") -and (Get-FileSha256 $target) -eq $sha)
    Check 'reports_the_line_that_completed' ($r.Line -eq 'only')
    $text=[IO.File]::ReadAllText($progress)
    Check 'progress_reports_real_bytes_total_and_line' ($text -match "(?m)^bytes=$($bytes.Length)\r?$" -and $text -match "(?m)^total=$($bytes.Length)\r?$" -and $text -match '(?m)^line=only\r?$' -and $text -match '(?m)^phase=download\r?$')
    $again=Receive-PinnedFile -Release $release -OutFile $target -ProgressFile $progress -Lines @(Lines @{Id='only';Path='/ok'})
    Check 'verified_file_is_reused_without_another_download' ($again.ok -and $again.Cached)

    $target=Join-Path $work 'stall\Fixture-Setup.exe'
    $r=Receive-PinnedFile -Release $release -OutFile $target -ProgressFile (Join-Path $work 'stall-progress.txt') -Lines @(Lines @{Id='stalled';Path='/stall'},@{Id='resumed';Path='/ok'}) -StallSeconds 2
    Check 'resumes_on_the_next_line_after_a_stall' ($r.ok -and $r.Line -eq 'resumed' -and (Get-FileSha256 $target) -eq $sha)
    $requests=[IO.File]::ReadAllText($log)
    Check 'resume_continues_with_an_http_range_request' ($requests -match 'range=bytes=65536-')

    $target=Join-Path $work 'slow\Fixture-Setup.exe'
    $r=Receive-PinnedFile -Release $release -OutFile $target -ProgressFile (Join-Path $work 'slow-progress.txt') -Lines @(Lines @{Id='slow';Path='/slow'},@{Id='fast';Path='/ok'}) -ProbeSeconds 1 -StallSeconds 4 -MinBytesPerSec 20000
    Check 'abandons_a_line_that_stays_slow_and_resumes_elsewhere' ($r.ok -and $r.Line -eq 'fast' -and (Get-FileSha256 $target) -eq $sha)

    $target=Join-Path $work 'corrupt\Fixture-Setup.exe'
    $r=Receive-PinnedFile -Release $release -OutFile $target -ProgressFile (Join-Path $work 'corrupt-progress.txt') -Lines @(Lines @{Id='bad';Path='/corrupt'})
    Check 'hash_mismatch_leaves_no_file_to_run' (!$r.ok -and $r.Code -eq 'hash' -and (Nothing-Left $target))

    $target=Join-Path $work 'missing\Fixture-Setup.exe'
    $r=Receive-PinnedFile -Release $release -OutFile $target -ProgressFile (Join-Path $work 'missing-progress.txt') -Lines @(Lines @{Id='gone';Path='/missing'})
    Check 'no_working_line_is_a_download_failure' (!$r.ok -and $r.Code -eq 'download' -and (Nothing-Left $target))

    $urls=@(Get-WPodsLineUrls)
    Check 'public_mirrors_are_tried_before_direct_github' ($urls.Count -eq 3 -and $urls[0].Id -eq 'ghproxy' -and $urls[1].Id -eq 'ghfast' -and $urls[2].Id -eq 'direct')
    $preferred=@(Get-WPodsLineUrls -Preferred 'direct')
    Check 'preferred_line_moves_to_the_front_and_keeps_the_others' ($preferred.Count -eq 3 -and $preferred[0].Id -eq 'direct' -and $preferred[1].Id -eq 'ghproxy' -and $preferred[2].Id -eq 'ghfast')
    $pin=Get-WPodsRelease
    Check 'release_is_pinned_to_the_digest_github_publishes' ($pin.Version -eq '0.4.4' -and $pin.Size -eq 99220852 -and
        $pin.Sha256 -eq 'abce60c00977c320155268553456497b1207085cad167b6aa33bb6358b4d529a' -and
        $pin.Url -eq 'https://github.com/FPNDev/wpods/releases/download/v0.4.4/WPods-Setup.exe' -and $pin.Service -eq 'WPodsService')
    Check 'every_production_line_is_https_and_ends_at_the_pinned_asset' (@($urls | Where-Object { $_.Url -notmatch '^https://' -or !$_.Url.EndsWith($pin.Url) }).Count -eq 0)

    $progress=Join-Path $work 'writer.txt'
    Write-SetupProgress $progress @{phase='download';bytes=5;total=10;cmd='calc.exe';line='ghproxy'}
    $text=[IO.File]::ReadAllText($progress)
    Check 'progress_writer_keeps_only_the_known_keys' ($text -ceq "phase=download`r`nbytes=5`r`ntotal=10`r`nline=ghproxy`r`n")
    Check 'progress_writer_leaves_no_temporary_file' (-not (Test-Path -LiteralPath "$progress.tmp"))

    $state=@{launched=@();waited=0};$fakeProcess=[pscustomobject]@{Id=0}
    $launch={param($t) $state.launched+=$t;return $fakeProcess}
    $orch=Join-Path $work 'orch';$p8=Join-Path $work 'orch-progress.txt';$lines=@(Lines @{Id='only';Path='/ok'})
    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory $orch -Release $release -Lines $lines -Launcher $launch `
        -Waiter {param($proc,$name,$p) $state.waited++;return @{Status='ok';Exit=0}} -StateReader {param($n) 'running'}
    Check 'launches_the_verified_file_exactly_once' ($r.Status -eq 'ok' -and $r.Phase -eq 'install' -and $state.launched.Count -eq 1 -and (Get-FileSha256 $state.launched[0]) -eq $sha -and $state.waited -eq 1)
    Check 'reports_the_service_state_seen_when_the_installer_exits' ($r.Service -eq 'running' -and $r.Line -eq 'only')
    $text=[IO.File]::ReadAllText($p8)
    Check 'asks_for_elevation_only_after_announcing_the_install_stage' ($text -match '(?m)^phase=install\r?$' -and $text -match '(?m)^detail=uac\r?$')

    $state.launched=@()
    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory $orch -Release $release -Lines $lines `
        -Launcher {param($t) $state.launched+=$t;throw 'The operation was canceled by the user.'} -Waiter {param($a,$b,$c) throw 'must not wait'} -StateReader {param($n) 'absent'}
    Check 'declined_elevation_is_reported_as_cancelled' ($r.Status -eq 'cancelled' -and $r.Phase -eq 'install' -and $state.launched.Count -eq 1)

    [IO.File]::WriteAllBytes((Join-Path $orch 'Fixture-Setup.exe'),$corrupt)
    $state.launched=@()
    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory $orch -Release $release -Lines $lines -Launcher $launch `
        -Downloader {param($a,$b,$c,$d) @{ok=$true;Cached=$true;Line='only'}} -Waiter {param($a,$b,$c) throw 'must not wait'} -StateReader {param($n) 'absent'}
    Check 'a_file_swapped_after_download_is_never_launched' ($r.Status -eq 'fail' -and $r.Phase -eq 'install' -and $r.Code -eq 'hash' -and $state.launched.Count -eq 0 -and
        !(Test-Path -LiteralPath (Join-Path $orch 'Fixture-Setup.exe')))

    $state.launched=@();$bad=@{}+$release;$bad.Url="$base/corrupt"
    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory (Join-Path $work 'orch-bad') -Release $bad -Lines @(Lines @{Id='bad';Path='/corrupt'}) -Launcher $launch `
        -Waiter {param($a,$b,$c) throw 'must not wait'} -StateReader {param($n) 'absent'}
    Check 'a_corrupt_download_fails_before_anything_is_launched' ($r.Status -eq 'fail' -and $r.Phase -eq 'download' -and $r.Code -eq 'hash' -and $state.launched.Count -eq 0)

    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory $orch -Release $release -Lines $lines -Launcher $launch `
        -Waiter {param($a,$b,$c) @{Status='ok';Exit=2}} -StateReader {param($n) 'absent'}
    Check 'backing_out_inside_the_installer_is_reported_as_cancelled' ($r.Status -eq 'cancelled' -and $r.Exit -eq 2)
    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory $orch -Release $release -Lines $lines -Launcher $launch `
        -Waiter {param($a,$b,$c) @{Status='ok';Exit=0}} -StateReader {param($n) 'stopped'}
    Check 'an_exited_installer_with_a_stopped_service_is_not_declared_ready' ($r.Status -eq 'ok' -and $r.Service -eq 'stopped')
    $r=Invoke-WPodsSetup -ProgressFile $p8 -Directory $orch -Release $release -Lines $lines -Launcher $launch `
        -Waiter {param($a,$b,$c) @{Status='timeout'}} -StateReader {param($n) 'absent'}
    Check 'an_installer_that_never_exits_is_a_timeout' ($r.Status -eq 'fail' -and $r.Code -eq 'timeout')

    # The real wait loop against a real, short-lived process: nothing is elevated or installed.
    $real=Start-Process -FilePath $env:ComSpec -ArgumentList '/c','exit','3' -WindowStyle Hidden -PassThru
    $w=Wait-SetupInstaller $real 'FixtureService' (Join-Path $work 'wait-progress.txt') -StateReader {param($n) 'stopped'}
    Check 'waits_for_the_real_process_and_reads_its_exit_code' ($w.Status -eq 'ok' -and $w.Exit -eq 3)
} finally {
    Stop-Job $server -ErrorAction SilentlyContinue|Out-Null
    Remove-Job $server -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Output "RESULT failures=0 tests=$count"
