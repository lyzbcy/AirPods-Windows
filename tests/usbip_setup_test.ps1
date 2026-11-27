$ErrorActionPreference = 'Stop'
$module = Import-Module (Join-Path $PSScriptRoot '../scripts/UsbIpSetup.psm1') -Force -PassThru
$directory = Join-Path ([IO.Path]::GetTempPath()) ('apb-usbip-tests-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $directory
$fixture = Join-Path $directory 'fixture.bin'
[IO.File]::WriteAllText($fixture, 'synthetic installer bytes; never execute')
$hash = (Get-FileHash -LiteralPath $fixture -Algorithm SHA256).Hash.ToLowerInvariant()
# Only the fixture module instance uses a synthetic digest. No file is launched.
& $module { param($digest) $script:InstallerHash = $digest } $hash
function Check($Name, $Condition) {
    if (!$Condition) { throw "FAIL $Name" }
    Write-Output "PASS $Name"
}
try {
    $exporter = { param($exe, $dir) $fixture }.GetNewClosure()
    $nullLauncher = { throw 'Unexpected launch' }
    $running = Get-UsbIpInstallState -ServiceReader { 'Running' }
    Check both_usbip_components_running ($running -eq 'running')
    Check one_registered_component_is_incomplete ((Get-UsbIpInstallState -ServiceReader {
        param($name) if ($name -eq 'usbip2_ude') { 'Running' } else { 'absent' }
    }) -eq 'incomplete')
    Check stopped_components_are_installed_without_running ((Get-UsbIpInstallState -ServiceReader { 'Stopped' }) -eq 'registered')
    Check unreadable_service_is_not_treated_as_absent ((Get-UsbIpInstallState -ServiceReader { 'unknown' }) -eq 'unknown')
    $unknown = Invoke-UsbIpSetup ignored $directory -Exporter $nullLauncher -Launcher $nullLauncher -StateReader { 'unknown' }
    Check unreadable_state_never_launches ($unknown.code -eq 'state-unknown')
    $installed = Invoke-UsbIpSetup ignored $directory -Exporter $nullLauncher -Launcher $nullLauncher -StateReader { 'registered' }
    Check existing_install_skips_extraction ($installed.code -eq 'existing')
    $invalid = Invoke-UsbIpSetup ignored $directory -Exporter { throw 'corrupt resource' } -Launcher $nullLauncher -StateReader { 'absent' }
    Check verification_failure_never_launches ($invalid.code -eq 'verification')
    $cancelled = Invoke-UsbIpSetup ignored $directory -Exporter $exporter -Launcher { throw 'UAC denied' } -StateReader { 'absent' }
    Check consent_denial_is_cancelled ($cancelled.status -eq 'cancelled')
    $process = New-Object PSObject -Property @{ ExitCode = 0; disposed = $false }
    $process | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { }
    $process | Add-Member -MemberType ScriptMethod -Name Dispose -Value { $this.disposed = $true }
    $launcher = { param($path) $process }.GetNewClosure()
    $missing = Invoke-UsbIpSetup ignored $directory -Exporter $exporter -Launcher $launcher -StateReader { 'incomplete' }
    Check zero_exit_is_not_install_confirmation ($missing.code -eq 'unconfirmed')
    Check installer_handle_is_disposed $process.disposed
    $process.ExitCode = 3010
    $restart = Invoke-UsbIpSetup ignored $directory -Exporter $exporter -Launcher $launcher -StateReader { 'absent' }
    Check restart_is_reported_without_restarting ($restart.code -eq 'restart' -and $restart.status -eq 'ready')
    $process.ExitCode = 7
    $failed = Invoke-UsbIpSetup ignored $directory -Exporter $exporter -Launcher $launcher -StateReader { 'absent' }
    Check nonzero_exit_is_failure ($failed.code -eq 'installer')
    [IO.File]::AppendAllText($fixture, 'tamper')
    $tampered = Invoke-UsbIpSetup ignored $directory -Exporter $exporter -Launcher $nullLauncher -StateReader { 'absent' }
    Check changed_extracted_file_cannot_launch ($tampered.code -eq 'verification')
} finally {
    Remove-Item -LiteralPath $fixture -Force
    Remove-Item -LiteralPath $directory -Force
}
