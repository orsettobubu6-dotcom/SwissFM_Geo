import {defaultViewState,serializeViewState,parseViewState,cloneViewState,parseStoredViewState,pageTitle,hashPath} from '../web/src/workspace-view-state.ts';
let n=0;
function eq(a,b,m){n++; if(a!==b){console.error('FAIL',m,'got',a,'expected',b); process.exitCode=1;}}
function ok(c,m){n++; if(!c){console.error('FAIL',m); process.exitCode=1;}}

eq(pageTitle('energy'),'Energia','title energy');
eq(pageTitle('orders'),'Interventi','title orders');
eq(hashPath('costs'),'#manutenzione/costi','hash costs');
eq(hashPath('state'),'#manutenzione/stato','hash state');
eq(hashPath('orders'),'#manutenzione','hash orders');

const full=defaultViewState({
  section:'orders',portfolio:1,building:1,year:2026,filter:'IN_PROGRESS',chip:'MINE',
  search:'perdita collettore',priority:'URGENT',overdue:true,page:2,view:'board',selected:12,
  planPage:3,planSelected:4,controlPage:2,controlSelected:5,alarmPage:2,alarmStatus:'RAISED',
  alarmSeverity:'HIGH',alarmSelected:7,invoiceFilter:'pending',invoicePage:2,invoiceSelected:4,
  energySelected:1,scroll:480
});
const hash=serializeViewState(full);
const back=parseViewState(hash);
ok(!!back,'parsed');
for(const k of Object.keys(full)){
  eq(JSON.stringify(back[k]),JSON.stringify(full[k]),'roundtrip '+k);
}

eq(parseViewState('#altro'),null,'foreign hash');
eq(parseViewState('#mappa'),null,'map hash is not a view');
eq(parseViewState('#manutenzione/stato').section,'state','parse stato');
const def=parseViewState('#manutenzione/energia');
eq(def?.section,'energy','energy section');
eq(def?.page,1,'default page');
eq(def?.invoiceFilter,'all','default invoice filter');
eq(def?.scroll,0,'default scroll');

const encoded=serializeViewState(defaultViewState({section:'alarms',search:'a&b=c',scroll:12.6}));
const p=parseViewState(encoded);
eq(p?.search,'a&b=c','search encoding');
eq(p?.scroll,13,'scroll rounded');

const cloned=cloneViewState(full);
eq(cloned.search,full.search,'clone search');
cloned.search='x';
eq(full.search,'perdita collettore','clone is a copy');
ok(parseStoredViewState(cloned)!==null,'stored ok');
eq(parseStoredViewState({v:2,section:'orders'}),null,'bad version');
eq(parseStoredViewState({v:1,section:'nope'}),null,'bad section');
eq(parseStoredViewState(null),null,'null stored');

if(!process.exitCode)console.log('PASS workspace-view-state (',n,'assertions)');
