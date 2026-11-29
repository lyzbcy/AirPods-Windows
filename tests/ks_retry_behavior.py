"""Headless fault-injection of the bounded KS link retry state machine."""
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
source = (ROOT / "airpods_buddy.ahk").read_text(encoding="utf-8-sig")


def function(name):
    start = source.index("\n" + name + "(")
    end = source.index("\n}", start) + 2
    return source[start:end]


if "SetTimer(() => TryKsConnectRetry(name, gen, op.retryEpoch), -15000)" not in function("ScheduleKsConnectRetry"):
    raise SystemExit("FAIL bounded_15_second_timer")
print("PASS bounded_15_second_timer")
if 'ScheduleKsConnectRetry(name, gen, "audio")' not in function("AudioVerifyTick"):
    raise SystemExit("FAIL audio_exhaustion_shares_retry")
print("PASS audio_exhaustion_shares_retry")
if 'DownVerifyTick(name, 26, gen)' not in function('StartDownVerify'):
    raise SystemExit('FAIL delayed_disconnect_30_second_window')
print('PASS delayed_disconnect_30_second_window')

body = r'''
#Requires AutoHotkey v2.0
#SingleInstance Off
#Warn All, StdOut
OnError((e, mode) => (FileAppend("ERROR " e.Message " line=" e.Line "`n", "*"), ExitApp(2)))
captureUseResult := 0
failures := 0, deviceOps := Map(), operationSerial := 0, routeOwner := 0, actionEpoch := 0, pendingRetryDisconnect := 0
busy := false, linkUp := false, renderActive := false, endpointOff := true, micSetting := "0", jobCount := 0, audioChecks := 0, events := [], lastPayload := "", probeResult := "supported"
devices := [{id: "AABBCCDDEEFF", info: Buffer(560)}, {id: "112233445566", info: Buffer(560)}]
NumPut("uint64", 0xAABBCCDDEEFF, devices[1].info, 8)
NumPut("uint64", 0x112233445566, devices[2].info, 8)
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
Check("successful_ks_no_link_enters_one_wait", deviceOps["AABBCCDDEEFF"].state = "link_retry_wait" && deviceOps["AABBCCDDEEFF"].retryCount = 1 && jobCount = 0)
Check("ui_poll_keeps_retry_wait", DeviceAudioState("AABBCCDDEEFF", false) = "link_retry_wait")
Check("retry_wait_progress_is_not_terminal", InStr(DeviceProgressJson("AABBCCDDEEFF"), '"phase":"retry_wait"'))
TryKsConnectRetry("AABBCCDDEEFF", gen, deviceOps["AABBCCDDEEFF"].retryEpoch)
Check("one_same_target_worker_only", jobCount = 1 && InStr(lastPayload, '"AABBCCDDEEFF"') && deviceOps["AABBCCDDEEFF"].state = "link_retrying")
Check("ui_poll_keeps_retry_inflight", DeviceAudioState("AABBCCDDEEFF", false) = "link_retrying")
Check("retry_worker_progress_is_not_terminal", InStr(DeviceProgressJson("AABBCCDDEEFF"), '"phase":"retrying"'))
FinishKsConnectRetry("AABBCCDDEEFF", gen, actionEpoch, Map("status", "fail", "error", "HRESULT 80004005"))
Check("failed_retry_is_terminal", deviceOps["AABBCCDDEEFF"].state = "service_failed" && !busy && jobCount = 1)
Check("failed_retry_progress_is_null", DeviceProgressJson("AABBCCDDEEFF") = "null")
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
Check("retry_limit_one", deviceOps["AABBCCDDEEFF"].state = "link_failed" && jobCount = 1)

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
linkUp := true
renderActive := true
TryKsConnectRetry("AABBCCDDEEFF", gen, deviceOps["AABBCCDDEEFF"].retryEpoch)
Check("external_link_skips_second_request", jobCount = 1 && audioChecks = 1)
linkUp := false
renderActive := false

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
epoch := deviceOps["AABBCCDDEEFF"].retryEpoch
BeginDeviceOp("AABBCCDDEEFF", "disconnect")
TryKsConnectRetry("AABBCCDDEEFF", gen, epoch)
Check("stale_same_device_timer_cannot_resend", jobCount = 1)

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
epoch := deviceOps["AABBCCDDEEFF"].retryEpoch
Check("new_other_device_action_starts", DoAction("112233445566", "disconnect") = "ok")
TryKsConnectRetry("AABBCCDDEEFF", gen, epoch)
Check("new_other_device_action_cancels_retry", jobCount = 2 && deviceOps["AABBCCDDEEFF"].state = "superseded" && DeviceProgressJson("AABBCCDDEEFF") = "null")
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
Check("old_link_timer_does_not_overwrite_cancel", deviceOps["AABBCCDDEEFF"].state = "superseded")
busy := false

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
Check("other_disconnect_before_wait_starts", DoAction("112233445566", "disconnect") = "ok")
busy := false
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
Check("new_action_before_deadline_prevents_retry", deviceOps["AABBCCDDEEFF"].state = "superseded" && deviceOps["AABBCCDDEEFF"].retryCount = 0)

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
linkUp := true
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("audio_exhaustion_enters_shared_wait", deviceOps["AABBCCDDEEFF"].state = "link_retry_wait" && deviceOps["AABBCCDDEEFF"].retryCount = 1 && deviceOps["AABBCCDDEEFF"].retryReason = "audio")
TryKsConnectRetry("AABBCCDDEEFF", gen, deviceOps["AABBCCDDEEFF"].retryEpoch)
Check("link_up_render_inactive_resends_ks", jobCount = 4 && deviceOps["AABBCCDDEEFF"].state = "link_retrying")
FinishKsConnectRetry("AABBCCDDEEFF", gen, actionEpoch, Map("status", "fail", "error", "HRESULT 80004005"))
Check("audio_retry_failure_is_terminal", deviceOps["AABBCCDDEEFF"].state = "service_failed" && deviceOps["AABBCCDDEEFF"].retryCount = 1)
checksBefore := audioChecks
renderActive := true, probeResult := "unsupported"
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
beforeJobs := jobCount
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("unsupported_playback_does_not_submit_second_ks", deviceOps["AABBCCDDEEFF"].state = "playback_unavailable" && jobCount = beforeJobs)
probeResult := "unknown"
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("unverified_playback_does_not_submit_second_ks", deviceOps["AABBCCDDEEFF"].state = "playback_unverified" && jobCount = beforeJobs)
probeResult := "supported", captureUseResult := 1
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
deviceOps["AABBCCDDEEFF"].captureId := "{0.0.1.00000000}.{BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB}"
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("active_voice_defers_connect_precheck_without_new_ks", deviceOps["AABBCCDDEEFF"].state = "playback_unverified" && jobCount = beforeJobs)
captureUseResult := -1
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
deviceOps["AABBCCDDEEFF"].captureId := "{0.0.1.00000000}.{BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB}"
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("unknown_voice_defers_without_claiming_audio_ready", deviceOps["AABBCCDDEEFF"].state = "playback_unverified" && jobCount = beforeJobs)
captureUseResult := 0
renderActive := false, probeResult := "supported", audioChecks := checksBefore
linkUp := false

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
Check("active_audio_wait_scheduled", ScheduleKsConnectRetry("AABBCCDDEEFF", gen, "audio"))
linkUp := true, renderActive := true
TryKsConnectRetry("AABBCCDDEEFF", gen, deviceOps["AABBCCDDEEFF"].retryEpoch)
Check("link_and_render_active_skip_second_request", jobCount = 4 && audioChecks = 2)
linkUp := false, renderActive := false

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks"
deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
TryKsConnectRetry("AABBCCDDEEFF", gen, deviceOps["AABBCCDDEEFF"].retryEpoch)
Check("retry_worker_inflight", busy && jobCount = 5)
Check("busy_disconnect_queues_target_only", DoAction("AABBCCDDEEFF", "disconnect") = "ok" && deviceOps["AABBCCDDEEFF"].state = "retry_cancelled" && IsObject(pendingRetryDisconnect) && pendingRetryDisconnect.name = "AABBCCDDEEFF")
epochBeforeCancelRepeat := actionEpoch
Check("repeat_cancel_keeps_latest_disconnect", DoAction("AABBCCDDEEFF", "disconnect") = "busy" && pendingRetryDisconnect.epoch = actionEpoch && actionEpoch = epochBeforeCancelRepeat)
FinishKsConnectRetry("AABBCCDDEEFF", gen, actionEpoch - 1, Map("status", "ok"))
Sleep(50)
Check("cancelled_worker_result_does_not_verify", audioChecks = 2 && jobCount = 6 && InStr(lastPayload, '"disconnect"'))
busy := false

gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
FinishBluetoothAction("AABBCCDDEEFF", "connect", gen, Map("status", "fail", "error", "driver unsupported"))
Check("initial_ks_failure_never_schedules_retry", deviceOps["AABBCCDDEEFF"].retryCount = 0 && deviceOps["AABBCCDDEEFF"].state = "service_failed" && jobCount = 6)
gen := BeginDeviceOp("AABBCCDDEEFF", "disconnect")
linkUp := true
DownVerifyTick("AABBCCDDEEFF", 1, gen)
Check("disconnect_still_up_at_deadline_fails", deviceOps["AABBCCDDEEFF"].state = "disconnect_failed")
gen := BeginDeviceOp("AABBCCDDEEFF", "disconnect")
linkUp := false
deviceOps["AABBCCDDEEFF"].targetEndpoints := "known-target"
DownVerifyTick("AABBCCDDEEFF", 1, gen)
Check("delayed_link_down_succeeds_without_new_request", deviceOps["AABBCCDDEEFF"].state = "disconnected" && jobCount = 6)
gen := BeginDeviceOp("AABBCCDDEEFF", "disconnect")
deviceOps["AABBCCDDEEFF"].targetEndpoints := "known-target"
endpointOff := false
DownVerifyTick("AABBCCDDEEFF", 1, gen)
Check("active_target_endpoint_cannot_claim_disconnect", deviceOps["AABBCCDDEEFF"].state = "disconnect_failed")
endpointOff := true
gen := BeginDeviceOp("AABBCCDDEEFF", "disconnect")
linkUp := -1
DownVerifyTick("AABBCCDDEEFF", 1, gen)
Check("unknown_link_query_cannot_claim_disconnect", deviceOps["AABBCCDDEEFF"].state = "disconnect_failed")
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks", deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
LinkVerifyTick("AABBCCDDEEFF", 1, gen)
Check("unknown_link_cannot_schedule_connect_retry", deviceOps["AABBCCDDEEFF"].state = "link_failed" && deviceOps["AABBCCDDEEFF"].retryCount = 0 && jobCount = 6)
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks", deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
ScheduleKsConnectRetry("AABBCCDDEEFF", gen, "link")
TryKsConnectRetry("AABBCCDDEEFF", gen, deviceOps["AABBCCDDEEFF"].retryEpoch)
Check("unknown_link_at_retry_does_not_submit_ks", deviceOps["AABBCCDDEEFF"].state = "link_failed" && jobCount = 6)
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("unknown_link_audio_phase_does_not_route_or_retry", deviceOps["AABBCCDDEEFF"].state = "link_failed" && jobCount = 6)
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
linkUp := 1, micSetting := "1"
deviceOps["AABBCCDDEEFF"].micRequested := true
MicSwitchTick("AABBCCDDEEFF", 1, gen)
Check("missing_target_microphone_reports_without_changing_default", events[events.Length].name = "toast" && audioChecks = 2)
ownedMicRoute := CaptureRouteFixture(), stereoSetting := "1"
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
op := deviceOps["AABBCCDDEEFF"], op.address := "AABBCCDDEEFF"
op.captureId := "{0.0.1.00000000}.{CCCCCCCC-CCCC-CCCC-CCCC-CCCCCCCCCCCC}"
op.micRequested := true
MicSwitchTick("AABBCCDDEEFF", 1, gen)
Check("legacy_preference_blocks_even_a_stale_explicit_route", ownedMicRoute.writes = 0)
stereoSetting := "0", op.micRequested := false
MicSwitchTick("AABBCCDDEEFF", 1, gen)
Check("late_enable_does_not_change_the_original_connect_intent", ownedMicRoute.writes = 0)
op.micRequested := true
MicSwitchTick("AABBCCDDEEFF", 1, gen)
Check("ordinary_explicit_capture_routes_exact_target", ownedMicRoute.writes = 1 && ownedMicRoute.target = op.captureId)
micSetting := "0"
MicSwitchTick("AABBCCDDEEFF", 1, gen)
Check("mic_disable_blocks_stale_route", ownedMicRoute.writes = 1)
micSetting := "0", linkUp := 0
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
deviceOps["AABBCCDDEEFF"].backend := "ks", deviceOps["AABBCCDDEEFF"].address := "AABBCCDDEEFF"
deviceOps["AABBCCDDEEFF"].renderId := "{0.0.0.00000000}.{AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA}"
linkUp := false, renderActive := false, busy := false
AudioVerifyTick("AABBCCDDEEFF", 8, gen)
Check("transient_link_drop_during_audio_gets_one_bounded_retry", deviceOps["AABBCCDDEEFF"].state = "link_retry_wait" && deviceOps["AABBCCDDEEFF"].retryReason = "link" && deviceOps["AABBCCDDEEFF"].retryCount = 1)
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("stale_audio_tick_during_retry_wait_cannot_cancel_retry", deviceOps["AABBCCDDEEFF"].state = "link_retry_wait")
SetOpState("AABBCCDDEEFF", gen, "audio_pending")
AudioVerifyTick("AABBCCDDEEFF", 1, gen)
Check("second_link_drop_after_retry_is_terminal", deviceOps["AABBCCDDEEFF"].state = "link_failed" && deviceOps["AABBCCDDEEFF"].retryCount = 1)
busy := false, linkUp := false, micSetting := "0"
devices[1].name := "AirPods Pro fixture"
Check("airpods_mic_off_initial_payload_prefers_exact_hfp", DoAction("AABBCCDDEEFF", "connect") = "ok" && InStr(lastPayload, '"preferHfp":true'))
gen := deviceOps["AABBCCDDEEFF"].gen
deviceOps["AABBCCDDEEFF"].backend := "ks", deviceOps["AABBCCDDEEFF"].connectStrategy := "hfp-link"
busy := false
ScheduleKsConnectRetry("AABBCCDDEEFF", gen, "link")
TryKsConnectRetry("AABBCCDDEEFF", gen, actionEpoch)
Check("one_retry_after_hfp_attempt_falls_back_to_stereo", InStr(lastPayload, '"preferHfp":false') && deviceOps["AABBCCDDEEFF"].retryCount = 1)
busy := false
devices[1].name := "Generic headphones fixture"
Check("other_headphone_initial_payload_stays_stereo", DoAction("AABBCCDDEEFF", "connect") = "ok" && InStr(lastPayload, '"preferHfp":false'))

busy := false
gen := BeginDeviceOp("AABBCCDDEEFF", "disconnect")
linkUp := false, endpointOff := true
StartDownVerify("AABBCCDDEEFF", gen)
Check("down_verified_timestamp_is_recorded", deviceOps["AABBCCDDEEFF"].HasOwnProp("downVerifiedAt") && deviceOps["AABBCCDDEEFF"].state = "disconnected")
eventCount := events.Length, beforeJobs := jobCount
linkUp := true
Check("verified_down_reappears_as_unknown_playback", DeviceAudioState("AABBCCDDEEFF", true) = "unknown" && events.Length = eventCount+1 && events[events.Length].name = "linkreappeared")
Check("reappearance_observation_does_not_retry", jobCount = beforeJobs && DeviceAudioState("AABBCCDDEEFF", true) = "unknown" && events.Length = eventCount+1)
gen := BeginDeviceOp("AABBCCDDEEFF", "disconnect")
SetOpState("AABBCCDDEEFF", gen, "disconnected")
eventCount := events.Length
Check("unverified_down_does_not_emit_reappearance", DeviceAudioState("AABBCCDDEEFF", true) = "unknown" && events.Length = eventCount)

busy := false, linkUp := 0, micSetting := "1", stereoSetting := "1"
devices[1].name := "AirPods Pro fixture"
Check("stereo_connect_worker_does_not_request_hfp_capture", DoAction("AABBCCDDEEFF", "connect") = "ok" && InStr(lastPayload, '"mic":false') && InStr(lastPayload, '"micRestore":false') && InStr(lastPayload, '"preferHfp":false'))
gen := deviceOps["AABBCCDDEEFF"].gen
deviceOps["AABBCCDDEEFF"].backend := "ks", deviceOps["AABBCCDDEEFF"].connectStrategy := "stereo"
busy := false
ScheduleKsConnectRetry("AABBCCDDEEFF", gen, "link")
TryKsConnectRetry("AABBCCDDEEFF", gen, actionEpoch)
Check("stereo_retry_worker_does_not_request_hfp_capture", InStr(lastPayload, '"mic":false') && InStr(lastPayload, '"preferHfp":false') && deviceOps["AABBCCDDEEFF"].retryCount = 1)

busy := false, linkUp := 0, micSetting := "1", stereoSetting := "0"
Check("ordinary_mic_initial_request_respects_explicit_mode", DoAction("AABBCCDDEEFF", "connect") = "ok" && InStr(lastPayload, '"mic":true'))
gen := deviceOps["AABBCCDDEEFF"].gen
deviceOps["AABBCCDDEEFF"].backend := "ks", deviceOps["AABBCCDDEEFF"].connectStrategy := "stereo"
busy := false
ScheduleKsConnectRetry("AABBCCDDEEFF", gen, "link")
micSetting := "0"
TryKsConnectRetry("AABBCCDDEEFF", gen, actionEpoch)
Check("disabled_mic_before_retry_is_not_requested_again", InStr(lastPayload, '"mic":false') && deviceOps["AABBCCDDEEFF"].retryCount = 1)

busy := false, micSetting := "0", stereoSetting := "0", linkUp := 1, endpointOff := true
gen := BeginDeviceOp("AABBCCDDEEFF", "connect")
SetOpState("AABBCCDDEEFF", gen, "ready")
beforeJobs := jobCount
Check("manual_reconnect_submits_disconnect_first", StartReconnect("AABBCCDDEEFF") = "ok" && jobCount = beforeJobs+1 && InStr(lastPayload, '"action":"disconnect"'))
gen := deviceOps["AABBCCDDEEFF"].gen, epoch := actionEpoch
Check("manual_reconnect_busy_does_not_duplicate", StartReconnect("AABBCCDDEEFF") = "busy" && actionEpoch = epoch && jobCount = beforeJobs+1)
Check("manual_reconnect_progress_exposes_intent", InStr(DeviceProgressJson("AABBCCDDEEFF"), '"reconnecting":true'))
busy := false
SetOpState("AABBCCDDEEFF", gen, "down_pending")
Check("manual_reconnect_verifying_does_not_duplicate", StartReconnect("AABBCCDDEEFF") = "busy" && jobCount = beforeJobs+1)
DownVerifyTick("AABBCCDDEEFF", 1, gen)
ContinueReconnect("AABBCCDDEEFF", gen, epoch)
Check("manual_reconnect_stops_when_disconnect_not_verified", jobCount = beforeJobs+1 && deviceOps["AABBCCDDEEFF"].state = "disconnect_failed")

Check("manual_reconnect_can_retry_after_failure", StartReconnect("AABBCCDDEEFF") = "ok")
gen := deviceOps["AABBCCDDEEFF"].gen, epoch := actionEpoch
busy := false, linkUp := 0, endpointOff := false
SetOpState("AABBCCDDEEFF", gen, "down_pending")
DownVerifyTick("AABBCCDDEEFF", 1, gen)
Check("manual_reconnect_requires_inactive_endpoints", deviceOps["AABBCCDDEEFF"].state = "disconnect_failed" && !deviceOps["AABBCCDDEEFF"].HasOwnProp("downVerifiedAt"))

StartReconnect("AABBCCDDEEFF")
gen := deviceOps["AABBCCDDEEFF"].gen, epoch := actionEpoch
busy := false, linkUp := 0, endpointOff := true
eventCount := events.Length, beforeJobs := jobCount
SetOpState("AABBCCDDEEFF", gen, "down_pending")
DownVerifyTick("AABBCCDDEEFF", 1, gen)
Check("manual_reconnect_no_intermediate_disconnect_success", deviceOps["AABBCCDDEEFF"].state = "down_pending" && events.Length = eventCount && jobCount = beforeJobs)
ContinueReconnect("AABBCCDDEEFF", gen, epoch)
Check("manual_reconnect_connects_same_target_once", jobCount = beforeJobs+1 && InStr(lastPayload, '"action":"connect"') && InStr(lastPayload, '"AABBCCDDEEFF"') && deviceOps["AABBCCDDEEFF"].reconnecting)
ContinueReconnect("AABBCCDDEEFF", gen, epoch)
Check("manual_reconnect_old_continuation_cannot_duplicate", jobCount = beforeJobs+1)

busy := false
SetOpState("AABBCCDDEEFF", deviceOps["AABBCCDDEEFF"].gen, "ready")
StartReconnect("AABBCCDDEEFF")
gen := deviceOps["AABBCCDDEEFF"].gen, epoch := actionEpoch
busy := false
SetOpState("AABBCCDDEEFF", gen, "down_pending")
DownVerifyTick("AABBCCDDEEFF", 1, gen)
DoAction("112233445566", "connect")
beforeJobs := jobCount
ContinueReconnect("AABBCCDDEEFF", gen, epoch)
Check("manual_reconnect_new_other_device_action_revokes_continuation", jobCount = beforeJobs && !deviceOps["AABBCCDDEEFF"].reconnecting)

FileAppend("RESULT failures=" failures "`n", "*")
ExitApp(failures ? 1 : 0)
Check(name, ok) {
    global failures
    if !ok
        failures++
    FileAppend((ok ? "PASS " : "FAIL ") name "`n", "*")
}
LogMsg(*) {
}
DiagnosticLinkObservation(*) {
}
PetUpdate(*) {
}
PetSchedule(*) {
}
PetFinish(*) {
}
PushEvent(event, data) {
    global events
    events.Push({name: event, data: data})
}
SetTrayLoading(*) {
}
IsLinkUp(*) {
    global linkUp
    return linkUp = 1
}
GetLinkState(*) {
    global linkUp
    return linkUp
}
TargetEndpointsInactive(*) {
    global endpointOff
    return endpointOff
}
RenderSwitchToId(*) {
    global audioChecks
    audioChecks++
    return AudioEndpointIdActive()
}
OnConnectSuccess() {
}
AudioCaptureUse(*) {
    global captureUseResult
    return captureUseResult
}
MicSwitchTo(*) {
}
TrayTip(*) {
}
AudioEndpointIdActive(*) {
    global renderActive
    return renderActive
}
AudioRenderProbe(*) {
    global probeResult
    return {status: probeResult, reason: "injected " probeResult}
}
StartBackgroundJob(kind, payload, callback, timeout) {
    global jobCount, lastPayload
    jobCount++, lastPayload := payload
    return true
}
FindAllAudioDevices() {
}
FindDevByName(name) {
    global devices
    for dev in devices
        if dev.id = name
            return dev
    return false
}
DeviceKey(dev) {
    return dev.id
}
SettingRead(key, fallback := "") {
    global micSetting, stereoSetting
    if key = "auto_mic_switch"
        return micSetting
    return key = "wpods_stereo_mic" && IsSet(stereoSetting) ? stereoSetting : fallback
}
ResolveWPodsStereoCapture(address) {
    global stereoFixture
    return address = "AABBCCDDEEFF" ? stereoFixture : ""
}
WPodsStereoServiceState() {
    global stereoService
    return stereoService
}
class CaptureRouteFixture {
    __New() {
        this.writes := 0
        this.target := ""
    }
    Switch(ep, backend?, guard?) {
        if !IsSet(guard) || !guard.Call()
            return false
        this.writes += 1
        this.target := ep
        return true
    }
}
'''
for name in ["BeginDeviceOp", "OpCurrent", "CanRoute", "SetOpState", "ProbeDeviceRender", "StartReconnect", "ContinueReconnect", "DoAction", "LinkVerifyTick", "ScheduleKsConnectRetry", "TryKsConnectRetry", "FinishKsConnectRetry", "DrainRetryDisconnect", "RunQueuedRetryDisconnect", "AudioVerifyTick", "MicSwitchTick", "StartDownVerify", "DownVerifyTick", "FinishBluetoothAction", "ValidEndpointId", "DeviceAudioState", "DeviceProgressJson", "JsonStr"]:
    body += function(name)
with tempfile.TemporaryDirectory(prefix="apb_ks_retry_") as directory:
    script = Path(directory) / "retry_test.ahk"
    script.write_text(body, encoding="utf-8-sig")
    run = subprocess.run(
        [str(ROOT / "tools/ahk_v2_portable/AutoHotkey64.exe"), "/ErrorStdOut=UTF-8", str(script)],
        capture_output=True,
        timeout=15,
    )
    output = (run.stdout + run.stderr).decode("utf-8-sig", errors="replace")
    print(output, end="")
    raise SystemExit(run.returncode)


