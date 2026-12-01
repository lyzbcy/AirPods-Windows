"""Deterministic synthetic tests: these do not exercise any hardware or OS input."""
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'advanced'))
from motion_intent import MotionIntent, Pose, Intent


def check(name, value):
    assert value, name
    print('PASS ' + name)


def sample(engine, t, yaw=0, pitch=0, *, source='verified_headphones', held=True, now=None):
    return engine.update(Pose(source, t, yaw, pitch), t if now is None else now, held=held)


def calibrate(engine, mode, t=1.0, yaw=0):
    engine.start('verified_headphones', mode, now=t)
    for i in range(5):
        assert sample(engine, t + i * .05, yaw) == Intent()
    assert engine.baseline is not None
    return t + .2


engine = MotionIntent()
check('default_disabled', sample(engine, 0, 90, 90) == Intent())
t = calibrate(engine, 'cursor')
check('explicit_hold_required', sample(engine, t + .05, 20, held=False) == Intent())
check('cursor_dead_zone', sample(engine, t + .10, 2, 2) == Intent())
check('cursor_capped_and_directional', sample(engine, t + .15, 64, -30) == Intent(12, -12, 0))
check('duplicate_sample_no_motion', sample(engine, t + .15, 64, -30) == Intent())
check('stale_stops_session', sample(engine, t + .2, 64, now=t + .5) == Intent() and engine.source is None)
t = calibrate(engine, 'cursor', yaw=179)
check('wraparound_neutral', sample(engine, t + .05, -179) == Intent())
check('wrong_source_stops', sample(engine, t + .10, 30, source='another') == Intent() and engine.source is None)
t = calibrate(engine, 'cursor')
check('future_sample_rejected', sample(engine, t + .05, 40, now=t) == Intent() and engine.source is None)
t = calibrate(engine, 'cursor')
check('invalid_number_rejected', sample(engine, t + .05, float('nan')) == Intent() and engine.source is None)
engine.start('verified_headphones', 'cursor', now=1)
for i in range(5):
    sample(engine, 1 + i * .05, 10 * i)
check('moving_samples_do_not_calibrate', engine.baseline is None)
t = calibrate(engine, 'scroll')
check('scroll_requires_neutral_arm', sample(engine, t + .05, 0, 30) == Intent())
sample(engine, t + .1)
sample(engine, t + .2)
check('single_threshold_crossing_does_not_scroll', sample(engine, t + .25, 0, 22) == Intent())
check('short_threshold_crossing_does_not_scroll', sample(engine, t + .30, 0, 22) == Intent())
check('confirmed_scroll_one_step', sample(engine, t + .36, 0, 22) == Intent(scroll=1))
check('held_tilt_does_not_repeat', sample(engine, t + .45, 0, 22) == Intent())
sample(engine, t + .55)
sample(engine, t + .65)
sample(engine, t + .70, 0, -22)
sample(engine, t + .75, 0, -22)
check('scroll_cooldown', sample(engine, t + .82, 0, -22) == Intent())
sample(engine, t + .90)
sample(engine, t + 1.0)
check('orthogonal_turn_not_scroll', sample(engine, t + 1.05, 20, -22) == Intent())
check('orthogonal_turn_requires_new_neutral', sample(engine, t + 1.10, 0, -22) == Intent())
sample(engine, t + 1.15)
sample(engine, t + 1.25)
sample(engine, t + 1.30, 0, -22)
sample(engine, t + 1.35, 0, -22)
check('reverse_scroll_after_rearm', sample(engine, t + 1.41, 0, -22) == Intent(scroll=-1))
sample(engine, t + 1.45, held=False)
check('release_disarms_scroll', sample(engine, t + 1.50, 0, 22) == Intent())
check('gap_stops_session', sample(engine, t + 1.80) == Intent() and engine.source is None)
t = calibrate(engine, 'cursor')
engine.stop()
check('manual_stop', sample(engine, t + .05, 40, 40) == Intent())

t = calibrate(engine, 'cursor')
check('release_duplicate_disarms_immediately', sample(engine, t, held=False) == Intent() and not engine.cursor_armed)
check('rehold_while_tilted_cannot_jump', sample(engine, t + .05, 50) == Intent())
check('neutral_rearms_cursor_without_motion', sample(engine, t + .10) == Intent() and engine.cursor_armed)
check('nonboolean_hold_does_not_arm', sample(engine, t + .15, 50, held='true') == Intent() and not engine.cursor_armed)
sample(engine, t + .20)
check('delayed_report_caps_single_cursor_step', sample(engine, t + .40, 60).dx == 12 and engine.source is not None)

def distance(hz):
    t = calibrate(engine, 'cursor')
    return sum(sample(engine, t + i / hz, 40).dx for i in range(1, hz + 1))

check('cursor_speed_is_independent_of_callback_rate', [distance(hz) for hz in (20, 50, 100)] == [240, 240, 240])
engine.start('verified_headphones', 'cursor', now=1)
for i in range(5):
    sample(engine, 1 + i * .001)
check('five_burst_callbacks_do_not_finish_calibration', engine.baseline is None)
for i in range(1, 21):
    sample(engine, 1.005 + i * .01)
check('stable_time_window_calibrates_at_high_rate', engine.baseline is not None)
t = calibrate(engine, 'cursor')
engine.expire(t + .251, held=True)
check('watchdog_stops_when_callbacks_cease', engine.source is None)
engine.start('verified_headphones', 'cursor', now=1)
engine.expire(1.251, held=True)
check('watchdog_stops_when_no_initial_sample_arrives', engine.source is None)
t = calibrate(engine, 'cursor')
engine.expire(t + .10, held=True)
check('clock_regression_stops_session', sample(engine, t + .05, 40) == Intent() and engine.source is None)
t = calibrate(engine, 'cursor')
check('oversized_number_rejected', sample(engine, t + .05, 10**1000) == Intent() and engine.source is None)
t = calibrate(engine, 'scroll')
sample(engine, t + .05)
sample(engine, t + .15)
sample(engine, t + .20, 0, 22)
sample(engine, t + .25, 0, -22)
check('direct_reversal_without_neutral_cannot_scroll', sample(engine, t + .40, 0, -22) == Intent())
t = calibrate(engine, 'scroll')
sample(engine, t + .05)
sample(engine, t + .15)
sample(engine, t + .20, 0, 22)
check('two_sparse_tilt_reports_do_not_confirm_scroll', sample(engine, t + .39, 0, 22) == Intent())
