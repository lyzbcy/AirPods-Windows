"""Run the production issue-submission function with offline log/send fakes."""
from pathlib import Path
import subprocess
import sys
import tempfile

sys.stdout.reconfigure(encoding="utf-8")
root = Path(__file__).resolve().parents[1]
source_path = Path(sys.argv[1]) if len(sys.argv) > 1 else root / "airpods_buddy.ahk"
source = source_path.read_text(encoding="utf-8-sig")
start = source.index("\nSendIssueAsync(")
end = source.index("\n}", start) + 2
function = source[start:end]
webhook_start=source.index("\nFbWebhook(")
webhook_end=source.index("\n}",webhook_start)+2
function += source[webhook_start:webhook_end]
truncate_start=source.index("\nTruncateUtf8(")
truncate_end=source.index("\n}",truncate_start)+2
function += source[truncate_start:truncate_end]

body = r'''
#Requires AutoHotkey v2.0
#SingleInstance Off
OnError((e, mode) => (FileAppend("ERROR " e.Message " line=" e.Line "`n", "*"), ExitApp(2)))
feedbackBusy := false
APP_VERSION := "fixture-1.2.3"
FEEDBACK_RELAY := ""
configured := "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=synthetic-test-key-12345678"
lastReply := ""
EnvSet("AIRPODS_FEEDBACK_WEBHOOK", "")
gatherCalls := 0, fileCalls := 0, diagnosticCalls := 0, sentPayload := "", sentPath := ""
SendIssueAsync(1, "连接", "测试", "00", "")
Check("unchecked_never_reads_log_tail", gatherCalls = 0)
Check("unchecked_never_builds_log_file", fileCalls = 0)
Check("unchecked_payload_has_product_version", InStr(sentPayload, "AirPodsBuddy vfixture-1.2.3 | Windows") > 0)
Check("unchecked_payload_has_no_log", !InStr(sentPayload, "LOG_MARKER"))
Check("unchecked_payload_has_no_file_path", !InStr(sentPayload, "FILE_MARKER") && sentPath = "")
Check("unchecked_never_collects_diagnostics", diagnosticCalls = 0)
gatherCalls := 0, fileCalls := 0, diagnosticCalls := 0, sentPayload := "", sentPath := ""
SendIssueAsync(2, "连接", "测试", "01", "")
Check("checked_reads_log_tail", gatherCalls = 1)
Check("checked_builds_log_file", fileCalls = 1)
Check("checked_payload_has_product_version", InStr(sentPayload, "AirPodsBuddy vfixture-1.2.3 | Windows") > 0)
Check("checked_payload_has_log_tail", InStr(sentPayload, "LOG_MARKER") > 0)
Check("checked_payload_has_file_path", InStr(sentPayload, "FILE_MARKER") > 0 && sentPath = "FILE_MARKER")
Check("checked_collects_diagnostics_once", diagnosticCalls = 1)
Check("checked_tail_receives_diagnostic", InStr(sentPayload, "DIAGNOSTIC_MARKER") > 0)
configured := "", sentPayload := "", gatherCalls := 0, fileCalls := 0, diagnosticCalls := 0
SendIssueAsync(3, "连接", "测试", "01", "")
Check("missing_transport_never_reads_or_sends_logs", lastReply = JsonStr("notconfigured") && gatherCalls = 0 && fileCalls = 0 && diagnosticCalls = 0 && sentPayload = "")
configured := "https://example.invalid/?key=synthetic-test-key-12345678"
Check("untrusted_transport_rejected", FbWebhook() = "")
configured := ""
EnvSet("AIRPODS_FEEDBACK_WEBHOOK", "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=synthetic-env-key-12345678")
Check("trusted_local_env_transport", InStr(FbWebhook(), "synthetic-env-key") > 0)
EnvSet("AIRPODS_FEEDBACK_WEBHOOK", "")
FEEDBACK_RELAY := "https://111.231.25.152:8443/airpods-feedback/feedback"
sentPayload := "", gatherCalls := 0, fileCalls := 0, diagnosticCalls := 0
SendIssueAsync(4, "fixture", "fixture", "00", "")
Check("clean_install_uses_public_relay", InStr(sentPayload, FEEDBACK_RELAY)>0 && gatherCalls=0 && fileCalls=0 && diagnosticCalls=0)
SendIssueAsync(5, "fixture", "fixture", "01", "")
Check("relay_attachment_only_when_consented", InStr(sentPayload, FEEDBACK_RELAY)>0 && sentPath="FILE_MARKER" && gatherCalls=1 && fileCalls=1 && diagnosticCalls=1)
Check("summary_exact_budget", TruncateUtf8("1234",4) = "1234")
Check("summary_drops_oversized_lines", TruncateUtf8("12345`nxy",2) = "xy")
Check("summary_rejects_oversized_final_line", TruncateUtf8("12345",4) = "")
Check("summary_zero_budget", TruncateUtf8("x",0) = "")
FileAppend("RESULT failures=" failures "`n", "*")
ExitApp(failures ? 1 : 0)
Check(name, ok) {
    global failures
    if !ok
        failures++
    FileAppend((ok ? "PASS " : "FAIL ") name "`n", "*")
}
GatherLogTail(diagnostic := "") {
    global gatherCalls
    gatherCalls++
    return "LOG_MARKER " diagnostic
}
BuildIssueLogFile(diagnostic := "") {
    global fileCalls
    fileCalls++
    return "FILE_MARKER"
}
DiagnosticCollectFeedback() {
    global diagnosticCalls
    diagnosticCalls++
    return "DIAGNOSTIC_MARKER"
}
SettingRead(*) {
    global configured
    return configured
}
JsonStr(s) => '"' s '"'
Reply(id, result) {
    global lastReply
    lastReply := result
}
SendFeedbackJob(id, kind, payload, logPath := "") {
    global sentPayload, sentPath
    sentPayload := payload
    sentPath := logPath
}
'''
body = body.replace('feedbackBusy := false\n', 'feedbackBusy := false\nfailures := 0\n', 1)
body += function
with tempfile.TemporaryDirectory(prefix="apb_feedback_consent_") as directory:
    script = Path(directory) / "consent.ahk"
    script.write_text(body, encoding="utf-8-sig")
    run = subprocess.run(
        [str(root / "tools/ahk_v2_portable/AutoHotkey64.exe"),
         "/ErrorStdOut=UTF-8", str(script)],
        capture_output=True,
        timeout=15,
    )
    print((run.stdout + run.stderr).decode("utf-8-sig", errors="replace"), end="")
    raise SystemExit(run.returncode)
