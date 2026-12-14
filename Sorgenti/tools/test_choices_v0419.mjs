// v0.4.19 · lists of the building sheet: hours and material, active plans, the choice kept after a fill. node --experimental-strip-types tools/test_choices_v0419.mjs
import assert from 'node:assert/strict';
import {options,placeholder,pick,advanceOrders,isWorkOrder} from '../web/src/choice-model.ts';
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const ok=(v,m)=>{assert.ok(v,m);n++;};
const order=(id,status,plan_id=null,due_on=null)=>({id,title:'I'+id,status,due_on,plan_id});
const c={limit:300,truncated:[],
  orders:[order(9,'DRAFT'),order(8,'OPEN'),order(7,'ASSIGNED'),order(6,'IN_PROGRESS'),order(5,'DONE'),order(4,'CLOSED',3,'2026-12-01'),order(3,'CANCELLED'),order(2,'CLOSED',4,'2026-12-01'),order(1,'CLOSED',5,'2026-12-01')],
  plans:[{id:3,title:'Caldaia',status:'ACTIVE',next_due_on:'2026-12-01'},{id:4,title:'Ascensore',status:'SUSPENDED',next_due_on:'2026-12-01'},{id:5,title:'Tetto',status:'CLOSED',next_due_on:'2026-12-01'}],
  assets:[],controls:[],contracts:[],suppliers:[],invoices:[],budgets:[]};
// defect 4: hours and material offer only what the server accepts (assigned, in progress, done)
eq(options(c,'orders-work').map(o=>o.value),['7','6','5'],'hours and material: assigned, in progress, done');
ok(!isWorkOrder(order(1,'DRAFT'))&&!isWorkOrder(order(1,'OPEN'))&&!isWorkOrder(order(1,'CLOSED'))&&isWorkOrder(order(1,'DONE')),'draft, open and closed take no hours');
eq(options(c,'orders-open').map(o=>o.value),['9','8','7','6','5'],'steps: still every intervention not closed or cancelled');
eq(placeholder('orders-work',0,true),'Nessun intervento assegnato o in corso','empty list of hours: says why');
eq(placeholder('orders-work',3,true),'Scegliere l\'intervento','with options');
// defect 7: a plan that is not active is not offered where the server refuses it, and says why
eq(options(c,'plans-active').map(o=>o.value),['3'],'new intervention: active plans only');
eq(options(c,'plans').map(o=>o.value),['3','4','5'],'plan action: every plan (to resume or close it)');
eq(placeholder('plans-active',0,false),'Nessun piano periodico attivo in questo edificio','no active plan');
eq(advanceOrders(c,3).map(o=>o.id),[4],'active plan: its closed intervention');
eq(advanceOrders(c,4),[],'suspended plan: nothing to move forward');eq(advanceOrders(c,5),[],'closed plan: nothing');
eq(placeholder('orders-closed',0,true,'4',c),'Il piano è sospeso: per farlo avanzare bisogna prima riprenderlo','suspended: the reason');
eq(placeholder('orders-closed',0,true,'5',c),'Il piano è chiuso: non avanza più','closed: the reason');
eq(placeholder('orders-closed',0,true,'3',c),'Nessun intervento chiuso di questo piano per la scadenza attuale','active, nothing closed');
eq(placeholder('orders-closed',0,true,'3'),'Nessun intervento chiuso di questo piano per la scadenza attuale','without the lists: as before');
// defect 1: the intervention just created wins over the choice made before, in the three forms
eq(pick('orders-open',['10','1'],'1',true,'10','10'),'10','step form: the new one, not the one chosen before');
eq(pick('orders-work',['1'],'1',true,'10','10'),'','hours: the new one is a draft and not offered: nothing chosen rather than the old one');
eq(pick('orders-work',['1'],'',true,'10','10'),'','even with a single other option');
// ... and after a step, hours or material the one worked on stays
eq(pick('orders-open',['10','1'],'1',true,null,'10'),'1','no new intervention: the current choice stays');
eq(pick('orders-work',['10','1'],'',true,null,'10'),'10','empty after the form was sent: the intervention just moved');
eq(pick('orders-open',['1'],'',true,null,'10'),'1','the one moved is closed: the only option of a required field');
// defect 2: a value of another list is not kept (the attachment form empties it on a change of kind)
eq(pick('resource',['2','5'],'',true,null,null),'','new kind: back to the first line');
eq(pick('resource',['2'],'',true,null,null),'2','unless only one is possible');
eq(pick('assets',['2'],'',false,'10','10'),'','optional field: nothing chosen by itself, the new intervention does not matter');
eq(pick('invoices-pending',['20'],'99',true,null,null),'20','a choice no longer offered (verified elsewhere) is dropped');
console.log(`scelte v0.4.19: ${n} controlli superati`);
