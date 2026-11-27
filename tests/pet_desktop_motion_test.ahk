#Requires AutoHotkey v2.0
#Include ../lib/PetDesktopMotion.ahk

checks := 0
Check(value, description) {
    global checks
    if !value
        throw Error(description)
    checks++
    FileAppend("PASS " description "`n", "*")
}

bounds := PetDesktopFit(-1920, 100, 0, 1120, 200, 260)
Check(bounds.left = -1904 && bounds.right = -216 && bounds.y = 844, "negative-origin monitor uses its own working area")
Check(!PetDesktopFit(0, 0, 150, 100, 200, 260), "oversize popup cannot leave the working area")
origin := PetDesktopSample(bounds, 0)
edge := PetDesktopSample(bounds, 2600)
returning := PetDesktopSample(bounds, 3200)
Check(origin.x = bounds.right && origin.direction = -1 && origin.velocity = 0, "pursuit starts from bottom right without teleporting")
Check(Abs(edge.x - bounds.left) < 1 && Abs(edge.velocity) < .001 && returning.direction = 1, "runner slows before reversing at the left edge")
Check(Abs(PetDesktopSample(bounds, 5199).x - origin.x) < 1, "loop wraps without changing location")
start := PetDesktopSample(bounds, 1300)
brakeStart := PetDesktopBrake(bounds, start, 0)
finish := PetDesktopBrake(bounds, start, 270)
Check(brakeStart.x = start.x && finish.x < start.x && finish.done, "catch brakes from the current position in the current direction")
Check(PetDesktopBrake(bounds, {x: bounds.left + 1, velocity: -2, direction: -1}, 270).x = bounds.left,
    "braking cannot push the popup outside the monitor")

window := Gui("+ToolWindow -Caption")
try {
    window.Show("Hide w200 h100")
    foreground := DllCall("user32\GetForegroundWindow", "ptr")
    realBounds := PetDesktopBounds(window.Hwnd)
    Check(IsObject(realBounds), "reads native popup size and monitor work area")
    sample := PetDesktopSample(realBounds, 1300)
    Check(PetDesktopMove(window.Hwnd, sample), "moves the isolated native popup")
    rc := Buffer(16)
    DllCall("user32\GetWindowRect", "ptr", window.Hwnd, "ptr", rc)
    Check(NumGet(rc, 0, "int") = Round(sample.x) && NumGet(rc, 4, "int") = Round(sample.y),
        "native coordinates match the requested path")
    Check(DllCall("user32\GetForegroundWindow", "ptr") = foreground
        && !DllCall("user32\IsWindowVisible", "ptr", window.Hwnd), "native move neither activates nor shows a hidden window")
} finally {
    window.Destroy()
}
FileAppend("RESULT checks=" checks "`n", "*")
ExitApp(0)
