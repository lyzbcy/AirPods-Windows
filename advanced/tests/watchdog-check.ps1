param(
    [Parameter(Mandatory=$true)][string]$ToolPath,
    [Parameter(Mandatory=$true)][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$journal = Join-Path $env:ProgramData 'AirPodsBuddy-DriverRecovery\adapter-recovery.json'
if (Test-Path -LiteralPath $journal) { throw 'Hardware-free acceptance refuses an existing recovery journal' }
$tool = (Resolve-Path -LiteralPath $ToolPath).Path
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$watchOut = Join-Path $OutputDirectory 'watcher.stdout.txt'
$watchErr = Join-Path $OutputDirectory 'watcher.stderr.txt'
$owner = $null
$watcher = $null
try {
    $owner = Start-Process -FilePath $tool -ArgumentList 'watch-test-owner' -WindowStyle Hidden -PassThru
    $ticks = $owner.StartTime.ToUniversalTime().Ticks
    $watcher = Start-Process -FilePath $tool -ArgumentList @('watch', [string]$owner.Id, [string]$ticks) -WindowStyle Hidden -PassThru -RedirectStandardOutput $watchOut -RedirectStandardError $watchErr
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    $ready = $false
    while ($deadline.Elapsed.TotalSeconds -lt 8) {
        if ((Test-Path -LiteralPath $watchOut) -and ((Get-Content -LiteralPath $watchOut -Raw) -match '"ready":true')) { $ready=$true; break }
        if ($watcher.HasExited) { break }
        Start-Sleep -Milliseconds 100
    }
    if (!$ready) { throw 'Recovery watcher did not reach readiness' }
    if ($owner.HasExited -or $watcher.HasExited) { throw 'Owner or watcher exited before crash simulation' }
    Stop-Process -Id $owner.Id -Force
    if (!$watcher.WaitForExit(10000)) { throw 'Independent watcher did not complete after owner termination' }
    $watcher.Refresh()
    if ($watcher.ExitCode -ne 0) { throw 'Independent watcher failed' }
    $result = Get-Content -LiteralPath $watchOut -Raw
    if ($result -notmatch '"recovered":false') { throw 'No-journal recovery result is incorrect' }
    if (Test-Path -LiteralPath $journal) { throw 'Hardware-free test unexpectedly created a recovery journal' }
    Write-Output 'PASS independent watcher survived owner termination; protected no-journal recovery completed; no driver mutation'
} finally {
    foreach ($owned in @($owner, $watcher)) {
        if ($null -ne $owned) {
            if (!$owned.HasExited) { Stop-Process -Id $owned.Id -Force -ErrorAction SilentlyContinue }
            $owned.Dispose()
        }
    }
}
