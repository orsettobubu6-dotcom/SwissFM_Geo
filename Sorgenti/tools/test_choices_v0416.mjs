// v0.4.16 · lists to choose from in the building sheet. node --experimental-strip-types tools/test_choices_v0416.mjs
import assert from 'node:assert/strict';
import {options,placeholder,truncatedNote,advanceOrders,orderLabel,planLabel,invoiceLabel,budgetLabel,isOpenOrder} from '../web/src/choice-model.ts';
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};const ok=(v,m)=>{assert.ok(v,m);n++;};
const c={limit:300,truncated:[],
  orders:[{id:9,title:'Perdita',status:'IN_PROGRESS',due_on:'2026-12-01',plan_id:null},{id:8,title:'Revisione',status:'CLOSED',due_on:'2026-12-01',plan_id:3},
    {id:7,title:'Revisione vecchia',status:'CLOSED',due_on:'2025-12-01',plan_id:3},{id:6,title:'Annullato',status:'CANCELLED',due_on:null,plan_id:null},{id:5,title:'Altro piano',status:'CLOSED',due_on:'2026-12-01',plan_id:4},
    {id:4,title:'Bozza',status:'DRAFT',due_on:null,plan_id:3}],
  plans:[{id:3,title:'Caldaia annuale',status:'ACTIVE',next_due_on:'2026-12-01'},{id:4,title:'Ascensore',status:'SUSPENDED',next_due_on:'2026-12-01'}],
  assets:[{id:2,name:'Caldaia'}],controls:[{id:1,title:'Antincendio',due_on:'2027-01-15'}],contracts:[{id:11,provider:'Pulizie SA',contract_ref:'C-1'}],
  suppliers:[{id:1,name:'Idraulica SA',identifier:'CHE-1'},{id:2,name:'Senza numero',identifier:''}],
  invoices:[{id:20,supplier:'Termo SA',document_ref:'F-1',document_type:'INVOICE',document_date:'2026-06-15',gross_rappen:432050,verification_status:'PENDING',own:0},
    {id:21,supplier:'Termo SA',document_ref:'F-2',document_type:'CREDIT_NOTE',document_date:'2026-07-01',gross_rappen:-5000,verification_status:'PENDING',own:1},
    {id:22,supplier:'Termo SA',document_ref:'F-0',document_type:'INVOICE',document_date:'2026-01-01',gross_rappen:100,verification_status:'VERIFIED',own:0}],
  budgets:[{id:30,fiscal_year:2026,cost_type:'OPEX',amount_rappen:6000000,building_id:5,own:0},{id:31,fiscal_year:2027,cost_type:'CAPEX',amount_rappen:123456789,building_id:null,own:1}]};
// labels
eq(orderLabel(c.orders[0]),'n. 9 · Perdita · in corso · scade il 01.12.2026','order');eq(orderLabel(c.orders[5]),'n. 4 · Bozza · in bozza','order without a date');
eq(orderLabel({id:1,title:'X',status:'NUOVO_STATO',due_on:null,plan_id:null}),'n. 1 · X · nuovo_stato','unknown status: shown, in lower case');
eq(planLabel(c.plans[0]),'n. 3 · Caldaia annuale · attivo · prossima scadenza 01.12.2026','active plan');eq(planLabel(c.plans[1]),'n. 4 · Ascensore · sospeso','suspended plan: no date');
eq(invoiceLabel(c.invoices[0]),'F-1 · Termo SA · CHF 4’320.50 · 15.06.2026','invoice');eq(invoiceLabel(c.invoices[1]),'F-2 · Termo SA · −CHF 50.00 · 01.07.2026 · nota di credito','credit note');
eq(budgetLabel(c.budgets[0]),'2026 · esercizio · CHF 60’000.00 · questo edificio','budget');eq(budgetLabel(c.budgets[1]),'2027 · investimento · CHF 1’234’567.89 · tutto il portafoglio','general investment budget');
// which orders
ok(isOpenOrder(c.orders[0])&&isOpenOrder(c.orders[5])&&!isOpenOrder(c.orders[1])&&!isOpenOrder(c.orders[3]),'open = not closed and not cancelled');
eq(options(c,'orders-open').map(o=>o.value),['9','4'],'steps, hours and material: open ones only');
eq(advanceOrders(c,3).map(o=>o.id),[8],'advance: closed, of that plan, for the current due date');eq(advanceOrders(c,4).map(o=>o.id),[],'v0.4.19: the other plan is suspended: it does not move, nothing offered');
eq(advanceOrders(c,null),[],'no plan chosen');eq(advanceOrders(c,99),[],'unknown plan');
eq(options(c,'orders-closed','3').map(o=>o.value),['8'],'as options, plan given as text');eq(options(c,'orders-closed',''),[],'no plan: empty');
// the other lists
eq(options(c,'plans').length,2,'plans');eq(options(c,'assets'),[{value:'2',label:'Caldaia'}],'assets');
eq(options(c,'suppliers').map(o=>o.label),['Idraulica SA · CHE-1','Senza numero'],'suppliers');
const inv=options(c,'invoices-pending');eq(inv.map(o=>o.value),['20','21'],'only pending invoices');
ok(!inv[0].disabled&&inv[1].disabled&&inv[1].label.endsWith('tua: serve un altro utente'),'own invoice: shown but not selectable');
const bud=options(c,'budgets-draft');ok(!bud[0].disabled&&bud[1].disabled&&/tua: serve un altro utente$/.test(bud[1].label),'own budget: not selectable');
// attachments
eq(options(c,'resource','work_order').length,6,'attachment to an intervention: all of them, closed included');
eq(options(c,'resource','asset').map(o=>o.label),['Caldaia'],'to a component');eq(options(c,'resource','contract').map(o=>o.label),['Pulizie SA · C-1'],'to a contract');
eq(options(c,'resource','control').map(o=>o.label),['n. 1 · Antincendio · scade il 15.01.2027'],'to a control');eq(options(c,'resource','invoice').length,3,'to an invoice: verified ones too');
eq(options(c,'resource','altro'),[],'unknown kind');
// first line
eq(placeholder('orders-open',2,true),'Scegliere l\'intervento','required');eq(placeholder('assets',1,false),'Nessuno','optional: none');
eq(placeholder('assets',0,false),'Nessun componente registrato in questo edificio','nothing to choose, said');eq(placeholder('budgets-draft',0,true),'Nessun budget da approvare','no budget');
eq(placeholder('orders-closed',0,false,''),'Scegliere prima il piano','plan first');eq(placeholder('orders-closed',0,true,'3'),'Nessun intervento chiuso di questo piano per la scadenza attuale','no closed order for the plan');
// cut lists
eq(truncatedNote(c),'','complete');eq(truncatedNote({...c,truncated:['orders','invoices']}),'Gli elenchi a scelta mostrano i 300 più recenti: non sono completi per interventi, fatture.','cut lists named');
console.log(`scelte v0.4.16: ${n} controlli superati`);
