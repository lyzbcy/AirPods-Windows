"""Headless frame-by-frame review of the production case transition, without hardware."""
from pathlib import Path
import os
from playwright.sync_api import sync_playwright
from PIL import Image, ImageDraw

ROOT=Path(__file__).resolve().parents[1]
OUT=Path(os.environ['TEMP'])/'airpods-1.9.57-motion'
OUT.mkdir(exist_ok=True)
EDGE=Path(os.environ.get('ProgramFiles(x86)',r'C:\Program Files (x86)'))/'Microsoft/Edge/Application/msedge.exe'

with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=str(EDGE),headless=True,args=['--disable-gpu'])
    try:
        page=browser.new_page(viewport={'width':560,'height':580})
        page.goto((ROOT/'webui/index_built.html').as_uri())
        page.evaluate("""()=>{window.shapeCalls=[];rpc=async(cmd,arg)=>{if(cmd==='windowshape')shapeCalls.push(arg);return cmd==='list'?JSON.stringify(devices):true};window.setFixture=connected=>{devices=[{id:'A',name:'AirPods Pro',connected,audioState:connected?'ready':'disconnected',apple:true,progress:null},{id:'B',name:'AirPods Max',connected:false,audioState:'disconnected',apple:true,progress:null}];selectedDeviceId='A';localAction=null;lastActiveProgress=null;progressOutcome=null;render()};setFixture(false)}""")
        page.wait_for_timeout(1100)
        def pose():
            return page.evaluate("""()=>{const lid=document.querySelector('.case-lid'),base=document.querySelector('.case-base'),m=new DOMMatrix(getComputedStyle(lid).transform);
                const rects=[...lid.children].map(e=>e.getBoundingClientRect()).filter(r=>r.height>.5);
                return {top:Math.min(...rects.map(r=>r.top)),bottom:base.getBoundingClientRect().bottom,
                    angle:Math.atan2(m.m23,m.m22)*180/Math.PI,shape:shapeCalls.at(-1)} }""")
        def snap(name):
            page.screenshot(path=str(OUT/(name+'.png')))
            return pose()
        closed=snap('00-closed')
        page.evaluate('setFixture(true)')
        samples=[]
        for i in range(18):
            page.wait_for_timeout(38)
            samples.append(pose())
            if i==2: snap('01-opening')
            if i==6: snap('02-opening')
        page.wait_for_timeout(320)
        opened=snap('03-open')
        assert abs(closed['angle']-90)<.1 and abs(opened['angle']+165)<.1,(closed,opened)
        assert min(p['top'] for p in samples)<opened['top']-12,samples
        assert all(p['top']>=0 and p['bottom']<=576 for p in samples),samples
        assert opened['shape']=='open' and any(str(p.get('shape')).startswith('lid') for p in samples)
        page.evaluate('setFixture(false)')
        page.wait_for_timeout(130)
        closing=snap('04-closing')
        assert str(closing['shape']).startswith('lid'),closing
        page.wait_for_timeout(160);snap('05-closing')
        page.wait_for_timeout(1150);settled=snap('06-closed')
        assert abs(settled['angle']-closed['angle'])<.1 and settled['shape']=='closed',settled
        print('PASS open_and_close_pose_progress_and_native_clip')
        page.evaluate('setFixture(true)');page.wait_for_timeout(170)
        reversal=page.evaluate("""()=>{const angle=()=>new DOMMatrix(getComputedStyle(document.querySelector('.case-lid')).transform).m23;
            const before=angle(); setFixture(false);return Math.abs(angle()-before)}""")
        assert reversal<.08,reversal
        page.wait_for_timeout(125);snap('07-reversing')
        page.evaluate("setFixture(true);openModal('mSet')")
        page.wait_for_timeout(110);assert pose()['shape']=='modal'
        page.wait_for_timeout(1050);assert pose()['shape']=='modal'
        page.evaluate("closeModal('mSet')");page.wait_for_timeout(350)
        reopened=snap('08-reopened')
        assert abs(reopened['angle']-opened['angle'])<.1 and reopened['shape']=='open',reopened
        print('PASS rapid_reversal_and_modal_clip')
        page.emulate_media(reduced_motion='reduce')
        page.evaluate('setFixture(false)');page.wait_for_timeout(80)
        reduced=pose()
        assert abs(reduced['angle']-closed['angle'])<.1 and reduced['shape']=='closed',reduced
        print('PASS reduced_motion_immediate_pose_and_clip')
    finally:
        browser.close()
frames=sorted(OUT.glob('0*.png'))
board=Image.new('RGB',(3*560,3*610),'#fff7e8');draw=ImageDraw.Draw(board)
for i,frame in enumerate(frames):
    x=(i%3)*560;y=(i//3)*610;board.paste(Image.open(frame).convert('RGB'),(x,y));draw.text((x+20,y+585),frame.stem,fill='#795b31')
board.save(OUT/'motion-board.png')
print('MOTION_BOARD',OUT/'motion-board.png')
