// v0.4.15 · long lists: contract schedule, pages, buttons of "Da approvare", budget filter. node --experimental-strip-types tools/test_lists_v0415.mjs
import assert from 'node:assert/strict';
import {scheduleDate,scheduleCounts,scheduleList,scheduleText,monthLabel,pageSlice,pageLabel,approvalButtons,approvalCountLabel,keyPagesStart,keyPagesForward,keyPagesBack,keyPagesLabel} from '../web/src/list-model.ts';
import {budgetCounts,filterBudgets,excludedSentence} from '../web/src/costs-model.ts';
import {chf,swissInt as count} from '../web/src/ui-format.ts';
import {contractAlerts,contractAlertText} from '../web/src/maintenance-model.ts';
const T=(c,t)=>scheduleText(c,t,contractAlertText);
let n=0;const ok=(v,m)=>{assert.ok(v,m);n++;};const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};
const c=(id,state,extra={})=>({id,building_id:1,building:'Via Roma 1',provider:'Fornitore '+id,contract_ref:'R'+id,state,ends_on:'2027-03-31',notice_by:'2026-12-31',send_by:'2026-12-24',days_left:35,alert:null,options:[],can_send:false,decision:null,...extra});
const board={as_of:'2026-11-26',total:7,
  dated:[c(1,'TERMINABLE',{alert:'D90'}),c(2,'ENDS',{ends_on:'2026-11-30',days_left:4,alert:'D7'}),c(3,'TERMINABLE',{notice_by:'2027-06-30',send_by:'2027-06-23',ends_on:'2027-09-30',days_left:216}),
    c(4,'DECIDE',{notice_by:'2027-01-15',ends_on:'2027-02-28'}),c(5,'TERMINATED',{ends_on:'2027-03-31',building:'Corso Italia 4',provider:'Ascensori SA'})],
  insufficient:[c(6,'INSUFFICIENT',{ends_on:null,notice_by:null,send_by:null,building:'Zeta',provider:'B'}),c(8,'INSUFFICIENT',{ends_on:null,notice_by:null,send_by:null,building:'Alfa',provider:'Z'})],
  ended:[c(7,'ENDED',{ends_on:'2026-06-30'})]};
// the date that matters
eq(scheduleDate(board.dated[0]),'2026-12-31','tacit: last day for the notice');eq(scheduleDate(board.dated[1]),'2026-11-30','fixed: its end');
eq(scheduleDate(board.dated[3]),'2027-01-15','to decide: decision day');eq(scheduleDate(board.dated[4]),'2027-03-31','terminated: its end');
eq(scheduleDate(c(9,'DECIDE',{notice_by:null})),'2027-03-31','no decision day: the end');
// counts and lists
eq(scheduleCounts(board),{SOON:2,RUNNING:5,FUTURE:0,MISSING:2,ENDED:1},'counts'); // v0.4.19: FUTURE added (contracts not started yet)
eq(scheduleCounts({as_of:'x',total:0,dated:[],insufficient:[]}),{SOON:0,RUNNING:0,FUTURE:0,MISSING:0,ENDED:0},'no ended list from an older server');
eq(scheduleList(board,'SOON','').map(x=>x.id),[2,1],'soon: the most urgent first');
eq(scheduleList(board,'RUNNING','').map(x=>x.id),[2,1,4,5,3],'running: by the date that matters');
eq(scheduleList(board,'MISSING','').map(x=>x.id),[8,6],'missing: by building');
eq(scheduleList(board,'ENDED','').map(x=>x.id),[7],'ended');
eq(scheduleList(board,'RUNNING','ascensori').map(x=>x.id),[5],'search by supplier, any case');
eq(scheduleList(board,'RUNNING','corso ITALIA').map(x=>x.id),[5],'search by building');
eq(scheduleList(board,'RUNNING','R3').map(x=>x.id),[3],'search by number');
eq(scheduleList(board,'RUNNING','zzz'),[],'nothing found');
ok(board.dated.map(x=>x.id).join()==='1,2,3,4,5','the board itself is not reordered');
eq(scheduleList(board,'SOON','').map(x=>x.id),contractAlerts(board.dated).map(x=>x.id),'the same order as the block of Oggi');
// wording
ok(T(board.dated[1],'2026-11-26').startsWith('Termina il 30.11.2026 (tra 4 giorni)'),'with a reminder: the words of Oggi');
eq(T(board.dated[2],'2026-11-26'),'Si rinnova da solo. Prossima disdetta possibile fino al 30.06.2027: spedirla entro il 23.06.2027','tacit, far away');
eq(T(board.dated[3],'2026-11-26'),'Termina il 28.02.2027: decidere entro il 15.01.2027 se rinnovare','to decide');
eq(T(board.dated[4],'2026-11-26'),'Disdetto: termina il 31.03.2027','terminated');
eq(T(board.ended[0],'2026-11-26'),'Terminato il 30.06.2026','ended');
ok(T(board.insufficient[0],'2026-11-26').startsWith('Mancano tipo di rinnovo'),'missing data');
eq(T(c(9,'ENDS'),'2026-11-26'),'Termina il 31.03.2027 e non si rinnova','fixed term');
// months
eq(monthLabel('2026-12-31'),'Dicembre 2026','month');eq(monthLabel('2027-01-01'),'Gennaio 2027','january');eq(monthLabel(null),'Senza data','no date');eq(monthLabel('2026-13-01'),'Senza data','bad month');
// pages
const items=Array.from({length:60},(_,i)=>i+1);
eq(pageSlice(items,1,25),{rows:items.slice(0,25),page:1,pages:3,total:60},'first page');
eq(pageSlice(items,3,25).rows,items.slice(50),'last page is shorter');
eq(pageSlice(items,9,25).page,3,'beyond the end: the last page');eq(pageSlice(items,0,25).page,1,'below one: the first');eq(pageSlice(items,NaN,25).page,1,'not a number');
eq(pageSlice([],1,25),{rows:[],page:1,pages:1,total:0},'empty');eq(pageSlice(items.slice(0,25),1,25).pages,1,'exactly one page');
eq(pageLabel(2,48),'Pagina 2 di 48','label');eq(pageLabel(1,1),'','one page: no label');
// buttons under "Da approvare"
const six=Array(6).fill(0);
eq(approvalButtons({orders_total:3,orders:[0,0,0],invoices_total:6,invoices:six,budgets_total:0,budgets:[]}),[],'everything is shown: no button');
const b=approvalButtons({orders_total:9,orders:six,invoices_total:1200,invoices:six,budgets_total:382,budgets:six,investments_total:7,investments:six});
eq(b.map(x=>x.kind),['orders','invoices','budgets','investments'],'one button for each kind with more');
eq(b[1].label,'Tutte le fatture da verificare (1’200)','label with the total, four digits with the apostrophe (v0.4.19)');
eq(approvalButtons({orders_total:0,orders:[],invoices_total:7,invoices:six,budgets_total:6,budgets:six}).map(x=>x.kind),['invoices'],'only the kind that has more; no investments field');
// budgets of the year
const g=(id,status,building_id=null)=>({id,building_id,building:null,cost_type:'OPEX',service_code:null,service_name:null,amount_chf:1,status,evidence_ref:'',created_by_name:null,created_at:'',approved_at:null,can_approve:false});
const budgets=[g(1,'WITHDRAWN'),g(2,'DRAFT',5),g(3,'APPROVED',6),g(4,'DRAFT'),g(5,'APPROVED',5)];
eq(budgetCounts(budgets,null),{ALL:5,DRAFT:2,APPROVED:2,WITHDRAWN:1},'counts, all buildings');
eq(budgetCounts(budgets,5),{ALL:4,DRAFT:2,APPROVED:1,WITHDRAWN:1},'one building: its lines and the general ones');
eq(filterBudgets(budgets,null,'ALL').map(x=>x.id),[2,3,4,5,1],'withdrawn last, the rest in order');
eq(filterBudgets(budgets,5,'DRAFT').map(x=>x.id),[2,4],'filter by state and building');
eq(filterBudgets(budgets,6,'WITHDRAWN').map(x=>x.id),[1],'a general withdrawn line');
// v0.4.19 · one way to write numbers and francs: typographic apostrophe always, also with four digits; the minus sign in front of CHF
eq([count(0),count(7),count(999),count(1000),count(1493),count(2289),count(12345),count(1234567)],['0','7','999','1’000','1’493','2’289','12’345','1’234’567'],'counts');
eq(count(-1493),'−1’493','negative count');eq(count(NaN),'—','not a number');eq(count(12.9),'13','whole numbers, rounded (v0.4.24: no longer cut)');
eq(pageLabel(2,1032),'Pagina 2 di 1’032','page label with thousands');
eq(approvalButtons({orders_total:0,orders:[],invoices_total:796,invoices:six,budgets_total:1493,budgets:six}).map(x=>x.label),
  ['Tutte le fatture da verificare (796)','Tutti i budget da approvare (1’493)'],'buttons of Oggi: 1’493, not 1493');
eq([chf(1000,2),chf(1000),chf(79600,2),chf(-50,2),chf(-1234.5,2),chf(0.1+0.2,2)],['CHF 1’000.00','CHF 1’000','CHF 79’600.00','−CHF 50.00','−CHF 1’234.50','CHF 0.30'],'amounts: one apostrophe, minus in front');
ok(!/'/.test(chf(1000,2))&&!/'/.test(count(1000)),'never the straight apostrophe');
eq(excludedSentence([{cost_type:'CAPEX',rows:1200,amount_chf:5000}]),'Fuori da questo confronto: investimenti CHF 5’000 (1’200 righe).','rows counted the same way');
// v0.4.19 · the heading of a page of "Da approvare" counts the lines ahead of it as the server read them
eq(approvalCountLabel(796,0,25),'796 in attesa · righe 1–25','first page');
eq(approvalCountLabel(1493,25,25),'1’493 in attesa · righe 26–50','second page, thousands');
eq(approvalCountLabel(791,20,25),'791 in attesa · righe 21–45','five lines of the pages seen approved by someone else: still true');
eq(approvalCountLabel(5,5,0),'5 in attesa','an empty page shows no lines');eq(approvalCountLabel(0,0,0),'','nothing waits');
// v0.4.19 · pages by key against a list that someone else shortens between two pages: nothing skipped, nothing twice
{
  const all=Array.from({length:57},(_,i)=>i+1);let live=[...all];
  const read=(after,size)=>{const from=after===null?0:live.findIndex(x=>x>Number(after));const rows=from<0?[]:live.slice(from,from+size);
    const more=from>=0&&from+size<live.length;return {rows,next:more?String(rows[rows.length-1]):null};};
  let s=keyPagesStart();const seen=[];const gone=new Set();
  eq(keyPagesLabel(s),'','one page so far: no label');eq(keyPagesBack(s),null,'no page before the first');
  for(let turn=0;turn<10;turn++){
    const r=read(s.after,20);seen.push(...r.rows);s={...s,next:r.next};
    if(turn===0)eq(keyPagesLabel(s),'Pagina 1','first of several');
    const f=keyPagesForward(s);if(!f)break;
    for(const id of r.rows.slice(0,5)){gone.add(id);}                      // another user approves five lines just seen
    const ahead=live.find(x=>!seen.includes(x)&&!gone.has(x));gone.add(ahead); // and one not seen yet
    live=live.filter(x=>!gone.has(x));s=f;
  }
  eq(all.filter(x=>!seen.includes(x)&&!gone.has(x)),[],'no line skipped');eq(new Set(seen).size,seen.length,'no line twice');
  ok(s.trail.length>=2&&keyPagesLabel(s)===`Pagina ${s.trail.length+1}`,'the label counts the pages turned: '+keyPagesLabel(s));
  const b1=keyPagesBack(s);eq(b1.after,s.trail[s.trail.length-1],'back: the key of the page before');eq(b1.trail.length,s.trail.length-1,'back: one page less');
  eq(keyPagesForward({...s,next:null}),null,'last page: no forward');
  // the same walk by page number skips lines (the defect of v0.4.18)
  live=[...all];const p1=live.slice(0,20);live=live.filter(x=>!p1.slice(0,5).includes(x));const p2=live.slice(20,40);
  ok(!p2.includes(21)&&!p1.includes(21),'by page number line 21 would have been on no page');
}
console.log(`liste v0.4.15: ${n} controlli superati`);
