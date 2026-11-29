#Requires AutoHotkey v2.0
#SingleInstance Force
Persistent   ; 常驻托盘：关闭窗口 = 缩到托盘，程序继续运行（开机自启依赖此行为）

; =====================================================================
;  AirPods Buddy - 米白简约风 AirPods 管理小助手（版本见 APP_VERSION）
;  UI: HTML/CSS via WebView2 (webui/index.html)
;  Core connect/disconnect logic from ChromuSx/BluetoothDeviceConnector (MIT)
; =====================================================================
#Include lib\WebView2\WebView2.ahk
#Include lib\AudioRouting.ahk
#Include lib\WPodsStereoCapture.ahk
#Include lib\BackgroundJobs.ahk
#Include lib\Diagnostics.ahk
#Include lib\AgentHelp.ahk
#Include lib\TrayPopup.ahk
#Include lib\RadioQuickControl.ahk
#Include lib\EmbeddedRadioWorker.ahk
#Include lib\PetDesktopMotion.ahk

; ------------------------- Config ------------------------------------
APP_VERSION   := "1.9.73"
UPDATE_API    := "https://api.github.com/repos/lyzbcy/AirPods-Windows/releases/latest"
RELEASE_PAGE  := "https://github.com/lyzbcy/AirPods-Windows/releases/latest"
; 微软官方 Evergreen Bootstrapper 直链（约 2MB，缺失运行时时的自愈安装器）
WEBVIEW2_SETUP_URL := "https://go.microsoft.com/fwlink/p/?LinkId=2124703"

deviceOps := Map()   ; per-device generations: bulk disconnects do not cancel each other
operationSerial := 0
routeOwner := 0       ; only the latest connect request may change system defaults
connectCount := 0
RUN_KEY   := "Software\Microsoft\Windows\CurrentVersion\Run"
RUN_NAME  := "AirPodsBuddy"
backgroundJobs := []
OnExit(StopBackgroundJobs)
updateBusy := false
feedbackBusy := false
wpodsSetupBusy := false   ; one WPods setup job at a time; the page only says start or cancel
wpodsSetupJob := 0
ownedMicRoute := OwnedCaptureRoute()
audioProfile := "a2dp-hfp"
maxRetries := 10
SEP := Chr(31)
; 链路连续失败计数与蓝牙自救状态（v1.9.11）：栈卡死时 API 全 ok 但链路
; 永远起不来，重启 App 无效、重启无线电/电脑才有效（2026-09-21 反馈实测）

; ------------------------- Logging system ----------------------------
; 日志统一写入 <脚本目录>\logs\app-YYYYMMDD.log，保留 7 天。
; 日志写入本身永不抛错（全部 try 保护），避免"为了记日志反而弹窗"。
LOG_DIR := A_ScriptDir "\logs"
LOG_QUEUE := []
LOG_VERBOSE := EnvGet("AIRPODS_DIAGNOSTIC_LOG") = "1"
LOG_MAX_BYTES := 2 * 1024 * 1024
LOG_FLUSHING := false
SetTimer(FlushLogs, 2000)
OnExit(FlushLogs)

LogMsg(msg, level := "INFO") {
    global LOG_QUEUE, LOG_VERBOSE
    if level = "DEBUG" && !LOG_VERBOSE
        return
    ; One boundary for local logs too; legacy files are sanitized again on export.
    try msg := DiagnosticSanitize(msg)
    catch
        msg := "diagnostic redaction failed; raw detail withheld"
    if StrLen(msg) > 4096
        msg := SubStr(msg, 1, 4096) " [bounded]"
    line := Format("[{}] [{}] {}`r`n", FormatTime(, "yyyy-MM-dd HH:mm:ss"), level, msg)
    if LOG_QUEUE.Length >= 512
        LOG_QUEUE.RemoveAt(1)
    LOG_QUEUE.Push(line)
    if LOG_QUEUE.Length >= 128 || level = "ERROR"
        FlushLogs()
}

FlushLogs(*) {
    global LOG_DIR, LOG_QUEUE, LOG_MAX_BYTES, LOG_FLUSHING
    if LOG_FLUSHING || !LOG_QUEUE.Length
        return
    LOG_FLUSHING := true
    batch := LOG_QUEUE
    LOG_QUEUE := []
    line := ""
    for entry in batch
        line .= entry
    path := LOG_DIR "\app-" FormatTime(, "yyyy-MM-dd") ".log"
    ; 三级回退：本机安全软件可能间歇性拦截文件写入（0x800704C7），
    ; 日志系统绝不允许自己把程序搞挂。
    try {
        DirCreate(LOG_DIR)
        if FileExist(path) && FileGetSize(path) + StrPut(line, "UTF-8") > LOG_MAX_BYTES {
            Loop 3 {
                n := 4 - A_Index
                source := n = 1 ? path : path "." (n - 1)
                if FileExist(source)
                    FileMove(source, path "." n, true)
            }
        }
        FileAppend(line, path, "UTF-8")
        LOG_FLUSHING := false
        return
    }
    try FileAppend(line, path)                       ; CP0 兜底
    catch
        DllCall("OutputDebugString", "str", "AirPodsBuddy " line)   ; 最后手段，永不失败
    LOG_FLUSHING := false
}

; 全局错误拦截：任何未捕获错误写入日志而不是弹出 AHK 报错对话框。
; 返回 -1 = 静默结束当前线程（不再弹窗）。
OnErrorHandler(err, mode) {
    try LogMsg(Type(err) " line=" err.Line (err.What ? " in " err.What : "") " : " err.Message, "ERROR")
    return -1
}
OnError(OnErrorHandler)

CleanOldLogs() {
    global LOG_DIR
    try {
        cutoff := DateAdd(A_Now, -7, "days")
        loop files, LOG_DIR "\app-*.log*"
        {
            if (A_LoopFileTimeModified < cutoff)
                FileDelete(A_LoopFileFullPath)
        }
    }
}
CleanOldLogs()
CleanManagedTemp()

; ------------------------- Device priority ---------------------------
; 用户自定义的"一键连接"优先顺序（每行一个设备名），Apple 设备默认排前。
SETTINGS_PATH := A_ScriptDir "\app_settings.ini"
try LOG_VERBOSE := IniRead(SETTINGS_PATH, "Diagnostics", "detailed", "0") = "1"
PRIO_PATH := A_ScriptDir "\device_priority.txt"
priorityList := []
LoadPriority()

LoadPriority() {
    global PRIO_PATH, priorityList
    priorityList := []
    try {
        if FileExist(PRIO_PATH) {
            txt := FileRead(PRIO_PATH, "UTF-8")
            for line in StrSplit(StrReplace(txt, "`r`n", "`n"), "`n") {
                if (Trim(line) != "")
                    priorityList.Push(line)
            }
        }
    }
}

SavePriority() {
    global PRIO_PATH, priorityList
    return AtomicWriteText(PRIO_PATH, Join(priorityList, "`n") "`n")
}


Join(arr, sep) {
    out := ""
    for i, v in arr {
        if (i > 1)
            out .= sep
        out .= v
    }
    return out
}

IsAppleDevice(name) {
    n := StrLower(name)
    return InStr(n, "airpods") || InStr(n, "beats")
}

; Classic Bluetooth discovery can report an unexpected Class of Device for a
; paired AirPods/Beats device. Keep this as a display-only candidate decision:
; the exact ContainerId and target render endpoint must still pass KS preflight
; before any connection request is sent. This does not enumerate LE-only devices.
IsAudioCandidate(cod, name) {
    return ((cod >> 8) & 0x1F) = 4 || IsAppleDevice(name)
}

; 排序键：用户优先级序号（未设置=999）→ Apple 家族优先 → 名称
DeviceSortKey(dev) {
    global priorityList
    n := StrLower(dev.name)
    for i, pn in priorityList {
        if (StrLower(pn) = StrLower(DeviceKey(dev)) || StrLower(pn) = n)
            return i
    }
    return 999
}

DevLess(a, b) {
    ka := DeviceSortKey(a), kb := DeviceSortKey(b)
    if (ka != kb)
        return ka < kb
    aa := IsAppleDevice(a.name), ab := IsAppleDevice(b.name)
    if (aa != ab)
        return aa
    return StrCompare(StrLower(a.name), StrLower(b.name)) < 0
}

SortDevices() {
    global devices
    n := devices.Length
    if (n < 2)
        return
    loop n - 1 {
        i := A_Index + 1
        key := devices[i]
        j := i - 1
        while (j >= 1 && DevLess(key, devices[j])) {
            devices[j + 1] := devices[j]
            j--
        }
        devices[j + 1] := key
    }
}

; ------------------------- Resources ---------------------------------
; compiled: extract the self-contained web UI + loader dll to temp
NewResourceRunId() {
    guid := Buffer(16, 0), text := Buffer(78, 0)
    if DllCall("ole32\CoCreateGuid", "ptr", guid, "int") != 0
        throw Error("resource run GUID unavailable")
    if DllCall("ole32\StringFromGUID2", "ptr", guid, "ptr", text, "int", 39, "int") != 39
        throw Error("resource run GUID formatting failed")
    return StrLower(StrReplace(SubStr(StrGet(text, "UTF-16"), 2, 36), "-", ""))
}

appRoot := A_ScriptDir
uiHtml := A_ScriptDir "\webui\index_built.html"
wvDll := A_ScriptDir "\lib\WebView2\64bit\WebView2Loader.dll"
if A_IsCompiled {
    appRoot := A_Temp "\AirPodsBuddy_app\" APP_VERSION "-" DllCall("GetCurrentProcessId") "-" NewResourceRunId()
    uiHtml := appRoot "\index_built.html"
    wvDll := appRoot "\WebView2Loader.dll"
    EnsureResources()
    SetTimer(EnsureResources, 30000)
}

EnsureResources() {
    global appRoot
    if !A_IsCompiled
        return true
    try {
        DirCreate(appRoot)
        if !FileExist(appRoot "\index_built.html")
            FileInstall "webui\index_built.html", appRoot "\index_built.html", 1
        if !FileExist(appRoot "\agent_built.html")
            FileInstall "webui\agent_built.html", appRoot "\agent_built.html", 1
        if !FileExist(appRoot "\tray_built.html")
            FileInstall "webui\tray_built.html", appRoot "\tray_built.html", 1
        if !FileExist(appRoot "\pet_built.html")
            FileInstall "webui\pet_built.html", appRoot "\pet_built.html", 1
        if !FileExist(appRoot "\WebView2Loader.dll")
            FileInstall "lib\WebView2\64bit\WebView2Loader.dll", appRoot "\WebView2Loader.dll", 1
        if !FileExist(appRoot "\brand-tray-off.ico")
            FileInstall "assets\brand-tray-off.ico", appRoot "\brand-tray-off.ico", 1
        if !FileExist(appRoot "\brand-tray-on.ico")
            FileInstall "assets\brand-tray-on.ico", appRoot "\brand-tray-on.ico", 1
        if !FileExist(appRoot "\brand-tray-loading-0.ico")
            FileInstall "assets\brand-tray-loading-0.ico", appRoot "\brand-tray-loading-0.ico", 1
        if !FileExist(appRoot "\brand-tray-loading-1.ico")
            FileInstall "assets\brand-tray-loading-1.ico", appRoot "\brand-tray-loading-1.ico", 1
        if !FileExist(appRoot "\brand-tray-loading-2.ico")
            FileInstall "assets\brand-tray-loading-2.ico", appRoot "\brand-tray-loading-2.ico", 1
        if !FileExist(appRoot "\brand-tray-loading-3.ico")
            FileInstall "assets\brand-tray-loading-3.ico", appRoot "\brand-tray-loading-3.ico", 1
        if !FileExist(appRoot "\brand-tray-loading-4.ico")
            FileInstall "assets\brand-tray-loading-4.ico", appRoot "\brand-tray-loading-4.ico", 1
        if !FileExist(appRoot "\brand-tray-loading-5.ico")
            FileInstall "assets\brand-tray-loading-5.ico", appRoot "\brand-tray-loading-5.ico", 1
        if !FileExist(appRoot "\background-worker.ps1")
            FileInstall "scripts\background-worker.ps1", appRoot "\background-worker.ps1", 1
        if !FileExist(appRoot "\KsBluetooth.cs")
            FileInstall "scripts\KsBluetooth.cs", appRoot "\KsBluetooth.cs", 1
        if !FileExist(appRoot "\KsBluetooth.psm1")
            FileInstall "scripts\KsBluetooth.psm1", appRoot "\KsBluetooth.psm1", 1
        if !FileExist(appRoot "\THIRD_PARTY_NOTICES.md")
            FileInstall "THIRD_PARTY_NOTICES.md", appRoot "\THIRD_PARTY_NOTICES.md", 1
        if !FileExist(appRoot "\UpdateCore.psm1")
            FileInstall "scripts\UpdateCore.psm1", appRoot "\UpdateCore.psm1", 1
        if !FileExist(appRoot "\update-swap.ps1")
            FileInstall "scripts\update-swap.ps1", appRoot "\update-swap.ps1", 1
        if !FileExist(appRoot "\UsbIpSetup.psm1")
            FileInstall "scripts\UsbIpSetup.psm1", appRoot "\UsbIpSetup.psm1", 1
        if !FileExist(appRoot "\WPodsSetup.psm1")
            FileInstall "scripts\WPodsSetup.psm1", appRoot "\WPodsSetup.psm1", 1
        return true
    } catch as e {
        LogMsg("resource recovery failed: " e.Message, "ERROR")
        return false
    }
}

LogMsg("boot v" APP_VERSION " compiled=" A_IsCompiled " os=" A_OSVersion " arch=" (A_PtrSize = 8 ? "x64" : "x86") " diagnosticSchema=1 session=" DiagnosticSession())
wv2Fallback := ""   ; 提前初始化：/testpet 模式在 EnsureWebView2Runtime 之前就会进 PetEnsure

; /testpet：宠物弹窗演示模式（QA/截图验证用）
if (A_Args.Length = 1 && A_Args[1] = "/testpet") {
    petShowSeq := 1
    if PetEnsure() {
        PetShow("connecting", "", 0, false, petShowSeq)
        SetTimer(PetFade, 0)
        for scene in [{state:"connecting", duration:5400}, {state:"ok", duration:3400},
            {state:"disconnecting", duration:2300}, {state:"off", duration:3600}] {
            PetUpdate(scene.state)
            Sleep(scene.duration)
        }
        PetFade()
        Sleep(700)
    }
    ExitApp(0)
}

; /testnoise：降噪切换自测（结果看日志与气泡）
if (A_Args.Length = 1 && A_Args[1] = "/testnoise") {
    OpenAdvancedControl()
    ExitApp(0)
}
if !A_IsCompiled && FileExist(A_ScriptDir "\assets\airpods-brand.ico")
    TraySetIcon(A_ScriptDir "\assets\airpods-brand.ico")

devices := []
busy := false
actionEpoch := 0
pendingRetryDisconnect := 0
myGui := 0
wv := 0

AnyConnected() {
    global devices
    for dev in devices {
        if dev.connected
            return true
    }
    return false
}

; ------------------------- Tray icon state machine --------------------
; 三态：统一原创耳机 Logo，未连接=品牌图标 / 已连接=品牌图标+绿点 /
; 连接中=品牌图标+旋转弧动画（防用户在慢连接期间重复操作）
TrayIconDir() {
    global appRoot
    EnsureResources()
    return A_IsCompiled ? appRoot : A_ScriptDir "\assets"
}

trayLoading := false
trayLoadFrame := 0
lastTrayOn := -1

UpdateTrayIcon(force := false) {
    global lastTrayOn, trayLoading
    if trayLoading
        return
    on := AnyConnected()
    if (!force && on = lastTrayOn)
        return
    lastTrayOn := on
    p := TrayIconDir() . (on ? "\brand-tray-on.ico" : "\brand-tray-off.ico")
    if FileExist(p)
        TraySetIcon(p)
    A_IconTip := on ? "AirPods 小助手 · 已连接（左键断开）" : "AirPods 小助手 · 未连接（左键连接）"
}

SetTrayLoading(on) {
    global trayLoading, trayLoadFrame
    if (on && !trayLoading) {
        trayLoading := true
        trayLoadFrame := 0
        SetTimer(TrayLoadingTick, 130)
        TrayLoadingTick()
    } else if (!on && trayLoading) {
        trayLoading := false
        SetTimer(TrayLoadingTick, 0)
        UpdateTrayIcon(true)
    }
}

TrayLoadingTick() {
    global trayLoadFrame
    p := TrayIconDir() "\brand-tray-loading-" trayLoadFrame ".ico"
    if FileExist(p)
        TraySetIcon(p)
    A_IconTip := "AirPods 小助手 · 连接中…"
    trayLoadFrame := Mod(trayLoadFrame + 1, 6)
}

; 独立看门：不依赖前端 statuspoll（窗口隐藏时 WebView2 会节流定时器，
; 曾导致托盘图标不更新）。每 2 秒自己枚举设备并刷新图标。
WatchTrayState() {
    global trayLoading
    if trayLoading
        return
    FindAllAudioDevices()
    SortDevices()
    UpdateTrayIcon()
    WatchFlap()
    WatchAudioRoutes()
}

; 连接来回跳检测（v1.9.8，用户 2026-09-06）：手机/电脑抢耳机或链路不稳时
; 连接状态反复翻转。120 秒窗口内翻转 ≥3 次 = 横跳，提示用户（5 分钟冷却）。
; 只提示不自动动作：自动重连会跟手机抢得更凶，决策权交给用户（docs/roadmap.md 待办调研）。
flapLog := Map()      ; name -> "|"-连接的时间戳串（必须 Map：Object 无 Has/__Item，见日志 8389 错误教训）
flapPrev := Map()     ; name -> 上次连接状态(1/0)
flapAdvised := Map()  ; name -> 上次提示时刻

WatchFlap() {
    global devices, flapLog, flapPrev, flapAdvised, deviceOps
    for dev in devices {
        key := DeviceKey(dev)
        now := dev.connected ? 1 : 0
        if !flapPrev.Has(key) {
            flapPrev[key] := now
            continue
        }
        if (flapPrev[key] = now)
            continue
        try LogMsg(DiagnosticLinkTransition(key, flapPrev[key], now, deviceOps.Has(key) ? deviceOps[key] : 0))
        flapPrev[key] := now
        stamps := flapLog.Has(key) ? flapLog[key] : ""
        stamps .= (stamps = "" ? "" : "|") A_Now
        fresh := ""
        for _, t in StrSplit(stamps, "|")
            if DateDiff(A_Now, t, "Seconds") <= 120
                fresh .= (fresh = "" ? "" : "|") t
        flapLog[key] := fresh
        cnt := StrLen(fresh) ? StrSplit(fresh, "|").Length : 0
        if (cnt < 3)
            continue
        last := flapAdvised.Has(key) ? flapAdvised[key] : ""
        if (last != "" && DateDiff(A_Now, last, "Seconds") <= 300)
            continue   ; 5 分钟冷却（对审计 #1：DateDiff(…,0,…)=ValueError，哨兵必须为空串）
        flapAdvised[key] := A_Now
        flapLog[key] := ""
        LogMsg("flap detected: '" key "' x" cnt "/120s", "WARN")
        TrayTip("检测到 «" dev.name "» 蓝牙链路反复变化；原因尚未确认，请查看日志与 Windows 蓝牙状态。", "AirPods 小助手", 2)
        PushEvent("flapping", JsonStr(key))
    }
}

; Observe loss even while the WebView is hidden. Never reclaim a newer output choice.
WatchAudioRoutes() {
    global devices, deviceOps
    for dev in devices {
        key := DeviceKey(dev)
        if !deviceOps.Has(key) || (deviceOps[key].state != "ready" && deviceOps[key].state != "audio_failed"
            && deviceOps[key].state != "playback_unavailable" && deviceOps[key].state != "playback_unverified")
            continue
        wasReady := deviceOps[key].state = "ready"
        state := DeviceAudioState(key, dev.connected)
        if (wasReady && state = "audio_lost") {
            LogMsg("verified route lost address=" key " state=" state, "WARN")
            PushEvent("routelost", JsonStr(key))
        } else if (wasReady && (state = "playback_unavailable" || state = "playback_unverified")) {
            ; The default route can still match while the shared stream fails.
            PushEvent("audioheld", JsonStr(key))
        }
    }
}

 ; Advanced AAP lab remains an optional, separate user-launched process.
; Do not run the historical user-mode L2CAP prototype or fake success.
AdvancedLabPath() {
    return EnvGet("LOCALAPPDATA") "\AirPodsBuddyBeta\app\AirPodsBuddy.Beta.exe"
}

ShowAdvancedExplanation(*) {
    global myGui, wv
    myGui.Show()
    SyncWebView()
    try wv.ExecuteScriptAsync("openAdvanced()")
}
; Native window region clips only the outer silhouette while keeping WebView opaque.
; Whitelisted logical modes; no arbitrary region coordinates from the page.
SetCaseWindowShape(mode) {
    global myGui, caseShapeMode
    caseShapeMode := mode
    if !IsObject(myGui)
        return false
    try {
        rect := Buffer(16, 0)
        if !DllCall("user32\GetClientRect", "ptr", myGui.Hwnd, "ptr", rect, "int")
            return false
        w := NumGet(rect, 8, "int"), h := NumGet(rect, 12, "int")
        if w <= 0 || h <= 0
            return false
        sx := w / 560, sy := h / 580
        ; Conservative physical envelope: never clip the animated lid or buttons.
        ; The case radius follows the lid corners in webui/index.html (64px top, 62px bottom)
        ; so no backdrop shows outside the rounded outline.
        x := Round((mode = "modal" ? 0 : 8)*sx)
        y := Round((mode = "closed" ? 101 : mode = "open" ? 32 : InStr(mode, "lid") = 1 ? Integer(SubStr(mode, 4)) : 0)*sy)
        right := w-x, bottom := h-Round((mode = "modal" ? 0 : 6)*sy)
        rgn := DllCall("gdi32\CreateRoundRectRgn","int",x,"int",y,"int",right,"int",bottom,
            "int",Round((mode = "modal" ? 28 : 62)*sx),"int",Round((mode = "modal" ? 28 : 62)*sy),"ptr")
        if !rgn
            return false
        if !DllCall("user32\SetWindowRgn","ptr",myGui.Hwnd,"ptr",rgn,"int",true,"int") {
            DllCall("gdi32\DeleteObject","ptr",rgn)
            return false
        }
        ; Windows owns rgn after success; do not delete it.
        return true
    } catch as e {
        LogMsg("case window region unavailable; opaque fallback", "WARN")
        return false
    }
}

OpenAdvancedControl() {
    path := AdvancedLabPath()
    if !FileExist(path) {
        PushEvent("toast", JsonStr("高级控制实验室尚未安装；普通连接与播放仍可使用"))
        return false
    }
    try {
        Run('"' path '"')
        LogMsg("optional AAP lab opened; no driver or control command requested")
        return true
    } catch as e {
        LogMsg("optional AAP lab launch failed code=" (e.HasOwnProp("Number") ? e.Number : "unknown"), "WARN")
        return false
    }
}

; 左键单击托盘图标 = 在"连接首选设备 / 断开全部"之间切换
ToggleQuickAction() {
    if AnyConnected()
        TrayQuickAction("disconnect")
    else
        TrayQuickAction("connect")
}

; ------------------------- Pet popup ----------------------------------
; 托盘操作的萌系反馈：点一下，星星布丁从右下角弹出来陪你等连接。
; 素材是四套 7×7 精灵表（webui/assets/headphones*-49.webp，128px 格、20fps），
; 对齐与来源见 docs/02 与 SKILL.md「视觉与资源」。
petGui := 0
petWvc := 0
petWv := 0
petVisible := false
petReady := false
petPending := ""
petOpName := ""
petOpAction := ""
petOpGen := 0
petBatch := []
petBatchGen := Map()
petBatchFailed := Map()
petBatchStarted := 0
petBatchTicket := 0
petControllerReady := false
petShowSeq := 0
petDeferred := ""
petShownSeq := 0
petVisualStart := "idle"
petMotionBounds := false
petCancelling := false

PetOnMsg(core, args) {
    global petReady, petPending
    if (args.Source != "https://app.airpods.local/pet_built.html" || core.Source != "https://app.airpods.local/pet_built.html")
        return
    try {
        m := args.TryGetWebMessageAsString()
        if m = "pet-radio-menu" {
            SetTimer(PetOpenRadioMenu, -1)
            return
        }
        if InStr(m, "pet-motion:") = 1 {
            PetReadMotion(m)
            return
        }
        if (m = "petready") {
            petReady := true
            LogMsg("petready received")
            ; IsSet 守卫：/testpet 在 auto-exec 前段就调用 Pet 系列，
            ; 此时顶层 pet* 全局初始化(见下方)还没执行到，直接读会 UnsetError
            if (IsSet(petPending) && IsObject(petPending)) {
                pending := petPending
                PetApply(pending.state, pending.detail)
                petPending := ""
                ; A quick terminal result must remain visible for a full dwell
                ; after WebView2 is ready, not expire during cold startup.
                if (pending.state = "ok" || pending.state = "off" || pending.state = "fail" || pending.state = "cancelled")
                    SetTimer(PetFade, pending.state = "ok" || pending.state = "off" ? -3700 : -2500)
            }
        }
    }
}

PetReadMotion(message) {
    global petVisible, petMotionBounds, petShownSeq, petShowSeq, petGui
    if !IsSet(petVisible) || !petVisible || !IsSet(petMotionBounds) || !IsObject(petMotionBounds)
        return
    if (!petShownSeq || petShownSeq != petShowSeq
        || !RegExMatch(message, "\Apet-motion:(\d{1,10}):(\d{1,4})\z", &fields)
        || Integer(fields[1]) != petShownSeq || Integer(fields[2]) > 1000)
        return
    bounds := petMotionBounds
    x := bounds.left + (bounds.right - bounds.left) * Integer(fields[2]) / 1000
    PetDesktopMove(petGui.Hwnd, {x:x, y:bounds.y})
}

PetOpenRadioMenu() {
    global petVisible, myGui, wv
    static settingsMenu := 0, showing := false
    if !IsSet(petVisible) || !petVisible || showing
        return
    if RadioMenuAvailable() {
        ShowRadioMenu()
        return
    }
    if !IsSet(myGui) || !IsObject(myGui) || !IsSet(wv) || !IsObject(wv)
        return
    if !settingsMenu {
        settingsMenu := Menu()
        settingsMenu.Add("降噪与高级控制", ShowAdvancedExplanation)
    }
    showing := true
    try settingsMenu.Show()
    finally showing := false
}

RadioMenuAvailable() {
    global trayRadioSession
    return IsSet(trayRadioSession) && trayRadioSession.IsAvailable()
}

ShowRadioMenu() {
    global trayRadioSession
    if !RadioMenuAvailable()
        return
    pointer := TrayMouse()
    trayRadioSession.ShowAt(pointer.x, pointer.y)
}

StartEmbeddedRadioSession(key) {
    global trayRadioSession
    static starting := false
    if starting || (IsSet(trayRadioSession) && trayRadioSession.stage != "closed")
        return "Busy"
    if !EmbeddedRadioWorker.Available()
        return "MissingWorker"
    if !A_IsAdmin
        return "AdministratorRequired"
    dev := FindDevByName(key)
    if !dev || DeviceKey(dev) != key || !dev.connected || !IsAppleDevice(dev.name)
        return "TargetAbsent"
    starting := true
    try {
        nonce := NewResourceRunId()
        pid := EmbeddedRadioWorker.Start(nonce, DllCall("GetCurrentProcessId", "uint"))
        trayRadioSession := RadioQuickControl(A_TrayMenu, nonce, pid,
            available => PushEvent("radiomenu", available ? "true" : "false"), key,
            reason => PushEvent("radiostopped", JsonStr(reason)))
        return "Starting"
    } catch {
        LogMsg("Embedded radio worker could not start", "WARN")
        return "LaunchFailed"
    } finally starting := false
}

StopEmbeddedRadioSession(*) {
    global trayRadioSession
    if IsSet(trayRadioSession)
        trayRadioSession.Stop()
}

EndEmbeddedRadioSession() {
    global trayRadioSession
    return IsSet(trayRadioSession) && trayRadioSession.RequestEnd()
}

StartRadioRecoveryCheck(id) {
    static busy := false
    if busy
        return Reply(id, JsonStr("busy"))
    if !EmbeddedRadioWorker.Available() || !A_IsAdmin
        return Reply(id, JsonStr("administrator-required"))
    busy := true
    try {
        nonce := NewResourceRunId()
        pid := EmbeddedRadioWorker.Start(nonce, DllCall("GetCurrentProcessId", "uint"), true)
        pipe := RadioControlPipe(nonce, pid)
        process := DllCall("OpenProcess", "uint", 0x100000, "int", false, "uint", pid, "ptr")
        if !process
            throw OSError()
    } catch {
        busy := false
        return Reply(id, JsonStr("radio-state-unavailable"))
    }
    deadline := A_TickCount + 7000
    SetTimer(Poll, 80)

    Poll() {
        try {
            if pipe.TryConnect() && RegExMatch(pipe.Read(),
                '\A\{"operation":"radio-recovery","state":"(original-driver-started|original-driver-not-healthy|original-driver-not-confirmed|no-journal|winusb-bound|radio-not-present|radio-state-unavailable|device-mismatch|virtual-cleanup-pending|busy)"\}\z',
                &result)
                return Finish(result[1])
            if A_TickCount < deadline && DllCall("WaitForSingleObject", "ptr", process, "uint", 0) = 258
                return
        }
        Finish("radio-state-unavailable")
    }

    Finish(state) {
        SetTimer(Poll, 0)
        pipe.Close()
        DllCall("CloseHandle", "ptr", process)
        busy := false
        Reply(id, JsonStr(state))
    }
}

PetApply(state, detail := "") {
    global petWv, petReady, petPending, petShownSeq, petVisualStart
    if (!IsSet(petReady) || !petReady) {
        petPending := {state: state, detail: detail}   ; 页面就绪后补播
        return
    }
    seq := IsSet(petShownSeq) ? petShownSeq : 0
    initial := IsSet(petVisualStart) ? petVisualStart : state
    try petWv.ExecuteScriptAsync('showPopup(' seq ',' JsonStr(initial) ');setState(' JsonStr(state) ',' JsonStr(detail) ',' seq ')')
}

PetEnsure() {
    global petGui, petWvc, petWv, wvDll, appRoot, wv2Fallback, wv
    global petControllerReady, petDeferred
    ; WebView2.create awaits while pumping messages. A reentrant action can see
    ; the GUI before the controller exists, so the GUI alone is not readiness.
    if (IsSet(petGui) && IsObject(petGui))
        return IsSet(petControllerReady) && petControllerReady && IsSet(petWvc) && IsObject(petWvc)
    EnsureResources()
    p := A_IsCompiled ? (appRoot "\pet_built.html") : (A_ScriptDir "\webui\pet_built.html")
    if (A_IsCompiled && !FileExist(p)) {
        try {
            DirCreate(appRoot)
            FileInstall "webui\pet_built.html", p, 1
            LogMsg("pet html restored: " p)
        } catch as e {
            LogMsg("pet html restore failed: " e.Message, "WARN")
        }
    }
    if !FileExist(p) {
        LogMsg("pet html missing: " p, "WARN")
        return false
    }
    petControllerReady := false
    started := A_TickCount
    petGui := Gui("+AlwaysOnTop -Caption +ToolWindow +E0x08000000", "AirPodsPet")
    petGui.MarginX := 0, petGui.MarginY := 0
    petGui.BackColor := "000000"   ; Gui 底色黑 = 颜色键色；webview 透明处露出黑再被挖穿
    petGui.Show("w340 h260 Hide")
    ; 透明方案：webview 用 DefaultBackgroundColor=真透明（旧版日志回读 00000000，
    ; 用户看到的"白"是 Gui 自身白底+白卡）；Gui 自身黑底再用颜色键挖穿。
    ; 注意 LWA_COLORKEY 只作用于顶层 GDI 表面，所以键色放在 Gui 底色而不是页面里。
    WinSetTransColor("000000", petGui)
    ex := DllCall("user32\GetWindowLongW", "ptr", petGui.Hwnd, "int", -20, "int")
    LogMsg("pet transcolor 000000 hwnd=" petGui.Hwnd " exstyle=" Format("0x{:X}", ex))
    try {
        ; Reuse the already-running main controller's environment instead of
        ; opening a second profile environment from inside a UI action.
        sharedEnv := 0
        if (IsSet(wv) && IsObject(wv)) {
            try sharedEnv := wv.Environment
        }
        petWvc := WebView2.create(petGui.Hwnd,, sharedEnv, EnvGet("LOCALAPPDATA") "\AirPodsBuddy_webview", wv2Fallback, 0, wvDll)
        if !IsObject(petWvc)
            throw Error("pet controller did not return an object")
        petWv := petWvc.CoreWebView2
        try {
            petWvc.DefaultBackgroundColor := 0x00000000
            LogMsg("pet bg readback=" Format("{:08X}", petWvc.DefaultBackgroundColor))
        }
        try {
            petWv.Settings.AreDevToolsEnabled := false
            petWv.Settings.AreDefaultContextMenusEnabled := false
        }
        petWv.add_NavigationStarting((core, args) => (args.Cancel := args.Uri != "https://app.airpods.local/pet_built.html"))
        petWv.add_NewWindowRequested((core, args) => (args.Handled := true))
        petWv.add_WebMessageReceived(PetOnMsg)
        petWv.SetVirtualHostNameToFolderMapping("app.airpods.local", A_IsCompiled ? appRoot : A_ScriptDir "\webui", 0)
        petWv.Navigate("https://app.airpods.local/pet_built.html")
        petGui.OnEvent("Close", (*) => petGui.Hide())
        petControllerReady := true
        LogMsg("pet controller ready elapsedMs=" (A_TickCount - started))
        if IsSet(petDeferred) && IsObject(petDeferred)
            SetTimer(PetResumeDeferred, -1)
        return true
    } catch as e {
        LogMsg("pet webview create failed: " e.Message, "WARN")
        try petGui.Destroy()
        petGui := 0, petWvc := 0, petWv := 0, petControllerReady := false
        return false
    }
}

PetBatchContains(name) {
    global petBatch
    if !IsSet(petBatch)
        return false
    for key in petBatch
        if key = name
            return true
    return false
}

PetStartBatch(queue) {
    global petBatch, petBatchGen, petBatchFailed, petBatchStarted, petBatchTicket
    petBatchTicket++
    petBatch := queue.Clone()
    petBatchGen := Map(), petBatchFailed := Map()
    petBatchStarted := A_TickCount
    try PetSchedule("disconnecting", queue[1], 0, true)
    catch as e
        LogMsg("pet batch display failed: " e.Message, "WARN")
    return petBatchTicket
}

PetBatchFail(name) {
    global petBatchFailed
    if PetBatchContains(name)
        petBatchFailed[name] := true
}

PetSchedule(state, name := "", gen := 0, fromBatch := false) {
    global petBatch, petBatchGen, petBatchFailed, petBatchTicket, petShowSeq
    if !IsSet(petBatch)
        petBatch := [], petBatchGen := Map(), petBatchFailed := Map()
    if !IsSet(petBatchTicket)
        petBatchTicket := 0
    if !IsSet(petShowSeq)
        petShowSeq := 0
    ; The old disconnect queue is invalidated synchronously at acceptance, not
    ; when the deferred display timer happens to run.
    preserveBatch := fromBatch && state = "disconnecting" && PetBatchContains(name)
    if (name != "" && !preserveBatch) {
        petBatch := [], petBatchGen := Map(), petBatchFailed := Map()
        petBatchTicket++
    }
    if (preserveBatch && gen)
        petBatchGen[name] := gen
    petShowSeq++
    seq := petShowSeq
    ; Never create a second WebView2 controller inside the main WebMessage RPC.
    SetTimer(() => PetRunScheduled(state, name, gen, fromBatch, seq), -1)
}

PetRunScheduled(state, name, gen, fromBatch, seq) {
    global petShowSeq
    if seq != petShowSeq
        return
    try PetShow(state, name, gen, fromBatch, seq)
    catch as e
        LogMsg("pet display failed: " e.Message, "WARN")
}

PetResumeDeferred() {
    global petDeferred, petShowSeq
    if !IsSet(petDeferred) || !IsObject(petDeferred)
        return
    request := petDeferred
    petDeferred := ""
    if request.seq = petShowSeq
        PetRunScheduled(request.state, request.name, request.gen, request.fromBatch, request.seq)
}

PetShow(state, name := "", gen := 0, fromBatch := false, seq := 0) {
    global petGui, petWvc, petVisible, petOpName, petOpAction, petOpGen
    global petShowSeq, petDeferred, petShownSeq, petVisualStart, petCancelling
    if (seq && seq != petShowSeq)
        return
    if !PetEnsure() {
        if seq && seq = petShowSeq
            petDeferred := {state: state, name: name, gen: gen, fromBatch: fromBatch, seq: seq}
        return
    }
    ; Controller creation can pump messages, so an older accepted action must
    ; not replace a newer popup when the first initialization finally returns.
    if (seq && seq != petShowSeq)
        return
    ; A previous operation's delayed fade must never hide a new operation.
    SetTimer(PetFade, 0), SetTimer(PetHideNow, 0), SetTimer(PetProgressTick, 0)
    petShownSeq := seq, petVisualStart := state, petCancelling := state = "cancelling"
    petOpName := name, petOpAction := state = "disconnecting" || petCancelling ? "disconnect" : "connect", petOpGen := gen
    if !IsSet(petVisible) || !petVisible
        PetPositionAtRest()
    petGui.Show("NoActivate")
    ; 主窗口同款坑：隐窗创建的 WebView2 控制器 IsVisible=false 会挂起渲染（白屏）
    petWvc.Fill()
    petWvc.IsVisible := true
    petVisible := true
    PetApply(state)
    if name != "" {
        SetTimer(PetProgressTick, 500)
        PetProgressTick()
    } else
        SetTimer(PetFade, -9000) ; /testpet 演示模式，无实际操作可跟踪
}

PetPositionAtRest() {
    global petGui, petMotionBounds
    anchor := DllCall("user32\GetForegroundWindow", "ptr")
    petMotionBounds := PetDesktopBounds(petGui.Hwnd, anchor)
    if IsObject(petMotionBounds)
        PetDesktopMove(petGui.Hwnd, {x:petMotionBounds.right, y:petMotionBounds.y})
}

PetUpdate(state, detail := "") {
    global petVisible, petPending, petShownSeq
    if (!IsSet(petVisible) || !petVisible)
        return
    global petWv, petReady
    if (!IsSet(petReady) || !petReady) {
        petPending := {state: state, detail: detail}
        return
    }
    seq := IsSet(petShownSeq) ? petShownSeq : 0
    try petWv.ExecuteScriptAsync('setState(' JsonStr(state) ',' JsonStr(detail) ',' seq ')')
}

PetFinish(state, detail := "") {
    global petReady
    SetTimer(PetProgressTick, 0)
    PetUpdate(state, detail)
    if (IsSet(petReady) && petReady)
        SetTimer(PetFade, state = "ok" || state = "off" ? -3700 : -2500)
}

PetPhaseText(action, state) {
    if action = "disconnect" {
        if state = "down_pending"
            return "等待 Windows 确认断开"
        return "正在提交断开请求"
    }
    switch state {
        case "link_pending", "link_up": return "正在确认蓝牙链路"
        case "link_retry_wait": return "等待同一副耳机重试"
        case "link_retrying": return "正在重试这副耳机"
        case "audio_pending": return "正在确认播放设备"
        default: return "正在提交连接请求"
    }
}

PetProgress(state, detail, elapsed) {
    global petReady, petWv, petShownSeq
    if (!IsSet(petReady) || !petReady)
        return
    payload := '{"state":' JsonStr(state) ',"phaseText":' JsonStr(detail) ',"elapsedMs":' Max(0, elapsed) '}'
    try petWv.ExecuteScriptAsync('setProgress(' payload ',' petShownSeq ')')
}

PetProgressTick() {
    global petVisible, petOpName, petOpAction, petOpGen, petBatch, petBatchGen, petBatchFailed
    global petBatchStarted, deviceOps, pendingRetryDisconnect, actionEpoch
    global petCancelling
    if (!IsSet(petVisible) || !petVisible || petOpName = "") {
        SetTimer(PetProgressTick, 0)
        return
    }
    if petBatch.Length {
        done := 0, failed := 0
        for name in petBatch {
            if petBatchFailed.Has(name) {
                done++, failed++
            } else if petBatchGen.Has(name) && deviceOps.Has(name) && deviceOps[name].gen = petBatchGen[name] {
                op := deviceOps[name]
                if op.state = "disconnected"
                    done++
                else if op.state = "disconnect_failed" || op.state = "service_failed"
                    done++, failed++
            }
        }
        if done = petBatch.Length {
            detail := failed ? (failed " 副耳机未断开，请查看详情") : ("已断开 " done " 副耳机")
            petBatch := []
            PetFinish(failed ? "fail" : "off", detail)
            return
        }
        PetProgress("disconnecting", "已处理 " done "/" petBatch.Length " 副，等待系统确认", A_TickCount - petBatchStarted)
        return
    }
    name := petOpName
    if (petOpAction = "disconnect" && IsObject(pendingRetryDisconnect)
        && pendingRetryDisconnect.name = name && pendingRetryDisconnect.epoch = actionEpoch) {
        PetProgress("cancelling", "取消连接已排队，等待当前请求结束", A_TickCount - pendingRetryDisconnect.started)
        return
    }
    if !deviceOps.Has(name) || deviceOps[name].gen != petOpGen || deviceOps[name].action != petOpAction {
        PetFinish("fail", "状态已变化，请打开详情确认")
        return
    }
    op := deviceOps[name]
    cancelling := IsSet(petCancelling) && petCancelling
    if DeviceProgressJson(name) != "null" {
        PetProgress(cancelling ? "cancelling" : petOpAction = "connect" ? "connecting" : "disconnecting",
            PetPhaseText(petOpAction, op.state), A_TickCount - op.started)
        return
    }
    if (petOpAction = "connect" && op.state = "ready")
        PetFinish("ok", "播放设备已就绪，请试听确认")
    else if (petOpAction = "connect" && op.state = "disconnected")
        PetFinish("fail", "设备已断开，连接未完成")
    else if (petOpAction = "disconnect" && op.state = "disconnected")
        PetFinish(cancelling ? "cancelled" : "off", "Windows 已确认断开")
    else if (petOpAction = "connect" && (op.state = "audio_failed" || op.state = "playback_unavailable" || op.state = "playback_unverified" || op.state = "audio_lost"))
        PetFinish("fail", "声音未就绪，请查看 Windows 输出")
    else if (op.state = "service_failed" || op.state = "link_failed" || op.state = "disconnect_failed")
        PetFinish("fail", petOpAction = "disconnect" ? "断开未完成，请查看详情" : "连接未完成，请查看详情")
    else if (op.state = "superseded" || op.state = "retry_cancelled")
        PetFinish("fail", "操作已取消或被新操作取代")
    else
        PetFinish("fail", "操作状态未确认，请查看详情")
}

PetFade() {
    global petVisible, petWv, petShownSeq
    if (!IsSet(petVisible) || !petVisible)
        return
    SetTimer(PetFade, 0)
    SetTimer(PetProgressTick, 0)
    try petWv.ExecuteScriptAsync('hidePopup(' petShownSeq ')')
    SetTimer(PetHideNow, -400)
}

PetHideNow() {
    global petGui, petVisible
    petGui.Hide()
    petVisible := false
}

; ------------------------- Window ------------------------------------
WinW := 560, WinH := 580

; Nonblocking physical pointer gesture: WebView owns the mouse capture.
caseShapeMode := "closed"
windowGesture := 0
windowBaseWidth := 0
windowBaseHeight := 0
StartWindowDrag(mode := "move") {
    global myGui, windowGesture, windowBaseWidth, windowBaseHeight
    if !(DllCall("user32\GetAsyncKeyState", "int", 1) & 0x8000)
        return
    pt := Buffer(8), rc := Buffer(16)
    DllCall("user32\GetCursorPos", "ptr", pt)
    DllCall("user32\GetWindowRect", "ptr", myGui.Hwnd, "ptr", rc)
    x := NumGet(rc, 0, "int"), y := NumGet(rc, 4, "int")
    w := NumGet(rc, 8, "int") - x, h := NumGet(rc, 12, "int") - y
    if !windowBaseWidth
        windowBaseWidth := w, windowBaseHeight := h
    windowGesture := {mode:mode, x:x, y:y, w:w, h:h, px:NumGet(pt,0,"int"), py:NumGet(pt,4,"int")}
    SetTimer(WindowGestureTick, 16)
}
WindowGestureTick() {
    global myGui, windowGesture, windowBaseWidth, windowBaseHeight
    if !IsObject(windowGesture) || !(DllCall("user32\GetAsyncKeyState","int",1) & 0x8000) {
        SetTimer(WindowGestureTick, 0)
        windowGesture := 0
        return
    }
    g := windowGesture, pt := Buffer(8)
    DllCall("user32\GetCursorPos","ptr",pt)
    dx := NumGet(pt,0,"int")-g.px, dy := NumGet(pt,4,"int")-g.py
    if g.mode = "move" {
        DllCall("user32\SetWindowPos","ptr",myGui.Hwnd,"ptr",0,"int",g.x+dx,"int",g.y+dy,"int",0,"int",0,"uint",0x0015)
    } else {
        scale := Max(.8, Min(1.5, (g.w + (dx + dy*g.w/g.h)/2)/windowBaseWidth))
        w := Round(windowBaseWidth*scale), h := Round(windowBaseHeight*scale)
        DllCall("user32\SetWindowPos","ptr",myGui.Hwnd,"ptr",0,"int",g.x,"int",g.y,"int",w,"int",h,"uint",0x0014)
    }
}
myGui := Gui("-Caption", "AirPods 小助手")
myGui.MarginX := 0, myGui.MarginY := 0
myGui.BackColor := "FFF7E8"
myGui.Show("w" WinW " h" WinH " Hide")

; Win11 rounded corners for the borderless window
DllCall("dwmapi\DwmSetWindowAttribute", "ptr", myGui.Hwnd, "int", 33, "int*", 2, "int", 4)

; ------------------------- WebView2 ----------------------------------
; WebView2 控件不会复用用户已装的 Edge 浏览器，只认 WebView2 Runtime
; （或 Edge Beta/Dev/Canary 通道）。精简系统/服务器镜像/被"优化工具"
; 清理过的机器上常常没有 → 0x80070002"找不到文件"，重试救不了。
; 自愈流程：探测 → 缺失则引导自动下载官方安装器静默装上 → 断网时
; 降级直接借用本机 Edge 目录 → 全失败才提示手动处理。
wv2Fallback := ""   ; 降级 Edge 目录（空=系统运行时可用），PetEnsure 也要用

; 用官方加载器 API 探测可用运行时版本，找不到返回 ''
WebView2RuntimeVersion() {
    global wvDll
    info := 0   ; 输出参数必须传 VarRef(&info)：传值会静默不回填，
    try {       ; 导致有运行时也误报缺失（本机实测 hr=0 但指针为空）
        hr := DllCall(wvDll "\GetAvailableCoreWebView2BrowserVersionString", "wstr", "", "ptr*", &info, "int")
        if (hr >= 0 && info) {
            ver := StrGet(info)
            DllCall("ole32\CoTaskMemFree", "ptr", info)
            return ver
        }
    } catch as e {
        LogMsg("WebView2 runtime probe failed: " e.Message, "WARN")
    }
    return ""
}

; 断网降级：借本机 Edge 浏览器目录当运行时（同一套内核，官方默认不
; 用它而已），返回最高版本目录，找不到返回 ''
EdgeFallbackDir() {
    best := "", ver := "0.0.0.0"
    for root in [EnvGet("ProgramFiles(x86)"), EnvGet("ProgramFiles"), EnvGet("LOCALAPPDATA")]
        loop files root "\Microsoft\Edge\Application\*", "D"
            if FileExist(A_LoopFileFullPath "\msedge.exe")
                && RegExMatch(A_LoopFilePath, "\\([\d.]+)$", &m) && VerCompare(m[1], ver) > 0
                best := A_LoopFileFullPath, ver := m[1]
    return best
}

; 自愈入口。返回值作为 WebView2.create 的 edgeRuntime 参数：
; '' = 系统运行时可用/已装好（走加载器默认查找）；非空 = 降级 Edge 目录
EnsureWebView2Runtime() {
    if (WebView2RuntimeVersion() != "")
        return ""
    LogMsg("WebView2 Runtime missing; using existing Edge fallback. Install via tray help if needed.", "WARN")
    return EdgeFallbackDir()
}


wv2Fallback := EnsureWebView2Runtime()
if (wv2Fallback != "")
    LogMsg("using Edge fallback dir: " wv2Fallback, "WARN")
; 创建失败（如被安全软件瞬时拦截 0x800704C7）时自动重试
wvc := 0
loop 3 {
    try {
        wvc := WebView2.create(myGui.Hwnd,, 0, EnvGet("LOCALAPPDATA") "\AirPodsBuddy_webview", wv2Fallback, 0, wvDll)
        break
    } catch as e {
        LogMsg("WebView2 init attempt " A_Index " failed: " e.Message, "WARN")
        if (A_Index = 3) {
            LogMsg("WebView2 init failed permanently", "ERROR")
            TrayTip("界面组件暂未就绪。请从托盘打开微软 WebView2 安装页面；详细原因已写入日志。", "AirPods 小助手", 2)
            ExitApp(1)
        }
        Sleep(1200)
    }
}
wv := wvc.CoreWebView2
try {
    wvc.DefaultBackgroundColor := 0xE8F7FFFF  ; opaque interactive surface, no color-key hit-through
} catch as e {
    LogMsg("case background fallback: " e.Message, "WARN")
}
wvc.Fill()   ; explicit: ensure bounds match client area even when created hidden
try {
    wv.Settings.AreDevToolsEnabled := false
    wv.Settings.AreDefaultContextMenusEnabled := false
}
wv.add_NavigationStarting((core, args) => (args.Cancel := args.Uri != "https://app.airpods.local/index_built.html"))
wv.add_NewWindowRequested((core, args) => (args.Handled := true))
wv.add_WebMessageReceived(WebMessageHandler)
wv.add_NavigationCompleted(MarkUpdateHealthy)
wv.add_NavigationCompleted((wv2, args) => LogMsg(
    "navigation " (args.IsSuccess ? "ok" : "FAILED webError=" args.WebErrorStatus),
    args.IsSuccess ? "INFO" : "ERROR"))

htmlText := FileRead(uiHtml, "UTF-8")
LogMsg("loading UI html chars=" StrLen(htmlText))
wv.SetVirtualHostNameToFolderMapping("app.airpods.local", A_IsCompiled ? appRoot : A_ScriptDir "\webui", 0)
wv.Navigate("https://app.airpods.local/index_built.html")

myGui.OnEvent("Close", (*) => (AgentHide(), myGui.Hide()))
myGui.OnEvent("Size", SyncWebView)

; ---------------------------------------------------------------------
; 白屏修复（根因）：窗口先以 Hide 方式创建、再创建 WebView2 控制器时，
; 控制器的 IsVisible 初始为 false，WebView2 会挂起渲染 —— 页面 JS 照常
; 运行（轮询、rpc 都正常）但屏幕上永远是一片空白。
; 因此每次窗口显示/尺寸变化后都要 Fill 边界并强制 IsVisible := true。
; ---------------------------------------------------------------------
SyncWebView(*) {
    global wvc, myGui, caseShapeMode, windowBaseWidth, windowBaseHeight
    if WinExist(myGui.Hwnd) && !DllCall("IsIconic", "ptr", myGui.Hwnd) {
        rc := Buffer(16)
        DllCall("user32\GetClientRect","ptr",myGui.Hwnd,"ptr",rc)
        w := NumGet(rc,8,"int"), h := NumGet(rc,12,"int")
        if !windowBaseWidth && w > 0
            windowBaseWidth := w, windowBaseHeight := h
        if windowBaseWidth && w > 0 {
            wvc.ZoomFactor := w/windowBaseWidth
            SetCaseWindowShape(caseShapeMode)
        }
        wvc.Fill()
        wvc.IsVisible := true
    }
}

myGui.Show()
SyncWebView()
LogMsg("window shown, controller IsVisible=" wvc.IsVisible)
A_IconTip := "AirPods 小助手 v" APP_VERSION

trayToggleName := "⇄ 切换连接"
A_TrayMenu.Delete()
A_TrayMenu.Add(trayToggleName, (*) => ToggleQuickAction())
A_TrayMenu.Add("🎧 降噪/通透实验室", (*) => ShowAdvancedExplanation())
A_TrayMenu.Add("打开界面", (*) => (myGui.Show(), SyncWebView()))
A_TrayMenu.Add("遇到问题反馈", (*) => (myGui.Show(), SyncWebView(), TrayOpenIssue()))
A_TrayMenu.Add("美化快捷菜单", (*) => SetTimer(TrayPopupShow, -1))
A_TrayMenu.Add()
A_TrayMenu.Add("🎧 一键连接", (*) => TrayQuickAction("connect"))
A_TrayMenu.Add("🚫 一键断开", (*) => TrayQuickAction("disconnect"))
A_TrayMenu.Add()
A_TrayMenu.Add("详细排障日志", ToggleDiagnosticLogging)
if LOG_VERBOSE
    A_TrayMenu.Check("详细排障日志")
A_TrayMenu.Add("检查更新", (*) => CheckUpdate(true))
A_TrayMenu.Add("退出", (*) => ExitApp())
if A_Args.Length = 3 && A_Args[1] = "/radio-session" {
    try {
        trayRadioSession := RadioQuickControl(A_TrayMenu, A_Args[2], Integer(A_Args[3]),
            available => PushEvent("radiomenu", available ? "true" : "false"))
    } catch {
        LogMsg("Could not initialize the supplied radio control session", "WARN")
    }
}
OnExit(StopEmbeddedRadioSession)
try {
    A_TrayMenu.Default := trayToggleName   ; 单击左键即触发，右键才弹菜单
    A_TrayMenu.ClickCount := 1   ; v2 属性名是 ClickCount；v1 的 Click 会被当普通属性静默赋值（左键单击失效根因，v1.8.1 修复）
} catch as e {
    LogMsg("tray default set failed: " e.Message, "ERROR")
}
OnMessage(0x404, TrayNotify)
lastTrayOn := -1
UpdateTrayIcon(true)
SetTimer(WatchTrayState, 2000)   ; 独立看门：托盘状态不依赖前端轮询

; tray quick action follows the device priority order:
;   connect    -> connect the FIRST non-connected device in sorted order
;   disconnect -> disconnect every connected device (top priority first)
TrayQuickAction(action) {
    global devices, busy
    FindAllAudioDevices()
    SortDevices()
    if (devices.Length = 0) {
        TrayTip("AirPods 小助手", "没有已配对的耳机，请先打开界面添加。", 3)
        return
    }
    if (busy) {
        TrayTip("AirPods 小助手", "上一个操作还在进行中…", 2)
        return
    }
    if (action = "connect") {
        target := 0
        for dev in devices {
            if !dev.connected {
                target := dev
                break
            }
        }
        if !target {
            DoAction(DeviceKey(devices[1]), "connect")
            return
        }
        SetTrayLoading(true)
        r := DoAction(DeviceKey(target), "connect")
        SetTrayLoading(false)
        if (r = "ok") {
            ; 真实链路由 LinkVerifyTick 异步核实，完成后修正宠物与提示
            TrayTip("AirPods 小助手", "正在连接 «" target.name "» …", 2)
        } else {
            TrayTip("AirPods 小助手", "连接失败 «" target.name "»", 3)
        }
    } else {
        queue := []
        for dev in devices
            if dev.connected
                queue.Push(DeviceKey(dev))
        if queue.Length {
            ticket := PetStartBatch(queue)
            DisconnectQueue(queue, ticket)
        } else
            TrayTip("当前没有连接中的耳机", "AirPods 小助手", 1)

    }
}

SetTimer(CheckUpdate, -3000)
SetTimer(CheckUpdateReceipt, -3500)   ; v1.9.2：核对上次自动更新回执，如实告知

; v1.9.2：上次更新置换的回执（swapper 写入 update_result.txt）。
; ok → 确认 toast；fail → 多半被 360 等安全软件拦截，如实提醒用户。
; ------------------------- 意见反馈（v1.9.6） -------------------------
; 通道：企业微信群机器人 webhook（免注册免跳转，直发用户手里）。
; 主通道：前端 WebView2(Edge 引擎) 内 fetch 直发（v1.9.8）——实测 360 主动防御
; 会拦截应用派生子进程（curl/powershell）的联网，但不拦浏览器引擎。
; 本函数仅作兜底通道（第二族传输，不同失败域）。
; webhook 存 app_settings.ini 的 feedback_webhook，可随时换 key 不用重编译。
FbWebhook() {
    webhook := SettingRead("feedback_webhook", "")
    if (webhook = "")
        webhook := EnvGet("AIRPODS_FEEDBACK_WEBHOOK")
    return RegExMatch(webhook, "i)^https://qyapi\.weixin\.qq\.com/cgi-bin/webhook/send\?key=[A-Za-z0-9_-]{16,128}$") ? webhook : ""
}




; 最近 50 条日志：今天优先，不足补昨天（横跳/闪断可能跨零点）
GatherLogTail(diagnostic := "") {
    dir := A_ScriptDir "\logs"
    today := dir "\app-" FormatTime(A_Now, "yyyy-MM-dd") ".log"
    yest := dir "\app-" FormatTime(DateAdd(A_Now, -1, "days"), "yyyy-MM-dd") ".log"
    lines := []
    for _, f in [yest, today] {
        if !FileExist(f)
            continue
        try {
            for line in StrSplit(FileRead(f, "UTF-8"), "`n", "`r")
                lines.Push(line)
        } catch {
            continue
        }
    }
    start := Max(1, lines.Length - 49)
    out := "=== AirPodsBuddy 日志（最近 " (lines.Length - start + 1) " 行 · " A_Now "） ===`r`n"
    Loop lines.Length - start + 1
        out .= lines[start + A_Index - 1] "`r`n"
    ; Snapshot last, so byte-budget trimming retains current discovery evidence.
    return DiagnosticSanitize(out) (diagnostic != "" ? "`r`n" diagnostic : "")
}

; 日志随反馈上传：企微机器人先 upload_media（multipart，HttpClient）拿 media_id，
; 再发 file 消息。50 行日志对一个文件，开发者可直接下载 grep，比贴文本好定位。
B64Utf16(str) {
    chars := StrLen(str)
    bytes := chars * 2
    buf := Buffer(bytes + 2, 0)
    StrPut(str, buf, "UTF-16")
    size := 0
    DllCall("crypt32\CryptBinaryToStringW", "ptr", buf, "uint", bytes, "uint", 0x40000001, "ptr", 0, "uint*", &size)
    out := Buffer(size * 2, 0)
    DllCall("crypt32\CryptBinaryToStringW", "ptr", buf, "uint", bytes, "uint", 0x40000001, "ptr", out, "uint*", &size)
    return StrGet(out, size)   ; base64（无换行），-EncodedCommand 直接可用
}

PsStr(v) {
    return "'" StrReplace(v, "'", "''") "'"   ; 拼进 PS 脚本本体的单引号字符串字面量
}

; ------------------------- 问题反馈（v1.9.10：类型 + 说明 + 完整日志文件） -------------------------
; 与「提意见」分工：意见 = 纯文本轻通道；问题反馈 = 类型化 + 完整日志（今天+昨天
; 合并成文件）经企微 upload_media → file 消息发到群里。前端 fetch 文本失败时，
; 文本兜底也在这里一并发。返回：ok / nofile（文本已达、文件没发出去）/ fail
BuildIssueLogFile(diagnostic := "") {
    dir := A_ScriptDir "\logs"
    today := dir "\app-" FormatTime(A_Now, "yyyy-MM-dd") ".log"
    yest := dir "\app-" FormatTime(DateAdd(A_Now, -1, "days"), "yyyy-MM-dd") ".log"
    body := "AirPodsBuddy v" APP_VERSION " 脱敏诊断日志 · " FormatTime(A_Now, "yyyy-MM-dd HH:mm:ss") "`r`n" diagnostic
    n := 0
    for label, f in Map("今天", today, "昨天", yest) {
        if FileExist(f) {
            n++
            try body .= "`r`n`r`n========== " label " ==========`r`n`r`n" SubStr(DiagnosticSanitize(FileRead(f, "UTF-8")), -49151)
        }
    }
    if (n = 0)
        return ""
    p := A_Temp "\AirPodsBuddy_issue_log_" DllCall("GetCurrentProcessId") "_" A_TickCount ".txt"
    try {
        fw := FileOpen(p, "w", "UTF-8-RAW")   ; 无 BOM，群里下载后记事本直接读
        fw.Write(DiagnosticSanitize(body))
        fw.Close()
        return p
    } catch as e {
        LogMsg("issue log file write failed: " e.Message, "WARN")
        return ""
    }
}

; 按 UTF-8 字节数从头部丢整行（与前端 fbBuildIssue 的预算逻辑同族）
TruncateUtf8(s, maxBytes) {
    if (StrPut(s, "UTF-8") - 1 <= maxBytes)
        return s
    loop {
        pos := InStr(s, "`n")
        if !pos
            break
        s := SubStr(s, pos + 1)
        if (StrPut(s, "UTF-8") - 1 <= maxBytes)
            break
    }
    return s
}




; ------------------------- 开机自启动（v1.9.5 设置项） -------------------------
; 机制：HKCU Run 键（任务管理器→启动应用 可见可逆，免管理员）。
; 兼容旧版启动文件夹快捷方式（存在即视为已开启，切换时迁移到注册表）。
; 若被安全软件/任务管理器禁用（StartupApproved 首字节为奇数），返回
; "disabled" 让前端如实提示，而不是假装开关没生效。

AutostartEnabled(shortcutPath := "") {
    global RUN_KEY, RUN_NAME
    lnkOn := FileExist(shortcutPath != "" ? shortcutPath : A_Startup "\AirPods小助手.lnk") ? true : false
    regOn := false
    try {
        v := RegRead("HKCU\" RUN_KEY, RUN_NAME)
        regOn := (v != "")
    } catch {
        regOn := false
    }
    if (regOn) {
        try {
            bin := RegRead("HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", RUN_NAME)
            ; RegRead(REG_BINARY) returns hexadecimal text, not a Buffer.
            if (StrLen(bin) >= 2 && InStr("13579BDF", StrUpper(SubStr(bin, 2, 1))))
                return "disabled"   ; Run 键还在但被禁用（安全软件/任务管理器所为）
        } catch {
        }
        return "on"
    }
    return lnkOn ? "on" : "off"
}

AutostartSet(on, shortcutPath := "") {
    global RUN_KEY, RUN_NAME
    lnk := shortcutPath != "" ? shortcutPath : A_Startup "\AirPods小助手.lnk"
    backup := lnk ".backup-" DllCall("GetCurrentProcessId") "-" A_TickCount
    moved := false
    oldPreference := SettingRead("autostart", "")
    oldRun := "", hadRun := false
    try {
        oldRun := RegRead("HKCU\" RUN_KEY, RUN_NAME)
        hadRun := true
    }
    if !SettingWrite("autostart", on ? "1" : "0")
        return "fail"
    try {
        if on {
            RegWrite('"' A_ScriptFullPath '"', "REG_SZ", "HKCU\" RUN_KEY, RUN_NAME)
            ; Preserve StartupApproved: an OS-disabled entry stays visibly disabled.
        } else if hadRun {
            RegDelete("HKCU\" RUN_KEY, RUN_NAME)
        }
        if FileExist(lnk) {
            FileMove(lnk, backup, 0)
            moved := true
        }
        state := AutostartEnabled(lnk)
        if (on && state != "on") || (!on && state != "off")
            throw Error("autostart readback: " state)
        if moved {
            try FileDelete(backup)
            catch as cleanupError
                LogMsg("autostart backup retained: " cleanupError.Message, "WARN")
        }
        return "ok"
    } catch as e {
        try {
            if hadRun
                RegWrite(oldRun, "REG_SZ", "HKCU\" RUN_KEY, RUN_NAME)
            else
                RegDelete("HKCU\" RUN_KEY, RUN_NAME)
        }
        if moved {
            try FileMove(backup, lnk, 0)
            catch as restoreError
                LogMsg("autostart shortcut restore failed; backup=" backup " error=" restoreError.Message, "ERROR")
        }
        SettingWrite("autostart", oldPreference)
        LogMsg("autostart change rolled back: " e.Message, "ERROR")
        return "fail"
    }
}


AutostartRepair() {
    global RUN_KEY, RUN_NAME
    ; Only restore an explicit user choice; do not silently enable startup for old installs.
    preference := SettingRead("autostart", "")
    LogMsg("autostart repair check: preference=" (preference = "" ? "unset" : preference))
    if (preference = "") {
        ; Migrate an existing active entry while it still exists, never infer from a missing entry.
        if (AutostartEnabled() = "on")
            SettingWrite("autostart", "1")
        return
    }
    if (preference != "1")
        return
    exe := '"' A_ScriptFullPath '"'
    try {
        observed := RegRead("HKCU\" RUN_KEY, RUN_NAME)
        LogMsg("autostart Run observed: " observed)
        if (observed = exe)
            return
    } catch as e {
        LogMsg("autostart Run absent/read failed: " e.Message)
    }
    try {
        RegWrite(exe, "REG_SZ", "HKCU\" RUN_KEY, RUN_NAME)
        state := AutostartEnabled()
        if (state = "on") {
            LogMsg("autostart Run entry restored: " exe)
            SetTimer((*) => PushEvent("toast", JsonStr("开机自启动项已恢复")), -1500)
        } else {
            LogMsg("autostart Run entry rewritten but state=" state, "WARN")
            SetTimer((*) => PushEvent("toast", JsonStr("开机自启动项已重建，但仍被系统禁用；请在启动应用中启用")), -1500)
        }
    } catch as e {
        LogMsg("autostart repair failed: " e.Message, "WARN")
    }
}
AutostartRepair()   ; startup must check before a network-bound update timer can block

CheckUpdateReceipt(left := 50) {
    p := A_ScriptDir "\update_result.txt"   ; 与 DoUpdate 的 exeDir(A_ScriptDir) 一致
    if !FileExist(p) {
        if left > 1
            SetTimer(() => CheckUpdateReceipt(left - 1), -1000)
        return
    }
    r := Trim(StrReplace(FileRead(p, "UTF-8"), Chr(0xFEFF), ""))   ; 去 BOM（PS5.1 UTF8 写入带 BOM）
    try FileDelete(p)
    if (r = "ok") {
        LogMsg("update swap receipt: ok")
        PushEvent("toast", JsonStr("已成功更新到 v" APP_VERSION " ✅"))
    } else {
        LogMsg("update swap receipt: " r, "WARN")
        PushEvent("toast", JsonStr("上次自动更新未完成，已保留或恢复旧程序；具体原因见日志。"))
    }
}


; ============ 求好评组件（组件库规范：不打扰用户） ============
SettingRead(key, default) {
    global SETTINGS_PATH
    try {
        if FileExist(SETTINGS_PATH) {
            loop read SETTINGS_PATH {
                line := Trim(A_LoopReadLine)
                p := InStr(line, "=")
                if (p && SubStr(line, 1, p - 1) = key)
                    return SubStr(line, p + 1)
            }
        }
    }
    return default
}

SettingWrite(key, value) {
    global SETTINGS_PATH
    wasCritical := A_IsCritical
    Critical("On")
    try {
    lines := []
    try {
        if FileExist(SETTINGS_PATH) {
            loop read SETTINGS_PATH {
                line := Trim(A_LoopReadLine)
                p := InStr(line, "=")
                if (p && SubStr(line, 1, p - 1) = key)
                    continue
                if (line != "")
                    lines.Push(line)
            }
        }
    }
    lines.Push(key "=" value)
    return AtomicWriteText(SETTINGS_PATH, Join(lines, "`n") "`n")
    } finally Critical(wasCritical)
}



; Only an explicit 0->1 preference change arms one target-scoped legacy HFP
; migration. Both fields are persisted in one atomic settings write.
MicPreferenceSet(value, stereo?) {
    global SETTINGS_PATH
    if (value != "0" && value != "1") || (IsSet(stereo) && stereo != "0" && stereo != "1")
        return false
    wasCritical := A_IsCritical
    Critical("On")
    try {
        old := SettingRead("auto_mic_switch", "0")
        oldStereo := SettingRead("wpods_stereo_mic", "0")
        selectingStereo := IsSet(stereo) && stereo = "1"
        leavingStereo := IsSet(stereo) && stereo = "0" && oldStereo = "1"
        pending := (value = "0" || selectingStereo) ? "0" : (old = "0" || leavingStereo ? "1" : SettingRead("mic_restore_pending", "0"))
        lines := []
        if FileExist(SETTINGS_PATH) {
            loop read SETTINGS_PATH {
                line := Trim(A_LoopReadLine)
                p := InStr(line, "=")
                if (p && (SubStr(line, 1, p - 1) = "auto_mic_switch" || SubStr(line, 1, p - 1) = "mic_restore_pending" || (IsSet(stereo) && SubStr(line, 1, p - 1) = "wpods_stereo_mic")))
                    continue
                if line != ""
                    lines.Push(line)
            }
        }
        lines.Push("auto_mic_switch=" value)
        lines.Push("mic_restore_pending=" pending)
        if IsSet(stereo)
            lines.Push("wpods_stereo_mic=" stereo)
        if !AtomicWriteText(SETTINGS_PATH, Join(lines, "`n") "`n")
            return false
        if value = "0"
            ReleaseOwnedMicRoute()
        return true
    } catch as e {
        LogMsg("mic preference save failed: " e.Message, "WARN")
        return false
    } finally Critical(wasCritical)
}

MicModeGet() {
    if SettingRead("auto_mic_switch", "0") != "1"
        return "computer"
    return SettingRead("wpods_stereo_mic", "0") = "1" ? "stereo" : "airpods"
}

MicModeSet(mode, statusReader?) {
    if mode = "computer"
        return MicPreferenceSet("0", "0")
    if mode = "airpods"
        return MicPreferenceSet("1", "0")
    if (mode != "stereo")
        return false
    if IsSet(statusReader)
        state := statusReader.Call()
    else
        state := WPodsGuideStatus()
    if state != "running"
        return false
    return MicPreferenceSet("1", "1")
}

; ------------------------- USB/IP 驱动 ------------------------------
ReplyUsbIpStatus(id, result) {
    driver := result.Has("driver") ? result["driver"] : "unknown"
    recovery := result.Has("recovery") ? result["recovery"] : "unknown"
    Reply(id, '{"driver":' JsonStr(driver) ',"recovery":' JsonStr(recovery) '}')
}

StartUsbIpSetup(id) {
    static busy := false
    if busy {
        Reply(id, JsonStr("busy"))
        return
    }
    if !A_IsCompiled || !DllCall("FindResourceW", "ptr", 0, "str", "AIRPODS_USBIP_0981_X64", "ptr", 10, "ptr") {
        Reply(id, JsonStr("missing"))
        return
    }
    busy := true
    done := (result, job) => (busy := false, PushEvent("usbipdone", '{"status":' JsonStr(result["status"]) ',"code":' JsonStr(result.Has("code") ? result["code"] : "worker") '}'))
    if !StartBackgroundJob("usbipsetup", '{"executable":' JsonStr(A_ScriptFullPath) '}', done, 45*60*1000) {
        busy := false
        Reply(id, JsonStr("failed"))
        return
    }
    Reply(id, JsonStr("started"))
}

; ------------------------- WPods 一键安装 ----------------------------
; The page only says "start" or "cancel". Package details live in scripts/WPodsSetup.psm1.
StartWPodsSetup(id) {
    global wpodsSetupBusy, wpodsSetupJob, backgroundJobs
    if wpodsSetupBusy {
        Reply(id, JsonStr("busy"))
        return
    }
    if WPodsGuideStatus() = "unsupported" {
        Reply(id, JsonStr("unsupported"))
        return
    }
    wpodsSetupBusy := true
    ; Download plus a user-driven installer can legitimately take many minutes.
    if !StartBackgroundJob("wpodssetup", "{}", (result, job) => FinishWPodsSetup(result, job), 45*60*1000, "progress.txt") {
        wpodsSetupBusy := false
        Reply(id, JsonStr("failed"))
        return
    }
    wpodsSetupJob := backgroundJobs[backgroundJobs.Length]
    LogMsg("wpods setup job started")
    Reply(id, JsonStr("started"))
}

FinishWPodsSetup(result, job) {
    global wpodsSetupBusy, wpodsSetupJob
    wpodsSetupBusy := false
    wpodsSetupJob := 0
    status := result.Get("status", "fail")
    ; Only fixed tokens are logged or forwarded, never the worker's free-text error.
    payload := '{"status":' JsonStr(RegExMatch(status, "^[a-z]{1,12}$") ? status : "fail")
    for key in ["phase", "code"] {
        if result.Has(key) && RegExMatch(result[key], "^[a-z]{1,12}$")
            payload .= "," JsonStr(key) ":" JsonStr(result[key])
    }
    payload .= "}"
    LogMsg("wpods setup finished status=" status " phase=" result.Get("phase", "none") " code=" result.Get("code", "none"))
    PushEvent("setupdone", payload)
}

; Only the download can be cancelled from here. Once the official installer has been
; launched it owns its own window, and the page stops offering the cancel button.
CancelWPodsSetup() {
    global wpodsSetupBusy, wpodsSetupJob
    job := wpodsSetupJob
    if !IsObject(job) || !job.handle || !InStr(job.progressSeen, "phase=download")
        return false
    job.cancelled := true
    DllCall("TerminateProcess", "ptr", job.handle, "uint", 125)
    DllCall("WaitForSingleObject", "ptr", job.handle, "uint", 1000)
    CleanupBackgroundJob(job)
    wpodsSetupBusy := false
    wpodsSetupJob := 0
    LogMsg("wpods setup cancelled by user")
    return true
}


; Per-device tasks retain cancellation across link/audio/microphone phases.
BeginDeviceOp(name, action) {
    global deviceOps, operationSerial, routeOwner, actionEpoch
    gen := ++operationSerial
    deviceOps[name] := {gen: gen, action: action, state: action, started: A_TickCount, phaseStarted: A_TickCount, backend: "", container: "", renderId: "", captureId: "", targetEndpoints: "", address: "", micRequested: false, stereoCall: false, micRestore: false, preferHfp: false, connectStrategy: "", retryCount: 0, retryEpoch: actionEpoch, probeId: "", probeAt: -1, probeStatus: "unknown", probeReason: ""}
    if (action = "connect")
        routeOwner := gen
    return gen
}

OpCurrent(name, gen) {
    global deviceOps
    return deviceOps.Has(name) && deviceOps[name].gen = gen
}

CanRoute(name, gen) {
    global routeOwner
    return OpCurrent(name, gen) && routeOwner = gen
}

SetOpState(name, gen, state) {
    global deviceOps
    if OpCurrent(name, gen) && deviceOps[name].state != state {
        deviceOps[name].state := state
        deviceOps[name].phaseStarted := A_TickCount
    }
}

StartAudioVerify(name) {
    global deviceOps
    if deviceOps.Has(name) && deviceOps[name].renderId != "" {
        SetOpState(name, deviceOps[name].gen, "audio_pending")
        AudioVerifyTick(name, deviceOps[name].connectStrategy = "hfp-link" ? 19 : 9, deviceOps[name].gen)
    }
}

; A route readback is not a playback check. Cache this silent exact-render
; shared-stream probe so the 2s status/watchdog loop never opens a stream on
; every tick. A new operation or a changed route invalidates its result.
ProbeDeviceRender(name, gen, minInterval := 30000) {
    global deviceOps
    if !OpCurrent(name, gen)
        return {status: "unknown", reason: "stale device operation"}
    op := deviceOps[name]
    id := op.renderId
    captureUse := op.captureId != "" ? AudioCaptureUse(op.captureId) : 0
    if !OpCurrent(name, gen)
        return {status: "unknown", reason: "stale capture observation"}
    if captureUse != 0
        return {status: "deferred", reason: captureUse = 1 ? "target microphone in use; playback probe deferred" : "capture use unavailable; playback probe deferred"}
    age := A_TickCount - op.probeAt
    if (op.probeId = id && op.probeAt >= 0 && age >= 0 && age < minInterval)
        return {status: op.probeStatus, reason: op.probeReason}
    probe := AudioRenderProbe(id)
    op.probeId := id, op.probeAt := A_TickCount
    op.probeStatus := probe.status, op.probeReason := probe.reason
    return probe
}

AudioVerifyTick(name, left, gen) {
    global deviceOps, actionEpoch
    if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != actionEpoch || deviceOps[name].state = "retry_cancelled"
        || deviceOps[name].state = "link_retry_wait" || deviceOps[name].state = "link_retrying")
        return
    epoch := deviceOps[name].retryEpoch
    renderId := deviceOps[name].renderId
    linkState := GetLinkState(name)
    if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != epoch || actionEpoch != epoch
        || deviceOps[name].renderId != renderId || deviceOps[name].state = "retry_cancelled")
        return
    if linkState = 0 {
        DiagnosticLinkObservation(name, deviceOps[name], linkState, left)
        LogMsg("Bluetooth link dropped during audio verification target=" name, "WARN")
        if ScheduleKsConnectRetry(name, gen, "link")
            return
        SetOpState(name, gen, "link_failed")
        PushEvent("linkfail", JsonStr(name))
        return
    }
    if linkState = -1 {
        if left > 1
            SetTimer(() => AudioVerifyTick(name, left - 1, gen), -1500)
        else {
            SetOpState(name, gen, "link_failed")
            LogMsg("Bluetooth link query unavailable during audio verification: '" name "'", "WARN")
            PushEvent("linkfail", JsonStr(name))
        }
        return
    }
    ; Probe before changing defaults: a Windows endpoint can say ACTIVE while
    ; rejecting its own shared mix format. Do not route users to that output.
    if (renderId != "" && AudioEndpointIdActive(renderId, 0)) {
        probe := ProbeDeviceRender(name, gen, 10000)
        ; COM may yield while the user starts another operation. A stale probe
        ; must never change a newer route, state, or UI after returning.
        if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != epoch || actionEpoch != epoch
            || deviceOps[name].renderId != renderId || deviceOps[name].state = "retry_cancelled")
            return
        freshLink := GetLinkState(name)
        if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != epoch || actionEpoch != epoch
            || deviceOps[name].renderId != renderId || deviceOps[name].state = "retry_cancelled")
            return
        if (freshLink = -1) {
            ; The second link read is no more authoritative than the first.
            ; Unknown remains a bounded wait, never an instant disconnect.
            if (left > 1)
                SetTimer(() => AudioVerifyTick(name, left - 1, gen), -1500)
            else {
                SetOpState(name, gen, "link_failed")
                LogMsg("Bluetooth link query unavailable after playback precheck address=" name, "WARN")
                PushEvent("linkfail", JsonStr(name))
            }
            return
        }
        if (freshLink != 1) {
            DiagnosticLinkObservation(name, deviceOps[name], freshLink, left)
            LogMsg("Bluetooth link not up after playback precheck address=" name " state=" freshLink, "WARN")
            if (freshLink = 0 && ScheduleKsConnectRetry(name, gen, "link"))
                return
            SetOpState(name, gen, "link_failed")
            PushEvent("linkfail", JsonStr(name))
            return
        }
        if (probe.status = "deferred") {
            if left > 1 {
                SetOpState(name, gen, "audio_pending")
                SetTimer(() => AudioVerifyTick(name, left - 1, gen), -1500)
            } else {
                SetOpState(name, gen, "playback_unverified")
                LogMsg("playback probe deferred until target microphone released", "WARN")
                PushEvent("audioheld", JsonStr(name))
            }
            return
        }
        if (probe.status != "supported") {
            state := probe.status = "unsupported" ? "playback_unavailable" : "playback_unverified"
            SetOpState(name, gen, state)
            LogMsg("playback precheck failed address=" name " status=" state " reason=" probe.reason, "WARN")
            TrayTip("蓝牙已连接，但 Windows 播放端点无法打开或播放未验证。请查看 Windows 声音输出。", "AirPods 小助手", 2)
            PushEvent("audioheld", JsonStr(name))
            return
        }
        if RenderSwitchToId(renderId) {
            if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != epoch || actionEpoch != epoch
                || deviceOps[name].renderId != renderId || deviceOps[name].state = "retry_cancelled")
                return
            SetOpState(name, gen, "ready")
            LogMsg("shared playback precheck passed address=" name " render=" renderId "; actual sound not listened to")
            OnConnectSuccess()
            PushEvent("audiook", JsonStr(name))
            MicSwitchTo(name, gen)
            return
        }
    }
    if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != epoch || actionEpoch != epoch
        || deviceOps[name].renderId != renderId || deviceOps[name].state = "retry_cancelled")
        return
    SetOpState(name, gen, "audio_pending")
    if (left <= 1) {
        if ScheduleKsConnectRetry(name, gen, "audio")
            return
        SetOpState(name, gen, "audio_failed")
        LogMsg("audio route not ready after verification window: '" name "'", "WARN")
        TrayTip("蓝牙已连接，但播放端点或默认输出尚未就绪。请查看 Windows 声音输出；原因尚未确认。", "AirPods 小助手", 2)
        PushEvent("audioheld", JsonStr(name))
        return
    }
    SetTimer(() => AudioVerifyTick(name, left - 1, gen), -1500)
}

ReleaseOwnedMicRoute() {
    global ownedMicRoute
    result := ownedMicRoute.Restore()
    LogMsg("mic automatic switch off restored=" result.restored " skipped=" result.skipped " failed=" result.failed)
    if result.failed || result.skipped
        PushEvent("toast", JsonStr("自动切麦已关闭；部分原麦克风未恢复，请在 Windows 或通话应用中确认输入设备"))
}

MicSwitchTo(name, gen) {
    if (SettingRead("auto_mic_switch", "0") = "1")
        MicSwitchTick(name, 4, gen)
}

MicSwitchTick(name, left, gen) {
    global deviceOps
    if (!CanRoute(name, gen) || SettingRead("auto_mic_switch", "0") != "1")
        return
    linkState := GetLinkState(name)
    if linkState != 1 {
        if (linkState = -1 && left > 1)
            SetTimer(() => MicSwitchTick(name, left - 1, gen), -2000)
        else
            LogMsg("mic route skipped: Bluetooth link " (linkState = -1 ? "unknown" : "down") " '" name "'", "WARN")
        return
    }
    op := deviceOps[name]
    ; Preserve the mode selected at connect start. A new preference applies next connect.
    if (op.stereoCall != (SettingRead("wpods_stereo_mic", "0") = "1"))
        return
    ep := op.stereoCall ? ResolveWPodsStereoCapture(op.address) : op.captureId
    if !CanRoute(name, gen)
        return
    if op.stereoCall {
        op.captureId := ep
        if ep = "" {
            if left > 1
                SetTimer(() => MicSwitchTick(name, left - 1, gen), -2000)
            else {
                LogMsg("stereo mic selection unavailable; defaults unchanged", "WARN")
                PushEvent("toast", JsonStr("未找到这副耳机的 WPods 立体声麦克风；保留原麦，不切免提"))
            }
            return
        }
    }
    if (ep = "") {
        LogMsg("mic route unavailable: target capture endpoint missing '" name "'", "WARN")
        PushEvent("toast", JsonStr("耳机已连接，但 Windows 没有提供这副耳机的麦克风；原默认麦克风保持不变"))
        return
    }
    global ownedMicRoute
    if ownedMicRoute.Switch(ep, , () => CanRoute(name, gen) && SettingRead("auto_mic_switch", "0") = "1"
        && (op.stereoCall = (SettingRead("wpods_stereo_mic", "0") = "1"))
        && (!op.stereoCall || WPodsStereoServiceState() = "running")) {
        LogMsg(op.stereoCall ? "stereo mic default routes verified; acoustic result not observed" : "mic route verified (roles 0/1/2): '" name "'")
        PushEvent("toast", JsonStr(op.stereoCall ? "已选 WPods 立体声麦克风，请在通话里确认" : "麦克风默认设备已确认切到耳机"))
        return
    }
    if (left > 1)
        SetTimer(() => MicSwitchTick(name, left - 1, gen), -2000)
    else {
        LogMsg("mic route not ready after 4 attempts: '" name "'", "WARN")
        PushEvent("toast", JsonStr("耳机已连接，但耳机麦克风未就绪；原默认麦克风保持不变"))
    }
}


OnConnectSuccess() {
    global connectCount, wv
    rawCount := SettingRead("connect_count", "0")
    connectCount := RegExMatch(rawCount, "^\d{1,9}$") ? rawCount + 0 : 0
    connectCount++
    SettingWrite("connect_count", connectCount)
    if (connectCount = 10 || Mod(connectCount, 50) = 0) {
        last := SettingRead("star_ask_last", "0")
        days := DaysSince(last)
        if (last = 0 || days > 15) {
            LogMsg("star ask shown (connect #" connectCount ")")
            try wv.ExecuteScriptAsync('window.__event("starask", "true")')
        }
    }
}

StarAskShown() {
    SettingWrite("star_ask_last", A_Now)
}

; ------------------------- JS bridge ---------------------------------
; protocol: "cmd<SEP>id<SEP>arg1<SEP>arg2..."
WebMessageHandler(core, args) {
    global myGui, APP_VERSION, priorityList, RELEASE_PAGE
    if (args.Source != "https://app.airpods.local/index_built.html" || core.Source != "https://app.airpods.local/index_built.html")
        return
    msg := args.TryGetWebMessageAsString()
    if StrLen(msg) > 16000
        return
    parts := StrSplit(msg, Chr(31))
    if (parts.Length < 2 || !RegExMatch(parts[2], "^\d{1,10}$"))
        return
    cmd := parts[1]
    id := parts[2]
    arg1 := parts.Length >= 3 ? parts[3] : ""
    arg2 := parts.Length >= 4 ? parts[4] : ""
    arg3 := parts.Length >= 5 ? parts[5] : ""
    arg4 := parts.Length >= 6 ? parts[6] : ""

    if !ValidBridgeArgs(cmd, parts) {
        Reply(id, "false")
        return
    }
    ; frontend forwards window.onerror / unhandledrejection here
    if (cmd = "jserror") {
        LogMsg("frontend error kind=" (InStr(arg1, "rawlist=[") = 1 ? "list_json_parse" : "script_error") " detailChars=" StrLen(arg1), "ERROR")
        return
    }
    ; Lid tracking sends a shape update every few frames of the open/close motion; log the resting modes only.
    if (cmd != "statuspoll" && !(cmd = "windowshape" && InStr(arg1, "lid") = 1)) {
        eventSummary := "rpc: " cmd " id=" id " args=" Max(0, parts.Length - 2)
        if cmd = "connect" || cmd = "disconnect" || cmd = "reconnect" || cmd = "remove"
            eventSummary .= " target=" DiagnosticAlias("device", arg1)
        LogMsg(eventSummary)
    }

    switch cmd {
        ; NOTE: Reply() injects its payload as a raw JS expression. Anything that
        ; is not already a JS literal (true/false/null/number/"quoted") must be
        ; wrapped with JsonStr(), otherwise the frontend receives bare identifiers
        ; (ReferenceError) or pre-parsed objects (JSON.parse throws "[object Object]").
        case "list", "statuspoll": Reply(id, JsonStr(BuildDevicesJson())), UpdateTrayIcon()
        case "openagent":         AgentQueue(arg1, true), Reply(id, "true")
        case "updateagent":       AgentQueue(arg1), Reply(id, "true")
        case "closeagent":        AgentHide(), Reply(id, "true")
        case "getversion":        Reply(id, JsonStr(APP_VERSION))
        case "connect":           Reply(id, JsonStr(DoAction(arg1, "connect")))
        case "reconnect":         Reply(id, JsonStr(StartReconnect(arg1)))
        case "disconnect":        Reply(id, JsonStr(DoAction(arg1, "disconnect")))
        case "remove":            Reply(id, JsonStr(RemoveDevice(arg1)))
        case "add":               Run("ms-settings:bluetooth"), Reply(id, "true")
        case "opensound":         Run("ms-settings:sound"), Reply(id, "true")
        case "windowshape":       Reply(id, SetCaseWindowShape(arg1) ? "true" : "false")
        case "advancedstatus":    Reply(id, FileExist(AdvancedLabPath()) ? "true" : "false")
        case "openadvanced":      Reply(id, OpenAdvancedControl() ? "true" : "false")
        case "radiomenustatus":    Reply(id, RadioMenuAvailable() ? "true" : "false")
        case "radioworker":        Reply(id, EmbeddedRadioWorker.Available() ? "true" : "false")
        case "startembeddedradio": Reply(id, JsonStr(StartEmbeddedRadioSession(arg1)))
        case "stopembeddedradio":  Reply(id, EndEmbeddedRadioSession() ? "true" : "false")
        case "confirmradiorecovery": StartRadioRecoveryCheck(id)
        case "radiomenu":
            available := RadioMenuAvailable()
            if available
                SetTimer(ShowRadioMenu, -1)
            Reply(id, available ? "true" : "false")
        case "winmin":            AgentHide(), myGui.Hide(), Reply(id, "true")   ; 最小化即缩托盘：不占任务栏（初心），随时托盘唤出
        case "winclose":          AgentHide(), myGui.Hide(), Reply(id, "true")
        case "openrelease":        Run(RELEASE_PAGE), Reply(id, "true")
        case "openrepo":           Run("https://github.com/lyzbcy/AirPods-Windows"), Reply(id, "true")
        case "stardone":           StarAskShown(), Reply(id, "true")
        case "windrag":           StartWindowDrag(), Reply(id, "true")
        case "winresize":         StartWindowDrag("resize"), Reply(id, "true")
        case "setprio":
            nextPriority := []
            loop Max(0, parts.Length - 2)
                nextPriority.Push(parts[A_Index + 2])
            oldPriority := priorityList
            priorityList := nextPriority
            if !SavePriority() {
                priorityList := oldPriority
                Reply(id, "false")
                return
            }
            LogMsg("priority updated entries=" priorityList.Length)
            Reply(id, "true")
        case "doupdate":          DoUpdate(id)
        case "getautostart":      Reply(id, JsonStr(AutostartEnabled()))
        case "setautostart":      Reply(id, JsonStr(AutostartSet(arg1 = "1")))
        case "getmicswitch":      Reply(id, JsonStr(SettingRead("auto_mic_switch", "0")))
        case "setmicswitch":      Reply(id, MicPreferenceSet(arg1) ? "true" : "false")
        case "getmicmode":        Reply(id, JsonStr(MicModeGet()))
        case "setmicmode":        Reply(id, MicModeSet(arg1) ? "true" : "false")
        case "getwpodsstatus":    Reply(id, JsonStr(WPodsGuideStatus()))
        case "openwpodsdownload": Reply(id, OpenApprovedUrl("https://github.com/FPNDev/wpods/releases/tag/v0.4.4") ? "true" : "false")
        case "openwpodsguide":    Reply(id, OpenApprovedUrl("https://github.com/FPNDev/wpods") ? "true" : "false")
        case "usbipavailable":    Reply(id, A_IsCompiled && DllCall("FindResourceW", "ptr", 0, "str", "AIRPODS_USBIP_0981_X64", "ptr", 10, "ptr") ? "true" : "false")
        case "usbipsetup":        StartUsbIpSetup(id)
        case "usbipstatus":
            if !StartBackgroundJob("usbipstatus", "{}", (result, job) => ReplyUsbIpStatus(id, result), 5000)
                ReplyUsbIpStatus(id, Map())
        case "wpodssetup":        StartWPodsSetup(id)
        case "wpodssetupcancel":  Reply(id, CancelWPodsSetup() ? "true" : "false")
        case "getwpodsstereomic": Reply(id, JsonStr(SettingRead("wpods_stereo_mic", "0")))
        case "setwpodsstereomic": Reply(id, SettingWrite("wpods_stereo_mic", arg1) ? "true" : "false")
        case "getrescue":         Reply(id, JsonStr("0"))
        case "setrescue":         Reply(id, "false")
        case "sendfeedback":      SendFeedbackAsync(id, arg1)
        case "sendissue":         SendIssueAsync(id, arg1, arg2, arg3, arg4)
        case "getfblogs":         Reply(id, JsonStr(GatherLogTail()))
        case "getfbwebhook":      Reply(id, "null") ; webhook stays in the host
        case "openurl":           Reply(id, OpenApprovedUrl(arg1) ? "true" : "false")
        default:                  Reply(id, "null")
    }
}

Reply(id, json) {
    global wv
    try wv.ExecuteScriptAsync('window.__rpc(' id ', ' json ')')
}
PushEvent(name, json) {
    global wv
    try wv.ExecuteScriptAsync('window.__event("' name '", ' json ')')
}

JsonStr(s) {
    s := StrReplace(s, "\", "\\")
    s := StrReplace(s, '"', '\"')
    loop 32
        s := StrReplace(s, Chr(A_Index - 1), Format("\u{:04X}", A_Index - 1))
    s := StrReplace(s, Chr(0x2028), "\u2028")
    s := StrReplace(s, Chr(0x2029), "\u2029")
    return '"' s '"'
}


BuildDevicesJson() {
    FindAllAudioDevices()
    SortDevices()
    out := "["
    for i, dev in devices {
        if (i > 1)
            out .= ","
        ; 单行拼接：v2 跨行 juxtaposition 不会续行，拆行会静默丢内容（踩过）
        out .= '{"id":' JsonStr(DeviceKey(dev)) ',"name":' JsonStr(dev.name) ',"connected":' (dev.connected ? 'true' : 'false') ',"audioState":' JsonStr(DeviceAudioState(DeviceKey(dev), dev.connected)) ',"apple":' (IsAppleDevice(dev.name) ? 'true' : 'false') ',"progress":' DeviceProgressJson(DeviceKey(dev)) '}'
    }
    return out "]"
}

; This is a current-stage observation, not a percentage of total wall time.
; Each budget is one bounded wait window; Windows APIs may block longer.
; Terminal states deliberately return null.
DeviceProgressJson(name) {
    global deviceOps, pendingRetryDisconnect, actionEpoch
    if !deviceOps.Has(name)
        return "null"
    ; A cancel accepted while the one target worker is still running has not
    ; submitted a disconnect yet. Keep that distinction visible until dispatch.
    if (IsObject(pendingRetryDisconnect) && pendingRetryDisconnect.name = name
        && pendingRetryDisconnect.epoch = actionEpoch) {
        elapsed := Max(0, A_TickCount - pendingRetryDisconnect.started)
        return '{"action":"disconnect","phase":"queued","step":1,"steps":3,"elapsedMs":' elapsed ',"phaseElapsedMs":' elapsed ',"phaseBudgetMs":30000}'
    }
    op := deviceOps[name]
    action := op.action
    state := op.state
    phase := "", step := 0, steps := action = "connect" ? 4 : 3, budget := 0
    if (state = action) {
        phase := "request", step := 1, budget := 30000
    } else if (action = "connect") {
        if (state = "link_pending" || state = "link_up")
            phase := "link", step := 2, budget := 9600
        else if (state = "link_retry_wait")
            phase := "retry_wait", step := 2, budget := 15000
        else if (state = "link_retrying")
            phase := "retrying", step := 2, budget := 30000
        else if (state = "audio_pending")
            phase := "audio", step := 3, budget := op.connectStrategy = "hfp-link" ? 28500 : 13500
    } else if (action = "disconnect" && state = "down_pending") {
        phase := "down", step := 2, budget := 30000
    }
    if (phase = "")
        return "null"
    elapsed := Max(0, A_TickCount - op.started)
    phaseElapsed := Max(0, A_TickCount - op.phaseStarted)
    intent := op.HasOwnProp("reconnecting") && op.reconnecting ? '"reconnecting":true,' : ""
    return '{' intent '"action":' JsonStr(action) ',"phase":' JsonStr(phase) ',"step":' step ',"steps":' steps ',"elapsedMs":' elapsed ',"phaseElapsedMs":' phaseElapsed ',"phaseBudgetMs":' budget '}'
}

; ------------------------- Device logic ------------------------------
FindAllAudioDevices() {
    global devices
    devices := []
    diagnostic := DiagnosticNewStats("authenticated"), diagnosticRows := [], started := A_TickCount
    searchParams := Buffer(40, 0)
    NumPut("uint", 40, searchParams, 0)
    NumPut("uint", 1, searchParams, 4)

    deviceInfo := Buffer(560, 0)
    NumPut("uint", 560, deviceInfo, 0)

    DllCall("SetLastError", "uint", 0)
    searchHandle := DllCall("Bthprops.cpl\BluetoothFindFirstDevice", "ptr", searchParams, "ptr", deviceInfo, "ptr")
    if !searchHandle {
        diagnostic.error := A_LastError
        diagnostic.status := diagnostic.error = 259 ? "no_match" : "api_error"
        diagnostic.elapsedMs := A_TickCount - started
        try DiagnosticObserveDiscovery(diagnostic, diagnosticRows)
        return
    }
    try {
    loop {
        cod := NumGet(deviceInfo, 16, "uint")
        try DiagnosticTrackRow(diagnostic, diagnosticRows, deviceInfo)
        catch
            diagnostic.status := "diagnostic_error"
        if IsAudioCandidate(cod, StrGet(deviceInfo.Ptr + 64, "UTF-16")) {
            info := Buffer(560)
            DllCall("RtlMoveMemory", "ptr", info, "ptr", deviceInfo, "ptr", 560)
            infoCode := DllCall("Bthprops.cpl\BluetoothGetDeviceInfo", "ptr", 0, "ptr", info, "uint")
            diagnostic.refreshErrors += infoCode != 0
            if infoCode != 0
                diagnostic.refreshError := infoCode
            devices.Push({
                id: Format("{:012X}", NumGet(info, 8, "uint64")),
                name: StrGet(info.Ptr + 64, "UTF-16"),
                info: info,
                connected: NumGet(info, 20, "uint") != 0   ; Windows 填的是位标志(实测32)，非零即已连接
            })
        }
        DllCall("SetLastError", "uint", 0)
        if !DllCall("Bthprops.cpl\BluetoothFindNextDevice", "ptr", searchHandle, "ptr", deviceInfo) {
            diagnostic.nextError := A_LastError
            if diagnostic.nextError != 259
                diagnostic.status := "partial"
            break
        }
    }
    } finally DllCall("Bthprops.cpl\BluetoothFindDeviceClose", "ptr", searchHandle)
    diagnostic.elapsedMs := A_TickCount - started
    try DiagnosticObserveDiscovery(diagnostic, diagnosticRows)
}

; Explicit user recovery, scoped to this device. Never reconnect on a passive poll.
StartReconnect(name) {
    global busy, deviceOps, actionEpoch
    if busy || DeviceProgressJson(name) != "null"
        return "busy"
    result := DoAction(name, "disconnect", false, true)
    if result = "ok"
        LogMsg("manual reconnect started address=" name)
    return result
}

ContinueReconnect(name, gen, epoch) {
    global deviceOps, actionEpoch, petVisible, petOpName, petOpGen, petOpAction
    if (!OpCurrent(name, gen) || actionEpoch != epoch
        || !deviceOps[name].HasOwnProp("reconnecting") || !deviceOps[name].reconnecting
        || !deviceOps[name].HasOwnProp("downVerifiedAt"))
        return
    ; The pet can finish the confirmed removal while the normal reconnect
    ; submits immediately. The main window still reports a single reconnect.
    if IsSet(petVisible) && petVisible && petOpName = name && petOpGen = gen && petOpAction = "disconnect"
        PetFinish("off", "已确认断开，正在重新连接")
    result := DoAction(name, "connect", false, true)
    if result = "ok" {
        LogMsg("manual reconnect connection submitted address=" name)
    } else {
        if OpCurrent(name, gen) {
            deviceOps[name].reconnecting := false
            SetOpState(name, gen, "service_failed")
        }
        LogMsg("manual reconnect connection not submitted result=" result, "WARN")
        PushEvent("toast", JsonStr("重新连接未能启动；请等当前操作结束后重试"))
    }
}

DoAction(name, action, fromBatch := false, reconnecting := false) {
    global busy, actionEpoch, deviceOps, pendingRetryDisconnect
    if (action != "connect" && action != "disconnect")
        return "invalid"
    if busy {
        ; Rejected clicks must not invalidate the accepted worker's epoch.
        if (action = "disconnect" && deviceOps.Has(name)
            && deviceOps[name].state = "link_retrying" && !IsObject(pendingRetryDisconnect)) {
            actionEpoch++
            SetOpState(name, deviceOps[name].gen, "retry_cancelled")
            pendingRetryDisconnect := {name: name, epoch: actionEpoch, started: A_TickCount, scheduled: false}
            LogMsg("KS retry cancellation queued same-target disconnect: '" name "'")
            try PetSchedule("cancelling", name, deviceOps[name].gen)
            catch as e
                LogMsg("pet queued display failed: " e.Message, "WARN")
            return "ok"
        }
        return "busy"
    }
    FindAllAudioDevices()
    dev := FindDevByName(name)
    if !dev
        return "notfound"
    name := DeviceKey(dev)
    cancelling := action = "disconnect" && !fromBatch && !reconnecting && deviceOps.Has(name)
        && deviceOps[name].action = "connect"
        && (deviceOps[name].state = "retry_cancelled" || DeviceProgressJson(name) != "null")
    actionEpoch++
    pendingRetryDisconnect := 0
    ; Any accepted newer action revokes an older reconnect continuation.
    for key, op in deviceOps
        if op.HasOwnProp("reconnecting")
            op.reconnecting := false
    ; A newer user action supersedes only prior connect verifiers. Otherwise
    ; their timers stop on the epoch while stale progress remains forever.
    for key, op in deviceOps
        if (op.action = "connect" && key != name
            && (op.state = "connect" || op.state = "link_pending" || op.state = "link_up"
                || op.state = "audio_pending" || op.state = "link_retry_wait" || op.state = "link_retrying"))
            SetOpState(key, op.gen, "superseded")
    busy := true
    gen := BeginDeviceOp(name, action)
    if reconnecting {
        deviceOps[name].reconnecting := true
        deviceOps[name].reconnectEpoch := actionEpoch
    }
    try {
        SetTrayLoading(true)
        deviceOps[name].address := Format("{:012X}", NumGet(dev.info, 8, "uint64"))
        deviceOps[name].micRequested := SettingRead("auto_mic_switch", "0") = "1"
        deviceOps[name].preferHfp := action = "connect" && !deviceOps[name].micRequested && dev.HasOwnProp("name") && InStr(StrLower(dev.name), "airpods") != 0
        deviceOps[name].stereoCall := action = "connect" && deviceOps[name].micRequested && SettingRead("wpods_stereo_mic", "0") = "1"
        deviceOps[name].micRestore := action = "connect" && !deviceOps[name].stereoCall && deviceOps[name].micRequested && SettingRead("mic_restore_pending", "0") = "1"
        if (deviceOps[name].micRestore && !SettingWrite("mic_restore_pending", "0"))
            throw Error("Cannot persist one-time microphone migration receipt")
        payload := '{"address":' JsonStr(deviceOps[name].address) ',"action":' JsonStr(action) ',"mic":' (deviceOps[name].micRequested && !deviceOps[name].stereoCall ? "true" : "false") ',"micRestore":' (deviceOps[name].micRestore ? "true" : "false") ',"preferHfp":' (deviceOps[name].preferHfp ? "true" : "false") '}'
        if !StartBackgroundJob("bluetooth", payload, (result, job) => FinishBluetoothAction(name, action, gen, result), 30000)
            throw Error("Bluetooth worker launch failed")
        try {
            if cancelling
                PetSchedule("cancelling", name, gen)
            else
                PetSchedule(action = "connect" ? "connecting" : "disconnecting", name, gen, fromBatch)
        }
        catch as e
            LogMsg("pet display failed: " e.Message, "WARN")
        return "ok"
    } catch as e {
        if deviceOps[name].micRestore
            SettingWrite("mic_restore_pending", "1")
        busy := false
        SetTrayLoading(false)
        SetOpState(name, gen, "service_failed")
        LogMsg("DoAction failed: " e.Message, "ERROR")
        return "fail"
    }
}




StartLinkVerify(name, gen) {
    SetOpState(name, gen, "link_pending")
    LinkVerifyTick(name, 8, gen)
}

LinkVerifyTick(name, left, gen) {
    global deviceOps, actionEpoch
    if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != actionEpoch || deviceOps[name].state = "retry_cancelled")
        return
    linkState := GetLinkState(name)
    if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != actionEpoch || deviceOps[name].state = "retry_cancelled")
        return
    if (left = 8 || left = 1 || linkState = 1)
        DiagnosticLinkObservation(name, deviceOps[name], linkState, left)
    if (!CanRoute(name, gen) || deviceOps[name].retryEpoch != actionEpoch || deviceOps[name].state = "retry_cancelled")
        return
    if linkState = 1 {
        SetOpState(name, gen, "link_up")
        LogMsg("link verified (audio still pending): '" name "'")
        PushEvent("linkok", JsonStr(name))
        SetOpState(name, gen, "audio_pending")
        AudioVerifyTick(name, deviceOps[name].connectStrategy = "hfp-link" ? 19 : 9, gen)
        return
    }
    if (left <= 1) {
        if (linkState = 0 && ScheduleKsConnectRetry(name, gen, "link"))
            return
        SetOpState(name, gen, "link_failed")
        LogMsg((linkState = -1 ? "link query unavailable" : "link not verified") " before deadline: '" name "'", "WARN")
        PushEvent("linkfail", JsonStr(name))
        return
    }
    SetTimer(() => LinkVerifyTick(name, left - 1, gen), -1200)
}

; One bounded delayed KS retry after a successful submission whose link did
; not materialize. This timer never blocks the GUI or switches backends.
ScheduleKsConnectRetry(name, gen, reason) {
    global deviceOps, actionEpoch
    if !CanRoute(name, gen)
        return false
    op := deviceOps[name]
    if (op.backend != "ks" || op.retryCount != 0 || op.retryEpoch != actionEpoch || !RegExMatch(op.address, "i)^[0-9a-f]{12}$"))
        return false
    op.retryCount := 1
    op.retryEpoch := actionEpoch
    op.retryReason := reason
    SetOpState(name, gen, "link_retry_wait")
    LogMsg("KS " reason " not verified; one same-target reconnect scheduled after 15 seconds: '" name "'", "WARN")
    PushEvent("toast", JsonStr((reason = "audio" ? "耳机播放端点暂未就绪" : "耳机链路暂未建立") "；15 秒后仅对这副耳机重试一次，新操作会取消重试"))
    SetTimer(() => TryKsConnectRetry(name, gen, op.retryEpoch), -15000)
    return true
}

TryKsConnectRetry(name, gen, epoch) {
    global deviceOps, actionEpoch, busy
    if (!CanRoute(name, gen) || actionEpoch != epoch || deviceOps[name].state != "link_retry_wait")
        return
    linkState := GetLinkState(name)
    if (!CanRoute(name, gen) || actionEpoch != epoch || deviceOps[name].state != "link_retry_wait")
        return
    if linkState = -1 {
        SetOpState(name, gen, "link_failed")
        LogMsg("KS retry skipped because Bluetooth link query is unavailable: '" name "'", "WARN")
        PushEvent("linkfail", JsonStr(name))
        return
    }
    if (linkState = 1 && (deviceOps[name].retryReason = "link" || AudioEndpointIdActive(deviceOps[name].renderId, 0))) {
        LogMsg("KS link recovered or playback endpoint active during retry wait; verify without second request: '" name "'")
        LinkVerifyTick(name, 1, gen)
        return
    }
    if busy {
        SetOpState(name, gen, "link_failed")
        LogMsg("KS retry skipped: another operation is busy", "WARN")
        PushEvent("linkfail", JsonStr(name))
        return
    }
    op := deviceOps[name]
    busy := true
    SetOpState(name, gen, "link_retrying")
    SetTrayLoading(true)
    ; Use the other compatible route after a failed HFP bootstrap; never
    ; auto-route microphone or send more than the existing one retry.
    preferHfp := linkState = 0 && op.preferHfp && op.connectStrategy != "hfp-link"
    payload := '{"address":' JsonStr(op.address) ',"action":"connect","mic":' (op.micRequested && !op.stereoCall ? "true" : "false") ',"preferHfp":' (preferHfp ? "true" : "false") '}'
    if !StartBackgroundJob("bluetooth", payload, (result, job) => FinishKsConnectRetry(name, gen, epoch, result), 30000) {
        busy := false
        SetTrayLoading(false)
        SetOpState(name, gen, "service_failed")
        PushEvent("linkfail", JsonStr(name))
        PushEvent("toast", JsonStr("耳机重试任务启动失败，请查看日志"))
    }
}

FinishKsConnectRetry(name, gen, epoch, result) {
    global actionEpoch, deviceOps, busy
    if (!CanRoute(name, gen) || actionEpoch != epoch || deviceOps[name].state != "link_retrying") {
        busy := false
        SetTrayLoading(false)
        DrainRetryDisconnect()
        return
    }
    try FinishBluetoothAction(name, "connect", gen, result)
    finally DrainRetryDisconnect()
}

DrainRetryDisconnect() {
    global pendingRetryDisconnect, actionEpoch
    if !IsObject(pendingRetryDisconnect)
        return
    queued := pendingRetryDisconnect
    if (queued.epoch = actionEpoch && !queued.scheduled) {
        queued.scheduled := true
        SetTimer(() => RunQueuedRetryDisconnect(queued.name, queued.epoch), -1)
    }
}

RunQueuedRetryDisconnect(name, epoch) {
    global actionEpoch, pendingRetryDisconnect
    if (IsObject(pendingRetryDisconnect) && pendingRetryDisconnect.name = name
        && pendingRetryDisconnect.epoch = epoch)
        pendingRetryDisconnect := 0
    if actionEpoch != epoch
        return
    if DoAction(name, "disconnect") != "ok" {
        PushEvent("downfail", JsonStr(name))
        PushEvent("toast", JsonStr("取消连接后的断开请求未能启动，请查看日志"))
    }
}

StartDownVerify(name, gen) {
    ; One KS disconnect can be accepted well before Windows drops the control link.
    ; A same-clock trace observed ACTIVE->UNPLUGGED->link down over ~25 s.
    ; Wait up to 30 s before calling it a failure; submit no extra request.
    SetOpState(name, gen, "down_pending")
    DownVerifyTick(name, 26, gen)
}

DownVerifyTick(name, left, gen) {
    global deviceOps, actionEpoch
    if !OpCurrent(name, gen)
        return
    ; An enum/API failure is unknown, not proof that the link went down.
    if (GetLinkState(name) = 0 && TargetEndpointsInactive(deviceOps[name].targetEndpoints)) {
        if !OpCurrent(name, gen)
            return
        deviceOps[name].downVerifiedAt := A_TickCount
        LogMsg("link down verified: '" name "'")
        if (deviceOps[name].HasOwnProp("reconnecting") && deviceOps[name].reconnecting
            && deviceOps[name].reconnectEpoch = actionEpoch) {
            ; Keep down_pending until the next turn: no intermediate success event.
            epoch := deviceOps[name].reconnectEpoch
            SetTimer(() => ContinueReconnect(name, gen, epoch), -1)
            return
        }
        SetOpState(name, gen, "disconnected")
        PushEvent("linkdown", JsonStr(name))
        return
    }
    if (left <= 1) {
        SetOpState(name, gen, "disconnect_failed")
        LogMsg("link still up after disconnect deadline: '" name "'", "WARN")
        PushEvent("downfail", JsonStr(name))
        return
    }
    SetTimer(() => DownVerifyTick(name, left - 1, gen), -1200)
}

; Exact IDs returned by the same ContainerId-bound worker. Enumeration errors
; and missing IDs are unknown, never confirmation that the endpoint is inactive.
TargetEndpointsInactive(spec, backend?) {
    if spec = ""
        return false
    try {
        api := IsSet(backend) ? backend : CoreAudioBackend()
        states := [Map(), Map()]
        loop 2 {
            flow := A_Index - 1
            for row in api.Endpoints(flow, 15)
                states[flow + 1][StrLower(row.id)] := row.state
        }
        for token in StrSplit(spec, ";") {
            parts := StrSplit(token, "|")
            if parts.Length != 2 || (parts[1] != "0" && parts[1] != "1")
                return false
            flow := Integer(parts[1])
            if !ValidEndpointId(parts[2], flow)
                return false
            id := StrLower(parts[2])
            if !states[flow + 1].Has(id) || states[flow + 1][id] = 1
                return false
        }
        return true
    } catch {
        return false
    }
}

; Whole-radio reset and Bluetooth service fallback remain removed.

IsLinkUp(name) {
    return GetLinkState(name) = 1
}

; 1 = confirmed connected, 0 = confirmed disconnected, -1 = unavailable.
GetLinkState(name) {
    searchParams := Buffer(40, 0)
    NumPut("uint", 40, searchParams, 0)
    NumPut("uint", 1, searchParams, 4)
    deviceInfo := Buffer(560, 0)
    NumPut("uint", 560, deviceInfo, 0)
    handle := DllCall("Bthprops.cpl\BluetoothFindFirstDevice", "ptr", searchParams, "ptr", deviceInfo, "ptr")
    if !handle
        return -1
    state := -1
    loop {
        if (Format("{:012X}", NumGet(deviceInfo, 8, "uint64")) = name || StrGet(deviceInfo.Ptr + 64, "UTF-16") = name) {
            code := DllCall("Bthprops.cpl\BluetoothGetDeviceInfo", "ptr", 0, "ptr", deviceInfo, "uint")
            if code = 0
                state := NumGet(deviceInfo, 20, "uint") != 0 ? 1 : 0
            break
        }
        if !DllCall("Bthprops.cpl\BluetoothFindNextDevice", "ptr", handle, "ptr", deviceInfo)
            break
    }
    DllCall("Bthprops.cpl\BluetoothFindDeviceClose", "ptr", handle)
    return state
}

FindDevByName(name) {
    global devices
    found := 0
    for dev in devices {
        if (DeviceKey(dev) = name || dev.name = name) {
            if found {
                LogMsg("ambiguous Bluetooth device name; action skipped", "WARN")
                return 0
            }
            found := dev
        }
    }
    return found
}


RemoveDevice(name) {
    global devices
    dev := FindDevByName(name)
    if !dev
        return "notfound"
    addr := Buffer(8)
    NumPut("uint64", NumGet(dev.info, 8, "uint64"), addr, 0)
    hr := DllCall("Bthprops.cpl\BluetoothRemoveDevice", "ptr", addr, "uint")
    return (hr = 0) ? "ok" : "fail:0x" Format("{:08X}", hr)
}

; ------------------------- Update system ------------------------------
CheckUpdate(manual := false) {
    global APP_VERSION, updateCheckBusy
    if IsSet(updateCheckBusy) && updateCheckBusy
        return
    updateCheckBusy := true
    if !ShouldCheckUpdate(manual) {
        updateCheckBusy := false
        return
    }
    if !StartBackgroundJob("checkupdate", '{"version":' JsonStr(APP_VERSION) '}', (result, job) => OnUpdateCheck(result, manual), 30000)
        updateCheckBusy := false
}

ShouldCheckUpdate(manual := false, today := "") {
    global SETTINGS_PATH, APP_VERSION
    static lastAttempt := ""
    if manual
        return true
    if today = ""
        today := FormatTime(DateAdd(A_NowUTC, 8, "hours"), "yyyy-MM-dd")
    key := today "|" APP_VERSION
    if lastAttempt = key
        return false
    persisted := ""
    try persisted := IniRead(SETTINGS_PATH, "Updates", "lastAttempt", "")
    if persisted = key {
        lastAttempt := key
        return false
    }
    lastAttempt := key
    try IniWrite(key, SETTINGS_PATH, "Updates", "lastAttempt")
    return true
}


ExtractJsonString(json, key) {
    needle := '"' key '":"'
    pos := InStr(json, needle)
    if !pos
        return ""
    start := pos + StrLen(needle)
    end := InStr(json, '"', true, start)
    return SubStr(json, start, end - start)
}

CompareVersions(a, b) {
    pa := StrSplit(a, "."), pb := StrSplit(b, ".")
    n := Max(pa.Length, pb.Length)
    loop n {
        x := (A_Index <= pa.Length) ? pa[A_Index] + 0 : 0
        y := (A_Index <= pb.Length) ? pb[A_Index] + 0 : 0
        if (x < y)
            return -1
        if (x > y)
            return 1
    }
    return 0
}

; returns "ok" or error text; restart is deferred so JS can render the result
DoUpdate(id) {
    global updateBusy, APP_VERSION
    if updateBusy {
        Reply(id, JsonStr("更新任务正在进行"))
        return
    }
    if !A_IsCompiled {
        Reply(id, JsonStr("开发模式请使用构建部署脚本"))
        return
    }
    updateBusy := true
    if !StartBackgroundJob("stageupdate", '{"version":' JsonStr(APP_VERSION) '}', (result, job) => FinishUpdateStage(id, result, job), 120000) {
        updateBusy := false
        Reply(id, JsonStr("更新任务启动失败"))
    }
}


; ------------------------- Helpers (upstream core) -------------------
AtomicWriteText(path, text) {
    temp := path "." DllCall("GetCurrentProcessId") "." A_TickCount ".tmp"
    try {
        file := FileOpen(temp, "w", "UTF-8-RAW")
        file.Write(text)
        file.Close()
        if !DllCall("MoveFileExW", "wstr", temp, "wstr", path, "uint", 9)
            throw OSError()
        return true
    } catch as e {
        LogMsg("atomic write failed: " e.Message, "ERROR")
        return false
    } finally {
        if FileExist(temp)
            try FileDelete(temp)
    }
}

StateProbeCurrent(name, op, renderId) {
    global deviceOps, routeOwner
    return deviceOps.Has(name) && deviceOps[name] = op && op.gen = routeOwner && op.renderId = renderId
}

DeviceAudioState(name, connected) {
    global deviceOps, routeOwner
    if !deviceOps.Has(name)
        return "unknown"
    if !connected {
        ; A missing control link during a bounded connect/disconnect operation
        ; is not its terminal result. Let the verifier finish the same target.
        if (DeviceProgressJson(name) != "null")
            return deviceOps[name].state
        ; A down verifier may fail because an exact audio endpoint remains
        ; active even after the Bluetooth control link disappears.
        if (deviceOps[name].state = "disconnect_failed" || deviceOps[name].state = "link_failed"
            || deviceOps[name].state = "service_failed")
            return deviceOps[name].state
        SetOpState(name, deviceOps[name].gen, "disconnected")
        return "disconnected"
    }
    if (deviceOps[name].state = "ready" && deviceOps[name].gen != routeOwner)
        return "unknown"
    ; A native Windows connection can recover after an earlier terminal failure.
    ; Keep link and route truth separate; expose explicit retry without automatic routing.
    if (deviceOps[name].state = "disconnected" || deviceOps[name].state = "link_failed"
        || (deviceOps[name].action = "connect" && deviceOps[name].state = "service_failed")) {
        op := deviceOps[name]
        if (op.action = "disconnect" && op.HasOwnProp("downVerifiedAt")) {
            age := Max(0, A_TickCount - op.downVerifiedAt)
            op.DeleteProp("downVerifiedAt")
            LogMsg("link reappeared after verified disconnect address=" name " ageMs=" age " origin=unverified", "WARN")
            PushEvent("linkreappeared", JsonStr(name))
        }
        SetOpState(name, op.gen, "unknown")
        return "unknown"
    }
    ; Windows may finish activating the exact stereo route after the bounded
    ; request deadline. Recognize that recovery without another KS request or
    ; changing a newer default-output choice.
    op := deviceOps[name]
    renderId := op.renderId
    ; Voice apps may switch A2DP/HFP while using this exact microphone. The
    ; passive watchdog must not open a render stream during that transition.
    if (op.captureId != "" && op.gen = routeOwner
        && (op.state = "ready" || op.state = "audio_failed" || op.state = "playback_unavailable" || op.state = "playback_unverified")) {
        captureUse := AudioCaptureUse(op.captureId)
        if !StateProbeCurrent(name, op, renderId)
            return "unknown"
        if !op.HasOwnProp("captureUseState") || op.captureUseState != captureUse {
            op.captureUseState := captureUse
            LogMsg("voice capture state=" captureUse " playbackProbe=" (captureUse = 0 ? "allowed" : "deferred"))
        }
        if captureUse != 0
            return captureUse = 1 ? (op.stereoCall ? "stereo_call_active" : "call_active") : "call_unverified"
    }
    if (op.state = "audio_failed" && op.gen = routeOwner
        && ValidEndpointId(renderId, 0) && AudioRouteMatchesId(renderId)) {
        if !StateProbeCurrent(name, op, renderId)
            return "unknown"
        probe := ProbeDeviceRender(name, op.gen)
        if !StateProbeCurrent(name, op, renderId)
            return "unknown"
        if (probe.status = "supported") {
            SetOpState(name, op.gen, "ready")
            LogMsg("late shared playback precheck passed address=" name "; actual sound not listened to")
            PushEvent("audiook", JsonStr(name))
        } else {
            state := probe.status = "unsupported" ? "playback_unavailable" : "playback_unverified"
            if (op.state != state)
                LogMsg("playback precheck failed address=" name " status=" state " reason=" probe.reason, "WARN")
            SetOpState(name, op.gen, state)
        }
    }
    if ((op.state = "playback_unavailable" || op.state = "playback_unverified")
        && op.gen = routeOwner && ValidEndpointId(renderId, 0)) {
        ; Preflight may have left the user's speaker as default. Reprobe only
        ; the exact target; never auto-route or announce audiook from here.
        probe := ProbeDeviceRender(name, op.gen)
        if !StateProbeCurrent(name, op, renderId)
            return "unknown"
        state := probe.status = "unsupported" ? "playback_unavailable" : "playback_unverified"
        if (op.state != state)
            LogMsg("playback recheck address=" name " status=" state " reason=" probe.reason "; user action required to route", "WARN")
        SetOpState(name, op.gen, state)
    }
    if (op.state = "ready") {
        observation := AudioRouteObservation(renderId)
        if !StateProbeCurrent(name, op, renderId)
            return "unknown"
        summary := "reason=" observation.reason " endpointState=" observation.state " defaultRoleMask=" observation.matchedRoles " failedRole=" observation.failedRole
        if !op.HasOwnProp("routeObservation") || op.routeObservation != summary {
            op.routeObservation := summary
            if !observation.matches
                LogMsg("route observation target=" name " " summary, "WARN")
        }
        if observation.reason = "query_failed"
            return "unknown"
        if !observation.matches {
            SetOpState(name, op.gen, "audio_lost")
            op.probeAt := -1, op.probeId := ""
        }
        ; Passive ready monitoring performs readback only, never opens a render stream.

    }
    return deviceOps[name].state
}


DeviceKey(dev) {
    return dev.HasOwnProp("id") ? dev.id : dev.name
}
DeviceLabel(key) {
    global devices
    dev := FindDevByName(key)
    if !dev
        return key
    matches := 0
    for candidate in devices
        if candidate.name = dev.name
            matches++
    return matches = 1 ? dev.name : "" ; fail closed until unique endpoint identity
}

FinishBluetoothAction(name, action, gen, result) {
    global busy, deviceOps
    detail := ""
    for field in ["backend", "connectStrategy", "container", "renderId", "captureId", "requested", "error", "ksTrace", "targetEndpoints", "linkState", "micRepair"]
        if result.Has(field)
            detail .= " " field "=" result[field]
    status := result.Get("status", "fail")
    LogMsg("bluetooth worker " action " address=" name " status=" status detail)
    try {
        if !OpCurrent(name, gen)
            return
        if (action = "connect" && deviceOps[name].micRestore) {
            repair := result.Get("micRepair", "unknown")
            if ((repair != "present" && repair != "restored" && repair != "already-enabled") || !ValidEndpointId(result.Get("captureId", ""), 1)) {
                if !MicPreferenceSet("0")
                    LogMsg("mic migration failed and preference rollback could not be saved", "ERROR")
                LogMsg("mic migration incomplete for exact target: " repair " '" name "'", "WARN")
                PushEvent("toast", JsonStr("耳机麦克风恢复未完成，已恢复原设置；播放连接将单独核实"))
            }
        }
        valid := status = "ok" && result.Get("backend", "") = "ks"
        valid := valid && RegExMatch(result.Get("container", ""), "i)^\{?[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\}?$")
        valid := valid && RegExMatch(result.Get("requested", "") "", "^\d+$")
        if (action = "connect")
            valid := valid && ValidEndpointId(result.Get("renderId", ""), 0)
        else
            valid := valid && result.Get("targetEndpoints", "") != ""
        if valid {
            deviceOps[name].backend := result["backend"]
            deviceOps[name].connectStrategy := result.Get("connectStrategy", "stereo")
            deviceOps[name].container := result["container"]
            deviceOps[name].renderId := result.Get("renderId", "")
            captureId := result.Get("captureId", "")
            ; The call probe must watch the same A2DP capture endpoint as the route switch.
            if action = "connect" && deviceOps[name].stereoCall
                captureId := ResolveWPodsStereoCapture(deviceOps[name].address)
            if !OpCurrent(name, gen)
                return
            deviceOps[name].captureId := ValidEndpointId(captureId, 1) ? captureId : ""
            deviceOps[name].targetEndpoints := result.Get("targetEndpoints", "")
            if action = "connect"
                StartLinkVerify(name, gen)
            else
                StartDownVerify(name, gen)
        } else {
            SetOpState(name, gen, "service_failed")
            reason := status = "ok" ? "蓝牙操作结果缺少可信的设备或音频端点信息" : result.Get("error", "蓝牙操作未完成")
            if (Trim(reason) = "")
                reason := "蓝牙操作未完成"
            PushEvent(action = "connect" ? "linkfail" : "downfail", JsonStr(name))
            PushEvent("toast", JsonStr("耳机" (action = "connect" ? "连接" : "断开") "失败：" SubStr(reason, 1, 160)))
        }
    } finally {
        busy := false
        SetTrayLoading(false)
    }
}

ValidEndpointId(id, flow) {
    return RegExMatch(id, "i)^\{0\.0\." flow "\.\d{8}\}\.\{[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\}$")
}
DisconnectQueue(queue, ticket := 0) {
    global busy, petBatchTicket
    if ticket && ticket != petBatchTicket
        return
    if !queue.Length
        return
    if !busy {
        name := queue.RemoveAt(1)
        if DoAction(name, "disconnect", true) != "ok" {
            PetBatchFail(name)
            PushEvent("downfail", JsonStr(name))
        }
    }
    if queue.Length
        SetTimer(() => DisconnectQueue(queue, ticket), -200)
}

DaysSince(stamp) {
    try {
        if RegExMatch(stamp, "^\d{14}$")
            return Max(0, DateDiff(A_Now, stamp, "days"))
    }
    return 999
}

ValidBridgeArgs(cmd, parts) {
    counts := Map("list",0,"statuspoll",0,"getversion",0,"openagent",1,"updateagent",1,"closeagent",0,"connect",1,"disconnect",1,"reconnect",1,"remove",1,"add",0,"opensound",0,"windowshape",1,"advancedstatus",0,"openadvanced",0,"winmin",0,"winclose",0,"openrelease",0,"openrepo",0,"stardone",0,"windrag",0,"winresize",0,"doupdate",0,"getautostart",0,"setautostart",1,"getmicswitch",0,"setmicswitch",1,"getmicmode",0,"setmicmode",1,"getwpodsstatus",0,"openwpodsguide",0,"openwpodsdownload",0,"usbipavailable",0,"usbipsetup",0,"wpodssetup",0,"wpodssetupcancel",0,"getwpodsstereomic",0,"setwpodsstereomic",1,"getrescue",0,"setrescue",1,"sendfeedback",1,"sendissue",4,"getfblogs",0,"getfbwebhook",0,"openurl",1,"jserror",1)
    argc := parts.Length - 2
    if (argc = 1 && parts[3] = "")
        argc := 0
    if cmd = "usbipstatus" || cmd = "radiomenustatus" || cmd = "radiomenu" || cmd = "radioworker" || cmd = "stopembeddedradio" || cmd = "confirmradiorecovery"
        return argc = 0
    if cmd = "startembeddedradio"
        return argc = 1 && RegExMatch(parts[3], "\A[0-9A-F]{12}\z") != 0
    if cmd = "setprio" {
        if (argc > 128)
            return false
        for i, part in parts
            if (i > 2 && (StrLen(part) > 256 || RegExMatch(part, "[\x00-\x1F]")))
                return false
        return true
    }
    if (!counts.Has(cmd) || argc != counts[cmd])
        return false
    if cmd = "windowshape"
        return parts[3] = "closed" || parts[3] = "open" || parts[3] = "modal"
            || RegExMatch(parts[3], "^lid(?:0|[1-9][0-9]?|10[0-8])$")
    if cmd = "setmicmode"
        return parts[3] = "computer" || parts[3] = "airpods" || parts[3] = "stereo"
    if (cmd = "setautostart" || cmd = "setmicswitch" || cmd = "setwpodsstereomic" || cmd = "setrescue")
        return parts[3] = "0" || parts[3] = "1"
    if (cmd = "connect" || cmd = "disconnect" || cmd = "reconnect" || cmd = "remove")
        return RegExMatch(parts[3], "^[0-9A-F]{12}$") != 0
    if (cmd = "openagent" || cmd = "updateagent")
        return StrLen(parts[3]) <= 6000
    if (cmd = "sendfeedback")
        return StrLen(parts[3]) <= 1000
    if (cmd = "sendissue")
        return StrLen(parts[3]) <= 500 && StrLen(parts[4]) <= 500 && RegExMatch(parts[5], "^0[01]$") && StrLen(parts[6]) <= 60
    return true
}

OpenApprovedUrl(url) {
    if url != "https://github.com/FPNDev/wpods" && url != "https://github.com/FPNDev/wpods/releases/tag/v0.4.4" && !RegExMatch(url, "^https://github\.com/lyzbcy/AirPods-Windows(?:[/#?][^\s\x00-\x20\x22<>]*)?$")
        return false
    try {
        Run(url)
        return true
    } catch {
        return false
    }
}

ToggleDiagnosticLogging(*) {
    global LOG_VERBOSE, SETTINGS_PATH
    next := !LOG_VERBOSE
    try IniWrite(next ? "1" : "0", SETTINGS_PATH, "Diagnostics", "detailed")
    catch {
        LogMsg("diagnostic preference save failed", "ERROR")
        return
    }
    LOG_VERBOSE := next
    A_TrayMenu.ToggleCheck("详细排障日志")
    LogMsg("diagnostic mode changed")
    LogMsg("diagnostic mode enabled", "DEBUG")
}

OnUpdateCheck(result, manual) {
    global updateCheckBusy, SETTINGS_PATH
    updateCheckBusy := false
    if result["status"] = "available" || result["status"] = "current"
        try IniWrite(FormatTime(DateAdd(A_NowUTC, 8, "hours"), "yyyy-MM-dd"), SETTINGS_PATH, "Updates", "lastSuccess")
    if result["status"] = "available"
        PushEvent("update", '{"ver":' JsonStr(result["version"]) ',"url":""}')
    else if manual
        PushEvent("toast", JsonStr(result["status"] = "current" ? "当前已是最新版本" : "更新检查未完成：发布包需提供可验证摘要"))
}

FinishUpdateStage(id, result, job) {
    global updateBusy, appRoot
    try {
        if result["status"] != "ready" {
            Reply(id, JsonStr("更新校验未完成，原程序保持不变"))
            return
        }
        token := Format("{:032X}", A_TickCount * 100000 + DllCall("GetCurrentProcessId"))
        request := job.dir "\swap.json"
        payload := '{"directory":' JsonStr(A_ScriptDir) ',"oldPid":' DllCall("GetCurrentProcessId") ',"token":' JsonStr(token) ',"candidate":' JsonStr(result["candidate"]) ',"version":' JsonStr(result["version"]) ',"hash":' JsonStr(result["hash"]) '}'
        FileAppend(payload, request, "UTF-8-RAW")
        Run('"' A_WinDir '\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' appRoot '\update-swap.ps1" -Request "' request '"',, "Hide")
        job.keep := true
        Reply(id, JsonStr("ok"))
        SetTimer(() => ExitApp(), -1200)
    } catch as e {
        LogMsg("update handoff failed: " e.Message, "ERROR")
        Reply(id, JsonStr("更新交接失败，原程序保持不变"))
    } finally updateBusy := false
}

MarkUpdateHealthy(core, args) {
    global APP_VERSION
    if (!args.IsSuccess || A_Args.Length != 2 || A_Args[1] != "/update-health" || !RegExMatch(A_Args[2], "^[0-9A-Fa-f]{32}$"))
        return
    AtomicWriteText(A_ScriptDir "\update-health-" A_Args[2] ".ready", APP_VERSION)
}

SendFeedbackAsync(id, text) {
    global APP_VERSION
    webhook := FbWebhook()
    if webhook = "" {
        Reply(id, JsonStr("notconfigured"))
        return
    }
    content := "AirPodsBuddy v" APP_VERSION " 意见反馈`n" text
    payload := '{"webhook":' JsonStr(webhook) ',"payload":{"msgtype":"markdown","markdown":{"content":' JsonStr(content) '}}}'
    SendFeedbackJob(id, "feedback", payload)
}
SendIssueAsync(id, types, note, flags, contact) {
    global feedbackBusy
    if feedbackBusy {
        Reply(id, JsonStr("busy"))
        return
    }
    webhook := FbWebhook()
    if webhook = "" {
        Reply(id, JsonStr("notconfigured"))
        return
    }
    wantFile := SubStr(flags, 2, 1) = "1"
    diagnostic := wantFile ? DiagnosticCollectFeedback() : ""
    content := "问题反馈：" types "`n" note "`n联系方式：" contact
    if wantFile
        content .= "`n" TruncateUtf8(GatherLogTail(diagnostic), 2200)
    logPath := wantFile ? BuildIssueLogFile(diagnostic) : ""
    payload := '{"webhook":' JsonStr(webhook) ',"payload":{"msgtype":"markdown","markdown":{"content":' JsonStr(content) '}},"wantFile":' (wantFile ? 'true' : 'false') ',"logPath":' JsonStr(logPath) '}'
    SendFeedbackJob(id, "issue", payload, logPath)
}
SendFeedbackJob(id, kind, payload, logPath := "") {
    global feedbackBusy
    if feedbackBusy {
        Reply(id, JsonStr("busy"))
        return
    }
    feedbackBusy := true
    if !StartBackgroundJob(kind, payload, (result, job) => FinishFeedback(id, result, logPath), 55000) {
        feedbackBusy := false
        if logPath != ""
            try FileDelete(logPath)
        Reply(id, JsonStr("net"))
    }
}
FinishFeedback(id, result, logPath) {
    global feedbackBusy
    try Reply(id, JsonStr(result["status"]))
    finally {
        feedbackBusy := false
        if logPath != ""
            try FileDelete(logPath)
    }
}

CleanManagedTemp() {
    cutoff := DateAdd(A_Now, -7, "days")
    for kind in ["AirPodsBuddy_app", "AirPodsBuddy_jobs"] {
        root := A_Temp "\" kind "\"
        loop files root "*", "D" {
            name := A_LoopFileName
            pid := ManagedTempPid(kind, name)
            if (pid > 0 && A_LoopFileTimeModified < cutoff && !ProcessExist(pid)) {
                path := A_LoopFileFullPath
                if SubStr(path, 1, StrLen(root)) = root
                    try DirDelete(path, true)
            }
        }
    }
}

ManagedTempPid(kind, name) {
    pattern := kind = "AirPodsBuddy_app" ? "^\d+\.\d+\.\d+-(\d+)(?:-[0-9a-fA-F]{32})?$" : "^(\d+)-\d+-\d+$"
    return RegExMatch(name, pattern, &m) ? m[1]+0 : 0
}
