// v0.4.9 · contract reminders in "Oggi": order, wording, tone. node --experimental-strip-types tools/test_contract_alerts_v049.mjs
import assert from 'node:assert/strict';
import {contractAlerts,contractAlertText,contractAlertTone,todaySummary} from '../web/src/maintenance-model.ts';
const c=(id,state,days,alert,extra={})=>({id,building_id:1,building:'B',provider:'P',contract_ref:'R'+id,state,ends_on:'2026-12-31',notice_by:'2026-09-30',send_by:'2026-09-23',days_left:days,alert,...extra});
let n=0;const ok=(v,m)=>{assert.ok(v,m);n++;};const eq=(a,b,m)=>{assert.equal(a,b,m);n++;};
// order: the most urgent first, contracts without a step left out, ties by id
const list=contractAlerts([c(1,'TERMINABLE',80,'D90'),c(2,'ENDS',3,'D7'),c(3,'TERMINABLE',200,null),c(4,'DECIDE',20,'D30'),c(5,'ENDS',3,'D7')]);
eq(list.map(x=>x.id).join(','),'2,5,4,1','order');
eq(contractAlerts([]).length,0,'empty');
ok(contractAlerts([c(1,'TERMINABLE',80,undefined)]).length===0,'no step, no row');
// wording
const t='2026-09-01';
eq(contractAlertText(c(1,'TERMINABLE',29,'D30'),t),'Disdetta possibile fino al 30.09.2026 (tra 29 giorni): spedirla entro il 23.09.2026. Senza disdetta si rinnova','tacit');
ok(contractAlertText(c(1,'TERMINABLE',7,'D7'),'2026-09-23').includes('spedirla oggi'),'last posting day');
ok(contractAlertText(c(1,'TERMINABLE',3,'D7'),'2026-09-27').includes('consegnarla subito'),'margin passed');
ok(contractAlertText(c(1,'TERMINABLE',0,'D7'),'2026-09-30').includes('(oggi)'),'today');
ok(contractAlertText(c(1,'TERMINABLE',1,'D7'),'2026-09-29').includes('(domani)'),'tomorrow');
eq(contractAlertText(c(1,'DECIDE',20,'D30',{notice_by:'2026-10-31'}),t),'Rinnovare o lasciar scadere: decidere entro il 31.10.2026 (tra 20 giorni). Termina il 31.12.2026','decide');
eq(contractAlertText(c(1,'ENDS',60,'D90',{notice_by:null,send_by:null}),t),'Termina il 31.12.2026 (tra 60 giorni) e non si rinnova','ends');
ok(!contractAlertText(c(1,'ENDS',60,'D90',{notice_by:null,send_by:null}),t).includes('isdetta'),'a fixed term never suggests a notice');
eq(contractAlertText(c(1,'DECIDE',20,'D30',{notice_by:'2026-12-31'}),t),'Rinnovare o lasciar scadere: decidere entro il 31.12.2026 (tra 20 giorni), giorno in cui termina','decide on the last day');
// tone
eq(contractAlertTone('D7'),'crit');eq(contractAlertTone('D30'),'warn');eq(contractAlertTone('D90'),undefined);eq(contractAlertTone(null),undefined);
// summary line
eq(todaySummary({alarms:0,due:0,approvals:0,contracts:0}),null);eq(todaySummary({alarms:0,due:0,approvals:0}),null);
eq(todaySummary({alarms:0,due:0,approvals:0,contracts:1}),'1 contratto con un termine vicino');
eq(todaySummary({alarms:1,due:0,approvals:0,contracts:3}),'1 allarme da gestire, 3 contratti con un termine vicino');
console.log(`contract alerts v0.4.9: ${n} checks passed`);
