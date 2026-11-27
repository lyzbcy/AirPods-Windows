"""Headless frame-by-frame review of the production case transition, without hardware.

The lid angle is one CSS transition, so frames are produced deterministically by pausing every
running transition and setting its currentTime. Native window clipping is observed through the
`windowshape` bridge calls the page makes while it follows the lid top.
Run after webui/build_ui.ps1: python scripts/ui_case_motion_check.py
"""
from pathlib import Path
import json, os
from playwright.sync_api import sync_playwright
from PIL import Image, ImageDraw

ROOT=Path(__file__).resolve().parents[1]
OUT=Path(os.environ['TEMP'])/'airpods-case-motion'
OUT.mkdir(exist_ok=True)
for old in OUT.glob('*.png'): old.unlink()
EDGE=Path(os.environ.get('ProgramFiles(x86)',r'C:\Program Files (x86)'))/'Microsoft/Edge/Application/msedge.exe'
# CSS px in the 560x580 window; the host clips to the same numbers (see SetCaseWindowShape).
LID_CLOSED,BASE_TOP,BASE_BOTTOM,LID_OPEN=102,196,574,33

SETUP="""()=>{
  window.shapeCalls=[];window.settleSeen=false;
  rpc=async(cmd,arg)=>{if(cmd==='windowshape')shapeCalls.push(arg);return cmd==='list'?JSON.stringify(devices):cmd==='getwpodsstatus'?'unsupported':cmd==='getmicmode'?'computer':true};
  window.setFixture=connected=>{devices=[{id:'A',name:'AirPods Pro',connected,audioState:connected?'ready':'disconnected',apple:true,progress:null},
    {id:'B',name:'AirPods Max',connected:false,audioState:'disconnected',apple:true,progress:null}];
    selectedDeviceId='A';localAction=null;lastActiveProgress=null;progressOutcome=null;caseInspect=false;render()};
  new MutationObserver(()=>{if(document.querySelector('#caseShell').classList.contains('case-settle'))settleSeen=true})
    .observe(document.querySelector('#caseShell'),{attributes:true,attributeFilter:['class']});
  window.pose=()=>{const shell=document.querySelector('#caseShell'),faces=[...shell.querySelectorAll('.case-lid > *')]
      .map(e=>e.getBoundingClientRect()).filter(r=>r.width>1&&r.height>0.5);
    // Each lid face is clipped inward by --lid-overhang, which getBoundingClientRect does not include.
    const over=parseFloat(getComputedStyle(shell).getPropertyValue('--lid-overhang'))||0;
    const top=Math.min(...faces.map(r=>r.top)),tb=document.getElementById('topbar').getBoundingClientRect();
    return {lidTop:Math.round(top*10)/10,lidBottom:Math.round(Math.max(...faces.map(r=>r.bottom))*10)/10,
      lidLeft:Math.round((Math.min(...faces.map(r=>r.left))+over)*10)/10,lidRight:Math.round((Math.max(...faces.map(r=>r.right))-over)*10)/10,
      baseTop:Math.round(shell.querySelector('.case-base').getBoundingClientRect().top),
      baseBottom:Math.round(shell.querySelector('.case-base').getBoundingClientRect().bottom),
      barOffset:Math.round((tb.top-top)*10)/10,state:shell.dataset.case,settle:shell.classList.contains('case-settle'),
      brand:getComputedStyle(shell.querySelector('.brand')).visibility,detail:getComputedStyle(shell.querySelector('.detail')).visibility};
  };
  window.scrub=ms=>{document.getAnimations().forEach(a=>{try{a.pause();a.currentTime=ms}catch(e){}});return pose()};
  setFixture(false)}"""

with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=str(EDGE),headless=True,args=['--disable-gpu'])
    try:
        page=browser.new_page(viewport={'width':560,'height':580})
        errors=[]
        page.on('pageerror',lambda e:errors.append(str(e)))
        # Plain Chromium has no WebView2 bridge; the real host is stubbed right after load.
        page.add_init_script("window.chrome={webview:{postMessage(){}}}")
        page.goto((ROOT/'webui/index_built.html').as_uri())
        page.evaluate(SETUP)
        page.wait_for_timeout(1500)
        shapes=lambda:page.evaluate('shapeCalls')
        frames=[]
        def shot(name):
            png=OUT/(name+'.png');page.screenshot(path=str(png));frames.append((name,png))
        def inside(p):
            # The lid always stays on the hinge, inside the window, and as wide as the base.
            return (0<=p['lidTop']<=LID_CLOSED+0.5 and p['lidBottom']<=BASE_TOP+0.6 and p['baseTop']==BASE_TOP
                    and p['baseBottom']==BASE_BOTTOM and 7.5<=p['lidLeft'] and p['lidRight']<=552.5)

        closed=page.evaluate('pose()');shot('00-closed')
        assert closed['lidTop']==LID_CLOSED and closed['brand']=='visible' and closed['detail']=='hidden',closed
        assert inside(closed),closed

        # ---- opening: deterministic frames through the 840ms transition ----
        page.evaluate('setFixture(true)')
        page.evaluate("document.getAnimations().forEach(a=>a.pause())")
        tops=[]
        for i,ms in enumerate([0,120,240,360,480,600,760,1200]):
            p=page.evaluate('ms=>scrub(ms)',ms)
            assert inside(p),p
            tops.append(p['lidTop']);shot(f'{i+1:02d}-open-{ms:04d}ms')
        opened=page.evaluate('pose()')
        assert tops[0]==LID_CLOSED and tops[3]<tops[0] and min(tops)>=0,(tops,opened)          # the lid rises through the swing...
        assert tops[5]<=LID_OPEN+2 and abs(opened['lidTop']-LID_OPEN)<=1,(tops,opened)        # ...and settles at the open pose
        assert opened['brand']=='hidden' and opened['detail']=='visible',opened
        print('open lid top by frame:',tops)
        print('PASS opening_stays_on_the_hinge_and_inside_the_window')
        page.evaluate("document.getAnimations().forEach(a=>{try{a.finish()}catch(e){}})")

        # ---- real-time opening: the buttons ride on the lid and the native clip follows it ----
        page.wait_for_timeout(1200)
        page.evaluate("shapeCalls.length=0;setFixture(false)");page.wait_for_timeout(1700)
        page.evaluate('setFixture(true)')
        offsets,clips=[],[]
        for _ in range(9):
            page.wait_for_timeout(95)
            p=page.evaluate('pose()');offsets.append(p['barOffset']);clips.append(shapes()[-1] if shapes() else None)
        page.wait_for_timeout(600)
        assert all(14<=o<=44 for o in offsets),(offsets,'window buttons must stay on the lid face')
        tracked=[c for c in shapes() if c.startswith('lid')]
        assert tracked and all(c[3:].isdigit() and 0<=int(c[3:])<=108 for c in tracked),tracked[:3]
        assert shapes()[-1]=='open',shapes()
        assert abs(page.evaluate("pose()['barOffset']")-(56-LID_OPEN))<=1.5,page.evaluate('pose()')
        print('PASS window_buttons_and_native_clip_follow_the_lid',clips)
        print('PASS resting_modes_are_sent_as_logical_shapes')

        # ---- closing: the clip never snaps to the closed shape before the lid has landed ----
        page.wait_for_timeout(300)
        page.evaluate("shapeCalls.length=0;settleSeen=false;setFixture(false)")
        page.wait_for_timeout(110)
        early=page.evaluate('pose()');shot('10-close-early')
        assert early['lidTop']<LID_CLOSED-20 and 'closed' not in shapes(),(early,shapes())
        page.wait_for_timeout(260);shot('11-close-mid')
        page.wait_for_timeout(1500)
        landed=page.evaluate('pose()');calls=shapes()
        assert landed['lidTop']==LID_CLOSED and landed['brand']=='visible' and landed['detail']=='hidden',landed
        assert calls[-1]=='closed' and any(c.startswith('lid') for c in calls) and calls.index('closed')==len(calls)-1,calls
        assert page.evaluate('settleSeen') is True and landed['settle'] is False
        print('PASS closing_follows_the_lid_down_lands_then_settles_then_clips',calls[-6:])
        page.wait_for_timeout(500)
        assert abs(page.evaluate("pose()['barOffset']")-(131-LID_CLOSED))<=1.5,page.evaluate('pose()')

        # ---- rapid reversal continues from the current pose ----
        page.evaluate("shapeCalls.length=0;setFixture(true)");page.wait_for_timeout(300)
        mid=page.evaluate('pose()');page.evaluate('setFixture(false)')
        first=page.evaluate('pose()');shot('12-reversing')
        assert abs(first['lidTop']-mid['lidTop'])<2,(mid,first)
        page.wait_for_timeout(1900)
        assert page.evaluate('pose()')['lidTop']==LID_CLOSED and shapes()[-1]=='closed',shapes()
        page.evaluate('setFixture(true)');page.wait_for_timeout(1500)
        again=page.evaluate('pose()')
        assert abs(again['lidTop']-LID_OPEN)<=1 and again['brand']=='hidden' and shapes()[-1]=='open',(again,shapes())
        print('PASS rapid_reversal_continues_from_the_current_pose_without_a_stale_clip')

        # ---- a dialog during the motion always gets the whole window ----
        page.evaluate("shapeCalls.length=0;setFixture(false)");page.wait_for_timeout(120)
        page.evaluate("openModal('mSet')");page.wait_for_timeout(80)
        assert shapes()[-1]=='modal',shapes()
        page.evaluate("closeModal('mSet')");page.wait_for_timeout(2200)
        assert shapes()[-1]=='closed' and page.evaluate('pose()')['lidTop']==LID_CLOSED,shapes()
        print('PASS a_dialog_during_the_motion_gets_the_whole_window')

        # ---- reduced motion: the pose and the clip switch immediately, nothing is tracked ----
        page.emulate_media(reduced_motion='reduce')
        page.evaluate("shapeCalls.length=0;setFixture(false)");page.wait_for_timeout(120)
        reduced=page.evaluate('pose()')
        # Already clipped to the closed shape, so nothing needs sending; the point is: no lid tracking.
        assert reduced['lidTop']==LID_CLOSED and reduced['brand']=='visible' and all(c=='closed' for c in shapes()),(reduced,shapes())
        page.evaluate("shapeCalls.length=0;setFixture(true)");page.wait_for_timeout(120)
        assert abs(page.evaluate('pose()')['lidTop']-LID_OPEN)<=1 and shapes()==['open'],shapes()
        page.emulate_media(reduced_motion='no-preference')
        print('PASS reduced_motion_switches_pose_and_clip_without_tracking')
        assert not errors,errors
    finally:
        browser.close()

board=Image.new('RGB',(5*560,3*604),'#f1e6cf');draw=ImageDraw.Draw(board)
for i,(name,png) in enumerate(frames):
    x=(i%5)*560;y=(i//5)*604
    board.paste(Image.open(png).convert('RGB'),(x,y));draw.text((x+10,y+584),name,fill='#795b31')
board.save(OUT/'motion-board.png')
(OUT/'result.json').write_text(json.dumps({'frames':[n for n,_ in frames]},indent=1),encoding='utf-8')
print('MOTION_BOARD',OUT/'motion-board.png')
print('RESULT failures=0')
