#Requires AutoHotkey v2.0
#Include ../lib/RadioControlPipe.ahk

try {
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
