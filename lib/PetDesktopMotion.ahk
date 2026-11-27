#Requires AutoHotkey v2.0

; Keep the popup on the monitor hosting the initiating window. All geometry
; comes from Win32 in one coordinate space, including negative monitor origins.
PetDesktopBounds(hwnd, anchorHwnd := 0) {
    monitor := DllCall("user32\MonitorFromWindow", "ptr", anchorHwnd ? anchorHwnd : hwnd,
        "uint", 2, "ptr")
    mi := Buffer(40, 0), rc := Buffer(16, 0)
    NumPut("uint", mi.Size, mi, 0)
    if (!monitor || !DllCall("user32\GetMonitorInfoW", "ptr", monitor, "ptr", mi)
        || !DllCall("user32\GetWindowRect", "ptr", hwnd, "ptr", rc))
        return false
    return PetDesktopFit(
        NumGet(mi, 20, "int"), NumGet(mi, 24, "int"), NumGet(mi, 28, "int"), NumGet(mi, 32, "int"),
        NumGet(rc, 8, "int") - NumGet(rc, 0, "int"), NumGet(rc, 12, "int") - NumGet(rc, 4, "int"))
}

PetDesktopFit(left, top, right, bottom, width, height, margin := 16) {
    if (width <= 0 || height <= 0 || width > right - left || height > bottom - top)
        return false
    insetX := Min(margin, Floor((right - left - width) / 2))
    insetY := Min(margin, bottom - top - height)
    return {left: left + insetX, right: right - width - insetX, y: bottom - height - insetY}
}

; Start at the bottom right and decelerate to zero at each turn.
PetDesktopSample(bounds, elapsedMs, crossingMs := 2600) {
    if (crossingMs <= 0)
        throw ValueError("Crossing duration must be positive")
    phase := Mod(Max(0, elapsedMs), 2 * crossingMs)
    angle := phase * 3.141592653589793 / crossingMs
    span := bounds.right - bounds.left
    return {x: bounds.left + span * (1 + Cos(angle)) / 2, y: bounds.y,
        direction: phase < crossingMs ? -1 : 1,
        velocity: -span * 3.141592653589793 * Sin(angle) / (2 * crossingMs)}
}

PetDesktopBrake(bounds, start, elapsedMs, brakeMs := 270) {
    if (brakeMs <= 0)
        throw ValueError("Braking duration must be positive")
    phase := Min(1, Max(0, elapsedMs / brakeMs))
    x := start.x + start.velocity * brakeMs / 2 * phase * (2 - phase)
    return {x: Min(bounds.right, Max(bounds.left, x)), y: bounds.y,
        direction: start.direction, done: phase = 1}
}

PetDesktopMove(hwnd, sample) {
    ; NOMOVE is intentionally absent. Keep size, stacking and focus unchanged.
    return !!DllCall("user32\SetWindowPos", "ptr", hwnd, "ptr", 0,
        "int", Round(sample.x), "int", Round(sample.y), "int", 0, "int", 0, "uint", 0x215)
}
