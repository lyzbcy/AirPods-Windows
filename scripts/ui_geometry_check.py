"""Offline Chromium geometry, hit-target and wizard checks for the real page.

Runs the built page with synthetic devices and a stubbed host bridge: no app process, no
Bluetooth, no network. The open/close motion itself is covered by ui_case_motion_check.py.
Run after webui/build_ui.ps1: python scripts/ui_geometry_check.py
"""
from pathlib import Path
from playwright.sync_api import sync_playwright
import os
root=Path(__file__).resolve().parents[1]
edge=Path(os.environ.get("ProgramFiles(x86)",r"C:\Program Files (x86)"))/"Microsoft/Edge/Application/msedge.exe"
shots=Path(os.environ['TEMP'])/'airpods-case-geometry';shots.mkdir(exist_ok=True)
# Everything the host would answer in these scenarios; anything else resolves to true.
STUB="""()=>{window.calls=[];window.guideStatus='unsupported';window.guideMode='computer';
rpc=async(cmd,...args)=>{calls.push([cmd,...args]);
  if(cmd==='list'||cmd==='statuspoll')return JSON.stringify(devices);
  if(cmd==='getwpodsstatus')return guideStatus;if(cmd==='getmicmode')return guideMode;
  if(cmd==='setmicmode'){guideMode=args[0];return true}
  if(cmd==='wpodssetup'){if(guideStatus==='unsupported')return 'unsupported';return 'started'}
  if(cmd==='wpodssetupcancel')return true;return true}}"""

def ok(name,cond,detail=None):
    assert cond,(name,detail)
    print('PASS',name)

with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=str(edge),headless=True,args=["--disable-gpu"])
    try:
        page=browser.new_page(viewport={"width":560,"height":580})
        errors=[]
        page.on("pageerror",lambda e:errors.append(str(e)))
        # Plain Chromium has no WebView2 bridge; the real host is stubbed right after load.
        page.add_init_script("window.chrome={webview:{postMessage(){}}}")
        page.goto((root/"webui/index_built.html").as_uri())
        page.evaluate(STUB)
        # Two synthetic devices; the selected one is the first.
        page.evaluate("""()=>{window.setFixture=(connected,state='disconnected')=>{
          devices=[{id:'A',name:'AirPods Pro',connected,audioState:state,apple:true,progress:null},
                   {id:'B',name:'AirPods Max',connected:false,audioState:'disconnected',apple:true,progress:null}];
          selectedDeviceId='A';localAction=null;lastActiveProgress=null;progressOutcome=null;caseInspect=false;render();renderProgress()}}""")
        page.wait_for_timeout(700)

        # The empty-state primary action is an add-device entry, not a disabled orb.
        page.evaluate("()=>{devices=[];selectedDeviceId='';localAction=null;lastActiveProgress=null;progressOutcome=null;caseInspect=false;calls=[];render();renderProgress()}")
        page.wait_for_timeout(1100)
        page.locator('#orbClosed').click()
        ok('empty_primary_button_opens_the_existing_add_device_flow',
           page.locator('#mHelp').is_visible() and page.evaluate("calls.some(c=>c[0]==='add')")
           and page.locator('#orbClosed').text_content().strip()=='先添加耳机')
        page.evaluate("()=>closeModal('mHelp')")
        page.wait_for_timeout(350)

        # ---------- closed: brand and one primary action, nothing else to decide ----------
        page.evaluate("()=>setFixture(false)")
        page.wait_for_timeout(1100)
        closed=page.evaluate("""()=>{const q=s=>document.querySelector(s),r=e=>{const b=e.getBoundingClientRect();return {t:b.top,b:b.bottom,l:b.left,r:b.right,w:b.width,h:b.height}},
          main=q('.case-main'),btn=q('#orbClosed'),b=r(btn),m=r(main),rail=q('.device-rail'),list=q('#devices'),wall=r(q('.lid-wall.front')),base=r(q('.case-base'));
          const hit=(e,x=.5,y=.5)=>{const c=r(e);return document.elementFromPoint(c.l+x*c.w,c.t+y*c.h)?.closest('button')===e};
          return {state:q('#caseShell').dataset.case,brandOpacity:getComputedStyle(q('.brand')).opacity,detailHidden:getComputedStyle(q('.detail')).visibility==='hidden',
            labelText:btn.textContent.trim(),buttonHeight:b.h>=56,buttonFit:b.t>=m.t&&b.b<=m.b&&b.l>=m.l&&b.r<=m.r,buttonCentered:Math.abs((b.l+b.r-m.l-m.r)/2)<2,buttonHit:hit(btn),
            logoHeight:r(q('.appicon')).h>=88,title:q('.brand h1').textContent,noScroll:main.scrollHeight<=main.clientHeight+1,
            twoDevices:list.children.length===2,deviceListFits:list.scrollHeight<=list.clientHeight+1,railFits:rail.scrollHeight<=rail.clientHeight+1,
            feedbackOneLine:r(q('.rail-issue')).h<36&&q('.rail-issue').scrollWidth<=q('.rail-issue').clientWidth+1,
            wallTop:Math.round(wall.t),baseTop:Math.round(base.t),baseBottom:Math.round(base.b),baseLeft:Math.round(base.l),baseRight:Math.round(base.r),
            windowButtons:[...document.querySelectorAll('#topbar button')].map(e=>{const c=r(e);return {size:c.w>=36&&c.h>=36,
              onLid:c.t>=wall.t-1&&c.b<=base.t-1,hit:[.5,.25,.75].every(x=>hit(e,x,.5))&&hit(e,.5,.25)&&hit(e,.5,.75)}})}}""")
        ok("closed_shows_brand_and_a_single_primary_action",
           closed['state']=='closed' and closed['brandOpacity']=='1' and closed['detailHidden'] and closed['labelText']=='连接耳机'
           and closed['buttonHeight'] and closed['buttonFit'] and closed['buttonCentered'] and closed['buttonHit'],closed)
        ok("closed_brand_title_and_avatar_match_the_approved_artwork",closed['logoHeight'] and closed['title']=='AirPods 小助手',closed)
        ok("closed_rail_shows_both_devices_without_scrolling",closed['twoDevices'] and closed['deviceListFits'] and closed['railFits'] and closed['noScroll'],closed)
        ok("rail_feedback_entry_stays_on_one_line",closed['feedbackOneLine'],closed)
        ok("case_sits_on_the_hinge_at_the_documented_geometry",
           closed['wallTop']==102 and closed['baseTop']==196 and closed['baseBottom']==574 and closed['baseLeft']==8 and closed['baseRight']==552,closed)
        ok("window_buttons_are_36px_on_the_lid_and_clickable",all(all(c.values()) for c in closed['windowButtons']),closed['windowButtons'])
        page.screenshot(path=str(shots/'closed.png'))

        # ---------- gestures: the lid drags, the grip resizes, the buttons do neither ----------
        page.evaluate("()=>{window.gestureCalls=[];rpc=async cmd=>{gestureCalls.push(cmd);return true}}")
        page.locator('.case-lid-wrap').dispatch_event('mousedown',{'button':0})
        page.locator('#resizeGrip').dispatch_event('mousedown',{'button':0})
        page.locator('#topbar button').first.dispatch_event('mousedown',{'button':0})
        page.locator('.brand h1').dispatch_event('mousedown',{'button':0})
        assert page.evaluate("gestureCalls")==['windrag','winresize','windrag'],page.evaluate("gestureCalls")
        print("PASS drag_and_resize_bridges_exclude_window_buttons")
        page.evaluate(STUB)

        # ---------- open: one status card, one split action, one collapsible diagnostics row ----------
        page.evaluate("()=>setFixture(true,'ready')")
        page.wait_for_timeout(1300)
        opened=page.evaluate("""()=>{const q=s=>document.querySelector(s),r=e=>{const b=e.getBoundingClientRect();return {t:b.top,b:b.bottom,l:b.left,r:b.right,h:b.height}},
          detail=q('.detail'),faces=[...q('.case-lid').children].map(r).filter(x=>x.h>1),orb=q('#orb');
          return {state:q('#caseShell').dataset.case,brandHidden:getComputedStyle(q('.brand')).visibility==='hidden',
            orbText:orb.textContent.trim(),status:q('.status-copy strong').textContent.trim(),device:q('.status-copy span').textContent,audio:q('.status-audio').textContent.trim(),
            lidTop:Math.round(Math.min(...faces.map(f=>f.t))),lidBottom:Math.max(...faces.map(f=>f.b)),baseTop:r(q('.case-base')).t,
            lidInside:faces.every(f=>f.l>=7.5&&f.r<=552.5),groupButtons:q('#actionGroup').querySelectorAll('button').length,
            detailFits:detail.scrollHeight<=detail.clientHeight+1,advancedBottom:r(q('#caseAdvanced')).b,detailBottom:r(detail).b}}""")
        ok("open_shows_status_split_action_and_diagnostics_without_scrolling",
           opened['state']=='open' and opened['brandHidden'] and opened['orbText']=='断开连接' and opened['status']=='已连接' and opened['device']=='AirPods Pro'
           and opened['audio']=='播放状态 · 请试听' and opened['groupButtons']==2 and opened['detailFits']
           and opened['advancedBottom']<=opened['detailBottom']+1,opened)
        ok("open_lid_stands_on_the_hinge_inside_the_window",
           33<=opened['lidTop']<=34 and opened['lidBottom']<=opened['baseTop']+1 and opened['lidInside'],opened)
        reconnect=page.locator('[data-act="reconnect"]')
        assert reconnect.is_visible() and reconnect.locator('..').get_attribute('id')=='actionGroup'
        assert reconnect.evaluate("e=>{const c=e.getBoundingClientRect();return document.elementFromPoint(c.x+c.width/2,c.y+c.height/2)?.closest('button')===e}")
        reconnect.click();page.wait_for_timeout(150)
        assert page.evaluate("calls.filter(c=>c[0]==='reconnect')")==[['reconnect','A']]
        print("PASS ready_device_reconnect_button_hit_and_rpc")
        page.wait_for_timeout(900)
        page.evaluate("()=>{localAction=null;devices[0].progress={action:'disconnect',phase:'down',step:2,steps:3,reconnecting:true};devices[0].audioState='down_pending';render()}")
        assert page.locator('[data-act="reconnect"]').count()==0
        assert '重新连接' in page.locator('#progressTitle').inner_text()
        print("PASS reconnect_progress_hides_the_duplicate_button")
        page.screenshot(path=str(shots/'open.png'))

        # ---------- failure: help, feedback and retry stay above the fold ----------
        for state,connected,help_text in (("link_failed",False,"打开 Windows 蓝牙设置"),("audio_failed",True,"打开 Windows 声音设置")):
            page.evaluate("([c,s])=>{setFixture(c,s);lastActiveProgress={id:'A',action:'connect'};renderProgress()}",[connected,state])
            page.wait_for_timeout(900)
            first=page.evaluate("""()=>{const q=s=>document.querySelector(s),b=q('.case-base').getBoundingClientRect(),seen=e=>{const c=e.getBoundingClientRect();return getComputedStyle(e).display!=='none'&&c.bottom<=b.bottom+1&&c.top>=b.top};
              return {help:seen(q('#progressHelp'))&&q('#progressHelp').textContent,issue:seen(q('#progressIssue')),retry:seen(q('#orb')),advanced:seen(q('#caseAdvanced')),
                audioRowHidden:getComputedStyle(q('.status-audio')).display==='none',scrollable:q('.detail').scrollHeight>q('.detail').clientHeight}}""")
            ok("failure_%s_keeps_help_feedback_and_retry_on_the_first_screen"%state,
               first['help']==help_text and first['issue'] and first['retry'] and first['advanced'] and first['audioRowHidden'],first)
        page.screenshot(path=str(shots/'failure.png'))

        # ---------- long names and long reasons wrap instead of overflowing ----------
        page.evaluate("""()=>{devices=[{id:'A',name:'测试设备 VeryLongHeadsetNameWithNoSpaces012345678901234567890',connected:true,audioState:'ready',apple:true,progress:null}];
          selectedDeviceId='A';render();const p=document.querySelector('#progressPanel');p.hidden=false;
          document.querySelector('#progressTitle').textContent='连接检查完成 · 请试听 · 超长设备名称ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789';
          document.querySelector('#progressWhy').textContent='已核实的技术状态需要完整展示，长文本不能碰到圆角或者溢出容器。'.repeat(6)}""")
        page.wait_for_timeout(600)
        text=page.evaluate("""()=>{const main=document.querySelector('.case-main'),panel=document.querySelector('#progressPanel');
          return {safe:[...document.querySelectorAll('.case-summary .status-copy strong,#progressTitle,#progressWhy')].every(e=>e.scrollWidth<=e.clientWidth+1),
            scrollable:main.scrollHeight>main.clientHeight||document.querySelector('.detail').scrollHeight>document.querySelector('.detail').clientHeight,
            padding:parseFloat(getComputedStyle(panel).paddingLeft)>=12}}""")
        ok("long_text_wraps_and_the_detail_area_scrolls",text['safe'] and text['scrollable'] and text['padding'],text)

        # ---------- the single microphone entry: a hint on the status card, guidance during a call ----------
        page.evaluate("()=>setFixture(true,'call_active')")
        page.wait_for_timeout(400)
        assert page.locator('.mic-tag').count()==0
        assert page.locator('.call-guidance button').inner_text()=='改用电脑麦克风'
        print("PASS unsupported_system_offers_the_computer_mic_instead_of_a_hidden_feature")
        # The stubbed host and the page's cached answer must agree, as they do in the real app.
        page.evaluate("()=>{guideStatus='absent';micSetService('absent');micSavedMode='computer'}")
        # A call on the ordinary earbud mic is exactly when the upgrade matters: point at the same picker.
        assert page.locator('.mic-tag').count()==0
        assert page.locator('.call-guidance button').inner_text()=='一键升级高音质通话'
        print("PASS a_plain_mic_call_offers_the_upgrade_through_the_same_picker")
        page.evaluate("()=>setFixture(true,'ready')")
        page.wait_for_timeout(400)
        tag=page.locator('.mic-tag')
        assert tag.count()==1 and tag.inner_text()=='高音质通话 ›'
        tag.click();page.wait_for_timeout(500)
        assert page.locator('#mMic').evaluate("e=>e.classList.contains('open')")
        print("PASS supported_system_gets_one_status_card_hint_that_opens_the_single_picker")
        page.evaluate("()=>{closeModal('mMic');micSavedMode='stereo';renderOrb()}")
        page.wait_for_timeout(500)
        assert page.locator('.mic-tag.on').count()==1,page.evaluate("()=>[micOs,micService,micSavedMode,micDraftMode,setup.phase,devices[0].connected,devices[0].audioState,document.querySelector('.case-summary').innerHTML.slice(0,240)]")
        assert page.locator('.mic-tag.on').inner_text()=='高音质通话 ✓'
        page.evaluate("()=>{devices[0].progress={action:'connect',phase:'link',step:2,steps:4};devices[0].audioState='link_pending';render()}")
        assert page.locator('.mic-tag').count()==0
        print("PASS enabled_state_is_shown_and_the_hint_hides_while_busy")

        # ---------- the one-click wizard on the real page, driven by host events ----------
        page.evaluate("()=>{guideStatus='absent';guideMode='computer';calls.length=0;setFixture(true,'ready')}")
        page.locator('#caseAdvanced summary').click()
        page.locator('#caseTools button',has_text='通话麦克风').click()
        page.locator('#micPrimary').wait_for(state='visible');page.wait_for_timeout(350)
        assert page.locator('#micChoiceText').inner_text()=='电脑麦克风（推荐）'
        page.locator('#micChoice').click()
        assert page.locator('[data-mic-mode]:visible').count()==3
        page.locator('[data-mic-mode="stereo"]').click()
        assert '尚未安装' in page.locator('#micStatus').inner_text()
        assert page.locator('#micPrimary').inner_text()=='一键配置'
        assert not page.locator('#setupSteps').is_visible()
        print("PASS one_picker_three_modes_and_a_single_button_to_start")
        page.locator('#micPrimary').click();page.wait_for_timeout(250)
        assert page.evaluate("calls.filter(c=>c[0]==='wpodssetup').length")==1
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode'||['openwpodsdownload','reconnect','connect','disconnect'].includes(c[0]))")==False
        steps=page.locator('#setupSteps')
        assert steps.is_visible() and steps.locator('.setup-step').count()==4
        assert steps.locator('.setup-step.done .setup-note').inner_text()=='系统版本符合要求 · 已检测到这副耳机'
        assert '选择最快的下载线路' in steps.locator('[data-step="download"] .setup-note').inner_text()
        assert page.locator('#micPrimary').inner_text()=='取消下载'
        assert page.locator('[data-mic-mode="stereo"]').is_disabled()
        print("PASS starting_setup_shows_real_stages_and_offers_only_cancel")
        page.evaluate("""()=>{const total=99220852;window.__event('setupprogress',{phase:'download',bytes:total/2,total:total,speed:734003,line:'ghproxy'})}""")
        page.wait_for_timeout(450)
        note=steps.locator('[data-step="download"] .setup-note').inner_text()
        assert '50%' in note and '47.3 MB / 94.6 MB' in note and '0.7 MB/s' in note and 'GH-Proxy 镜像' in note,note
        assert steps.locator('.setup-bar em').evaluate("e=>Math.round(e.getBoundingClientRect().width/e.parentElement.getBoundingClientRect().width*100)")==50
        print("PASS download_progress_is_the_reported_fraction_with_speed_and_line")
        page.evaluate("window.__event('setupprogress',{phase:'install',detail:'uac',service:'absent',elapsed:0})")
        page.wait_for_timeout(200)
        assert '管理员权限' in steps.locator('[data-step="install"] .setup-note').inner_text()
        assert '官方 SHA-256 校验通过' in steps.locator('[data-step="download"] .setup-note').inner_text()
        assert page.locator('#micPrimary').is_disabled() and page.locator('#micPrimary').inner_text()=='安装进行中…'
        page.evaluate("window.__event('setupprogress',{phase:'install',detail:'installer',service:'stopped',elapsed:12})")
        page.wait_for_timeout(200)
        install_note=steps.locator('[data-step="install"] .setup-note').inner_text()
        assert '我接受 → 下一步 → 安装' in install_note and '已等待 12 秒' in install_note,install_note
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode')")==False
        print("PASS installer_stage_explains_the_two_clicks_and_waits_for_the_host")
        page.screenshot(path=str(shots/'wizard.png'))
        page.evaluate("guideStatus='running';window.__event('setupdone',{status:'ok'})")
        page.wait_for_timeout(900)
        assert page.evaluate("calls.filter(c=>c[0]==='setmicmode')")==[['setmicmode','stereo']]
        assert page.evaluate("calls.filter(c=>['reconnect','connect','disconnect'].includes(c[0]))")==[['reconnect','A']]
        assert steps.locator('[data-step="enable"].done').count()==1
        assert page.locator('#micStatus').inner_text()=='高音质通话已开启'
        assert page.locator('#micPrimary').inner_text()=='完成'
        print("PASS a_running_service_is_detected_then_saved_and_reconnected_automatically")
        page.locator('#micPrimary').click();page.wait_for_timeout(400)
        assert not page.locator('#mMic').evaluate("e=>e.classList.contains('open')")
        page.evaluate("localAction=null;devices[0].progress=null;devices[0].audioState='ready';render()")
        page.wait_for_timeout(400)
        assert page.locator('.mic-tag.on').count()==1
        print("PASS finishing_the_wizard_returns_to_the_card_with_the_enabled_hint")

        # ---------- cancel, failure, declined elevation, unsupported system ----------
        def reopen_where_nothing_is_installed():
            # A fresh wizard state, as after restarting the app on a machine without WPods.
            page.evaluate("()=>{guideStatus='absent';guideMode='computer';calls.length=0;setup.phase='idle';setup.errorKind='';openMic()}")
            page.wait_for_timeout(350)
            page.locator('#micChoice').click()
            page.locator('[data-mic-mode="stereo"]').click()
            assert page.locator('#micPrimary').inner_text()=='一键配置'
        def start():
            page.locator('#micPrimary').click();page.wait_for_timeout(250)
        note_of=lambda step:steps.locator('[data-step="%s"] .setup-note'%step).inner_text()

        reopen_where_nothing_is_installed();start()
        page.locator('#micPrimary').click();page.wait_for_timeout(450)
        assert page.evaluate("calls.filter(c=>c[0]==='wpodssetupcancel').length")==1
        assert not steps.is_visible() and page.locator('#micPrimary').inner_text()=='一键配置'
        assert page.locator('[data-mic-mode="computer"]').is_enabled()
        print("PASS cancelling_the_download_stops_the_job_and_restores_the_start_button")

        reopen_where_nothing_is_installed();start()
        page.evaluate("window.__event('setupdone',{status:'fail',phase:'download',code:'hash'})");page.wait_for_timeout(150)
        assert steps.locator('[data-step="download"].failed').count()==1 and '校验值对不上' in note_of('download')
        assert page.locator('#micPrimary').inner_text()=='重试' and page.locator('#micPrimary').is_enabled()
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode')")==False
        print("PASS a_failed_download_is_explained_and_offers_a_retry")

        reopen_where_nothing_is_installed();start()
        page.evaluate("window.__event('setupprogress',{phase:'install',detail:'uac',service:'absent',elapsed:0})")
        page.evaluate("window.__event('setupdone',{status:'cancelled'})");page.wait_for_timeout(150)
        assert page.locator('#micStatus').inner_text()=='安装已取消'
        assert page.locator('#micPrimary').inner_text()=='重新安装'
        assert steps.locator('[data-step="download"].done').count()==1 and steps.locator('[data-step="install"].failed').count()==1
        print("PASS declined_elevation_is_reported_as_cancelled_with_a_reinstall_button")

        reopen_where_nothing_is_installed();start()
        page.evaluate("()=>{window.__event('setupprogress',{phase:'install',detail:'installer',service:'absent',elapsed:5});window.__event('setupdone',{status:'ok'})}")
        page.wait_for_timeout(300)
        # The installer window closed but WPods is not on the machine: never announced as ready.
        assert page.locator('#micStatus').inner_text()=='安装已取消'
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode')")==False
        print("PASS an_installer_that_left_nothing_behind_is_not_announced_as_ready")

        reopen_where_nothing_is_installed();start()
        page.evaluate("()=>{guideStatus='inactive';window.__event('setupdone',{status:'ok'})}")
        page.wait_for_timeout(250)
        assert page.locator('#micStatus').inner_text()=='等待 WPods 后台服务启动'
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode')")==False
        page.evaluate("()=>{setup.pollLeft=0}")
        page.wait_for_timeout(2400)
        assert steps.locator('[data-step="install"].failed').count()==1 and '没检测到 WPods 后台服务' in note_of('install')
        assert page.locator('#micPrimary').inner_text()=='重试'
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode')")==False
        print("PASS a_service_that_never_appears_is_reported_not_enabled")

        page.evaluate("()=>{guideStatus='unsupported';guideMode='computer';calls.length=0;setup.phase='idle';setup.errorKind='';closeModal('mMic')}")
        page.wait_for_timeout(400)
        page.evaluate("()=>openMic()");page.wait_for_timeout(350)
        page.locator('#micChoice').click()
        page.locator('[data-mic-mode="stereo"]').click()
        assert '不符合要求' in page.locator('#micStatus').inner_text()
        assert page.locator('#micPrimary').is_disabled() and not steps.is_visible()
        page.locator('#micChoice').click()
        page.locator('[data-mic-mode="airpods"]').click()
        assert page.locator('#micPrimary').is_enabled() and page.locator('#micPrimary').inner_text()=='应用并重连'
        assert page.evaluate("calls.some(c=>c[0]==='wpodssetup')")==False
        print("PASS an_unsupported_system_keeps_the_ordinary_modes_and_never_starts_the_setup")

        # ---------- the optional one-image flow ----------
        page.evaluate("guideStatus='absent';openMicFlow()")
        page.wait_for_timeout(1100)
        assert page.locator('#mMicFlow .flow-step').count()==4
        flow=page.locator('#mMicFlow').inner_text()
        assert all(t in flow for t in ("检查环境","一键下载安装","你只需点两次","试一次通话","管理员权限，会改变蓝牙适配器工作方式","不覆盖你后来的手动选择"))
        page.locator('#mMicFlow .dlg').screenshot(path=str(shots/'mic-flow.png'),animations='disabled')
        page.locator('#mMicFlow .row button').click();page.wait_for_timeout(400)
        assert page.locator('#mMic').evaluate("e=>e.classList.contains('open')")
        print("PASS the_optional_flow_explains_the_same_four_steps_in_plain_words")

        page.evaluate("""()=>{closeModal('mMic');window.usbIpFixture={driver:'running',recovery:'record'};window.radioMenuFixture=false;window.recoveryFixture='winusb-bound';
          const previousRpc=rpc;rpc=async(cmd,...args)=>{
            if(cmd==='usbipstatus')return usbIpFixture;
            if(cmd==='usbipavailable')return true;
            if(cmd==='usbipsetup'){calls.push([cmd]);return 'started'}
            if(cmd==='confirmradiorecovery'){
              if(recoveryFixture==='original-driver-started')usbIpFixture.recovery='no-record';
              return recoveryFixture;
            }
            if(cmd==='radioworker')return true;
            if(cmd==='startembeddedradio'){calls.push([cmd,...args]);return 'Starting'}
            if(cmd==='stopembeddedradio'){calls.push([cmd]);return true}
            if(cmd==='radiomenustatus')return radioMenuFixture;
            if(cmd==='radiomenu'){calls.push([cmd]);return radioMenuFixture}
            return previousRpc(cmd,...args);
          };openAdvanced()}""")
        page.wait_for_function("""()=>document.getElementById('usbipInstallState').textContent.includes('恢复记录仍在')""")
        driver_status=page.locator('#usbipInstallState')
        ok('advanced_status_keeps_installed_driver_separate_from_available_controls',
           '驱动已安装并运行' in driver_status.inner_text() and not page.locator('#radioMenu').is_visible()
           and driver_status.bounding_box()['y'] < page.locator('#mAdvanced .flow').bounding_box()['y']
           and not page.locator('#usbipInstall').is_visible())
        page.locator('#usbipRecovery').click()
        page.wait_for_function("()=>document.getElementById('usbipInstallState').textContent.includes('仍绑定 WinUSB')")
        ok('advanced_recovery_check_keeps_the_action_until_recovery_is_verified',
           page.locator('#usbipRecovery').is_visible() and '恢复记录仍在' in driver_status.inner_text())
        page.evaluate("()=>{recoveryFixture='original-driver-started'}")
        page.locator('#usbipRecovery').click()
        page.wait_for_function("()=>document.getElementById('usbipRecovery').hidden")
        ok('advanced_recovery_check_retires_verified_record', '恢复记录已清除' in driver_status.inner_text())
        page.evaluate("()=>{usbIpFixture={driver:'incomplete',recovery:'no-record'};refreshUsbIpStatus()}")
        page.locator('#usbipInstall').click()
        ok('advanced_explicit_install_is_available_for_incomplete_driver',
           page.evaluate("calls.filter(c=>c[0]==='usbipsetup').length===1") and page.locator('#usbipInstall').is_disabled())
        page.evaluate("()=>{usbIpFixture={driver:'registered',recovery:'no-record'};window.__event('usbipdone',{code:'restart'})}")
        page.wait_for_function("""()=>document.getElementById('usbipInstallState').textContent.includes('部分组件尚未运行')""")
        ok('advanced_install_result_reports_restart_without_claiming_controls',
           '要求重启' in driver_status.inner_text() and not page.locator('#usbipInstall').is_visible())
        page.evaluate("()=>{radioMenuFixture=true;window.__event('radiomenu',true)}")
        page.locator('#radioMenu').click()
        page.wait_for_function("()=>calls.some(c=>c[0]==='radiomenu')")
        page.locator('#radioStop').click()
        page.wait_for_function("()=>document.getElementById('radioStop').disabled")
        ok('stopping_radio_control_waits_for_worker_exit_before_reenabling_start',
           not page.locator('#radioStart').is_visible() and '正在结束' in page.locator('#radioMenuState').inner_text())
        page.evaluate("()=>{radioMenuFixture=false;window.__event('radiostopped','Restored')}")
        ok('ending_control_reports_original_driver_recovery_only_with_receipt',
           '已确认恢复' in page.locator('#radioMenuState').inner_text())
        page.evaluate("()=>window.__event('radiostopped','RecoveryUnconfirmed')")
        ok('ending_control_with_unconfirmed_recovery_presents_unknown',
           '还未确认' in page.locator('#radioMenuState').inner_text())
        page.evaluate("()=>{radioMenuFixture=false;window.__event('radiomenu',false)}")
        ok('advanced_menu_opens_for_a_live_session_and_hides_on_close',
           not page.locator('#radioMenu').is_visible() and page.locator('#radioStart').is_visible())
        page.evaluate("""()=>{devices=[{id:'020000000001',apple:true,connected:true}];selectedDeviceId='020000000001'}""")
        page.locator('#radioStart').click()
        page.wait_for_function("()=>calls.some(c=>c[0]==='startembeddedradio'&&c[1]==='020000000001')")
        page.evaluate("()=>window.__event('radiostopped','RecoveryRequired')")
        ok('advanced_start_uses_the_selected_peer_and_reports_pending_recovery',
           not page.locator('#radioStart').is_disabled() and '尚待恢复' in page.locator('#radioMenuState').inner_text())
        assert not errors,errors
    finally:
        browser.close()
print("RESULT failures=0")
