import assert from 'node:assert/strict';
import {elapsedShare,excludedSentence,basisHint,BUDGET_STATUS,costState,budgetBar,totalsSentence,filterInvoices,countStates,scopeBoard,monthChart,invoicesCsv,dateLabel,budgetTitle} from '../web/src/costs-model.ts';
import {chf} from '../web/src/ui-format.ts';
let n=0;const eq=(a,b)=>{assert.deepEqual(a,b);n++;};
eq(chf(186173.39),'CHF 186’173');eq(chf(186173.39,2),'CHF 186’173.39');eq(chf(950),'CHF 950');eq(chf(-1268.5),'−CHF 1’269');eq(chf(null),'—');eq(chf(1234567),'CHF 1’234’567');
eq(costState(null,10),'NOBUDGET');eq(costState(100,101),'OVER');eq(costState(100,85),'NEAR');eq(costState(100,84.9),'OK');eq(costState(0,0),'OK');
eq(budgetBar(50,25,100),{spent:50,pending:25,marker:100,over:false});eq(budgetBar(120,30,100),{spent:80,pending:20,marker:66.7,over:true});
eq(budgetBar(10,0,null),{spent:100,pending:0,marker:null,over:false});eq(budgetBar(0,0,null).spent,0);
eq(totalsSentence({budget_chf:null,spent_chf:5,pending_chf:0,remaining_chf:null,used_percent:null}),'Nessun budget approvato: il confronto non è possibile.');
eq(totalsSentence({budget_chf:100,spent_chf:120,pending_chf:0,remaining_chf:-20,used_percent:120}),'Budget superato di CHF 20.');
eq(totalsSentence({budget_chf:1000,spent_chf:760,pending_chf:50,remaining_chf:240,used_percent:76.5}),'Usato il 76.5% del budget: restano CHF 240. Altri CHF 50 attendono la verifica.');
const inv=(id,b,state,date,svc,amount,supplier='AIL SA')=>({allocation_id:id,document_id:id,building_id:b,building:b===1?'Scuola':'Palestra',supplier,document_ref:'F-'+id,document_type:'INVOICE',
  document_date:date,service_code:svc,service_name:svc==='RISC'?'Riscaldamento':'Elettricità',amount_chf:amount,document_gross_chf:amount,state});
const list=[inv(1,1,'CONFIRMED','2026-01-10','RISC',100.1),inv(2,1,'CONFIRMED','2026-01-20','RISC',200.2),inv(3,1,'PENDING','2026-03-02','ELE',50),inv(4,2,'CONFIRMED','2026-02-01','ELE',70,'AIM =x'),inv(5,1,'REJECTED','2026-02-02','ELE',999)];
eq(filterInvoices(list,{building:null,state:'ALL',query:''}).length,5);eq(filterInvoices(list,{building:1,state:'CONFIRMED',query:''}).length,2);
eq(filterInvoices(list,{building:null,state:'ALL',query:'  aim'}).map(i=>i.allocation_id),[4]);eq(filterInvoices(list,{building:null,state:'ALL',query:'riscalda'}).length,2);
eq(countStates(list,null),{ALL:5,CONFIRMED:3,PENDING:1,REJECTED:1});eq(countStates(list,2),{ALL:1,CONFIRMED:1,PENDING:0,REJECTED:0});
const board={portfolio_id:1,year:2026,as_of:'2026-11-18',scope:'OPEX',totals:{budget_chf:1000,budget_draft_chf:0,budget_shared_chf:0,spent_chf:370.3,pending_chf:50,remaining_chf:629.7,used_percent:37,state:'OK'},
  buildings:[{id:1,name:'Scuola',municipality:'M',budget_chf:500,budget_draft_chf:0,spent_chf:300.3,pending_chf:50,remaining_chf:199.7,used_percent:60.1,state:'OK',ledger_coverage:'UNKNOWN'}],
  services:[{code:'RISC',name:'Riscaldamento',spent_chf:300.3,pending_chf:0,budget_chf:null}],months:Array.from({length:12},(_,i)=>({month:i+1,spent_chf:i})),invoices:list,invoices_truncated:false,
  budgets:[{id:1,building_id:1,building:'Scuola',cost_type:'OPEX',service_code:'RISC',service_name:'Riscaldamento',amount_chf:400,status:'APPROVED',evidence_ref:'e',created_by_name:'w',created_at:'',approved_at:'',can_approve:false},
   {id:2,building_id:null,building:null,cost_type:'CAPEX',service_code:null,service_name:null,amount_chf:1,status:'DRAFT',evidence_ref:'e',created_by_name:'w',created_at:'',approved_at:null,can_approve:true}],service_codes:[],note:''};
const all=scopeBoard(board,null);eq(all.totals,board.totals);eq(all.months[3],3);eq(all.name,null);
const one=scopeBoard(board,1);eq(one.name,'Scuola');eq(one.totals.budget_chf,500);eq(one.months[0],300.3);eq(one.months[2],0);eq(one.months[1],0);
eq(one.services.map(s=>[s.code,s.spent_chf,s.pending_chf,s.budget_chf]),[['RISC',300.3,0,400],['ELE',0,50,null]]);
const mc=monthChart([10,20,0,0,0,0,0,0,0,0,5,0],2026,'2026-11-18');eq(mc.max,20);eq(mc.bars.length,12);eq(mc.bars[11].future,true);eq(mc.bars[10].current,true);eq(mc.bars[10].future,false);eq(mc.top.label,'feb');
eq(mc.bars[1].height,152);eq(monthChart([0,0,0,0,0,0,0,0,0,0,0,0],2025,'2026-11-18').bars.some(b=>b.future),false);eq(monthChart([1],2027,'2026-11-18').bars[0].future,true);
const csv=invoicesCsv(list,2026).split('\r\n');eq(csv.length,7);eq(csv[0].split(';').length,11);eq(csv[1],'2026;2026-01-10;AIL SA;F-1;Fattura;Scuola;RISC;Riscaldamento;100.10;100.10;Confermata');
eq(csv[4].includes(';AIM =x;'),true);eq(invoicesCsv([inv(9,1,'PENDING','2026-01-01','ELE',1,'=cmd;"x"')],2026).split('\r\n')[1].split(';')[2].startsWith('"\'=cmd'),true);
eq(invoicesCsv([inv(9,1,'PENDING','2026-01-01','ELE',1,'@sum')],2026).includes(";'@sum;"),true);
// v0.3.16: calendar-aware "near the limit", excluded costs, withdrawn budgets.
eq(costState(100,86,88),'OK');eq(costState(100,90,88),'NEAR');eq(costState(100,86,20),'NEAR');eq(costState(100,101,99),'OVER');eq(costState(100,86,null),'NEAR');
eq(elapsedShare({year:2026,as_of:'2026-11-18',year_elapsed_percent:88.2}),88.2);eq(elapsedShare({year:2025,as_of:'2026-11-18',year_elapsed_percent:100}),null);eq(elapsedShare({year:2026,as_of:'2026-11-18'}),null);
eq(excludedSentence([]),'');eq(excludedSentence(undefined),'');eq(excludedSentence([{cost_type:'CAPEX',rows:2,amount_chf:12000},{cost_type:'OTHER',rows:1,amount_chf:50}]),'Fuori da questo confronto: investimenti CHF 12’000 (2 righe), altri costi CHF 50 (1 riga).');
eq(basisHint('SERVICES'),'somma dei budget per prestazione');eq(basisHint('GENERAL'),'');eq(BUDGET_STATUS.WITHDRAWN.label,'Ritirato');
eq(scopeBoard({...board,budgets:[{...board.budgets[0],status:'WITHDRAWN'}]},1).services[0].budget_chf,null);
eq(dateLabel('2026-09-14'),'14.09.2026');eq(dateLabel(null),'—');eq(budgetTitle(board.budgets[0]),'Scuola · Riscaldamento');eq(budgetTitle(board.budgets[1]),'Tutto il portafoglio · investimento');
console.log(`PASS costs model: amounts, states, bars, filters, per-building scope, months, CSV (${n} assertions)`);
