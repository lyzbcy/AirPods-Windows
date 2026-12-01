"""Offline replay data check for the actual MotionIntent implementation."""
from pathlib import Path
import json
import re
import sys
import tempfile

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'advanced'))
import motion_preview

payload=motion_preview.make_payload()
assert payload['origin']=='synthetic_only'
cursor,scroll=payload['scenarios']['cursor'],payload['scenarios']['scroll']
for rows in (cursor,scroll):
    assert all(a['ms']<b['ms'] for a,b in zip(rows,rows[1:]))
    x=y=steps=0
    for row in rows:
        x+=row['intent']['dx'];y+=row['intent']['dy'];steps+=row['intent']['scroll']
        assert row['position']==[x,y] and row['scrollPosition']==steps
print('PASS actual_intent_trace_preserves_time_and_integrated_output')

move=[r for r in cursor if r['note']=='tilt']
assert any(r['intent']['dx']>0 and r['intent']['dy']<0 for r in move)
for note in ('released','rehold-tilted'):
    assert all(r['intent']=={'dx':0,'dy':0,'scroll':0} for r in cursor if r['note']==note)
assert any(r['intent']['dx']<0 for r in cursor if r['note']=='tilt-again')
print('PASS cursor_release_and_neutral_rearm_are_visible_in_synthetic_timeline')

assert cursor[-1]['state']=='stopped' and all(r['intent']=={'dx':0,'dy':0,'scroll':0}
    for r in cursor if not r['callback'])
assert scroll[-1]['state']=='stopped'
print('PASS watchdog_gap_and_source_change_end_preview_intent')

events=[r for r in scroll if r['intent']['scroll']]
assert [r['intent']['scroll'] for r in events]==[1,-1]
assert [r['note'] for r in events]==['hold-down','hold-up']
assert all(r['intent']['scroll']==0 for r in scroll if r['note']=='orthogonal-tilt')
print('PASS sustained_tilt_emits_only_one_step_and_orthogonal_input_is_blocked')

with tempfile.TemporaryDirectory() as directory:
    page=Path(directory)/'preview.html'
    motion_preview.render(page)
    html=page.read_text(encoding='utf-8-sig')
    raw=re.search(r'const model=(\{.*?\});\s*const \$',html,re.S)
    assert raw and json.loads(raw[1])==payload
    assert not re.search(r'<(?:script|link|img)\b[^>]+(?:src|href)=["\']https?://',html,re.I)
    assert '/*TRACE_PAYLOAD*/' not in html
print('PASS preview_is_self_contained_and_embeds_real_algorithm_trace')
print('RESULT failures=0 tests=5')
