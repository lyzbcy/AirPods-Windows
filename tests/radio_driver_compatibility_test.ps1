$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSScriptRoot '../scripts/RadioDriverCompatibility.psm1') -Force
function Check($n,$ok){if(!$ok){throw "FAIL $n"};Write-Output "PASS $n"}
$id='USB\VID_1234&PID_5678\PRIVATE'
$node=[pscustomobject]@{InstanceId=$id;Class='Bluetooth';Present=$true}
$target={param($x)if($x -ne $id){throw 'wrong target'};$node}.GetNewClosure()
$ids={
    [pscustomobject]@{KeyName='DEVPKEY_Device_HardwareIds';Data=[string[]]@('USB\VID_1234&PID_5678')}
    [pscustomobject]@{KeyName='DEVPKEY_Device_CompatibleIds';Data=[string[]]@('USB\Class_E0')}
}
$driver={ 'Instance ID: PRIVATE'; 'Driver Name: bth.inf'; 'Matching Drivers:'; '    Driver Name: bth.inf'; '    Driver Status: Installed' }
$result=Get-RadioDriverCompatibility -InstanceId $id -ReadTarget $target -ReadIds $ids -ReadDrivers $driver
Check 'native_bth_driver_is_not_winusb_compatibility' ($result.status -eq 'observed' -and !$result.genericWinUsbCompatible -and !$result.matchedGenericWinUsbInf -and $result.matchingDriverNames.Count -eq 1 -and $result.matchingDriverNames[0] -eq 'bth.inf')
Check 'no_private_instance_in_result' (($result|ConvertTo-Json -Compress) -notmatch 'PRIVATE|VID_1234')
$yesIds={
    [pscustomobject]@{KeyName='DEVPKEY_Device_HardwareIds';Data=[string[]]@('USB\VID_1234&PID_5678')}
    [pscustomobject]@{KeyName='DEVPKEY_Device_CompatibleIds';Data=[string[]]@('USB\MS_COMP_WINUSB')}
}
$yes=Get-RadioDriverCompatibility -InstanceId $id -ReadTarget $target -ReadIds $yesIds -ReadDrivers {'Matching Drivers:';'  Driver Name: winusb.inf'}
Check 'firmware_id_and_matching_inf_distinct_readbacks' ($yes.genericWinUsbCompatible -and $yes.matchedGenericWinUsbInf)
$unrecognized=Get-RadioDriverCompatibility -InstanceId $id -ReadTarget $target -ReadIds $ids -ReadDrivers {'Other locale: bth.inf'}
Check 'unknown_matching_list_locale_not_false' ($unrecognized.matchingListStatus -eq 'unrecognized' -and $null -eq $unrecognized.matchedGenericWinUsbInf)
$missing=Get-RadioDriverCompatibility -InstanceId $id -ReadTarget $target -ReadIds {$null} -ReadDrivers $driver
Check 'missing_compatible_ids_are_unknown' ($null -eq $missing.genericWinUsbCompatible -and $missing.status -eq 'unavailable')
$dup=Get-RadioDriverCompatibility -InstanceId $id -ReadTarget {$node;$node}.GetNewClosure() -ReadIds {throw 'should not read'} -ReadDrivers {throw 'should not read'}
Check 'ambiguous_device_rejected_before_property_query' ($dup.status -eq 'target_not_unique_present_bluetooth' -and $dup.matchingListStatus -eq 'not_checked')
$wild=Get-RadioDriverCompatibility -InstanceId 'USB\VID_1234&PID_5678\*' -ReadTarget {throw 'should not enumerate'}
Check 'wildcard_rejected' ($wild.status -eq 'invalid_target')
$custom=Get-RadioDriverCompatibility -InstanceId $id -ReadTarget $target -ReadIds $ids -ReadDrivers {'Matching Drivers:';'  Driver Name: oem42.inf'}
Check 'other_matched_inf_not_claimed_as_generic_winusb' (!$custom.genericWinUsbCompatible -and !$custom.matchedGenericWinUsbInf -and $custom.matchingDriverNames[0] -eq 'oem42.inf')
