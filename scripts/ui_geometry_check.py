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

        # ---------- microphone modes and standalone driver route ----------
        page.evaluate("()=>setFixture(true,'call_active')")
        page.wait_for_timeout(400)
        assert page.locator('.mic-tag').count()==0
        assert page.locator('.call-guidance button').inner_text()=='改用电脑麦克风'
        page.locator('.call-guidance button').click()
        page.locator('#micPrimary').wait_for(state='visible');page.wait_for_timeout(350)
        assert page.locator('#micChoiceText').inner_text()=='电脑麦克风（推荐）'
        page.locator('#micChoice').click()
        assert page.locator('[data-mic-mode]:visible').count()==3
        page.locator('[data-mic-mode="stereo"]').click()
        assert '实验验证中' in page.locator('#micStatus').inner_text()
        assert page.locator('#micPrimary').inner_text()=='查看高级控制'
        page.evaluate("calls.length=0")
        page.locator('#micPrimary').click()
        page.wait_for_timeout(400)
        assert page.locator('#mAdvanced').evaluate("e=>e.classList.contains('open')")
        assert page.evaluate("calls.some(c=>c[0].includes('wpods')||['setmicmode','usbipsetup','reconnect','connect','disconnect'].includes(c[0]))")==False
        print("PASS experimental_mic_opens_driver_status_without_install_routing_or_reconnect")
        page.evaluate("()=>{closeModal('mAdvanced');guideMode='legacy';calls.length=0;openMic()}")
        page.wait_for_timeout(400)
        assert '旧高音质偏好已停用' in page.locator('#micStatus').inner_text()
        assert page.locator('#micPrimary').inner_text()=='使用电脑麦克风'
        assert page.evaluate("calls.some(c=>c[0]==='setmicmode')")==False
        page.locator('#micPrimary').click()
        page.wait_for_timeout(400)
        assert page.evaluate("calls.filter(c=>c[0]==='setmicmode')")==[['setmicmode','computer']]
        print("PASS stale_preference_is_not_silently_applied_and_can_be_cleared_explicitly")
        page.evaluate("()=>{setFixture(true,'ready');openMic()}")
        page.wait_for_timeout(400)
        page.locator('#micChoice').click()
        page.locator('[data-mic-mode="airpods"]').click()
        assert page.locator('#micPrimary').inner_text()=='应用并重连'
        print("PASS ordinary_mic_still_offered")
        
        # ---------- the optional one-image flow ----------
        page.evaluate("guideStatus='absent';openMicFlow()")
        page.wait_for_timeout(1100)
        assert page.locator('#mMicFlow .flow-step').count()==4
        flow=page.locator('#mMicFlow').inner_text()
        assert all(t in flow for t in ("检查环境","独立签名驱动","高级控制","试一次通话","管理员权限，会改变蓝牙适配器工作方式","不覆盖你后来的手动选择"))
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
            if(cmd==='radiosessioninfo')return {active:radioMenuFixture,matches:radioMenuFixture,available:radioMenuFixture,
              observation:radioMenuFixture?{channelOpen:true,leftBattery:100,rightBattery:0,caseBattery:null,batteryAt:Math.floor(Date.now()/1000)-172800,
                primaryEar:'InEar',secondaryEar:'InCase',earsAt:Math.floor(Date.now()/1000)-600}:null};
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
        page.wait_for_function("()=>document.getElementById('radioMenuState').textContent.includes('左 100% · 右 0% · 盒 未知')")
        ok('advanced_observation_displays_zero_and_unknown', '主耳 入耳 · 副耳 盒内' in page.locator('#radioMenuState').inner_text())
        report=page.locator('#radioMenuState').inner_text()
        ok('advanced_observation_marks_battery_and_wear_report_age',
           '2 天前上报' in report and '10 分钟前上报' in report)
        page.screenshot(path=shots/'advanced-observed.png')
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
           '仍未确认' in page.locator('#radioMenuState').inner_text())
        page.evaluate("()=>{radioMenuFixture=false;window.__event('radiomenu',false)}")
        ok('advanced_menu_opens_for_a_live_session_and_hides_on_close',
           not page.locator('#radioMenu').is_visible() and page.locator('#radioStart').is_visible())
        page.evaluate("""()=>{devices=[{id:'020000000001',apple:true,connected:true}];selectedDeviceId='020000000001'}""")
        page.locator('#radioStart').click()
        page.wait_for_function("()=>calls.some(c=>c[0]==='startembeddedradio'&&c[1]==='020000000001')")
        page.evaluate("()=>window.__event('radiostopped','RecoveryRequired')")
        ok('advanced_start_uses_the_selected_peer_and_reports_pending_recovery',
           not page.locator('#radioStart').is_disabled() and '尚待恢复' in page.locator('#radioMenuState').inner_text())
        page.evaluate("()=>window.__event('radiostopped','NoCompatibleWinUsb')")
        ok('advance_preflight_no_compatible_driver_preserves_native_connection',
           '没有匹配' in page.locator('#radioMenuState').inner_text() and
           '未开始切换' in page.locator('#radioMenuState').inner_text() and not page.locator('#radioMenu').is_visible())
        page.screenshot(path=shots/'advanced-no-compatible-driver.png')
        page.evaluate("()=>window.__event('radiostopped','WinUsbCompatibilityUnavailable')")
        ok('advanced_preflight_unknown_is_not_presented_as_a_match',
           '尚未确认' in page.locator('#radioMenuState').inner_text() and not page.locator('#radioMenu').is_visible())
        page.evaluate("()=>closeModal('mAdvanced')")
        page.wait_for_function("()=>!document.getElementById('mAdvanced').classList.contains('open')")
        page.evaluate("""()=>{const previousRpc=rpc;rpc=async(cmd,...args)=>{
          if(cmd==='getversion')return '1.9.79';
          if(cmd==='doupdate')return new Promise(resolve=>window.finishUpdateFixture=resolve);
          return previousRpc(cmd,...args);
        };showUpdate({ver:'1.9.80',url:''})}""")
        page.locator('#updGo').click()
        page.wait_for_function("()=>typeof window.finishUpdateFixture==='function'")
        page.evaluate("()=>window.__event('updateprogress',{phase:'download',line:'ghproxy',bytes:31457280,total:62914560})")
        ok('update_modal_displays_measured_download_progress',
           page.locator('#updProgress').is_visible() and page.locator('#updProgress').evaluate('(e)=>e.value')==50
           and 'GH-Proxy' in page.locator('#updState').inner_text() and page.locator('#updGo').is_disabled())
        page.wait_for_function("()=>getComputedStyle(document.getElementById('mUpd')).opacity==='1'&&getComputedStyle(document.querySelector('#mUpd .dlg')).transform==='none'")
        page.screenshot(path=shots/'update-download-progress.png')
        page.evaluate("()=>window.finishUpdateFixture('下载或校验未完成，请重试或打开发布页。')")
        page.wait_for_function("()=>!document.getElementById('updGo').disabled")
        ok('update_failure_keeps_retry_and_manual_release_path',
           not page.locator('#updProgress').is_visible() and page.locator('#mUpd').get_by_role('button',name='打开发布页',exact=True).is_visible()
           and '请重试' in page.locator('#updState').inner_text())
        assert not errors,errors
    finally:
        browser.close()
print("RESULT failures=0")
