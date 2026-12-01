"""Headless interaction check of the standalone synthetic replay."""
import os
from pathlib import Path
import sys

from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'advanced'))
import motion_preview

EDGE = Path(os.environ.get('ProgramFiles(x86)', r'C:\Program Files (x86)')) / 'Microsoft/Edge/Application/msedge.exe'
OUT = Path(os.environ['TEMP']) / 'airpods-motion-preview-shots'
PAGE = ROOT / 'reference/design/motion-intent-preview.html'


def run():
    OUT.mkdir(exist_ok=True)
    preview = OUT / 'preview.html'
    motion_preview.render(preview)
    assert PAGE.read_bytes() == preview.read_bytes(), 'generated preview is stale'
    traces = motion_preview.make_payload()['scenarios']
    errors, network = [], []
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=str(EDGE), headless=True, args=['--disable-gpu'])
        page = browser.new_page(viewport={'width':1080,'height':760})
        page.on('pageerror', lambda error: errors.append(str(error)))
        page.on('request', lambda req: network.append(req.url) if req.url.startswith(('http:', 'https:')) else None)
        page.goto(preview.as_uri())
        assert page.locator('#cursorScene').is_visible() and not page.locator('#scrollScene').is_visible()

        def seek(rows, index):
            page.locator('#seek').evaluate('(el,index)=>{el.value=index;el.dispatchEvent(new Event("input"))}', index)
            row = rows[index]
            assert page.locator('#delta').inner_text() == f'{row["intent"]["dx"]} / {row["intent"]["dy"]}'
            assert int(page.locator('#scrollIntent').inner_text()) == row['intent']['scroll']
            return row

        rows = traces['cursor']
        i = 57
        row = seek(rows, i)
        assert row['position'][0] != 0
        left = float(page.locator('#pointer').evaluate('el=>parseFloat(el.style.left)'))
        assert abs(left - (300 + .85*row['position'][0])/6) < .001
        assert len(page.locator('#path').get_attribute('points').split()) == i+1
        page.screenshot(path=str(OUT/'cursor.png'))
        for note in ('released','rehold-tilted'):
            i = next(i for i,r in enumerate(rows) if r['note']==note)
            row = seek(rows,i)
            assert not row['intent']['dx'] and not row['intent']['dy']
        seek(rows,len(rows)-1)
        assert page.locator('#state').evaluate('el=>el.textContent') and rows[-1]['state']=='stopped'
        print('PASS cursor_replay_tracks_actual_python_output')
        page.locator('#scroll').click()
        assert page.locator('#scrollScene').is_visible() and not page.locator('#cursorScene').is_visible()
        rows = traces['scroll']
        events = [i for i,r in enumerate(rows) if r['intent']['scroll']]
        assert len(events)==2
        for i in events:
            row = seek(rows,i)
            assert int(page.locator('#card').inner_text()) == 2+row['scrollPosition']
        page.screenshot(path=str(OUT/'scroll.png'))
        seek(rows,len(rows)-1)
        assert rows[-1]['state']=='stopped'
        print('PASS scroll_replay_preserves_explicit_single_event')
        page.locator('#reset').click()
        page.locator('#play').click()
        page.wait_for_function('Number(document.querySelector("#seek").value)>2')
        page.locator('#play').click()
        pos=page.locator('#seek').input_value()
        page.wait_for_timeout(120)
        assert page.locator('#seek').input_value()==pos
        page.set_viewport_size({'width':390,'height':844})
        page.locator('#cursor').click()
        assert page.evaluate('document.documentElement.scrollWidth<=innerWidth')
        page.screenshot(path=str(OUT/'mobile.png'),full_page=True)
        assert not errors and not network, (errors,network)
        print('PASS playback_pause_responsive_and_no_network')
        browser.close()


if __name__ == '__main__':
    run()
