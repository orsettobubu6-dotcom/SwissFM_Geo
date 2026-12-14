// v0.4.28 · accessibility rules: text rows of the charts, one-key shortcuts, titles, undo window, Esc, contrast.
import assert from 'node:assert/strict';
import {monthRows,planRows,hourRows,dayRows,isTypingTarget,shortcutsOn,shortcutAllowed,viewTitle,BASE_TITLE,UNDO_MS,undoStart,undoHold,undoRelease,undoWait,escAction,contrastRatio,luminance,accountLabel}
  from '../web/src/a11y-model.ts';
let n=0;const ok=(c,m)=>{assert.ok(c,m);n++;};const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};

// charts: same figures as the picture, written like the rest of the page
const m=monthRows([1493,0,12.5,0,0,0,0,0,0,0,0,0],2026,'2026-03-14');
eq(m[0],['gennaio','CHF 1’493'],'month amount');eq(m[1],['febbraio','CHF 0'],'zero month');eq(m[2],['marzo','CHF 12.50 (mese in corso)'],'current month with rappen');eq(m[3],['aprile','non ancora'],'future month');
eq(monthRows(new Array(12).fill(5),2025,'2026-03-14')[11],['dicembre','CHF 5'],'past year all months');
eq(monthRows(new Array(12).fill(5),2027,'2026-03-14')[0][1],'non ancora','future year');
eq(planRows([{year:2027,approved_chf:60000,draft_chf:0.05,end_of_life_cost_chf:0}]),[['2027','CHF 60’000','CHF 0.05','CHF 0']],'plan row');
eq(hourRows([{hour:7,measured:12.345,reference_low:10,reference_high:20},{hour:8,measured:null,reference_low:null,reference_high:null}],'kW'),
  [['07:00','12.3 kW','10 – 20 kW'],['08:00','nessun dato','—']],'hour rows');
eq(dayRows([{label:'oggi',value:1250,partial:true},{label:'lun 24',value:null,partial:false}],'kWh'),[['oggi','1’250 kWh (parziale)'],['lun 24','nessun dato']],'day rows');

// shortcuts: never while typing, off when switched off
const t=(tagName,extra={})=>({tagName,isContentEditable:false,getAttribute:()=>null,...extra});
for(const tag of ['INPUT','SELECT','TEXTAREA','input'])ok(isTypingTarget(t(tag)),tag);
ok(isTypingTarget(t('DIV',{isContentEditable:true})),'contenteditable property');
ok(isTypingTarget(t('DIV',{getAttribute:a=>a==='contenteditable'?'plaintext-only':null})),'contenteditable attribute');
ok(!isTypingTarget(t('DIV',{getAttribute:a=>a==='contenteditable'?'false':null})),'contenteditable=false');
ok(isTypingTarget(t('DIV',{getAttribute:a=>a==='role'?'combobox':null})),'role combobox');
ok(!isTypingTarget(t('BUTTON')),'button');ok(!isTypingTarget(null),'null');ok(!isTypingTarget(undefined),'undefined');
ok(shortcutsOn(null),'default on');ok(shortcutsOn('1'),'1 on');ok(shortcutsOn('xyz'),'garbage on');ok(!shortcutsOn('0'),'0 off');
const base={enabled:true,target:t('BODY'),ctrl:false,alt:false,meta:false,key:'n'};
ok(shortcutAllowed(base),'allowed on body');
ok(!shortcutAllowed({...base,enabled:false}),'off');ok(!shortcutAllowed({...base,target:t('INPUT')}),'in input');
ok(!shortcutAllowed({...base,ctrl:true}),'ctrl');ok(!shortcutAllowed({...base,alt:true}),'alt');ok(!shortcutAllowed({...base,meta:true}),'meta');

// titles
eq(viewTitle('Oggi'),'Oggi · SwissFM Geo','title');eq(viewTitle('  Stato e   investimenti '),'Stato e investimenti · SwissFM Geo','spaces');
eq(viewTitle(''),BASE_TITLE,'empty');eq(viewTitle(null),BASE_TITLE,'null');

// undo window: 15 s, stops while held, resumes with what is left
eq(UNDO_MS,15000,'15 s');let c=undoStart();eq(undoWait(c),15000,'full');
c=undoHold(c,4000);eq(undoWait(c),null,'held');c=undoRelease(c);eq(undoWait(c),11000,'resumes with the rest');
c=undoHold(c,3000);c=undoHold(c,0);c=undoRelease(c);eq(undoWait(c),null,'two holds, one released');c=undoRelease(c);eq(undoWait(c),8000,'both released');
eq(undoWait(undoHold(undoStart(),99999)),null,'held after time ran out');ok(undoRelease(undoHold(undoStart(),99999)).left===0,'never negative');
ok(undoRelease(undoStart()).holds===0,'release without hold');

// Esc
const E=(target,o={})=>escAction({target,dialogOpen:false,defaultPrevented:false,...o});
eq(E(t('INPUT')),'blur','input');eq(E(t('SELECT')),'blur','select');eq(E(t('TEXTAREA')),'blur','textarea');eq(E(t('BUTTON')),'close','button');eq(E(t('BODY')),'close','body');
eq(E(t('BODY'),{dialogOpen:true}),'none','dialog');eq(E(t('BODY'),{defaultPrevented:true}),'none','already used');eq(E(t('SELECT'),{expanded:true}),'none','open select');

// contrast: the borders of fields reach 3:1 in both themes
ok(Math.abs(luminance('#ffffff')-1)<1e-9,'white');ok(Math.abs(contrastRatio('#000000','#ffffff')-21)<1e-9,'21:1');
for(const [a,b] of [['#78918d','#ffffff'],['#78918d','#f4f8f7'],['#78918d','#fbfdfc'],['#6a8d92','#15282d'],['#6a8d92','#0f1e22'],['#6a8d92','#233c42'],['#6a8d92','#16282d']])
  ok(contrastRatio(a,b)>=3,`${a} on ${b} = ${contrastRatio(a,b).toFixed(2)}`);
ok(contrastRatio('#d9e7e4','#ffffff')<3,'the old border was below');
eq(accountLabel('CA'),'Account CA','avatar name has the visible letters');eq(accountLabel(''),'Account','no initials');
console.log(`test_a11y_v0428: ${n} ok`);
