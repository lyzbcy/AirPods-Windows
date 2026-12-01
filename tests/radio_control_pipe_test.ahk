#Requires AutoHotkey v2.0
#Include ../lib/RadioQuickControl.ahk

try {
    if A_Args.Length = 4 && A_Args[3] = "desktop-rejected" {
        tray := Menu(), availability := [], stopped := []
        quick := RadioQuickControl(tray, A_Args[1], Integer(A_Args[2]), available => availability.Push(available),
            "020000000001", reason => stopped.Push(reason))
        deadline := A_TickCount + 3000
        while quick.stage != "closed" {
            if A_TickCount >= deadline
                throw Error("The startup failure did not close the pending session")
            Sleep(15)
        }
        if quick.IsAvailable() || availability.Length || stopped.Length != 1 || stopped[1] != A_Args[4]
            throw Error("The host did not preserve the explicit preflight result")
        FileAppend("PASS " stopped[1] "`n", "*")
        ExitApp(0)
    }
    if A_Args.Length = 3 && (A_Args[3] = "menu" || A_Args[3] = "desktop-menu") {
        tray := Menu()
        availability := []
        stopped := []
        selection := A_Args[3] = "desktop-menu" ? "020000000001" : ""
        quick := RadioQuickControl(tray, A_Args[1], Integer(A_Args[2]), available => availability.Push(available), selection, reason => stopped.Push(reason))
        if quick.IsAvailable() || availability.Length
            throw Error("Quick controls were shown before the worker replied")
        deadline := A_TickCount + 3000
        while !quick.visible {
            if A_TickCount >= deadline || quick.stage = "closed"
                throw Error("The supplied session did not populate the quick menu")
            Sleep(15)
        }
        if !InStr(quick.hint, "58%")
            throw Error("The quick menu did not display the earbud's reported level")
        if !InStr(quick.batteryHint, "左 100% · 右 0% · 盒 未知") || !InStr(quick.earsHint, "主 入耳 · 副 盒内")
            throw Error("The quick menu did not display the reported battery and wear state")
        if !InStr(quick.batteryHint, "上报") || !InStr(quick.earsHint, "上报")
            throw Error("The quick menu omitted the age of the reported state")
        flags := DllCall("user32\GetMenuState", "ptr", quick.menu.Handle, "uint", 3, "uint", 0x400, "uint")
        if flags = 0xffffffff || !(flags & 8)
            throw Error("The quick menu did not check the reported Adaptive mode")
        if selection != "" && (!quick.RequestEnd() || quick.IsAvailable() || quick.stage != "stopping" || !quick.process)
            throw Error("Ending the session did not keep the worker pinned during cleanup")
        if selection != "" {
            deadline := A_TickCount + 3000
            while quick.endReason = "" {
                if A_TickCount >= deadline
                    throw Error("The host did not receive a recovery receipt after quit")
                Sleep(15)
            }
            if quick.endReason != "Restored" || stopped.Length
                throw Error("The host published the recovery receipt before the worker exited")
        }
        quick.Stop(quick.endReason)
        if selection != "" && (stopped.Length != 1 || stopped[1] != "Restored")
            throw Error("The host did not pass the confirmed result to the page")
        expectedAvailabilityCount := selection = "" ? 2 : 1
        if quick.IsAvailable() || quick.stage != "closed" || availability.Length != expectedAvailabilityCount
            || !availability[1] || (selection = "" && availability[2])
            throw Error("Stopping the session left stale quick controls")
        if quick.observation != "null"
            throw Error("Stopping the session retained a previous observation")
        FileAppend("PASS AutoHotkey tray menu follows the active worker`n", "*")
        ExitApp(0)
    }
    pipe := RadioControlPipe(A_Args[1], Integer(A_Args[2]))
    if !pipe.TryConnect()
        throw Error("The test radio pipe was unavailable")
    if !InStr(ReadRecord(pipe), '"channel-open"')
        throw Error("The worker did not report an open channel")
    if pipe.Read() != ""
        throw Error("An idle pipe returned unexpected data")
    try {
        pipe.Send("status`nquit")
        throw Error("The host accepted more than one command")
    } catch ValueError {
    }
    pipe.Send("status")
    try {
        pipe.Send("status")
        throw Error("The host allowed two in-flight requests")
    } catch Error as blocked {
        if blocked.Message != "Wait for the current radio response"
            throw blocked
    }
    if !InStr(ReadRecord(pipe), '"observedLevel":58')
        throw Error("The worker did not report the simulated earbud's level")
    pipe.Send("quit")
    pipe.Close()
    FileAppend("PASS AutoHotkey control client returned observed state`n", "*")
} catch as failure {
    FileAppend(failure.Message "`n", "**")
    ExitApp(1)
}
ExitApp(0)

ReadRecord(pipe) {
    deadline := A_TickCount + 3000
    loop {
        line := pipe.Read()
        if line != ""
            return line
        if A_TickCount >= deadline
            throw Error("The worker did not respond")
        Sleep(15)
    }
}
