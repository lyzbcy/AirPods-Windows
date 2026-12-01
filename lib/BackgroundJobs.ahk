; Each operation gets private files and an owned process handle. The UI never
; waits on network downloads, PowerShell, or Bluetooth service-state calls.
; progressName opts in to a worker-written key=value file that is forwarded as events.
StartBackgroundJob(kind, payload, callback, timeoutMs := 45000, progressName := "") {
    global backgroundJobs, appRoot
    static serial := 0
    dir := A_Temp "\AirPodsBuddy_jobs\" DllCall("GetCurrentProcessId") "-" A_TickCount "-" (++serial)
    job := {dir: dir, handle: 0, started: A_TickCount, timeout: timeoutMs, callback: callback, keep: false}
    if progressName != ""
        job.progress := dir "\" progressName, job.progressSeen := "",
            job.progressEvent := kind = "stageupdate" ? "updateprogress" : "setupprogress"
    try {
        DirCreate(dir)
        request := dir "\request.json"
        job.result := dir "\result.txt"
        FileAppend('{"kind":' JsonStr(kind) ',"result":' JsonStr(job.result) ',"args":' payload '}', request, "UTF-8-RAW")
        worker := A_IsCompiled ? appRoot "\background-worker.ps1" : A_ScriptDir "\scripts\background-worker.ps1"
        EnsureResources()
        command := '"' A_WinDir '\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' worker '" -Request "' request '"'
        pid := 0
        Run(command,, "Hide", &pid)
        job.handle := DllCall("OpenProcess", "uint", 0x101001, "int", 0, "uint", pid, "ptr")
        if !job.handle {
            try ProcessClose(pid)
            throw Error("worker handle unavailable")
        }
        backgroundJobs.Push(job)
        SetTimer(() => PollBackgroundJob(job), -100)
        return true
    } catch as e {
        LogMsg("worker start failed: " kind " " e.Message, "ERROR")
        CleanupBackgroundJob(job)
        return false
    }
}

PollBackgroundJob(job) {
    ; A job cancelled from the UI was already torn down; its last timer tick must not revive it.
    if job.HasOwnProp("cancelled") && job.cancelled
        return
    done := DllCall("WaitForSingleObject", "ptr", job.handle, "uint", 0, "uint") = 0
    timedOut := BackgroundJobTimedOut(done, job.started, job.timeout, A_TickCount)
    if (!done && !timedOut) {
        if job.HasOwnProp("progress")
            ReportJobProgress(job)
        SetTimer(() => PollBackgroundJob(job), -100)
        return
    }
    result := Map("status", "fail", "error", timedOut ? "worker timeout" : "worker result missing")
    if timedOut {
        DllCall("TerminateProcess", "ptr", job.handle, "uint", 124)
        DllCall("WaitForSingleObject", "ptr", job.handle, "uint", 1000)
    } else {
        try {
            parsed := Map()
            for line in StrSplit(FileRead(job.result, "UTF-8"), "`n", "`r") {
                pos := InStr(line, "=")
                if pos
                    parsed[SubStr(line, 1, pos-1)] := SubStr(line, pos+1)
            }
            if parsed.Has("status") && (parsed["status"] = "ok" || parsed["status"] = "fail"
                || parsed["status"] = "ready" || parsed["status"] = "current"
                || parsed["status"] = "available" || parsed["status"] = "nofile"
                || parsed["status"] = "cancelled")
                result := parsed  ; do not retain a synthetic missing-result error
        }
    }
    try job.callback.Call(result, job)
    catch as e
        LogMsg("worker callback failed: " e.Message, "ERROR")
    finally CleanupBackgroundJob(job)
}

; The progress file is written by our own worker with a fixed key set. Only those keys
; are forwarded, token keys must look like tokens and numbers like numbers, so a tampered
; or truncated file cannot turn into script or an arbitrary payload.
JobProgressJson(text) {
    pairs := []
    for line in StrSplit(text, "`n", "`r") {
        pos := InStr(line, "=")
        if !pos
            continue
        key := SubStr(line, 1, pos-1), value := SubStr(line, pos+1)
        if !InStr(",phase,bytes,total,speed,line,detail,service,elapsed,", "," key ",")
            continue
        if (key = "phase" || key = "detail" || key = "service" || key = "line") {
            if RegExMatch(value, "^[a-z]{1,12}$")
                pairs.Push(JsonStr(key) ":" JsonStr(value))
        } else if RegExMatch(value, "^\d{1,12}$")
            pairs.Push(JsonStr(key) ":" value)
    }
    return pairs.Length ? "{" Join(pairs, ",") "}" : ""
}

ReportJobProgress(job) {
    if !FileExist(job.progress)
        return
    try text := FileRead(job.progress, "UTF-8")
    catch
        return
    if text = job.progressSeen
        return
    job.progressSeen := text
    json := JobProgressJson(text)
    if json != ""
        PushEvent(job.HasOwnProp("progressEvent") ? job.progressEvent : "setupprogress", json)
}

; Process completion wins over a late UI timer tick. A completed worker must
; have its result read even if polling resumed after the nominal deadline.
BackgroundJobTimedOut(done, started, timeout, now) {
    return !done && now - started > timeout
}

CleanupBackgroundJob(job) {
    global backgroundJobs
    if job.handle {
        DllCall("CloseHandle", "ptr", job.handle)
        job.handle := 0
    }
    for i, item in backgroundJobs {
        if item = job {
            backgroundJobs.RemoveAt(i)
            break
        }
    }
    if !job.keep {
        ; dir is generated internally and never supplied by WebView content.
        try DirDelete(job.dir, true)
    }
}

StopBackgroundJobs(*) {
    global backgroundJobs
    for job in backgroundJobs.Clone() {
        if job.handle {
            DllCall("TerminateProcess", "ptr", job.handle, "uint", 125)
            DllCall("WaitForSingleObject", "ptr", job.handle, "uint", 1000)
        }
        CleanupBackgroundJob(job)
    }
}
