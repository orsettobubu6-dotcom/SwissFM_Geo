// v0.4.23 · Disposizione: the nine reachable combinations of window, width, workspace and view, and the four answers each one gets
// (docs/designs/disposizione.md). Expected values are the table of the design, written by hand.
// node --experimental-strip-types tools/test_split_v0423.mjs
import assert from 'node:assert/strict';
const m=await import('../web/src/split-model.ts');
let n=0;const eq=(a,b,t)=>{assert.deepEqual(a,b,t);n++;};
// [label, window width, stored choice, open, view, liveOf, mapBesideWork, clickTellsPage, mapInView]
const TABLE=[
  ['wide Mappa grande open',   1360,'map', true, 'list', true, true, true, true],
  ['wide Mappa grande closed', 1360,'map', false,'list', true, false,false,true],
  ['wide Metà open',           1360,'half',true, 'list', true, true, true, true],
  ['wide Metà closed',         1360,'half',false,'list', true, false,false,true],
  ['wide Solo elenco open',    1360,'list',true, 'list', false,false,false,false],
  ['wide Solo elenco closed',  1360,'list',false,'list', false,false,false,true],
  ['narrow closed list',       390, null,  false,'list', false,false,false,true],
  ['narrow open list',         390, null,  true, 'list', false,false,false,true],
  ['narrow open map',          390, null,  true, 'map',  true, false,true, true],
];
for(const [label,vw,stored,open,view,live,beside,tells,inView] of TABLE){
  const g=m.geometry(vw,stored);
  // what split-layout.ts builds: the geometry, the opening of the workspace, the view of the phone ('list' when wide or closed)
  const s={open,narrow:g.narrow,split:g.split,sideBySide:g.sideBySide,view};
  eq(m.liveOf(s),live,`${label}: liveOf`);
  eq(m.mapBesideWork(s),beside,`${label}: mapBesideWork`);
  eq(m.clickTellsPage(s),tells,`${label}: clickTellsPage`);
  eq(m.mapInView(s),inView,`${label}: mapInView`);
  eq(m.mapIsLive(g,view),live,`${label}: mapIsLive(geometry, view) is liveOf`);
}
console.log(`ok ${n} controlli`);
