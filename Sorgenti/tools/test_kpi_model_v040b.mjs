// Node 22+: node --experimental-strip-types tools/test_kpi_model_v040b.mjs
import assert from 'node:assert/strict';
import {approvalsTotal,kpiItems,kpiItemsForBuilding} from '../web/src/kpi-model.ts';

assert.equal(approvalsTotal(null),0);
assert.equal(approvalsTotal(undefined),0);
assert.equal(approvalsTotal({orders_total:1,invoices_total:2,budgets_total:3}),6);
assert.equal(approvalsTotal({orders_total:0,invoices_total:0,budgets_total:0}),0);

assert.deepEqual(kpiItems(null,null),[],'no data yet');

const empty=kpiItems({
  work_orders_open:0,work_orders_overdue:0,maintenance_plans_due:0,contract_terms_90d:0,
},{dueTotal:0,approvalsTotal:0});
assert.equal(empty.length,5);
for(const k of empty){
  assert.equal(k.value,0);
  assert.equal(k.tone,'ok','zero is not an alert');
}

const full=kpiItems({
  work_orders_open:4,work_orders_overdue:2,maintenance_plans_due:1,contract_terms_90d:3,
},{dueTotal:1,approvalsTotal:4});
assert.equal(full.length,5);
const by=Object.fromEntries(full.map(k=>[k.id,k]));
assert.equal(by.overdue.value,2);
assert.equal(by.overdue.tone,'alert');
assert.equal(by.overdue.section,'orders');
assert.equal(by.overdue.chip,'OVERDUE');
assert.equal(by.overdue.label,'interventi in ritardo');
assert.equal(by['due-today'].value,1);
assert.equal(by['due-today'].tone,'soon');
assert.equal(by['due-today'].section,'today');
assert.equal(by['due-today'].label,'intervento in scadenza oggi');
assert.equal(by.approvals.value,4);
assert.equal(by.approvals.tone,'soon');
assert.equal(by.approvals.label,'approvazioni in sospeso');
assert.equal(by.plans.value,1);
assert.equal(by.plans.tone,'alert');
assert.equal(by.plans.section,'plans');
assert.equal(by.plans.chip,null);
assert.equal(by.plans.label,'piano periodico scaduto');
assert.equal(by.contracts.value,3);
assert.equal(by.contracts.tone,'soon');
assert.equal(by.contracts.section,'today');
assert.equal(by.contracts.label,'contratti con un termine entro 90 giorni');

// v0.4.20 (M9): the strip of a building says the building's numbers (and never the portfolio's)
{const k=kpiItemsForBuilding({overdue:1,due:2,toVerify:0,plansDue:0,contracts:3});
 assert.deepEqual(k.map(x=>[x.id,x.value]),[['overdue',1],['due-today',2],['to-verify',0],['plans',0],['contracts',3]]);
 assert.equal(k[0].label,'intervento in ritardo');assert.equal(k[1].label,'interventi in scadenza oggi o in ritardo');assert.equal(k[2].tone,'ok');assert.equal(k[2].chip,'REVIEW');assert.equal(k[0].tone,'alert');}
console.log('test_kpi_model_v040b: PASS', empty.length+full.length, 'items checked');
