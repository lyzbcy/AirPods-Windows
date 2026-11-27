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
    quitSent := false
    endReason := ""

    __New(parent, nonce, pid, onAvailability := false, selectedTarget := "", onStopped := false) {
        this.parent := parent
        this.onAvailability := onAvailability
        this.selectedTarget := selectedTarget
        this.desktopOwned := selectedTarget != ""
        this.onStopped := onStopped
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
                    this.Request("status", "status")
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
                    if RegExMatch(record, '\A\{"operation":"radio-startup","state":"(RecoveryRequired|RecoveryUnavailable|TargetAbsent|AmbiguousTarget|UnsupportedRadio)"\}\z', &failure)
                        return this.Stop(failure[1])
                    if this.selectedTarget != "" && record = '{"operation":"radio-session","state":"select-target"}' {
                        this.pipe.SelectTarget(this.selectedTarget)
                        this.selectedTarget := ""
                        return
                    }
                    if this.selectedTarget != ""
                        return this.Stop()
                    if record != '{"operation":"radio-session","state":"channel-open"}'
                        return this.Stop()
                    this.channelOpened := true
                    this.Request("status", "status")
                case "command":
                    this.Request("status", "status")
                case "status":
                    if !this.UpdateMenu(record)
                        return this.Stop()
                    this.stage := "ready"
                    this.nextPoll := A_TickCount + 2000
            }
        } catch {
            if this.channelOpened {
                this.RequestEnd()
                this.pipe.Close()
            } else this.Stop()
        }
    }

    Request(command, stage) {
        this.pipe.Send(command)
        this.stage := stage
        this.deadline := A_TickCount + 6500
    }

    Select(command, *) {
        if this.stage != "ready"
            return
        try this.Request(command, "command")
        catch
            this.Stop()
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
        this.selectedTarget := ""
        if !this.desktopOwned || !this.channelOpened
            this.pipe.Close()
        if !this.displaying
            this.RemoveMenu()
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
    }

    UpdateMenu(record) {
        pattern := '\A\{"operation":"radio-state","channelOpen":true,"observedMode":(null|"Off"|"Anc"|"Transparency"|"Adaptive"),"observedLevel":(null|[0-9]{1,3})\}\z'
        if !RegExMatch(record, pattern, &fields) || (fields[2] != "null" && Integer(fields[2]) > 100)
            return false
        mode := Trim(fields[1], '"'), observedLevel := fields[2]
        nextHint := this.modes.Has(mode) ? "耳机回报 " this.modes[mode][1] : "等待耳机回报"
        if mode = "Adaptive" && observedLevel != "null"
            nextHint .= " · " observedLevel "%"
        if nextHint != this.hint {
            this.menu.Rename(this.hint, nextHint)
            this.hint := nextHint
        }
        for key, action in this.modes {
            this.menu.Uncheck(action[1])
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

    Stop(reason := "", *) {
        if this.stage = "closed"
            return
        if this.HasOwnProp("tick") {
            SetTimer(this.tick, 0)
            this.DeleteProp("tick")
        }
        this.stage := "closed"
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
            reason := this.desktopOwned && this.channelOpened ? "RecoveryUnconfirmed" : "Closed"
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
