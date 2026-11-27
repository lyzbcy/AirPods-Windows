"""Offline Chromium geometry + hit checks for the two real case states."""
from pathlib import Path
from playwright.sync_api import sync_playwright
import os
root=Path(__file__).resolve().parents[1]
edge=Path(os.environ.get("ProgramFiles(x86)",r"C:\Program Files (x86)"))/"Microsoft/Edge/Application/msedge.exe"
with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=str(edge),headless=True,args=["--disable-gpu"])
    try:
        page=browser.new_page(viewport={"width":560,"height":580})
        page.goto((root/"webui/index_built.html").as_uri())
        page.evaluate("""()=>{devices=[{id:'A',name:'AirPods Pro',connected:false,audioState:'disconnected',apple:true,progress:null},{id:'B',name:'AirPods Max',connected:false,audioState:'disconnected',apple:true,progress:null}];selectedDeviceId='A';render()}""")
        page.wait_for_timeout(1000)
        closed=page.evaluate("""()=>{const shell=document.querySelector('#caseShell'),main=document.querySelector('.case-main'),orb=document.querySelector('#orb'),b=orb.getBoundingClientRect(),m=main.getBoundingClientRect();return {closed:shell.dataset.case==='closed',onlyActionAndBrand:[...main.children].filter(e=>getComputedStyle(e).visibility!=='hidden').every(e=>e.matches('.brand,.detail'))&&[...main.querySelector('.detail').children].every(e=>e.id==='actionGroup'||getComputedStyle(e).visibility==='hidden'),logo:main.querySelector('.appicon').getBoundingClientRect().height>=70,visibleTitle:getComputedStyle(main.querySelector('.title')).display!=='none',noScroll:main.scrollHeight<=main.clientHeight+1,buttonFit:b.top>=m.top&&b.bottom<=m.bottom&&b.left>=m.left&&b.right<=m.right,centered:Math.abs((b.left+b.right-m.left-m.right)/2)<2,hit:document.elementFromPoint((b.left+b.right)/2,(b.top+b.bottom)/2)?.closest('button')===orb,devices:(()=>{const list=document.querySelector('#devices');return list.children.length===2&&list.scrollHeight<=list.clientHeight+1})()}}""")
        assert all(closed.values()),closed
        print("PASS closed_case_brand_and_primary_action_no_scroll",closed)
        shots=Path(os.environ['TEMP'])/'airpods-1.9.58-geometry';shots.mkdir(exist_ok=True)
        page.screenshot(path=str(shots/'closed.png'))
        page.evaluate("""()=>{window.gestureCalls=[];rpc=async(cmd)=>{gestureCalls.push(cmd);return true}}""")
        page.locator('.case-lid-wrap').dispatch_event('mousedown',{'button':0})
        page.locator('#resizeGrip').dispatch_event('mousedown',{'button':0})
        page.locator('#topbar button').first.dispatch_event('mousedown',{'button':0})
        assert page.evaluate("gestureCalls") == ['windrag','winresize']
        print("PASS drag_and_resize_bridges_exclude_window_buttons")
        for state in ["closed","open"]:
            page.evaluate("""s=>{const shell=document.querySelector('#caseShell');shell.dataset.case=s;shell.classList.remove('case-opening','case-closing')}""",state)
            page.wait_for_timeout(1000)
            result=page.evaluate("""s=>{
              const bounds=e=>{const r=e.getBoundingClientRect();return [r.left,r.top,r.right,r.bottom]};
              const checks=[...document.querySelectorAll('#topbar button')].map(e=>{
                const r=e.getBoundingClientRect();const samples=[[.5,.5],[.25,.5],[.75,.5],[.5,.25],[.5,.75]];
                return {size:r.width>=36&&r.height>=36,inside:r.left>=8&&r.right<=552&&r.top>=(s==='closed'?101:32)&&r.bottom<=574,
                  hit:samples.every(([x,y])=>document.elementFromPoint(r.left+x*r.width,r.top+y*r.height)?.closest('button')===e)};
              });
              const lid=bounds(document.querySelector(s==='closed'?'.lid-wall.front':'.lid-inside')),base=bounds(document.querySelector('.case-base'));
              return {checks,lid,base,fit:[lid,base].every(r=> r[0]>=5&&r[2]<=555&&r[1]>=(s==='closed'?101:32)&&r[3]<=574)};
            }""",state)
            print(state,result)
            assert result['fit'] and all(all(c.values()) for c in result['checks']),result
            print("PASS "+state+"_case_geometry_and_button_hit_targets")
        page.evaluate("""()=>{devices=[{id:'A',name:'测试设备 VeryLongHeadsetNameWithNoSpaces012345678901234567890',connected:true,audioState:'ready',apple:true,progress:null}];selectedDeviceId='A';render();let p=document.querySelector('#progressPanel');p.hidden=false;document.querySelector('#progressTitle').textContent='连接检查完成 · 请试听 · 超长设备名称ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789';document.querySelector('#progressWhy').textContent='已核实的技术状态需要完整展示，长文本不能碰到圆角或者溢出容器。'.repeat(4)}""")
        page.wait_for_timeout(1000)
        assert page.locator('#caseSummary').is_visible()
        assert page.locator('#caseAdvanced').is_visible()
        text_check=page.evaluate("""()=>{const main=document.querySelector('.case-main'),panel=document.querySelector('#progressPanel');const safe=[...document.querySelectorAll('.case-summary .status-copy strong,#progressTitle,#progressWhy')].every(e=>e.scrollWidth<=e.clientWidth+1);return {safe,scrollable:document.querySelector('.detail').scrollHeight>document.querySelector('.detail').clientHeight,padding:parseFloat(getComputedStyle(panel).paddingLeft)>=14}}""")
        assert all(text_check.values()),text_check
        print("PASS long_text_wraps_and_scroll_is_available",text_check)
        page.evaluate("""()=>{devices=[{id:'A',name:'AirPods Pro',connected:true,audioState:'ready',apple:true,progress:null},{id:'B',name:'AirPods Max',connected:false,audioState:'disconnected',apple:true,progress:null}];selectedDeviceId='A';localAction=null;lastActiveProgress=null;progressOutcome=null;render();window.reconnectCalls=[];rpc=async(cmd,...args)=>{reconnectCalls.push([cmd,...args]);return cmd==='list'?JSON.stringify(devices):'ok'}}""")
        button=page.locator('[data-act="reconnect"]')
        assert button.is_visible()
        assert button.locator('..').get_attribute('id')=='actionGroup'
        assert page.locator('#actionGroup button').count()==2
        button.scroll_into_view_if_needed()
        page.wait_for_timeout(1000)
        assert button.evaluate("e=>{const r=e.getBoundingClientRect();return document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)?.closest('button')===e}")
        (Path(os.environ['TEMP'])/'airpods-1.9.58-geometry').mkdir(exist_ok=True)
        page.screenshot(path=str(Path(os.environ['TEMP'])/'airpods-1.9.58-geometry'/'reconnect-ready.png'))
        button.click()
        page.wait_for_timeout(100)
        assert page.evaluate("reconnectCalls.filter(x=>x[0]==='reconnect')") == [['reconnect','A']]
        print("PASS ready_device_manual_reconnect_button_hit_and_rpc")
        page.evaluate("""()=>{localAction=null;devices[0].progress={action:'disconnect',phase:'down',step:2,steps:3,reconnecting:true};devices[0].audioState='down_pending';render()}""")
        assert page.locator('[data-act="reconnect"]').count()==0
        assert '重新连接' in page.locator('#progressTitle').inner_text()
        print("PASS reconnect_progress_hides_duplicate_button")
        page.evaluate("""()=>{devices=[{id:'A',name:'AirPods Pro',connected:true,audioState:'ready',apple:true,progress:null}];selectedDeviceId='A';localAction=null;lastActiveProgress=null;progressOutcome=null;render();window.guideCalls=[];window.guideStatus='absent';window.guideMode='computer';rpc=async(cmd,arg)=>{guideCalls.push([cmd,arg]);if(cmd==='getwpodsstatus')return guideStatus;if(cmd==='getmicmode')return guideMode;if(cmd==='setmicmode'){guideMode=arg;return true}if(cmd==='list')return JSON.stringify(devices);return true}}""")
        page.evaluate("micSetService('absent')")
        page.locator('.mic-tag').click()
        page.locator('#micPrimary').wait_for(state='visible')
        assert page.locator('#micChoiceText').inner_text()=='AirPods 麦克风 · 高音质'
        page.locator('#micChoice').click()
        assert page.locator('[data-mic-mode]:visible').count()==3
        page.locator('[data-mic-mode="stereo"]').click()
        assert '尚未安装' in page.locator('#micStatus').inner_text()
        assert page.locator('#micPrimary').inner_text()=='打开官方下载页'
        page.locator('#micPrimary').click()
        assert page.evaluate("guideCalls.filter(x=>x[0]==='openwpodsdownload')")==[['openwpodsdownload',None]]
        assert page.locator('#setupSteps').is_visible()
        assert '等待你完成安装' in page.locator('#setupSteps').inner_text()
        page.wait_for_timeout(250)
        hit=page.locator('#micPrimary').evaluate("""e=>{const r=e.getBoundingClientRect();
            return {y:r.y,height:r.height,hit:document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)?.id,
                modal:document.querySelector('.mic-dlg').getBoundingClientRect().toJSON(),display:getComputedStyle(e.closest('.mic-dlg')).display, rows:getComputedStyle(e.closest('.mic-dlg')).gridTemplateRows, parents:[...e.closest('.mic-dlg').children].map(x=>x.className),
                body:document.querySelector('.mic-body').getBoundingClientRect().toJSON()}}""")
        page.screenshot(path=str(shots/'mic-install-wait.png'))
        assert hit['hit']=='micPrimary',hit
        assert not page.evaluate("guideCalls.some(x=>x[0]==='setmicmode')")
        page.evaluate("guideStatus='running';window.dispatchEvent(new Event('focus'))")
        assert page.locator('#micPrimary').inner_text()=='启用并重连'
        page.wait_for_timeout(350)
        page.evaluate("document.getElementById('toast').classList.remove('show')")
        page.wait_for_timeout(300)
        page.screenshot(path=str(shots/'mic-mode.png'))
        page.locator('#mMic .mic-link').click()
        assert page.locator('#mMicFlow').is_visible()
        assert page.locator('#mMicFlow .flow-step').count()==4
        page.wait_for_timeout(900)
        page.screenshot(path=str(shots/'mic-flow.png'))
        page.set_viewport_size({'width':560,'height':900})
        page.evaluate("document.querySelector('#mMicFlow .dlg').style.maxHeight='none'")
        page.locator('#mMicFlow .dlg').screenshot(path=str(shots/'mic-flow-poster.png'),animations='disabled')
        page.evaluate("document.querySelector('#mMicFlow .dlg').style.maxHeight=''")
        page.set_viewport_size({'width':560,'height':580})
        page.locator('#mMicFlow .row button').click()
        assert page.locator('#mMic').is_visible()
        page.evaluate("guideStatus='unsupported';guideMode='computer';openMic()")
        page.locator('#micChoice').click();page.locator('[data-mic-mode="stereo"]').click()
        assert 'Windows 10 2004' in page.locator('#micStatus').inner_text()
        assert page.locator('#micPrimary').is_disabled()
        page.locator('#micChoice').click();page.locator('[data-mic-mode="airpods"]').click()
        assert page.locator('#micPrimary').is_enabled()
        assert not page.evaluate("guideCalls.some(x=>['connect','disconnect','reconnect'].includes(x[0]))")
        page.evaluate("guideStatus='running';guideMode='computer';guideCalls=[];openMic()")
        page.locator('#micChoice').click();page.locator('[data-mic-mode="stereo"]').click()
        assert page.locator('#micPrimary').inner_text()=='启用并重连'
        page.locator('#micPrimary').click()
        page.wait_for_timeout(200)
        assert page.evaluate("guideCalls.filter(x=>['setmicmode','reconnect'].includes(x[0]))")==[['setmicmode','stereo'],['reconnect','A']]
        page.evaluate("guideStatus='absent';guideMode='computer';guideCalls=[];localAction=null;lastActiveProgress=null;progressOutcome=null;openMic()")
        page.locator('#micChoice').click();page.locator('[data-mic-mode="stereo"]').click()
        page.locator('#micPrimary').click()
        page.evaluate("guideStatus='running';window.dispatchEvent(new Event('focus'))")
        assert page.locator('#micPrimary').inner_text()=='启用并重连'
        assert not page.evaluate("guideCalls.some(x=>['setmicmode','reconnect'].includes(x[0]))")
        page.locator('#micPrimary').click()
        page.wait_for_timeout(200)
        assert page.evaluate("guideCalls.filter(x=>['setmicmode','reconnect'].includes(x[0]))")==[['setmicmode','stereo'],['reconnect','A']]
        print("PASS return_from_external_install_refreshes_readiness_without_writes")
        print("PASS unified_mic_picker_optional_flow_safe_setup_and_preferences")
    finally:
        browser.close()
