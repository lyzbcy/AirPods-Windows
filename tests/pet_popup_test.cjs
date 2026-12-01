const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const html = fs.readFileSync(process.argv[3] || 'webui/pet.html','utf8');
const script = html.match(/<script>([\s\S]*?)<\/script>/)?.[1];
assert.ok(script, 'pet script exists');

function boot(reduced = false) {
  const frames = new Map(), messages = [], events = new Map();
  const elements = Object.fromEntries(['stage','sprite','prop','bubbleTitle','bubbleDetail'].map(id => [
    id, {style:{}, dataset:{}, addEventListener:(name,handler) => events.set(name,handler)},
  ]));
  let now = 0, nextId = 0;
  const media = {matches:reduced, addEventListener:(name,handler) => events.set('motion:'+name,handler)};
  const window = {matchMedia:() => media};
  const document = {
    hidden:false, getElementById:id => elements[id], addEventListener:(name,handler) => events.set(name,handler),
  };
  vm.runInNewContext(script, {
    window, document, performance:{now:() => now},
    Image:class {},
    chrome:{webview:{postMessage:message => messages.push(message)}},
    requestAnimationFrame:fn => {const id=++nextId; frames.set(id,fn); return id;},
    cancelAnimationFrame:id => frames.delete(id),
  });
  function advance(count, elapsed = 50) {
    for (let i=0;i<count;i++) {
      assert.equal(frames.size,1,'exactly one scheduled frame while shown');
      const [id,fn]=frames.entries().next().value;
      frames.delete(id); now+=elapsed; fn(now);
    }
  }
  function show(seq, state) {window.showPopup(seq,state);}
  const animation=() => elements.sprite.dataset.animation;
  const positions=seq => messages.filter(message=>message.startsWith('pet-motion:'+seq+':'))
    .map(message=>Number(message.split(':')[2]));
  return {window, document, elements, frames, messages, events, advance, show, animation, positions};
}

const pet=boot();
let menuClicks=0;
const contextmenu=isTrusted=>pet.events.get('contextmenu')({isTrusted,preventDefault(){menuClicks++;}});
contextmenu(true);
pet.show(1,'connecting');
contextmenu(false);
contextmenu(true);
assert.equal(menuClicks,1);
assert.deepEqual(pet.messages,['petready','pet-radio-menu']);
console.log('PASS only_trusted_visible_pet_right_click_requests_the_native_menu');

pet.window.setProgress({state:'connecting',phaseText:'正在核实链路',elapsedMs:2500},1);
assert.equal(pet.elements.bubbleTitle.textContent,'连接中');
assert.equal(pet.elements.bubbleDetail.textContent,'正在核实链路 · 已等待 2 秒');
pet.advance(7);
const progressFrame=pet.elements.sprite.dataset.frame;
pet.window.setProgress({state:'connecting',phaseText:'<b>原样文本</b>',elapsedMs:-1},1);
assert.equal(pet.elements.sprite.dataset.frame,progressFrame);
assert.equal(pet.elements.bubbleDetail.textContent,'<b>原样文本</b>');
console.log('PASS progress_only_changes_plain_text');

pet.advance(45);
assert.equal(pet.animation(),'turn');
assert.equal(pet.elements.prop.hidden,false);
assert.match(pet.elements.sprite.style.backgroundImage,/pet-v4-turn/);
assert.equal(pet.positions(1).at(-1),0);
pet.advance(14);
assert.equal(pet.animation(),'run');
assert.ok(pet.positions(1).at(-1)>0);
console.log('PASS chase_moves_across_the_working_range_and_turns');

const turning=boot();
turning.show(2,'connecting');
turning.advance(50);
turning.window.setState('ok','',2);
assert.equal(turning.animation(),'turn');
assert.equal(turning.elements.prop.hidden,false);
turning.advance(6);
assert.equal(turning.animation(),'catch');
assert.equal(turning.elements.prop.hidden,true);
turning.advance(49);
assert.equal(turning.animation(),'wear');
assert.equal(turning.elements.bubbleTitle.textContent,'连接已就绪');
console.log('PASS confirmation_during_turn_brakes_then_catches_and_wears');

turning.show(3,'disconnecting');
assert.equal(turning.animation(),'grip');
turning.advance(16);
assert.equal(turning.animation(),'tug');
turning.advance(46);
assert.equal(turning.animation(),'tug');
turning.window.setState('off','',3);
assert.ok(['relax','release'].includes(turning.animation()));
turning.advance(60);
assert.equal(turning.animation(),'bare');
console.log('PASS disconnect_only_releases_after_confirmation');

const interrupted=boot();
interrupted.show(7,'connecting');
interrupted.advance(15);
const stoppedAt=interrupted.positions(7).at(-1);
interrupted.show(8,'cancelling');
interrupted.window.setState('off','',8);
interrupted.window.setState('ok','',7);
interrupted.window.setState('cancelled','',8);
assert.equal(interrupted.animation(),'bare');
assert.equal(interrupted.elements.bubbleTitle.textContent,'已取消连接');
assert.deepEqual(interrupted.positions(8),[]);
interrupted.show(9,'connecting');
interrupted.advance(1,32);
assert.ok(Math.abs(interrupted.positions(9).at(-1)-stoppedAt)<25);
interrupted.window.setState('fail','',9);
interrupted.window.setState('ok','',9);
assert.equal(interrupted.animation(),'bare');
assert.equal(interrupted.elements.prop.hidden,true);
assert.equal(interrupted.elements.bubbleTitle.textContent,'连接未完成');
console.log('PASS cancellation_and_failed_connection_never_wear_or_replay_stale_success');

const retry=boot();
retry.show(10,'disconnecting');
retry.advance(10);
retry.window.setState('fail','',10);
retry.window.setState('off','',10);
assert.equal(retry.animation(),'wear');
assert.equal(retry.elements.bubbleTitle.textContent,'断开未完成');
retry.show(11,'disconnecting');
retry.advance(20);
retry.window.setState('off','',11);
retry.show(12,'connecting');
assert.ok(['relax','release'].includes(retry.animation()));
assert.equal(retry.elements.prop.hidden,true);
assert.deepEqual(retry.positions(12),[]);
retry.advance(60);
assert.equal(retry.animation(),'run');
assert.equal(retry.elements.prop.hidden,false);
assert.ok(retry.positions(12).length>0);
console.log('PASS failed_disconnect_stays_worn_and_reconnect_finishes_confirmed_removal');

retry.document.hidden=true;
retry.events.get('visibilitychange')();
assert.equal(retry.frames.size,0);
retry.document.hidden=false;
retry.events.get('visibilitychange')();
assert.equal(retry.frames.size,1);
retry.window.hidePopup(12);
assert.equal(retry.frames.size,0);
console.log('PASS hidden_pet_stops_native_motion_and_frames');

const quiet=boot(true);
quiet.show(13,'connecting');
quiet.window.setState('ok','',13);
assert.equal(quiet.frames.size,0);
assert.deepEqual(quiet.positions(13),[]);
assert.equal(quiet.animation(),'wear');
assert.equal(quiet.elements.prop.hidden,true);
assert.equal(quiet.elements.bubbleDetail.textContent,'请试听确认声音');
console.log('PASS reduced_motion_shows_confirmed_pose_without_running');

const smooth=boot(), sparse=boot();
smooth.show(20,'connecting'); sparse.show(20,'connecting');
smooth.advance(4,50); sparse.advance(2,100);
assert.equal(sparse.elements.sprite.dataset.frame,smooth.elements.sprite.dataset.frame,
  'sprite timeline follows the same bounded elapsed time at 10Hz and 20Hz');
assert.equal(sparse.positions(20).at(-1),smooth.positions(20).at(-1));
console.log('PASS animation_and_desktop_motion_share_elapsed_time_under_slow_frames');

const preference=boot();
preference.show(21,'disconnecting');
preference.advance(4);
preference.events.get('motion:change')({matches:true});
assert.equal(preference.frames.size,0);
assert.equal(preference.animation(),'wear');
preference.events.get('motion:change')({matches:false});
assert.equal(preference.animation(),'grip','resume from the worn pose instead of restarting abruptly');
assert.equal(preference.frames.size,1);
preference.advance(10);
assert.equal(preference.animation(),'tug','return to the still-pending disconnect animation');
preference.window.setState('off','',21);
assert.ok(['relax','release'].includes(preference.animation()));
console.log('PASS reenabling_motion_resumes_pending_disconnect_without_early_release');
