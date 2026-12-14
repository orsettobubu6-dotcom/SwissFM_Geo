// v0.4.30 · Live sensors and estimated occupants: model without DOM.
// node --experimental-strip-types tools/test_live_v0430.mjs
import assert from 'node:assert/strict';
const m=await import('../web/src/live-model.ts');
let n=0,failed=0;
const t=(name,f)=>{try{f();n++;console.log('ok: '+name);}catch(e){failed++;console.log('FAIL: '+name+' · '+e.message);}};
const P=(id,o={})=>({id,label:'C'+id,origin:'SENSOR',state:'ACTIVE',unit_code:'ppm',reading_kind:'INSTANT',...o});

t('linkable channels: sensor or meter, active, not already linked',()=>{
  const pts=[P(1),P(2,{origin:'METER'}),P(3,{origin:'MANUAL'}),P(4,{state:'RETIRED'}),P(5),P(6,{origin:'CALCULATED'})];
  const got=m.linkableChannels(pts,[{id:9,point_id:5,state:'ACTIVE'},{id:8,point_id:1,state:'RETIRED'}]).map(p=>p.id);
  assert.deepEqual(got,[1,2]);
});
t('CO2 channels: ppm and instant, active, without an active estimate',()=>{
  const pts=[P(1),P(2,{unit_code:'C'}),P(3,{reading_kind:'CUMULATIVE'}),P(4,{state:'RETIRED'}),P(5),P(6)];
  assert.deepEqual(m.co2ChannelsWithoutEstimate(pts,[{co2_point_id:5,state:'ACTIVE'},{co2_point_id:6,state:'RETIRED'}]).map(p=>p.id),[1,6]);
});
t('sensor address: accepted',()=>{for(const s of ['a','edificio/aula1/co2','a/b-c_d.e','x'.repeat(200)])assert.equal(m.checkTopic(s),'',s);});
t('sensor address: refused',()=>{
  for(const s of ['','x'.repeat(201),'a b','a\tb','a\u0000b','a\u007fb','a/+/b','a/#','$SYS/x','/a','a/','a//b'])assert.notEqual(m.checkTopic(s),'','«'+s+'»');
});
t('sensor address: the sentences are Italian and complete',()=>{assert.match(m.checkTopic('a b'),/^L’indirizzo del sensore .*\.$/);});
t('value name',()=>{
  for(const s of ['','co2','a.b.c','A_1-x.y','x'.repeat(80)])assert.equal(m.checkValueKey(s),'',s);
  for(const s of ['x'.repeat(81),'a b','.a','a.','a..b','a/b','à'])assert.notEqual(m.checkValueKey(s),'','«'+s+'»');
});
t('positive number',()=>{
  assert.equal(m.positiveNumberText('120'),'120');assert.equal(m.positiveNumberText(' 1,5 '),'1.5');assert.equal(m.positiveNumberText('0.5'),'0.5');
  for(const s of ['','0','0.0','-1','abc','1.2.3','1e3'])assert.equal(m.positiveNumberText(s),null,s);
});
t('state class, shape and word (rule 16)',()=>{
  assert.equal(m.statusClass('CONNECTED'),'OK');assert.equal(m.statusClass('WAITING'),'WARN');assert.equal(m.statusClass('OFF'),'NONE');assert.equal(m.statusClass('?'),'NONE');
  assert.deepEqual([m.STATUS_SHAPE.OK,m.STATUS_SHAPE.WARN,m.STATUS_SHAPE.NONE],['●','▲','■']);
  assert.equal(new Set(Object.values(m.STATUS_WORD)).size,3);
});
t('last estimate text',()=>{
  assert.equal(m.estimateText(23400),'23 persone (stima)');assert.equal(m.estimateText(1000),'1 persona (stima)');assert.equal(m.estimateText(0),'0 persone (stima)');
  assert.equal(m.estimateText(1234500),'1’235 persone (stima)');assert.equal(m.estimateText(null),'nessuna stima');assert.equal(m.estimateText(-5000),'0 persone (stima)');
});
t('volume and air changes use the Swiss format',()=>{
  assert.equal(m.volumeText(120000),'120 m³');assert.equal(m.volumeText(1234500),'1’234.5 m³');assert.equal(m.airChangesText(1500),'1.5 ricambi all’ora');
});
t('fixed sentences',()=>{
  assert.equal(m.OCCUPANCY_NOTE,'È una stima dal bilancio della CO₂: dipende dal volume e dai ricambi d\'aria indicati e peggiora con le finestre aperte. Non è un conteggio delle persone.');
  assert.match(m.OFF_HELP,/LEGGIMI/);assert.equal(m.countText(1,'canale','canali'),'1 canale');assert.equal(m.countText(3,'canale','canali'),'3 canali');
});
console.log(failed?`FAIL: ${failed} su ${n+failed}`:`ok: ${n} prove`);
process.exit(failed?1:0);
