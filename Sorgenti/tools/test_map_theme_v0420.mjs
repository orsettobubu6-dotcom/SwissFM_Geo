// v0.4.20 · The theme map: symbol and number, "99+", counts per class, class filter, rectangles, slow answers.
// node --experimental-strip-types tools/test_map_theme_v0420.mjs
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
const M=await import('../web/src/map-theme-model.ts');
let n=0;const eq=(a,b,m)=>{assert.deepEqual(a,b,m);n++;};
const raw=JSON.parse(readFileSync(new URL('../fixtures/map-mock-v0420.json',import.meta.url),'utf8'));
const d=M.parseMapData(raw);
assert.ok(d);n++;
eq(d.themes.map(t=>t.key),['today','orders','contracts','costs','condition','alarms','energy'],'seven themes in order');
eq(d.themes[1].label,'Interventi','label from the server');
eq(d.buildings.length,4);eq(d.unlocated,[5]);
// symbol and number
const b1=d.buildings[0];
eq(M.symbolFor(b1,'today'),{cls:'CRIT',label:'2',text:'1 allarme aperto · 1 intervento in ritardo',rank:3});
eq(M.symbolFor(b1,'costs').label,'','null count: no number');
eq(M.symbolFor(b1,'energy').label,'','zero: no number');
eq(M.symbolFor(b1,'orders').label,'12');
eq([M.countLabel(0),M.countLabel(1),M.countLabel(99),M.countLabel(100),M.countLabel(4000),M.countLabel(null),M.countLabel(NaN),M.countLabel(-3)],['','1','99','99+','99+','','',''],'99+');
eq(M.iconName('CRIT','99+'),'fmt-CRIT-99+');
// shapes and drawing order
eq(M.CLASS_ORDER.map(c=>M.CLASS_STYLE[c].shape),['diamond','triangle','circle','square']);
eq(M.CLASS_ORDER.map(c=>M.CLASS_STYLE[c].color),['#c5372c','#b86e00','#1f7a48','#6b7a80']);
assert.ok(M.CLASS_STYLE.CRIT.rank>M.CLASS_STYLE.WARN.rank&&M.CLASS_STYLE.WARN.rank>M.CLASS_STYLE.OK.rank&&M.CLASS_STYLE.OK.rank>M.CLASS_STYLE.NONE.rank);n++;
eq(M.classFromRank(2),'WARN');
// every theme of every building
for(const t of M.THEME_KEYS)for(const b of d.buildings){
  const f=b.themes[t];if(!f)continue;const s=M.symbolFor(b,t);eq(s.cls,f.cls,`${b.id}/${t}`);eq(s.label,M.countLabel(f.count));
}
// features: only located buildings, class filter, the unlocated one is excluded
const all=M.themeFeatures(d,'today',[...M.CLASS_ORDER]);
eq(all.features.length,d.buildings.filter(b=>b.located).length,'located only');
assert.ok(!all.features.some(f=>f.properties.id===5));n++;
const onlyCrit=M.themeFeatures(d,'today',['CRIT']);
assert.ok(onlyCrit.features.every(f=>f.properties.cls==='CRIT'));n++;
eq(all.features.find(f=>f.properties.id===1).geometry.coordinates,[d.buildings[0].lon,d.buildings[0].lat],'[lon,lat]');
// counts per class
const cc=M.classCounts(d,'today');
eq(cc.CRIT+cc.WARN+cc.OK+cc.NONE,3,'counts add up to the located buildings');
eq(M.classCounts(null,'today'),{CRIT:0,WARN:0,OK:0,NONE:0});
// the filter is never empty
eq(M.toggleClass(['CRIT','WARN','OK','NONE'],'WARN'),['CRIT','OK','NONE']);
eq(M.toggleClass(['CRIT'],'CRIT'),['CRIT','WARN','OK','NONE'],'last one visible: everything back on');
eq(M.toggleClass(['OK'],'CRIT'),['CRIT','OK'],'order kept');
// list order: CRIT first
const lo=M.listOrder(d,'today',[...M.CLASS_ORDER]);
eq(lo.length,4,'the list holds the unlocated building too');
for(let i=1;i<lo.length;i++)assert.ok(M.CLASS_STYLE[M.figureOf(lo[i-1],'today').cls].rank>=M.CLASS_STYLE[M.figureOf(lo[i],'today').cls].rank);n++;
assert.match(M.rowText(d.buildings.find(b=>b.id===5),'today',M.themeInfo(d,'today').legend),/senza posizione/);n++;
// rectangles
const everyone=M.boundsOf(d);
eq(M.idsInRect(d,everyone).sort(),[1,2,3],'the box of all contains all the located');
eq(M.idsInRect(d,{west:8.98,east:8.99,south:45.87,north:45.88}),[1],'only Mendrisio');
eq(M.idsInRect(d,{west:0,east:1,south:0,north:1}),[]);
eq(M.idsInRect(null,everyone),[]);
// v0.4.20 (M9): «visible on the map» = DRAWN: inside the free rectangle AND with a class that is not hidden in the legend
{const all=[...M.CLASS_ORDER];
  eq(M.drawnIdsInRect(d,everyone,'today',all).sort(),[1,2,3],'every class shown: every located building');
  const cls=id=>M.figureOf(d.buildings.find(b=>b.id===id),'today').cls;
  const hideFirst=all.filter(c=>c!==cls(1));
  eq(M.drawnIdsInRect(d,everyone,'today',hideFirst).sort(),[2,3].filter(id=>cls(id)!==cls(1)),'a class hidden in the legend: its buildings are not drawn, so not visible');
  eq(M.drawnIdsInRect(d,{west:8.98,east:8.99,south:45.87,north:45.88},'today',hideFirst),[],'hidden class and inside: not drawn');
  eq(M.drawnIdsInRect(d,{west:0,east:1,south:0,north:1},'today',all),[],'drawn class but outside the free part');
  eq(M.drawnIdsInRect(null,everyone,'today',all),[]);}
// v0.4.20 (M9): the label of a building stays inside the free part of the map, at every edge
{const free={left:0,top:60,right:680,bottom:800},size={w:240,h:48};
 const inside=r=>r.left>=free.left&&r.top>=free.top&&r.left+size.w<=free.right&&r.top+size.h<=free.bottom;
 eq(M.placeTip({x:340,y:400},size,free).side,'above','room above: above');
 for(const at of [{x:340,y:70},{x:10,y:70},{x:670,y:70},{x:5,y:400},{x:675,y:400},{x:10,y:795},{x:670,y:795},{x:340,y:790},{x:340,y:62}]){
   const r=M.placeTip(at,size,free);assert.ok(inside(r),`inside the free part for ${JSON.stringify(at)}: ${JSON.stringify(r)}`);n++;}
 eq(M.placeTip({x:340,y:70},size,free).side,'below','near the top bar: below the symbol');
 eq(M.placeTip({x:340,y:790},size,free).side,'above','near the bottom: above');
 const tiny={left:0,top:0,right:100,bottom:30};assert.ok(M.placeTip({x:50,y:15},size,tiny).left>=0,'a free part smaller than the label: never negative');n++;}
const one=M.boundsOf(d,[2]);assert.ok(one.east>one.west&&one.north>one.south);n++;
eq(M.boundsOf(d,[5]),null,'no position: no box');
eq(M.boundsOf({...d,buildings:[]}),null);
eq(M.freeRect({lng:9,lat:46},{lng:8,lat:45}),{west:8,east:9,north:46,south:45});
eq(M.freePixels(1000,800,{top:0,right:500,bottom:0,left:0}),{x0:0,y0:0,x1:500,y1:800});
eq(M.freePixels(1000,800,{top:0,right:1000,bottom:0,left:0}),null);
eq(M.cleanPadding({top:-4,right:12.4,bottom:NaN,left:3}),{top:0,right:12,bottom:0,left:3});
// parsing: robust
eq(M.parseMapData(null),null);eq(M.parseMapData({}),null);eq(M.parseMapData({buildings:'x'}),null);
const odd=M.parseMapData({buildings:[{id:9,name:'X',located:true,lat:null,lon:null},{nope:1},{id:10,lat:45.8,lon:9,themes:{today:{cls:'ZZZ',count:'3'}}}]});
eq(odd.buildings.map(b=>b.located),[false,true]);eq(odd.unlocated,[9],'no position: listed as unlocated');
eq(odd.buildings[1].themes.today.cls,'NONE','unknown class -> NONE');eq(odd.themes.length,7,'themes filled with defaults');
// year and addresses
eq(M.effectiveYear(2024,2025,2026),2024);eq(M.effectiveYear(null,2025,2026),2025);eq(M.effectiveYear(null,null,2026),2026);eq(M.effectiveYear(null,NaN,2026),2026);
eq(M.geojsonPath(1,2026),'/api/fm/1/map.geojson?year=2026');eq(M.dataPath(2,2025),'/api/fm/2/map?year=2025');
// a slow answer of an earlier request is discarded
{const L=M.makeLatest();const a=L.begin();const b=L.begin();
 eq([L.isCurrent(a),L.isCurrent(b)],[false,true],'older request discarded');L.invalidate();eq(L.isCurrent(b),false,'invalidated by a change of portfolio');}
// at most one call per 150 ms
{let t=0;const timers=[];let calls=0;const th=M.makeThrottle(()=>calls++,150,()=>t,(f,ms)=>timers.push({f,at:t+ms}));
 th();eq(calls,1,'first at once');t=10;th();th();th();eq(calls,1,'collapsed');eq(timers.length,1);
 t=150;timers.shift().f();eq(calls,2,'one at the end');t=160;th();eq(calls,2);t=300;timers.shift().f();eq(calls,3);
 t=1000;th();eq(calls,4,'after a quiet time: at once');}
// (v0.4.23) workspaceBeside moved into split-model.ts (clickTellsPage), tested by tools/test_split_v0423.mjs
// v0.4.20 M6: compact legend: full accessible names of the class buttons; the buildings without a position
eq(M.chipName('Termine entro 7 giorni',1),'Termine entro 7 giorni: 1 edificio');
eq(M.chipName('Allarme o ritardo',0),'Allarme o ritardo: 0 edifici');
eq(M.chipName('Regolare',2),'Regolare: 2 edifici');
eq(M.chipName('Regolare',1493),'Regolare: 1’493 edifici','Swiss thousands separator');
eq(M.chipName('X',NaN),'X: 0 edifici');
eq(M.unlocatedRows(d,'today').map(b=>b.id),[5],'only the building without a position, whatever the classes shown');
eq(M.unlocatedRows(null,'today'),[]);
// v0.4.20 M8: the legend of a theme holds only the classes that theme produces (the server's legend), in the order CRIT, WARN, OK, NONE
eq(d.themes.map(t=>t.classes),[['CRIT','WARN','OK'],['CRIT','WARN','OK'],['CRIT','WARN','OK','NONE'],['CRIT','WARN','OK','NONE'],['CRIT','WARN','OK','NONE'],['CRIT','OK','NONE'],['WARN','OK','NONE']],'classes per theme from the fixture (real legends)');
eq(M.legendClasses(d,'today'),['CRIT','WARN','OK'],'Oggi has no NONE');
eq(M.legendClasses(d,'alarms'),['CRIT','OK','NONE'],'Allarmi has no WARN');
eq(M.legendClasses(d,'energy'),['WARN','OK','NONE'],'Energia has no CRIT');
eq(M.legendClasses(null,'today'),['CRIT','WARN','OK','NONE'],'no data: all four (fallback)');
{const odd2=structuredClone(raw);odd2.buildings[0].themes.today.cls='NONE';
 const dd=M.parseMapData(odd2);eq(M.legendClasses(dd,'today'),['CRIT','WARN','OK','NONE'],'a building with a class missing from the legend: shown anyway');
 eq(M.themeInfo(dd,'today').legend.NONE,'Senza dati','fallback text for it');}
eq(M.themeInfo(M.parseMapData({buildings:[],themes:[{key:'today',label:'Oggi',legend:{}}]}),'today').classes,['CRIT','WARN','OK','NONE'],'empty legend: all four');
eq(d.buildings.map(b=>b.shared_portfolios),[2,1,0,0],'shared_portfolios read');
eq(M.parseMapData({buildings:[{id:1,lat:45.8,lon:9},{id:2,lat:45.8,lon:9,shared_portfolios:'x'},{id:3,lat:45.8,lon:9,shared_portfolios:-2}]}).buildings.map(b=>b.shared_portfolios),[0,0,0],'missing or odd: 0');
// v0.4.20 (M10): Swiss separator for lone numbers of a sentence, nothing else touched
{const S=M.swissText;
 eq(S('1019 interventi aperti'),'1’019 interventi aperti','four digits');
 eq(S('Ci sono 12345 righe e 999 altre'),'Ci sono 12’345 righe e 999 altre','five digits, three digits alone');
 eq(S('Esercizio 2026: 3 interventi'),'Esercizio 2026: 3 interventi','year after a word');
 eq(S('Nel 2026 e anno 2025'),'Nel 2026 e anno 2025','years');
 eq(S('Speso CHF 1200.00 su CHF 5000.00'),'Speso CHF 1200.00 su CHF 5000.00','CHF amounts are the server’s job');
 eq(S('Speso CHF 1’234.50'),'Speso CHF 1’234.50','already formatted');
 eq(S('termine entro 90 giorni: 30.11.2026'),'termine entro 90 giorni: 30.11.2026','days and dates');
 eq(S('E 2720183.18 N 1081187.02'),'E 2720183.18 N 1081187.02','coordinates');
 eq(S('EGID 11158706 · 1500 contatori'),'EGID 11158706 · 1’500 contatori','registry number alone, count formatted');
 eq(S('1019'),'1’019','alone');
 eq(S(''),'','empty');}
console.log(`ok test_map_theme_v0420: ${n} controlli`);
