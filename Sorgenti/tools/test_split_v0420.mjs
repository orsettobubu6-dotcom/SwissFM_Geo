// v0.4.20 · Map beside the workspace: widths, default, padding, when the map is usable.
// node --experimental-strip-types tools/test_split_v0420.mjs
import assert from 'node:assert/strict';
const m=await import('../web/src/split-model.ts');
let n=0;const eq=(a,b,t)=>{assert.deepEqual(a,b,t);n++;};
// stored choice: only the three words
eq(['map','half','list','x',null,undefined,'',3].map(m.parseChoice),['map','half','list',null,null,null,null,null],'parseChoice');
// default: half from 1280, list under it
eq([1100,1279,1280,1360,1920].map(m.defaultChoice),['list','list','half','half','half'],'defaultChoice');
// half at 1360: the work is 668 wide, covers 680 from the right edge
let g=m.geometry(1360,null);
eq([g.choice,g.split,g.narrow,g.sideBySide,g.panelWidth,g.covered],['half','half',false,true,668,680],'half at 1360');
g=m.geometry(1280,null);eq([g.panelWidth,g.covered],[628,640],'half at 1280');
// map big: about a third, never under 420
g=m.geometry(1360,'map');eq([g.split,g.panelWidth,g.covered],['map',449,461],'map at 1360');
g=m.geometry(1100,'map');eq([g.panelWidth,g.covered],[420,432],'map at 1100: the minimum');
g=m.geometry(1200,'map');eq(g.panelWidth,420,'map at 1200: a third is 396, so the minimum');
g=m.geometry(1920,'map');eq(g.panelWidth,636,'map at 1920');
// the work is never under 420 and the map keeps at least 540 px of the window
for(const vw of [1100,1150,1280,1366,1440,1600,1920,2560])for(const c of ['map','half']){const x=m.geometry(vw,c);assert.ok(x.panelWidth>=420,`${vw} ${c} work`);assert.ok(vw-x.covered>=540,`${vw} ${c} map`);n+=2;}
// list: as before, nothing covered
g=m.geometry(1360,'list');eq([g.split,g.sideBySide,g.panelWidth,g.covered],['list',false,null,0],'list');
// narrow window: one part at a time, the stored choice is kept but 'list' is what is on screen
g=m.geometry(1099,'half');eq([g.narrow,g.choice,g.split,g.sideBySide,g.covered],[true,'half','list',false,0],'narrow keeps the choice');
g=m.geometry(390,null);eq([g.narrow,g.choice,g.split],[true,'list','list'],'phone');
eq(m.geometry(1100,'half').narrow,false,'1100 is not narrow');
// the map is live: side by side, or narrow and looking at the map
eq([m.mapIsLive(m.geometry(1360,'half'),'list'),m.mapIsLive(m.geometry(1360,'map'),'list'),m.mapIsLive(m.geometry(1360,'list'),'list')],[true,true,false],'live wide');
eq([m.mapIsLive(m.geometry(390,null),'list'),m.mapIsLive(m.geometry(390,null),'map'),m.mapIsLive(m.geometry(1000,'half'),'map')],[false,true,true],'live narrow');
// padding told to the map
const bars={top:52,bottom:60},Z={top:0,right:0,bottom:0,left:0};
eq(m.coveredPadding(m.geometry(1360,'half'),true,'list',bars),{top:0,right:680,bottom:0,left:0},'half open');
eq(m.coveredPadding(m.geometry(1360,'half'),false,'list',bars),Z,'closed');
eq(m.coveredPadding(m.geometry(1360,'map'),true,'list',bars),{top:0,right:461,bottom:0,left:0},'map open');
eq(m.coveredPadding(m.geometry(1360,'list'),true,'list',bars),Z,'list: nothing, the whole map stays the area of "only buildings in the map"');
eq(m.coveredPadding(m.geometry(390,null),true,'list',bars),Z,'phone on the list');
eq(m.coveredPadding(m.geometry(390,null),true,'map',bars),{top:52,right:0,bottom:60,left:0},'phone on the map: the switch and the strip');
eq(m.padText({top:0,right:680,bottom:0,left:0}),'0,680,0,0','padText');
eq([m.stripText('Costi'),m.stripText('  '),m.stripText(null)],['Pagina aperta: Costi','Pagina aperta','Pagina aperta'],'strip');
eq([m.isPhonePanel(420),m.isPhonePanel(760),m.isPhonePanel(761),m.isPhonePanel(900)],[true,true,false,false],'phone panel');
console.log(`ok: ${n} controlli del modello della mappa accanto al lavoro`);
