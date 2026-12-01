# Explicit target, one-shot read-only diagnostic.
param([string]$InstanceId=$env:AIRPODS_BUDDY_RADIO)
$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSScriptRoot 'RadioDriverCompatibility.psm1') -Force
if([string]::IsNullOrWhiteSpace($InstanceId)){'{"status":"explicit_target_required","settingsChanged":false}';exit 2}
Get-RadioDriverCompatibility -InstanceId $InstanceId | ConvertTo-Json -Compress
