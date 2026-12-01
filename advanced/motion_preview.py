"""Generate an offline replay of the actual motion intent algorithm.

All poses are synthetic. The resulting HTML never opens a sensor, sends
network requests, injects OS input, or claims physical earbud support.
"""
from __future__ import annotations

import argparse
from dataclasses import asdict
import json
from pathlib import Path

from motion_intent import MotionIntent, Pose, Intent

ROOT = Path(__file__).resolve().parent
TEMPLATE = ROOT / 'motion_preview.html'
SOURCE = 'synthetic-headset'


def scenario(mode: str):
    # 50 Hz input; exact decimal times in one monotonic clock domain.
    engine = MotionIntent()
    engine.start(SOURCE, mode, now=0.0)
    records = []
    x = y = scroll_position = 0

    def row(t, yaw, pitch, held, note, source=SOURCE, callback=True):
        nonlocal x, y, scroll_position
        if callback:
            intent = engine.update(Pose(source, t, yaw, pitch), t, held=held)
        else:
            engine.expire(t, held=held)
            intent = Intent()
        x += intent.dx
        y += intent.dy
        scroll_position += intent.scroll
        state = ('stopped' if engine.source is None else 'calibrating' if engine.baseline is None
                 else 'armed' if (engine.cursor_armed if mode == 'cursor' else engine.scroll_armed)
                 else 'waiting-neutral')
        records.append({'ms':round(t*1000), 'yaw':yaw, 'pitch':pitch, 'held':held,
                        'callback':callback, 'state':state, 'note':note,
                        'intent':asdict(intent), 'position':[x,y], 'scrollPosition':scroll_position})

    if mode == 'cursor':
        for i in range(201):
            t = i/50
            if i <= 15: pose=(0,0,True,'calibrate')
            elif i <= 65: pose=(18,-9,True,'tilt')
            elif i <= 90: pose=(18,-9,False,'released')
            elif i <= 110: pose=(18,-9,True,'rehold-tilted')
            elif i <= 125: pose=(0,0,True,'neutral')
            elif i <= 160: pose=(-15,10,True,'tilt-again')
            else: pose=(0,0,True,'neutral')
            row(t,*pose)
        # No callback after 4 s; watchdog ends after 250 ms without a sample.
        for t in (4.1,4.2,4.3,4.4):
            row(t,0,0,True,'no-callback',callback=False)
    elif mode == 'scroll':
        for i in range(211):
            t=i/50
            if i <= 20: pose=(0,0,True,'calibrate')
            elif i <= 70: pose=(0,22,True,'hold-down')
            elif i <= 95: pose=(0,0,True,'neutral')
            elif i <= 145: pose=(0,-23,True,'hold-up')
            elif i <= 165: pose=(0,0,True,'neutral')
            else: pose=(22,22,True,'orthogonal-tilt')
            row(t,*pose)
        row(4.3,0,0,True,'source-changed',source='synthetic-other')
    else:
        raise ValueError('unsupported synthetic scenario')
    return records


def make_payload() -> dict:
    return {'origin':'synthetic_only', 'algorithm':'advanced/motion_intent.py',
            'scenarios':{'cursor':scenario('cursor'),'scroll':scenario('scroll')}}


def render(output: Path) -> None:
    data = json.dumps(make_payload(),ensure_ascii=True,separators=(',',':'))
    html = TEMPLATE.read_text(encoding='utf-8')
    if html.count('/*TRACE_PAYLOAD*/') != 1:
        raise ValueError('motion preview template invalid')
    output = output.absolute()
    with output.open('w',encoding='utf-8') as page:
        page.write(html.replace('/*TRACE_PAYLOAD*/',data))


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',type=Path,required=True,help='self-contained preview HTML path')
    args=parser.parse_args()
    render(args.output)
    print('MOTION_PREVIEW_READY synthetic=true hardware=false')


if __name__ == '__main__':
    main()
