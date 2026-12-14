// v0.4.20 · Pages <-> map: theme per page, the choice from the legend, rows limited to the buildings in the map with «n di m» and «senza posizione»,
// repeated pick, pace of the map and when the map is beside the work. node --experimental-strip-types tools/test_page_map_v0420.mjs
import assert from 'node:assert/strict';
const M=await import('../web/src/page-map-model.ts');
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};

// 1. one theme per page
const want={today:'today',orders:'orders',plans:'orders',controls:'orders',costs:'costs',energy:'energy',state:'condition',diagnostics:'today',registry:'today',alarms:'alarms'};
for(const [s,t] of Object.entries(want))eq(M.themeForSection(s),t,'theme of '+s);
eq(M.themeForSection('nonsense'),'today','unknown page = today');

// 2. changes of page, year, window and the person's choice
let r=M.themeStep(null,{section:'today',year:2026,schedule:false});
eq(r.call,{theme:'today',year:null},'opening');
r=M.themeStep(r.state,{section:'today',year:2026,schedule:false});eq(r.call,null,'nothing changed: nothing sent');
r=M.themeStep(r.state,{section:'costs',year:2026,schedule:false});eq(r.call,{theme:'costs',year:2026},'costs carry the year');
let s=r.state;
r=M.themeStep(s,{section:'costs',year:2025,schedule:false});eq(r.call,{theme:'costs',year:2025},'new year in costs');
s=r.state;
r=M.themeStep(s,{section:'orders',year:2025,schedule:false});eq(r.call,{theme:'orders',year:null},'orders');
r=M.themeStep(r.state,{section:'plans',year:2025,schedule:false});eq(r.call,null,'plans is a tab of Interventi: same page');
r=M.themeStep(r.state,{section:'energy',year:2025,schedule:false});eq(r.call,{theme:'energy',year:null});
r=M.themeStep(r.state,{section:'state',year:2025,schedule:false});eq(r.call,{theme:'condition',year:null});
r=M.themeStep(r.state,{section:'diagnostics',year:2025,schedule:false});eq(r.call,{theme:'today',year:null},'Diagnosi shows today');
r=M.themeStep(r.state,{section:'registry',year:2025,schedule:false});eq(r.call,{theme:'today',year:null},'Registro shows today (a page of its own)');
r=M.themeStep(r.state,{section:'alarms',year:2025,schedule:false});eq(r.call,{theme:'alarms',year:null});
r=M.themeStep(r.state,{section:'today',year:2025,schedule:false});
const today=r.state;
let w=M.themeStep(today,{section:'today',year:2025,schedule:true});eq(w.call,{theme:'contracts',year:null},'contract window opens');
w=M.themeStep(w.state,{section:'today',year:2025,schedule:false});eq(w.call,{theme:'today',year:null},'closing returns the theme of the page');
// the legend: respected until the next page; a year in another page does not take the choice away
let c=M.themeChosenStep(today,'energy');eq(c.chosen,'energy','chosen');
{ // v0.4.20 (M10): a theme chosen by hand survives opening and closing the contract window
  const h=M.themeChosenStep(today,'alarms');
  const o=M.themeStep(h,{section:'today',year:2025,schedule:true});eq(o.call,{theme:'contracts',year:null},'window open: contracts');
  const k=M.themeStep(o.state,{section:'today',year:2025,schedule:false});eq(k.call,{theme:'alarms',year:null},'window closed: the theme chosen by hand is back');
  const n=M.themeStep(k.state,{section:'costs',year:2025,schedule:false});eq(n.call,{theme:'costs',year:2025},'next page: the choice is over');}
r=M.themeStep(c,{section:'today',year:2026,schedule:false});eq(r.call,null,'a reload or a new year on Oggi does not undo the choice');
eq(r.state.chosen,'energy','still chosen');
r=M.themeStep(r.state,{section:'costs',year:2026,schedule:false});eq(r.call,{theme:'costs',year:2026},'next page: the choice is over');
eq(r.state.chosen,null);
c=M.themeChosenStep(r.state,'alarms');
r=M.themeStep(c,{section:'costs',year:2024,schedule:false});eq(r.call,null,'costs page but the person chose alarms: the year does not override it');
c=M.themeChosenStep(today,'costs');r=M.themeStep(c,{section:'today',year:2020,schedule:false});eq(r.call,{theme:'costs',year:2020},'costs chosen from the legend follow the year');
eq(M.themeChosenStep(null,'costs'),null,'nothing open: nothing to remember');

// 3. a set of buildings: «n di m», rows without a building, buildings without a position
const rows=[{b:1},{b:2},{b:3},{b:5},{b:null},{b:2},{b:undefined}];
const scope={visible:new Set([1,2]),unlocated:new Set([5])};
let k=M.keepRows(rows,x=>x.b,scope);
eq(k.rows.map(x=>x.b),[1,2,2],'only the buildings in the map');
eq(k.tally,{shown:3,total:7,unlocated:1},'3 of 7, one row of a building without position');
k=M.keepRows(rows,x=>x.b,null);eq(k.rows.length,7,'no limit: every row');eq(k.tally,{shown:7,total:7,unlocated:0},'no limit: n of n, nothing said about positions');
k=M.keepRows(rows,x=>x.b,{visible:new Set(),unlocated:new Set([5])});eq(k.rows.length,0,'empty map: no rows');eq(k.tally.shown,0);
k=M.keepRows([],x=>x,scope);eq(k.tally,{shown:0,total:0,unlocated:0},'empty list');
eq(M.keepRows([{b:5}],x=>x.b,{visible:new Set([5]),unlocated:new Set([5])}).rows.length,1,'a building the map shows is shown (the position comes from the map)');
eq(M.addTally({shown:1,total:4,unlocated:1},{shown:2,total:3,unlocated:0}),{shown:3,total:7,unlocated:1},'sum of blocks');
eq(M.summaryText({shown:12,total:40,unlocated:0}),'Mostrati 12 di 40: solo gli edifici visibili sulla mappa','sentence');
eq(M.summaryText({shown:12,total:1493,unlocated:3}),'Mostrati 12 di 1’493: solo gli edifici visibili sulla mappa · 3 senza posizione','sentence with unlocated and Swiss thousands');
eq(M.countOf(2,6),'2 di 6','block head limited');eq(M.countOf(6,6),'6','block head not limited');

// 4. picking the same building again takes the filter off, a building of another portfolio is ignored (rule of the page, here its model: toggle)
const pick=(cur,id,known)=>known.includes(id)?(cur===id?null:id):cur;
eq(pick(null,2,[1,2,3]),2,'pick');eq(pick(2,2,[1,2,3]),null,'pick again = off');eq(pick(2,9,[1,2,3]),2,'unknown id ignored');eq(pick(null,4,[1,2,3]),null,'id of another portfolio ignored');

// 5. when the switch can be on
eq(M.availability('today',[1]).ok,true);
eq(M.availability('orders',[1]),{ok:false,kind:'page',reason:'In Interventi si filtra un edificio alla volta: cliccarlo sulla mappa.'},'Interventi sentence');
eq(M.availability('plans',[1]).reason,'In Interventi si filtra un edificio alla volta: cliccarlo sulla mappa.');
eq(M.availability('alarms',[1]).ok,false);eq(M.availability('diagnostics',[1]).ok,false);
for(const sec of ['today','costs','state','energy'])eq(M.availability(sec,null).kind,'map','no map: '+sec);
eq(M.availability('orders',null,true).ok,false,'no map, even where the section is ignored');
eq(M.availability('orders',[1],true).ok,true,'the window of the contracts ignores the page behind it');

// 6. pace and keys
eq(M.throttleDelay(1000,0),0,'first call goes');eq(M.throttleDelay(1100,1000),200,'100 ms later: wait the other 200');eq(M.throttleDelay(1300,1000),0,'300 ms later: go');
eq(M.viewKey([3,1,2]),M.viewKey([1,2,3]),'same set, same key');eq(M.viewKey(null),'null');eq(M.viewKey([]),'','empty set has a key');
// 7. (v0.4.23) beside the work: mapBeside moved into split-model.ts (mapBesideWork), tested by tools/test_split_v0423.mjs
// 8. v0.4.20 (M9): the last movement of the map is never lost; «Solo elenco» switches the limit off and says why
eq(M.viewPlan(1000,0).runNow,true,'first call runs now');eq(M.viewPlan(1100,1000).runNow,false,'inside 300 ms: waits');eq(M.viewPlan(1400,1000).runNow,true);
for(const [now,last] of [[1000,0],[1100,1000],[1250,1000],[1400,1000]])assert.ok(M.viewPlan(now,last).trailing>0,'a run always follows the last call');n++;
eq(M.viewKey([])!==null,true,'the empty view has a key of its own ("" is not "nothing drawn yet")');
// (v0.4.23) mapShownFor moved into split-model.ts (mapInView), tested by tools/test_split_v0423.mjs
eq(M.availability('costs',[1,2],false,false),{ok:false,kind:'map',reason:'La mappa non è visibile: scegliere «Metà» o «Mappa grande».'});
eq(M.availability('costs',[1,2],false,true).ok,true);eq(M.availability('orders',[1],false,false).kind,'page','a paged page says its own reason first');
console.log(`ok ${n} controlli`);
