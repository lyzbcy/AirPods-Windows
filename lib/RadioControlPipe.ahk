#Requires AutoHotkey v2.0

; A single local session, owned by the process that launched the radio worker.
; The host polls from its normal timer. No operation waits for pipe data.
class RadioControlPipe {
    handle := 0
    pending := ""
    awaiting := true
    canSelectTarget := false
    bytes := Buffer(1024)

    __New(nonce, workerPid) {
        if !RegExMatch(nonce, "i)\A[0-9a-f]{32}\z") || nonce = "00000000000000000000000000000000"
            throw ValueError("Invalid radio session identifier")
        if !IsInteger(workerPid) || workerPid < 1 || workerPid > 0xffffffff
            throw ValueError("Invalid radio worker process ID")
        this.name := "\\.\pipe\AirPodsBuddy-Radio-" StrLower(nonce)
        this.workerPid := workerPid
    }

    TryConnect() {
        if this.handle
            return true
        ; GENERIC_READ | GENERIC_WRITE, OPEN_EXISTING, SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION.
        pipe := DllCall("kernel32\CreateFileW", "str", this.name, "uint", 0xc0000000,
            "uint", 0, "ptr", 0, "uint", 3, "uint", 0x110000, "ptr", 0, "ptr")
        if pipe = -1 {
            if A_LastError = 2 || A_LastError = 231 ; ERROR_FILE_NOT_FOUND or ERROR_PIPE_BUSY
                return false
            throw OSError()
        }
        try {
            actualPid := 0
            if !DllCall("kernel32\GetNamedPipeServerProcessId", "ptr", pipe, "uint*", &actualPid)
                throw OSError()
            if actualPid != this.workerPid
                throw Error("The pipe belongs to a different worker")
            ; Byte-read mode plus PIPE_NOWAIT keeps reads and writes nonblocking.
            if !DllCall("kernel32\SetNamedPipeHandleState", "ptr", pipe, "uint*", 1, "ptr", 0, "ptr", 0)
                throw OSError()
        } catch as failure {
            DllCall("kernel32\CloseHandle", "ptr", pipe)
            throw failure
        }
        this.handle := pipe
        return true
    }

    Read() {
        if !this.handle
            throw Error("The radio control pipe is closed")
        available := 0
        if !DllCall("kernel32\PeekNamedPipe", "ptr", this.handle, "ptr", 0, "uint", 0,
            "ptr", 0, "uint*", &available, "ptr", 0)
            throw OSError()
        if available {
            received := 0
            if !DllCall("kernel32\ReadFile", "ptr", this.handle, "ptr", this.bytes,
                "uint", Min(available, this.bytes.Size), "uint*", &received, "ptr", 0)
                throw OSError()
            if !received
                throw Error("The radio control pipe reached EOF")
            ; The worker serializes its fixed protocol records as ASCII JSON.
            this.pending .= StrGet(this.bytes, received, "CP0")
        }
        end := InStr(this.pending, "`n")
        if StrLen(this.pending) > this.bytes.Size
            throw Error("The radio control response is too long")
        if !end
            return ""
        line := SubStr(this.pending, 1, end - 1)
        this.pending := SubStr(this.pending, end + 1)
        this.awaiting := false
        this.canSelectTarget := line = '{"operation":"radio-session","state":"select-target"}'
        return line
    }

    Send(command) {
        if !this.handle || this.awaiting
            throw Error("Wait for the current radio response")
        if !RegExMatch(command, "\A(?:status(?: extended)?|quit|anc|transparency|adaptive|off|level (?:[0-9]{1,2}|100))\z")
            throw ValueError("Invalid radio control command")
        this.WriteLine(command)
    }

    SelectTarget(address) {
        if !this.handle || this.awaiting || !this.canSelectTarget
            throw Error("The worker has not requested a selected device")
        if !RegExMatch(address, "i)\A(?!0{12}\z|f{12}\z)[0-9a-f]{12}\z")
            throw ValueError("Expected one selected Bluetooth address")
        this.canSelectTarget := false
        this.WriteLine("select " StrUpper(address))
    }

    WriteLine(command) {
        payload := Buffer(StrPut(command "`n", "UTF-8"))
        length := StrPut(command "`n", payload, "UTF-8") - 1
        sent := 0
        if !DllCall("kernel32\WriteFile", "ptr", this.handle, "ptr", payload, "uint", length, "uint*", &sent, "ptr", 0)
            throw OSError()
        if sent != length
            throw Error("The radio control command was not sent")
        this.awaiting := true
    }

    Close() {
        if this.handle {
            DllCall("kernel32\CloseHandle", "ptr", this.handle)
            this.handle := 0
        }
        this.awaiting := true
        this.pending := ""
        this.canSelectTarget := false
    }

    __Delete() {
        this.Close()
    }
}
