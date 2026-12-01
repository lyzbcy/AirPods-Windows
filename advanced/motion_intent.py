"""Offline intent prototype; contains no device access or OS/app input injection.

A future authorized adapter must supply verified, per-device attitude in degrees
and timestamps in the same monotonic clock domain as ``now``. No sensor source
is bundled or fabricated, and no feature starts automatically.
"""
from dataclasses import dataclass
from math import isfinite


@dataclass(frozen=True)
class Pose:
    source: str
    timestamp: float
    yaw: float
    pitch: float


@dataclass(frozen=True)
class Intent:
    dx: int = 0
    dy: int = 0
    scroll: int = 0  # +1/-1 means one deliberate navigation step, not a wheel event


def angle_delta(angle, baseline):
    return (angle - baseline + 180) % 360 - 180


class MotionIntent:
    MAX_AGE = 0.25
    CALIBRATION_SAMPLES = 5
    CALIBRATION_DURATION = 0.18
    CALIBRATION_TOLERANCE = 2.0
    DEAD_ZONE = 4.0
    CURSOR_GAIN = 20.0
    MAX_CURSOR_SPEED = 240.0
    MAX_CURSOR_INTERVAL = 0.05
    NEUTRAL_DURATION = 0.08
    SCROLL_THRESHOLD = 18.0
    SCROLL_CONFIRM_DURATION = 0.10
    SCROLL_CONFIRM_SAMPLES = 3
    SCROLL_COOLDOWN = 0.65

    def __init__(self):
        self.stop()

    def stop(self):
        self.source = self.mode = None
        self.baseline = None
        self._reset_calibration()
        self.last_timestamp = self.last_scroll = self.last_now = None
        self.started_at = None
        self._release()

    def start(self, source, mode, *, now):
        """Explicit activation after source identity is verified externally."""
        if (not isinstance(source, str) or not source or mode not in ('cursor', 'scroll')
                or not self._finite(now)):
            raise ValueError('verified source identity and supported mode required')
        self.stop()
        self.source, self.mode = source, mode
        self.started_at = self.last_now = now

    @staticmethod
    def _finite(value):
        if not isinstance(value, (int, float)) or isinstance(value, bool):
            return False
        try:
            return isfinite(value)
        except OverflowError:
            return False

    def _reset_calibration(self):
        self.calibration_first = None
        self.calibration_count = 0
        self.calibration_yaw = self.calibration_pitch = 0.0

    def _release(self):
        self.cursor_armed = self.scroll_armed = False
        self.neutral_since = None
        self._reset_tilt()
        self.cursor_remainder = (0.0, 0.0)

    def _reset_tilt(self):
        self.tilt_since = None
        self.tilt_direction = self.tilt_count = 0

    def expire(self, now, *, held=False):
        """A host watchdog calls this even when no sensor callback arrives."""
        if self.source is None:
            return
        latest = self.last_timestamp if self.last_timestamp is not None else self.started_at
        if (not self._finite(now) or now < self.last_now or now - latest > self.MAX_AGE):
            self.stop()
        else:
            self.last_now = now
            if held is not True:
                self._release()
                if self.baseline is None:
                    self._reset_calibration()

    def update(self, pose, now, *, held=False):
        """Produce local intent only while a separate explicit control is held."""
        if self.source is None:
            return Intent()
        held = held is True
        self.expire(now, held=held)
        if self.source is None:
            return Intent()
        if not isinstance(pose, Pose) or pose.source != self.source:
            self.stop()
            return Intent()
        values = (now, pose.timestamp, pose.yaw, pose.pitch)
        if (not all(self._finite(value) for value in values)
                or not -180 <= pose.yaw <= 180 or not -90 <= pose.pitch <= 90
                or not 0 <= now - pose.timestamp <= self.MAX_AGE):
            self.stop()
            return Intent()
        if pose.timestamp < self.started_at:
            self.stop()
            return Intent()
        previous = self.last_timestamp
        if previous is not None:
            if pose.timestamp <= self.last_timestamp:
                return Intent()
            if pose.timestamp - self.last_timestamp > self.MAX_AGE:
                self.stop()
                return Intent()
        self.last_timestamp = pose.timestamp
        self.last_now = now

        if self.baseline is None:
            # Require a cluster of stationary, deliberate samples; movement resets it.
            if not held:
                self._reset_calibration()
                return Intent()
            first = self.calibration_first
            if first is not None:
                if (abs(angle_delta(pose.yaw, first.yaw)) > self.CALIBRATION_TOLERANCE
                        or abs(pose.pitch - first.pitch) > self.CALIBRATION_TOLERANCE):
                    self._reset_calibration()
            if self.calibration_first is None:
                self.calibration_first = pose
            first = self.calibration_first
            self.calibration_count += 1
            self.calibration_yaw += angle_delta(pose.yaw, first.yaw)
            self.calibration_pitch += pose.pitch
            if (self.calibration_count >= self.CALIBRATION_SAMPLES
                    and pose.timestamp - first.timestamp >= self.CALIBRATION_DURATION):
                yaw = first.yaw + self.calibration_yaw / self.calibration_count
                pitch = self.calibration_pitch / self.calibration_count
                self.baseline = (yaw, pitch)
                self.cursor_armed = True
                self._reset_calibration()
            return Intent()

        yaw = angle_delta(pose.yaw, self.baseline[0])
        pitch = pose.pitch - self.baseline[1]
        if not held:
            self._release()
            return Intent()
        neutral = abs(yaw) <= self.DEAD_ZONE and abs(pitch) <= self.DEAD_ZONE
        if self.mode == 'cursor':
            if not self.cursor_armed:
                self.cursor_armed = neutral
                return Intent()
            dt = min(pose.timestamp - previous, self.MAX_CURSOR_INTERVAL)
            def axis(value, remainder):
                if abs(value) <= self.DEAD_ZONE:
                    return 0, 0.0
                tilt = value - self.DEAD_ZONE if value > 0 else value + self.DEAD_ZONE
                speed = max(-self.MAX_CURSOR_SPEED, min(self.MAX_CURSOR_SPEED, tilt * self.CURSOR_GAIN))
                total = speed * dt + remainder
                pixels = round(total)
                return pixels, total - pixels
            dx, rx = axis(yaw, self.cursor_remainder[0])
            dy, ry = axis(pitch, self.cursor_remainder[1])
            self.cursor_remainder = (rx, ry)
            return Intent(dx=dx, dy=dy)

        # Require return to neutral while explicitly held. Sustained tilt does
        # not repeatedly scroll, and an orthogonal head turn is not a scroll.
        if neutral:
            self._reset_tilt()
            if self.neutral_since is None:
                self.neutral_since = pose.timestamp
            if pose.timestamp - self.neutral_since >= self.NEUTRAL_DURATION:
                self.scroll_armed = True
            return Intent()
        self.neutral_since = None
        if abs(yaw) > self.DEAD_ZONE:
            self.scroll_armed = False
            self._reset_tilt()
            return Intent()
        if self.scroll_armed and abs(pitch) >= self.SCROLL_THRESHOLD:
            direction = 1 if pitch > 0 else -1
            if self.tilt_direction and self.tilt_direction != direction:
                self.scroll_armed = False
                self._reset_tilt()
                return Intent()
            if self.tilt_since is None:
                self.tilt_since = pose.timestamp
                self.tilt_direction = direction
            self.tilt_count += 1
            if (self.tilt_count < self.SCROLL_CONFIRM_SAMPLES
                    or pose.timestamp - self.tilt_since < self.SCROLL_CONFIRM_DURATION):
                return Intent()
            self.scroll_armed = False
            self._reset_tilt()
            if self.last_scroll is None or now - self.last_scroll >= self.SCROLL_COOLDOWN:
                self.last_scroll = now
                return Intent(scroll=direction)
        else:
            self._reset_tilt()
        return Intent()
