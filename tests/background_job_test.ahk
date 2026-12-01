#Requires AutoHotkey v2.0
#SingleInstance Off
#Include ..\lib\BackgroundJobs.ahk
FileEncoding("UTF-8-RAW")
OnError((e, mode) => (FileAppend("ERROR " e.Message "`n", "*"), ExitApp(2)))
backgroundJobs := [], appRoot := "", resultStatus := "", resultError := false, callbackCount := 0
dir := A_Temp "\AirPodsBuddy_jobs\" DllCall("GetCurrentProcessId") "-" A_TickCount "-9999"
DirCreate(dir)
pid := 0
Run('"' A_WinDir '\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -Command "Start-Sleep -Seconds 30"',, "Hide", &pid)
handle := DllCall("OpenProcess", "uint", 0x101001, "int", 0, "uint", pid, "ptr")
job := {dir:dir, handle:handle, result:dir "\result.txt", started:A_TickCount-500, timeout:10, callback:Finished,keep:false}
backgroundJobs.Push(job)
PollBackgroundJob(job)
if (resultStatus != "fail" || callbackCount != 1 || job.handle != 0 || backgroundJobs.Length || DirExist(dir) || ProcessExist(pid)) {
    FileAppend("FAIL worker_timeout_cleanup`n", "*")
    ExitApp(1)
}
FileAppend("PASS worker_timeout_terminates_owned_process`nPASS callback_runs_once`nPASS private_files_and_handle_cleaned`n", "*")

; A signaled Win32 event models a worker that has already exited. Delayed
; polling must read its result even though the deadline has passed.
doneDir := A_Temp "\AirPodsBuddy_jobs\" DllCall("GetCurrentProcessId") "-" A_TickCount "-9998"
DirCreate(doneDir)
FileAppend("status=ok`n", doneDir "\result.txt", "UTF-8-RAW")
doneHandle := DllCall("CreateEventW", "ptr", 0, "int", 1, "int", 1, "ptr", 0, "ptr")
if !doneHandle {
    FileAppend("FAIL completed_late_poll_handle`n", "*")
    ExitApp(2)
}
resultStatus := "", resultError := false, callbackCount := 0
doneJob := {dir:doneDir, handle:doneHandle, result:doneDir "\result.txt",
    started:A_TickCount-2000, timeout:1000, callback:Finished, keep:false}
backgroundJobs.Push(doneJob)
PollBackgroundJob(doneJob)
if (resultStatus != "ok" || resultError || callbackCount != 1 || doneJob.handle != 0 || backgroundJobs.Length || DirExist(doneDir)) {
    FileAppend("FAIL completed_late_poll_keeps_result`n", "*")
    ExitApp(1)
}
FileAppend("PASS completed_late_poll_keeps_result`nPASS successful_result_has_no_synthetic_error`n", "*")

; The setup worker reports a user who backed out of the installer as "cancelled";
; that is a real result, not the synthetic "result missing" failure.
backOutDir := A_Temp "\AirPodsBuddy_jobs\" DllCall("GetCurrentProcessId") "-" A_TickCount "-9996"
DirCreate(backOutDir)
FileAppend("status=cancelled`nphase=install`n", backOutDir "\result.txt", "UTF-8-RAW")
backOutHandle := DllCall("CreateEventW", "ptr", 0, "int", 1, "int", 1, "ptr", 0, "ptr")
resultStatus := "", resultError := false, callbackCount := 0
backOutJob := {dir:backOutDir, handle:backOutHandle, result:backOutDir "\result.txt",
    started:A_TickCount-2000, timeout:1000, callback:Finished, keep:false}
backgroundJobs.Push(backOutJob)
PollBackgroundJob(backOutJob)
if (resultStatus != "cancelled" || resultError || callbackCount != 1 || backOutJob.handle != 0) {
    FileAppend("FAIL cancelled_is_a_real_worker_result`n", "*")
    ExitApp(1)
}
FileAppend("PASS cancelled_is_a_real_worker_result`n", "*")

; A worker-written progress file is forwarded once per change. Only the fixed keys leave
; the host, and only as tokens or integers, whatever else the file may contain.
progressDir := A_Temp "\AirPodsBuddy_jobs\" DllCall("GetCurrentProcessId") "-" A_TickCount "-9995"
DirCreate(progressDir)
FileAppend("phase=download`nbytes=512`ntotal=1024`nspeed=64`nline=ghproxy`ndetail=not a token`ncmd=calc.exe`n",
    progressDir "\progress.txt", "UTF-8-RAW")
progressHandle := DllCall("CreateEventW", "ptr", 0, "int", 1, "int", 0, "ptr", 0, "ptr")
resultStatus := "", resultError := false, callbackCount := 0, pushedEvents := []
progressJob := {dir:progressDir, handle:progressHandle, result:progressDir "\result.txt", started:A_TickCount,
    timeout:60000, callback:Finished, keep:false, progress:progressDir "\progress.txt", progressSeen:""}
backgroundJobs.Push(progressJob)
PollBackgroundJob(progressJob)
if (callbackCount != 0 || pushedEvents.Length != 1
    || pushedEvents[1] != 'setupprogress {"phase":"download","bytes":512,"total":1024,"speed":64,"line":"ghproxy"}') {
    FileAppend("FAIL progress_forwarded_with_fixed_keys_only`n", "*")
    ExitApp(1)
}
PollBackgroundJob(progressJob)
if (pushedEvents.Length != 1) {
    FileAppend("FAIL unchanged_progress_is_not_resent`n", "*")
    ExitApp(1)
}
progressJob.progressEvent := "updateprogress", progressJob.progressSeen := ""
ReportJobProgress(progressJob)
if (pushedEvents.Length != 2 || InStr(pushedEvents[2], 'updateprogress {"phase":"download"') != 1) {
    FileAppend("FAIL update_progress_has_distinct_event`n", "*")
    ExitApp(1)
}
FileAppend("PASS update_progress_has_distinct_event`n", "*")
DllCall("CloseHandle", "ptr", progressHandle)
backgroundJobs.RemoveAt(backgroundJobs.Length)
FileAppend("PASS progress_forwarded_with_fixed_keys_only`nPASS unchanged_progress_is_not_resent`n", "*")

; A job cancelled from the UI is already torn down. Its last timer tick must neither
; report a timeout nor run the callback.
resultStatus := "", resultError := false, callbackCount := 0
cancelledHandle := DllCall("CreateEventW", "ptr", 0, "int", 1, "int", 0, "ptr", 0, "ptr")
cancelledJob := {dir:A_Temp "\AirPodsBuddy_jobs\cancelled-without-a-folder", handle:cancelledHandle,
    started:A_TickCount-5000, timeout:10, callback:Finished, keep:false, cancelled:true}
PollBackgroundJob(cancelledJob)
if (callbackCount != 0 || cancelledJob.handle != cancelledHandle) {
    FileAppend("FAIL cancelled_job_is_not_polled_again`n", "*")
    ExitApp(1)
}
DllCall("CloseHandle", "ptr", cancelledHandle)
FileAppend("PASS cancelled_job_is_not_polled_again`nRESULT failures=0`n", "*")
ExitApp(0)

Finished(result, job) {
    global resultStatus, resultError, callbackCount
    resultStatus := result["status"]
    resultError := result.Has("error")
    callbackCount++
}
LogMsg(*) {
}
EnsureResources() {
}
JsonStr(s) {
    return '"' s '"'
}
; The library forwards events and joins strings through helpers that live in the main script.
PushEvent(name, json) {
    global pushedEvents
    pushedEvents.Push(name " " json)
}
Join(parts, sep) {
    out := ""
    for i, v in parts
        out .= (i > 1 ? sep : "") v
    return out
}
