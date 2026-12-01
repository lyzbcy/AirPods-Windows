$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$count=0
function Check([string]$Name,[bool]$Ok){
    if(!$Ok){throw "FAIL $Name"}
    $script:count++
    Write-Output "PASS $Name"
}
function Read-CheckBlock([string]$Path){
    $tokens=$null;$errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile($Path,[ref]$tokens,[ref]$errors)
    if($errors.Count){throw "PowerShell parse failed: $Path"}
    $assignment=$ast.Find({param($node)
        $node -is [Management.Automation.Language.AssignmentStatementAst] -and
        $node.Left.Extent.Text -eq '$check'},$true)
    if(!$assignment){throw "Health check missing: $Path"}
    Invoke-Expression ('$script:checkBlock = '+$assignment.Right.Extent.Text)
    return $script:checkBlock
}
function Start-Process {param($FilePath,$ArgumentList,$WindowStyle,[switch]$PassThru)
    return $script:fakeProcess
}
function Test-Path {param($LiteralPath,$Path) return $true}
function Get-Content {param($LiteralPath,$Path,[switch]$Raw) throw 'simulated unreadable health marker'}
$script:r=[pscustomobject]@{token='0123456789abcdef0123456789abcdef';version='1.2.3'}
$script:healthFile='fixture.ready';$script:receipt='fixture.ready';$script:version='1.2.3';$script:token=$r.token
foreach($name in 'update-swap.ps1','build-deploy.ps1') {
    $script:fakeProcess=[pscustomobject]@{HasExited=$false;Killed=$false}
    $script:fakeProcess | Add-Member ScriptMethod Kill {$this.Killed=$true;$this.HasExited=$true}
    $script:fakeProcess | Add-Member ScriptMethod WaitForExit {param($timeout) return $true}
    $block=Read-CheckBlock (Join-Path $root ('scripts\'+$name))
    $threw=$false
    try {& $block 'fixture.exe'|Out-Null}catch{$threw=$true}
    Check "health_exception_kills_child_$name" ($threw -and $script:fakeProcess.Killed -and $script:fakeProcess.HasExited)
}
Remove-Item Function:\Start-Process,Function:\Test-Path,Function:\Get-Content
# Read the recovery function without running the swapper's top-level code.
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'scripts\update-swap.ps1'),[ref]$tokens,[ref]$errors)
$recovery=$ast.Find({param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
    $node.Name -eq 'Invoke-UpdateFailureRecovery'},$true)
if(!$recovery){throw 'Recovery function missing'}
. ([scriptblock]::Create($recovery.Extent.Text))
$work=Join-Path ([IO.Path]::GetTempPath()) ('AirPodsBuddy_recovery_test_'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work|Out-Null
try {
    $exe=Join-Path $work 'AirPodsBuddy.exe'
    [IO.File]::WriteAllText($exe,'original fixture')
    $hash=(Get-FileHash -LiteralPath $exe).Hash
    $global:restartCount=0
    Invoke-UpdateFailureRecovery -Directory $work -OriginalHash $hash -OldProcess $null -Receipt (Join-Path $work 'blocked-receipt.txt') -Message 'health failed' `
        -WriteReceipt {param($path,$text) throw 'simulated receipt denial'} `
        -StartApp {param($path) $global:restartCount++}
    Check 'receipt_denial_does_not_block_old_app_restart' ($global:restartCount -eq 1)
} finally {Remove-Item -LiteralPath $work -Recurse -Force}
# Backup pruning touches only the copies this module wrote and keeps the newest ones.
Import-Module (Join-Path $root 'scripts\UpdateCore.psm1') -Force
$work=Join-Path ([IO.Path]::GetTempPath()) ('AirPodsBuddy_prune_test_'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work|Out-Null
try {
    $exe=Join-Path $work 'AirPodsBuddy.exe'
    [IO.File]::WriteAllText($exe,'installed fixture')
    $names=@()
    foreach($i in 1..4){
        $p=Join-Path $work ('AirPodsBuddy.exe.backup-'+[guid]::NewGuid().ToString('N'))
        $names+=$p;[IO.File]::WriteAllText($p,'old '+$i)
        [IO.File]::SetLastWriteTimeUtc($p,[DateTime]::new(2026,1,1,0,0,$i,[DateTimeKind]::Utc))
    }
    $stranger=Join-Path $work ('AirPodsBuddy.exe.backup-'+[guid]::NewGuid().ToString('N'))
    [IO.File]::WriteAllText((Join-Path $work 'AirPodsBuddy.exe.backup-notours'),'user file')
    [IO.File]::WriteAllText((Join-Path $work 'AirPodsBuddy.exe.stage-x'),'leftover')
    [IO.File]::WriteAllText((Join-Path $work ('Other.exe.backup-'+[guid]::NewGuid().ToString('N'))),'other app')
    $removed=Remove-UpdateBackups -Destination $exe -Keep 2
    Check 'prune_removes_only_the_oldest_own_backups' ($removed.Count -eq 2 -and !(Test-Path -LiteralPath $names[0]) -and !(Test-Path -LiteralPath $names[1]))
    Check 'prune_keeps_newest_backups_installed_exe_and_foreign_files' (
        (Test-Path -LiteralPath $names[2]) -and (Test-Path -LiteralPath $names[3]) -and (Test-Path -LiteralPath $exe) -and
        (Test-Path -LiteralPath (Join-Path $work 'AirPodsBuddy.exe.backup-notours')) -and (Test-Path -LiteralPath (Join-Path $work 'AirPodsBuddy.exe.stage-x')) -and
        @(Get-ChildItem -LiteralPath $work -Filter 'Other.exe.backup-*').Count -eq 1)
    $again=Remove-UpdateBackups -Destination $exe -Keep 2
    Check 'prune_is_idempotent' ($again.Count -eq 0 -and @(Get-ChildItem -LiteralPath $work -Filter 'AirPodsBuddy.exe.backup-*').Count -eq 3)
    $none=Remove-UpdateBackups -Destination (Join-Path $work 'Missing.exe') -Keep 2
    Check 'prune_without_backups_returns_empty' ($none.Count -eq 0)
    [IO.File]::WriteAllText($stranger,'locked fixture')
    [IO.File]::SetLastWriteTimeUtc($stranger,[DateTime]::new(2025,12,31,0,0,0,[DateTimeKind]::Utc))
    $locked=[IO.File]::Open($stranger,'Open','Read','None')
    try {
        $kept=Remove-UpdateBackups -Destination $exe -Keep 1
    } finally { $locked.Dispose() }
    Check 'prune_skips_a_backup_it_cannot_delete_without_failing' (
        $kept.Count -eq 1 -and (Test-Path -LiteralPath $stranger) -and (Test-Path -LiteralPath $names[3]) -and !(Test-Path -LiteralPath $names[2]))
} finally {Remove-Item -LiteralPath $work -Recurse -Force}
$work=Join-Path ([IO.Path]::GetTempPath()) ('AirPodsBuddy_download_test_'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work|Out-Null
try {
    $source=Join-Path $work 'official-fixture.zip'
    [IO.File]::WriteAllBytes($source,[byte[]](1,2,3,4,5,6,7,8))
    $release=@{Version='1.9.99';Url='https://github.com/lyzbcy/AirPods-Windows/releases/download/v1.9.99/AirPodsBuddy-Windows.zip';Size=8;Sha256=(Get-FileHash $source).Hash}
    $out=Join-Path $work 'download.zip'
    $progress=Join-Path $work 'progress.txt'
    $script:attempts=@()
    $probe={param($url,$size,$clock,$deadline) if($url.StartsWith('https://ghfast.top/')){[double]0.02}elseif($url.StartsWith('https://gh-proxy.com/')){[double]0.1}else{[double]2}}
    $transfer={
        param($url,$part,$size,$clock,$deadline,$line,$progress,$more)
        $script:attempts+=$line
        if($line -eq 'ghfast'){[IO.File]::WriteAllBytes($part,[byte[]](0,0,0,0,0,0,0,0));return}
        if($line -eq 'ghproxy'){[IO.File]::WriteAllBytes($part,[byte[]](1,2));return}
        [IO.File]::WriteAllBytes($part,[byte[]](1,2,3,4,5,6,7,8))
    }
    $result=Receive-VerifiedUpdateArchive -Release $release -OutFile $out -ProgressFile $progress -Probe $probe -Transfer $transfer
    Check 'fastest_measured_line_first_then_verified_fallback' (($script:attempts -join ',') -eq 'ghfast,ghproxy,direct' -and $result.Line -eq 'direct')
    Check 'hash_and_size_failure_leave_no_partial_or_wrong_archive' ((Get-FileHash $out).Hash -eq $release.Sha256 -and @(Get-ChildItem $work -Filter '*.part-*').Count -eq 0)
    $text=Get-Content -LiteralPath $progress -Raw
    Check 'progress_changes_to_verified_attempt' ($text -match 'phase=verify' -and $text -match 'line=direct' -and $text -match 'bytes=8')
    $threw=$false
    try {Receive-VerifiedUpdateArchive -Release $release -OutFile $out -Probe {throw 'must not probe'} -Transfer {throw 'must not transfer'}|Out-Null}catch{$threw=$true}
    Check 'existing_archive_is_never_overwritten' ($threw -and (Get-FileHash $out).Hash -eq $release.Sha256)
    $script:attempts=@()
    $failed=Join-Path $work 'failed.zip'
    $threw=$false
    try {
        Receive-VerifiedUpdateArchive -Release $release -OutFile $failed -Probe $probe -Transfer {
            param($url,$part,$size,$clock,$deadline,$line)
            $script:attempts+=$line
            [IO.File]::WriteAllBytes($part,[byte[]](0,0,0,0,0,0,0,0))
        } | Out-Null
    } catch {$threw=$true}
    Check 'all_unverified_lines_fail_without_publishing_archive' ($threw -and $script:attempts.Count -eq 3 -and !(Test-Path -LiteralPath $failed) -and @(Get-ChildItem $work -Filter '*.part-*').Count -eq 0)
    $threw=$false
    try {$bad=$release.Clone();$bad.Url='https://unapproved.invalid/fixture.zip';Receive-VerifiedUpdateArchive $bad $failed -Probe {throw 'not reached'} -Transfer {throw 'not reached'}}catch{$threw=$true}
    Check 'nonapproved_asset_rejected_before_any_transfer' ($threw -and !(Test-Path $failed))
    $installed=Join-Path $work 'AirPodsBuddy.exe'
    [IO.File]::WriteAllText($installed,'old application fixture')
    $before=(Get-FileHash $installed).Hash
    try {Invoke-UpdateTransaction $out $installed $release.Sha256 {$false}|Out-Null}catch{}
    Check 'verified_download_health_failure_restores_exact_previous_hash' ((Get-FileHash $installed).Hash -eq $before)
    $swap=Invoke-UpdateTransaction $out $installed $release.Sha256 {$true}
    Check 'verified_download_success_preserves_exact_backup' ($swap.Status -eq 'ok' -and (Get-FileHash $installed).Hash -eq $release.Sha256 -and (Get-FileHash $swap.Backup).Hash -eq $before)
    $module=Get-Module UpdateCore
    $uriChecks=& $module {
        (Test-UpdateTransferUri ([uri]'https://release-assets.githubusercontent.com/example')) -and
        !(Test-UpdateTransferUri ([uri]'http://github.com/example')) -and
        !(Test-UpdateTransferUri ([uri]'https://github.com.evil.invalid/example')) -and
        !(Test-UpdateTransferUri ([uri]'https://github.com:444/example')) -and
        !(Test-UpdateTransferUri ([uri]'https://user@github.com/example'))
    }
    Check 'redirect_transport_requires_exact_https_allowlist' $uriChecks
    $deadlineChecks=& $module {
        $clock=[pscustomobject]@{Elapsed=[TimeSpan]::FromSeconds(87.5)}
        $limited=(Get-UpdateWaitMs $clock 88 5000) -eq 500
        $clock.Elapsed=[TimeSpan]::FromSeconds(88)
        $expired=$false
        try {Get-UpdateWaitMs $clock 88 5000|Out-Null}catch{$expired=$true}
        $limited -and $expired
    }
    Check 'every_network_wait_is_bounded_by_global_deadline' $deadlineChecks
    $copy=Join-Path $work 'body.part'
    $streamChecks=& $module {
        param($path)
        function FakeResponse([int]$Status,[long]$Length,[byte[]]$Bytes,[string]$Range='') {
            $r=[pscustomobject]@{StatusCode=$Status;ContentLength=$Length;Headers=@{'Content-Range'=$Range};Bytes=$Bytes}
            $r|Add-Member ScriptMethod GetResponseStream { [IO.MemoryStream]::new([byte[]]$this.Bytes) }
            $r|Add-Member ScriptMethod Dispose {}
            $r
        }
        $clock=[Diagnostics.Stopwatch]::StartNew()
        $score=Probe-UpdateTransfer 'https://github.com/fixture' 8 $clock 10 {FakeResponse 206 8 ([byte[]](1,2,3,4,5,6,7,8)) 'bytes 0-7/8'}
        $badRange=$false
        try {Probe-UpdateTransfer 'https://github.com/fixture' 8 $clock 10 {FakeResponse 206 8 ([byte[]](1,2,3,4,5,6,7,8)) 'bytes 1-8/8'}|Out-Null}catch{$badRange=$true}
        Copy-UpdateTransfer 'https://github.com/fixture' $path 8 $clock 10 'direct' '' $false {FakeResponse 200 -1 ([byte[]](1,2,3,4,5,6,7,8))}
        $exact=([IO.File]::ReadAllBytes($path) -join ',') -eq '1,2,3,4,5,6,7,8'
        $over=$false
        try {Copy-UpdateTransfer 'https://github.com/fixture' ($path+'.over') 8 $clock 10 'direct' '' $false {FakeResponse 200 -1 ([byte[]](1,2,3,4,5,6,7,8,9))}}catch{$over=$true}
        $short=$false
        try {Copy-UpdateTransfer 'https://github.com/fixture' ($path+'.short') 8 $clock 10 'direct' '' $false {FakeResponse 200 8 ([byte[]](1,2,3))}}catch{$short=$true}
        $score -gt 0 -and $badRange -and $exact -and $over -and $short
    } $copy
    Check 'streaming_checks_probe_range_chunked_size_overflow_and_truncation' $streamChecks
} finally {Remove-Item -LiteralPath $work -Recurse -Force}
Write-Output "RESULT failures=0 tests=$count"
