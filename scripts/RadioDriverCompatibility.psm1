# Independent read-only PnP compatibility observation. No driver loading, binding,
# registry modification, device restart, or raw identifiers in the result.
Set-StrictMode -Version Latest
$ErrorActionPreference='Stop'

function Get-RadioDriverCompatibility {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$InstanceId,
          [scriptblock]$ReadTarget,
          [scriptblock]$ReadIds,
          [scriptblock]$ReadDrivers)
    $result=[ordered]@{status='unavailable';genericWinUsbCompatible=$null;matchingListStatus='not_checked';matchingDriverNames=@();matchedGenericWinUsbInf=$null;settingsChanged=$false}
    if($InstanceId -notmatch '^USB\\VID_[0-9A-Fa-f]{4}&PID_[0-9A-Fa-f]{4}(?:&MI_[0-9A-Fa-f]{2})?\\[^\\*?]+$') {
        $result.status='invalid_target';return [pscustomobject]$result
    }
    if(!$ReadTarget){$ReadTarget={param($id)Get-PnpDevice -InstanceId $id -ErrorAction Stop}}
    if(!$ReadIds){$ReadIds={param($id)Get-PnpDeviceProperty -InstanceId $id -KeyName 'DEVPKEY_Device_HardwareIds','DEVPKEY_Device_CompatibleIds' -ErrorAction Stop}}
    if(!$ReadDrivers){$ReadDrivers={param($id)$lines=@(& pnputil.exe /enum-devices /instanceid $id /drivers); if($LASTEXITCODE -ne 0){throw 'PnPUtil failed'}; $lines}}
    try {
        $nodes=@(& $ReadTarget $InstanceId | Where-Object {$_.InstanceId -eq $InstanceId})
        if($nodes.Count -ne 1 -or $nodes[0].Class -ne 'Bluetooth' -or $nodes[0].Present -isnot [bool] -or !$nodes[0].Present) {
            $result.status='target_not_unique_present_bluetooth';return [pscustomobject]$result
        }
        $ids=@(& $ReadIds $InstanceId)
        $hardware=@($ids|Where-Object KeyName -eq 'DEVPKEY_Device_HardwareIds')
        $compatible=@($ids|Where-Object KeyName -eq 'DEVPKEY_Device_CompatibleIds')
        if($hardware.Count -eq 1 -and $compatible.Count -eq 1 -and $hardware[0].Data -is [string[]] -and $compatible[0].Data -is [string[]]) {
            $result.genericWinUsbCompatible=(@($hardware[0].Data+$compatible[0].Data) -contains 'USB\MS_COMP_WINUSB')
            $result.status='observed'
        }
    } catch { return [pscustomobject]$result }
    try {
        # PnPUtil's text is localized. Accept only a recognized matching-list
        # heading and allowlisted INF filenames; unknown locale is unavailable.
        $lines=@(& $ReadDrivers $InstanceId)
        $head=@(for($i=0;$i -lt $lines.Count;$i++){if([string]$lines[$i] -match '^\s*Matching Drivers:\s*$'){$i}})
        if($head.Count -ne 1){$result.matchingListStatus='unrecognized';return [pscustomobject]$result}
        $names=@(for($i=$head[0]+1;$i -lt $lines.Count;$i++){
            if([string]$lines[$i] -match '^\s*Driver Name:\s*([A-Za-z0-9_.-]+\.inf)\s*$'){$Matches[1].ToLowerInvariant()}
        })
        if($names.Count -eq 0){$result.matchingListStatus='unrecognized';return [pscustomobject]$result}
        $result.matchingListStatus='observed'
        $result.matchingDriverNames=@($names|Sort-Object -Unique)
        $result.matchedGenericWinUsbInf=($result.matchingDriverNames -contains 'winusb.inf')
    } catch { $result.matchingListStatus='unavailable' }
    return [pscustomobject]$result
}
Export-ModuleMember -Function Get-RadioDriverCompatibility
