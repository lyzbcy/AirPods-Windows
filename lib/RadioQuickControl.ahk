#Requires AutoHotkey v2.0
#Include RadioControlPipe.ahk

; Presents a single verified worker session. Opening the menu only shows controls.
class RadioQuickControl {
    title := "降噪与通透"
    hint := "等待耳机回报"
    modes := Map("Off", ["关闭", "off"], "Anc", ["降噪", "anc"],
        "Transparency", ["通透", "transparency"], "Adaptive", ["自适应", "adaptive"])
    modeOrder := ["Anc", "Transparency", "Adaptive", "Off"]
    levels := [0, 25, 50, 75, 100]
    stage := "connection"
    visible := false
    displaying := false
    process := 0
    nextPoll := 0
    channelOpened := false
    selectionIssued := false
    quitSent := false
    endReason := ""
    waitingNotified := false
    extendedStatus := true
    observation := "null"
    batteryHint := "电量 · 等待设备上报"
    earsHint := "佩戴 · 等待设备上报"

    __New(parent, nonce, pid, onAvailability := false, selectedTarget := "", onStopped := false, onWaiting := false) {
        this.parent := parent
        this.onAvailability := onAvailability
        this.selectedTarget := selectedTarget
        this.sessionTarget := selectedTarget
        this.desktopOwned := selectedTarget != ""
        this.onStopped := onStopped
        this.onWaiting := onWaiting
        this.pipe := RadioControlPipe(nonce, pid)
        this.process := DllCall("kernel32\OpenProcess", "uint", 0x100000, "int", false, "uint", pid, "ptr")
        if !this.process
            throw OSError()
        this.menu := Menu()
        this.menu.Add(this.hint, (*) => 0)
        this.menu.Disable(this.hint)
        for key in this.modeOrder {
            action := this.modes[key]
            this.menu.Add(action[1], ObjBindMethod(this, "Select", action[2]))
        }
        this.levelMenu := Menu()
        for level in this.levels
            this.levelMenu.Add(level "%", ObjBindMethod(this, "Select", "level " level))
        this.menu.Add("自适应档位", this.levelMenu)
        this.menu.Add(this.batteryHint, (*) => 0)
        this.menu.Disable(this.batteryHint)
        this.menu.Add(this.earsHint, (*) => 0)
        this.menu.Disable(this.earsHint)
        this.tick := ObjBindMethod(this, "Poll")
        this.deadline := A_TickCount + 45000
        SetTimer(this.tick, 100)
    }

    Poll() {
        try {
            exited := DllCall("kernel32\WaitForSingleObject", "ptr", this.process, "uint", 0) != 258
            if this.stage = "stopping"
                return this.PollStopping(exited)
            if this.stage = "connection" {
                if exited
                    return this.Stop()
                if !this.pipe.TryConnect() {
                    if A_TickCount >= this.deadline
                        this.RequestEnd()
                    return
                }
                this.stage := "greeting"
            }
            if this.stage = "ready" {
                if this.ReadEndReason(this.pipe.Read())
                    return this.RequestEnd()
                if exited
                    return this.Stop()
                if A_TickCount >= this.nextPoll
                    this.RequestStatus()
                return
            }
            if A_TickCount >= this.deadline
                return this.RequestEnd()
            record := this.pipe.Read()
            if this.ReadEndReason(record)
                return this.RequestEnd()
            if record = "" {
                if exited
                    this.Stop()
                return
            }
            switch this.stage {
                case "greeting":
                    if RegExMatch(record, '\A\{"operation":"radio-startup","state":"(RecoveryRequired|RecoveryUnavailable|TargetAbsent|AmbiguousTarget|UnsupportedRadio|NoCompatibleWinUsb|WinUsbCompatibilityUnavailable)"\}\z', &failure)
                        return this.Stop(failure[1])
                    if this.selectedTarget != "" && record = '{"operation":"radio-session","state":"select-target"}' {
                        ; Sending can fail after partially delivering the selection. From
                        ; this point only a verified end receipt can claim recovery.
                        this.selectionIssued := true
                        this.pipe.SelectTarget(this.selectedTarget)
                        this.selectedTarget := ""
                        return
                    }
                    if this.selectedTarget != ""
                        return this.Stop()
                    if record != '{"operation":"radio-session","state":"channel-open"}'
                        return this.FailSession()
                    this.channelOpened := true
                    this.RequestStatus()
                case "command":
                    this.RequestStatus()
                case "status":
                    if this.extendedStatus && record = '{"operation":"radio-control","state":"invalid-command"}' {
                        this.extendedStatus := false
                        return this.RequestStatus()
                    }
                    if !this.UpdateMenu(record)
                        return this.FailSession()
                    this.stage := "ready"
                    this.nextPoll := A_TickCount + 2000
            }
        } catch {
            this.FailSession()
        }
    }

    FailSession() {
        if this.channelOpened || this.selectionIssued {
            this.RequestEnd()
            this.pipe.Close()
        } else this.Stop()
    }

    Request(command, stage) {
        this.pipe.Send(command)
        this.stage := stage
        this.deadline := A_TickCount + 6500
    }

    RequestStatus() {
        this.Request(this.extendedStatus ? "status extended" : "status", "status")
    }

    Select(command, *) {
        if this.stage != "ready"
            return
        try this.Request(command, "command")
        catch
            this.FailSession()
    }

    ShowAt(x, y) {
        if !this.IsAvailable() || this.displaying
            return
        this.displaying := true
        coordinates := A_CoordModeMenu
        CoordMode("Menu", "Screen")
        try this.menu.Show(x, y)
        finally {
            CoordMode("Menu", coordinates)
            this.displaying := false
            if this.stage = "closed" || this.stage = "stopping"
                this.RemoveMenu()
        }
    }

    IsAvailable() {
        return this.visible && this.stage != "closed" && this.stage != "stopping"
    }

    RequestEnd() {
        if this.stage = "closed" || this.stage = "stopping"
            return false
        this.stage := "stopping"
        this.observation := "null"
        this.stoppingDeadline := A_TickCount + 7000
        this.selectedTarget := ""
        if !this.desktopOwned || !this.channelOpened
            this.pipe.Close()
        if !this.displaying
            this.RemoveMenu()
        if this.onWaiting
            try this.onWaiting.Call("Stopping")
        return true
    }

    ReadEndReason(record) {
        if !this.desktopOwned || !RegExMatch(record,
            '\A\{"operation":"radio-ended","state":"(NoChange|Restored|RecoveryRequired|RecoveryUnconfirmed)"\}\z', &result)
            return false
        this.endReason := result[1]
        return true
    }

    PollStopping(exited) {
        if this.pipe.handle && this.endReason = "" {
            try {
                this.ReadEndReason(this.pipe.Read())
                if !exited && this.endReason = "" && !this.quitSent && !this.pipe.awaiting {
                    this.pipe.Send("quit")
                    this.quitSent := true
                }
            } catch {
                this.pipe.Close()
            }
        }
        if exited
            this.Stop(this.endReason)
        else if !this.waitingNotified && A_TickCount >= this.stoppingDeadline {
            ; A pending synchronous PnP call can outlast the worker's timeout.
            ; Retain the process/session and report waiting, never a recovery receipt.
            this.waitingNotified := true
            if this.onWaiting
                try this.onWaiting.Call("RecoveryWaiting")
        }
    }

    UpdateMenu(record) {
        fields := RadioQuickControl.ParseStatus(record)
        if !fields
            return false
        mode := fields.mode, observedLevel := fields.level
        this.observation := fields.extended ? record : "null"
        batteryHint := fields.extended && fields.batteryAt != "null"
            ? "电量（" RadioQuickControl.ReportAge(fields.batteryAt) "） 左 " fields.left " · 右 " fields.right " · 盒 " fields.caseBattery
            : "电量 · 等待设备上报"
        earsHint := fields.extended && fields.earsAt != "null"
            ? "佩戴（" RadioQuickControl.ReportAge(fields.earsAt) "） 主 " fields.primary " · 副 " fields.secondary
            : "佩戴 · 等待设备上报"
        if batteryHint != this.batteryHint {
            this.menu.Rename(this.batteryHint, batteryHint)
            this.batteryHint := batteryHint
        }
        if earsHint != this.earsHint {
            this.menu.Rename(this.earsHint, earsHint)
            this.earsHint := earsHint
        }
        nextHint := this.modes.Has(mode) ? "耳机回报 " this.modes[mode][1] : "等待耳机回报"
        if mode = "Adaptive" && observedLevel != "null"
            nextHint .= " · " observedLevel "%"
        if nextHint != this.hint {
            this.menu.Rename(this.hint, nextHint)
            this.hint := nextHint
        }
        for key, action in this.modes {
            this.menu.Uncheck(action[1])
            if this.modes.Has(mode)
                this.menu.Enable(action[1])
            else
                this.menu.Disable(action[1])
            if key = mode
                this.menu.Check(action[1])
        }
        this.menu.Disable("自适应档位")
        if mode = "Adaptive"
            this.menu.Enable("自适应档位")
        for level in this.levels {
            this.levelMenu.Uncheck(level "%")
            if mode = "Adaptive" && observedLevel = String(level)
                this.levelMenu.Check(level "%")
        }
        if !this.visible {
            this.parent.Add(this.title, this.menu)
            this.visible := true
            this.NotifyAvailability(true)
        }
        return true
    }

    ; Reports may be event-driven, not periodic. Show their age, not an
    ; invented expiry or current value. Minute/hour buckets avoid menu churn.
    static ReportAge(stamp, nowUnix := "") {
        if stamp = "null"
            return ""
        try {
            if nowUnix = ""
                nowUnix := DateDiff(A_NowUTC, "19700101000000", "Seconds")
            age := nowUnix - Integer(stamp)
            if age < 0
                return "上报时间待核"
            if age < 60
                return "1 分钟内上报"
            if age < 3600
                return Floor(age / 60) " 分钟前上报"
            if age < 86400
                return Floor(age / 3600) " 小时前上报"
            return Floor(age / 86400) " 天前上报"
        } catch
            return "上报时间待核"
    }

    ; The worker sends fixed-schema ASCII JSON; never pass unidentified fields to the UI.
    static ParseStatus(record) {
        number := '(null|0|[1-9][0-9]?|100)'
        stamp := '(null|[1-9][0-9]{0,10})'
        ear := '(null|"InEar"|"Out"|"InCase")'
        base := '\A\{"operation":"radio-state","channelOpen":true,"observedMode":(null|"Off"|"Anc"|"Transparency"|"Adaptive"),"observedLevel":' number
        tail := ',"leftBattery":' number ',"rightBattery":' number ',"caseBattery":' number ',"batteryAt":' stamp
            . ',"primaryEar":' ear ',"secondaryEar":' ear ',"earsAt":' stamp
        if !RegExMatch(record, base '(?:' tail ')?\}\z', &m)
            return false
        mode := Trim(m[1], '"')
        if m[2] != "null" && mode != "Adaptive"
            return false
        value := {mode:mode,level:m[2],extended:m[3] != ""}
        if !value.extended
            return value
        if (m[6] = "null" && (m[3] != "null" || m[4] != "null" || m[5] != "null"))
            || (m[9] = "null" ? (m[7] != "null" || m[8] != "null") : (m[7] = "null" || m[8] = "null"))
            return false
        EarText(state) => state = '"InEar"' ? "入耳" : state = '"Out"' ? "未入耳" : "盒内"
        Percent(state) => state = "null" ? "未知" : state "%"
        value.left := Percent(m[3]), value.right := Percent(m[4]), value.caseBattery := Percent(m[5])
        value.batteryAt := m[6], value.earsAt := m[9]
        value.primary := EarText(m[7]), value.secondary := EarText(m[8])
        return value
    }

    Stop(reason := "", *) {
        if this.stage = "closed"
            return
        if this.HasOwnProp("tick") {
            SetTimer(this.tick, 0)
            this.DeleteProp("tick")
        }
        this.stage := "closed"
        this.observation := "null"
        this.selectedTarget := ""
        if this.visible
            this.NotifyAvailability(false)
        if !this.displaying
            this.RemoveMenu()
        this.pipe.Close()
        if this.process {
            DllCall("kernel32\CloseHandle", "ptr", this.process)
            this.process := 0
        }
        if reason = ""
            reason := this.desktopOwned && (this.channelOpened || this.selectionIssued) ? "RecoveryUnconfirmed" : "Closed"
        if this.onStopped
            try this.onStopped.Call(reason)
    }

    NotifyAvailability(available) {
        if this.onAvailability
            try this.onAvailability.Call(available)
    }

    RemoveMenu() {
        if this.visible {
            this.parent.Delete(this.title)
            this.visible := false
        }
        this.menu.Delete()
        this.levelMenu.Delete()
    }
}
