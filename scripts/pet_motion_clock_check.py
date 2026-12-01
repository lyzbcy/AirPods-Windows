"""Deterministic headless checks of the actual built pet UI, without desktop or hardware."""
from pathlib import Path
import os
from playwright.sync_api import sync_playwright

ROOT = Path(__file__).resolve().parents[1]
EDGE = Path(os.environ.get('ProgramFiles(x86)', r'C:\Program Files (x86)')) / 'Microsoft/Edge/Application/msedge.exe'
OUT = Path(os.environ['TEMP']) / 'airpods-pet-clock'
OUT.mkdir(exist_ok=True)
CLOCK = r"""
(() => {
    let time = 0, token = 0;
    const next = new Map(), messages = [];
    Object.defineProperty(performance, 'now', {value: () => time});
    window.requestAnimationFrame = fn => {next.set(++token, fn); return token};
    window.cancelAnimationFrame = id => next.delete(id);
    window.chrome = window.chrome || {};
    window.chrome.webview = {postMessage: msg => messages.push(msg)};
    window.petClock = {
        step(count, elapsed) {
            for (let i = 0; i < count; i++) {
                if (next.size !== 1) throw Error('expected exactly one outstanding callback');
                const [id, fn] = next.entries().next().value;
                next.delete(id); time += elapsed; fn(time);
            }
        },
        snapshot() {
            const sprite = document.querySelector('#sprite'), prop = document.querySelector('#prop');
            const css = getComputedStyle(sprite);
            return {frame: Number(sprite.dataset.frame), animation: sprite.dataset.animation,
                background: css.backgroundPosition, embedded: css.backgroundImage.startsWith('url("data:image/webp;base64,'),
                motion: messages.filter(m => m.startsWith('pet-motion:')).at(-1),
                pending: next.size, propHidden: prop.hidden};
        }
    };
})();
"""

def run():
    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=str(EDGE), headless=True, args=['--disable-gpu'])
        try:
            errors = []
            def fixture():
                page = browser.new_page(viewport={'width': 340, 'height': 260},
                                        reduced_motion='no-preference')
                page.on('pageerror', lambda e: errors.append(str(e)))
                page.add_init_script(CLOCK)
                page.goto((ROOT / 'webui/pet_built.html').as_uri(), wait_until='load')
                return page

            page = fixture()
            page.evaluate("showPopup(1,'connecting');petClock.step(4,50)")
            smooth = page.evaluate('petClock.snapshot()')
            page.close()
            page = fixture()
            page.evaluate("showPopup(1,'connecting');petClock.step(2,100)")
            sparse = page.evaluate('petClock.snapshot()')
            assert sparse == smooth and sparse['embedded'] and sparse['animation'] == 'run', (smooth, sparse)
            page.screenshot(path=str(OUT/'slow-frame.png'), animations='disabled')
            print('PASS real_built_pet_matches_time_and_frame_under_slow_callbacks')
            page.close()

            page = fixture()
            page.evaluate("showPopup(2,'disconnecting');petClock.step(4,50)")
            page.emulate_media(reduced_motion='reduce')
            page.wait_for_function("petClock.snapshot().pending===0 && petClock.snapshot().animation==='wear'", polling=50, timeout=5000)
            assert page.evaluate('petClock.snapshot().propHidden')
            page.emulate_media(reduced_motion='no-preference')
            page.wait_for_function("petClock.snapshot().animation==='grip' && petClock.snapshot().pending===1", polling=50, timeout=5000)
            page.evaluate('petClock.step(10,50)')
            snap = page.evaluate('petClock.snapshot()')
            assert snap['animation'] == 'tug' and snap['embedded'], snap
            page.screenshot(path=str(OUT/'resume-removal.png'), animations='disabled')
            page.evaluate("setState('off','',2)")
            assert page.evaluate('petClock.snapshot().animation') in ('relax','release')
            page.evaluate('hidePopup(2)')
            assert page.evaluate('petClock.snapshot().pending') == 0
            assert not errors, errors
            print('PASS real_built_pet_resumes_pending_removal_and_stops_when_hidden')
            page.close()
            print('RESULT failures=0 tests=2')
        finally:
            browser.close()

if __name__ == '__main__':
    run()
