#Requires AutoHotkey v2.0
#Include ../lib/RadioQuickControl.ahk

class ClosedPipe {
    handle := 0
    Close() {
        this.handle := 0
    }
}

class FixtureRadio extends RadioQuickControl {
    __New() {
        this.desktopOwned := true
        this.selectedTarget := ""
        this.pipe := ClosedPipe()
        this.waitEvents := []
        this.stopEvents := []
        this.onWaiting := reason => this.waitEvents.Push(reason)
        this.onStopped := reason => this.stopEvents.Push(reason)
    }
    RemoveMenu() {
        this.visible := false
    }
}

Check(name, condition) {
    if !condition
        throw Error("FAIL " name)
    FileAppend("PASS " name "`n", "*")
}

try {
    legacy := '{"operation":"radio-state","channelOpen":true,"observedMode":"Adaptive","observedLevel":58}'
    extended := SubStr(legacy, 1, -1) ',"leftBattery":100,"rightBattery":0,"caseBattery":null,"batteryAt":1796180000,"primaryEar":"InEar","secondaryEar":"InCase","earsAt":1796180001}'
    data := RadioQuickControl.ParseStatus(extended)
    Check("extended_status_parses_zero_and_unknown_distinctly", data && data.left = "100%" && data.right = "0%" && data.caseBattery = "未知")
    Check("extended_status_does_not_guess_physical_ear_side", data.primary = "入耳" && data.secondary = "盒内")
    Check("legacy_status_still_supported", RadioQuickControl.ParseStatus(legacy) && !RadioQuickControl.ParseStatus(legacy).extended)
    Check("reject_battery_without_timestamp", !RadioQuickControl.ParseStatus(StrReplace(extended, "1796180000", "null")))
    Check("reject_battery_out_of_range", !RadioQuickControl.ParseStatus(StrReplace(extended, '"leftBattery":100', '"leftBattery":101')))
    Check("reject_unknown_ear_role", !RadioQuickControl.ParseStatus(StrReplace(extended, '"InEar"', '"Left"')))
    Check("reject_adaptive_level_outside_adaptive_mode", !RadioQuickControl.ParseStatus(StrReplace(extended, '"Adaptive"', '"Anc"')))
    stamp := "1796180000"
    Check("battery_age_first_minute", RadioQuickControl.ReportAge(stamp, 1796180059) = "1 分钟内上报")
    Check("battery_age_minutes", RadioQuickControl.ReportAge(stamp, 1796180600) = "10 分钟前上报")
    Check("battery_age_hours", RadioQuickControl.ReportAge(stamp, 1796187200) = "2 小时前上报")
    Check("battery_age_days", RadioQuickControl.ReportAge(stamp, 1796352800) = "2 天前上报")
    Check("future_or_missing_report_age_not_live", RadioQuickControl.ReportAge(stamp, 1796179999) = "上报时间待核" && RadioQuickControl.ReportAge("null", 1796180000) = "")
    before := FixtureRadio()
    before.Stop()
    Check("closed_before_target_selection", before.stopEvents[1] = "Closed")

    after := FixtureRadio()
    after.selectionIssued := true
    after.Stop()
    Check("pre_channel_exit_after_selection_recovery_unconfirmed", after.stopEvents[1] = "RecoveryUnconfirmed")

    stalled := FixtureRadio()
    stalled.selectionIssued := true
    stalled.FailSession()
    Check("failure_after_selection_retains_stopping_session", stalled.stage = "stopping" && stalled.waitEvents[1] = "Stopping" && !stalled.stopEvents.Length)
    stalled.stoppingDeadline := A_TickCount - 1
    stalled.PollStopping(false)
    Check("prolonged_wait_not_a_recovery_receipt", stalled.stage = "stopping" && stalled.waitEvents[2] = "RecoveryWaiting" && !stalled.stopEvents.Length)
    stalled.PollStopping(false)
    Check("prolonged_wait_not_repeated", stalled.waitEvents.Length = 2)
    stalled.PollStopping(true)
    Check("worker_exit_without_receipt_is_unknown", stalled.stage = "closed" && stalled.stopEvents[1] = "RecoveryUnconfirmed")

    confirmed := FixtureRadio()
    confirmed.selectionIssued := true
    confirmed.RequestEnd()
    confirmed.ReadEndReason('{"operation":"radio-ended","state":"Restored"}')
    confirmed.PollStopping(false)
    Check("end_receipt_waits_for_worker_exit", !confirmed.stopEvents.Length)
    confirmed.PollStopping(true)
    Check("explicit_restored_receipt_preserved", confirmed.stopEvents[1] = "Restored")
    ExitApp(0)
} catch as failure {
    FileAppend(failure.Message "`n", "**")
    ExitApp(1)
}
