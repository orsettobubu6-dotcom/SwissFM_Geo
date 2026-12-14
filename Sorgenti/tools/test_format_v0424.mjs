// Node 22+: node --experimental-strip-types tools/test_format_v0424.mjs
// v0.4.24 · one number primitive, one CHF function that takes francs; rappen always go through fromRappen.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {swissNumber,swissMax,swissInt,fromRappen,chf} from '../web/src/ui-format.ts';
import * as invoice from '../web/src/invoice-model.ts';
import * as choice from '../web/src/choice-model.ts';
import * as costs from '../web/src/costs-model.ts';
import * as cond from '../web/src/condition-model.ts';
import {formatNumber} from '../web/src/energy-model.ts';
import {swissText} from '../web/src/map-theme-model.ts';
import * as position from '../web/src/position-model.ts';
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};

// the table shared with the server (tools/format-cases.json)
const table=JSON.parse(readFileSync(new URL('./format-cases.json',import.meta.url),'utf8'));
for(const c of table.cases){
  if(c.kind==='int')eq(swissInt(c.value),c.expected,`int ${c.value}`);
  else if(c.kind==='chf')eq(chf(fromRappen(c.value),c.decimals??2),c.expected,`chf ${c.value}`);
  else assert.fail('unknown kind '+c.kind);
}

// the primitive: decimals 0–3, apostrophe from four digits, point, U+2212, never −0, — when not finite
eq(swissNumber(1493,0),'1’493');eq(swissNumber(999,0),'999');eq(swissNumber(1234567.891,0),'1’234’568');
eq(swissNumber(1493,1),'1’493.0');eq(swissNumber(1493.26,1),'1’493.3');eq(swissNumber(0.5,2),'0.50');eq(swissNumber(1493.1234,3),'1’493.123');eq(swissNumber(12.5,0),'13');
eq(swissNumber(-1493.5,1),'−1’493.5');eq(swissNumber(-0.4,0),'0');eq(swissNumber(-0.001,2),'0.00');eq(swissNumber(0,2),'0.00');eq(swissNumber(-0,0),'0');
eq(swissNumber(NaN,0),'—');eq(swissNumber(Infinity,2),'—');eq(swissNumber(-Infinity,0),'—');
eq(swissInt(NaN),'—');eq(swissInt(-1),'−1');eq(swissInt(1081187.6),'1’081’188');
// at most N decimals, trailing zeros dropped (the rule of the energy, telemetry, dossier and measure figures)
eq(swissMax(12,1),'12');eq(swissMax(12.04,1),'12');eq(swissMax(1493.25,2),'1’493.25');eq(swissMax(1493.2,3),'1’493.2');eq(swissMax(-0.001,2),'0');eq(swissMax(NaN,2),'—');eq(swissMax(3.2,3),'3.2');
eq(formatNumber(12345.6),'12’346');eq(formatNumber(1493.04),'1’493');eq(formatNumber(12.34),'12.3');eq(formatNumber(1.5),'1.5');eq(formatNumber(1.5,3),'1.5');eq(formatNumber(null),'—');eq(formatNumber(-1493.5,1),'−1’493.5');
eq(swissText('Consumo 1493 kWh, anno 2026, CHF 1200.00'),'Consumo 1’493 kWh, anno 2026, CHF 1200.00');
eq(/'|-/.test(swissNumber(-1234567.5,2)),false,'neither ASCII apostrophe nor hyphen');

// the unit is explicit: rappen through fromRappen, francs straight
eq(fromRappen(149300),1493);eq(fromRappen(5),0.05);eq(fromRappen(-1250),-12.5);
eq(chf(fromRappen(149300),2),'CHF 1’493.00');eq(chf(1493,2),'CHF 1’493.00');eq(chf(1493),'CHF 1’493');
eq(chf(-12.5,2),'−CHF 12.50');eq(chf(-0.001,2),'CHF 0.00');eq(chf(NaN),'—');eq(chf(null),'—');eq(chf(undefined,2),'—');eq(chf(Infinity),'—');
eq(typeof costs.chf+typeof cond.chf+typeof invoice.chf+typeof choice.chf,'undefinedundefinedundefinedundefined','no other chf is exported');

// every model touched: 149300 rappen and 1493 francs give the same amount
eq(invoice.split(149300,'equal',[null,null],[]).message,'2 parti uguali: CHF 1’493.00 in tutto.');
eq(invoice.split(149300,'manual',[1,1],[100000,49300]).message,'Attribuiti CHF 1’493.00: il totale torna.');
eq(invoice.rappenText(149300),'1493.00');eq(invoice.rappenText(-5),'-0.05');   // the raw text of the input fields and of the payload
const inv={id:1,supplier:'S',document_ref:'F1',document_type:'INVOICE',document_date:'2026-01-02',gross_rappen:149300,verification_status:'X',own:0};
eq(choice.invoiceLabel(inv).includes('CHF 1’493.00'),true);
eq(choice.invoiceLabel({...inv,gross_rappen:-1250}).includes('−CHF 12.50'),true,'U+2212 in the choices');
eq(choice.budgetLabel({id:1,fiscal_year:2026,cost_type:'CAPEX',amount_rappen:149300,building_id:null,own:0}),'2026 · investimento · CHF 1’493.00 · tutto il portafoglio');
eq(costs.totalsSentence({budget_chf:2000,spent_chf:0,pending_chf:1493,remaining_chf:507,used_percent:0,state:'OK'}),'Usato il 0% del budget: restano CHF 507. Altri CHF 1’493 attendono la verifica.');
eq(costs.excludedSentence([{cost_type:'CAPEX',rows:1493,amount_chf:1493}]).includes('CHF 1’493 (1’493 righe)'),true);
eq(cond.fundSentence(1493,null,0,{from:2026,to:2030}).includes('CHF 1’493 al'),true);
eq(cond.completionText({completed_on:'2026-03-01',actual_chf:1493,amount_chf:1493,completion_ref:'r'}).includes('consuntivo CHF 1’493,'),true);
eq(cond.completionText({completed_on:'2026-03-01',actual_chf:1493.5,amount_chf:1493,completion_ref:'r'}).includes('consuntivo CHF 1’493.50,'),true,'two decimals only with cents');

// distances: point, apostrophe, same rule as the server
eq(position.lengthText(37.4),'37 m');eq(position.lengthText(1000),'1.0 km');eq(position.lengthText(3200),'3.2 km');eq(position.lengthText(1493000),'1’493.0 km');
eq(position.confirmText(3200),'L’edificio si sposta di 3.2 km: confermare?');

// exports stay raw: no U+2019 in the CSV
const csvs=[
  costs.invoicesCsv([{allocation_id:1,document_id:1,building_id:1,building:'B',supplier:'S',document_ref:'F',document_type:'INVOICE',document_date:'2026-01-01',service_code:'X',service_name:'Y',amount_chf:1493000.5,document_gross_chf:1493000.5,state:'CONFIRMED'}],2026),
  cond.planCsv([{planned_year:2027,building:'B',asset:'A',title:'T',priority:'HIGH',amount_chf:1493000.5,status:'APPROVED',overdue:false,completed_on:null,actual_chf:1493.25,reason:'r',evidence_ref:'e',created_by_name:'n'}]),
  position.csvPositionColumns({e:2720183.18,n:1081187.06,lat:45.87,lon:8.98,position_source:'REA'}).join(';'),
  position.copyText(2720183.18,1081187.06)];
for(const c of csvs)eq(c.includes('’')||c.includes('−'),false,'export without separator: '+c.slice(0,60));
eq(csvs[0].includes('1493000.50'),true);eq(csvs[2].startsWith('2720183.18;1081187.06'),true);
console.log(`PASS format v0.4.24 (${n} assertions)`);
