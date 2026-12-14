// v0.4.23 · Disposizione: browser checks for docs/designs/disposizione.md (Verifica, punto 3). Prints ok / FAIL for each check and a total.
// Run against a started program (the database needs a few interventions on different buildings: see tools/ for the seeding of your site):
//   node tools/browser_disposizione_v0423.mjs
// Variables: SWISSFM_URL (default http://localhost:8765), SWISSFM_USER / SWISSFM_PASSWORD (default collega / Passw0rd-lunga-2!),
//   SWISSFM_PORTFOLIO (default 1), SWISSFM_PUPPETEER (path of puppeteer-core; default below), SWISSFM_CHROME (default /usr/bin/google-chrome).
// «visibleIds inside onSplitChange» is not exposed: the effect is checked instead (the filter «Solo edifici nella mappa» agrees with the map after
// a change of width, and the second flight on the phone uses the margins of the map view).
const PUPPETEER=process.env.SWISSFM_PUPPETEER||'puppeteer-core';
import {createRequire} from 'node:module';
const pp=createRequire(import.meta.url)(PUPPETEER),puppeteer=pp.default??pp;
const URL_=process.env.SWISSFM_URL||'http://localhost:8765',USER=process.env.SWISSFM_USER||'collega',PASS=process.env.SWISSFM_PASSWORD||'Passw0rd-lunga-2!',PF=process.env.SWISSFM_PORTFOLIO||'1';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,400):''));}};
const ODAY=`#manutenzione/oggi?pf=${PF}`;

const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:'new',args:['--no-sandbox','--proxy-bypass-list=localhost;127.0.0.1']});
async function login(W,H){
  const ctx=await browser.createBrowserContext(),p=await ctx.newPage();
  await p.setViewport({width:W,height:H,isMobile:W<600,hasTouch:W<600,deviceScaleFactor:1});
  p.problems=[];p.on('pageerror',e=>p.problems.push(e.message.slice(0,160)));
  await p.goto(URL_+'/',{waitUntil:'domcontentloaded'});await wait(3000);
  await p.evaluate(()=>document.getElementById('sh-login-open')?.click());await wait(500);
  await p.type('#username',USER);await p.type('#password',PASS);
  await p.evaluate(()=>document.querySelector('#login-form button[type=submit]').click());await wait(4500);
  for(let i=0;i<30;i++){if(await p.evaluate(()=>!!window.swissfmMap?.data()).catch(()=>false))break;
    if(i===6)await p.evaluate(v=>{const s=document.getElementById('portfolio');if(s&&!s.value){s.value=v;s.dispatchEvent(new Event('change',{bubbles:true}));}},PF);await wait(500);}
  return p;
}
const clickSel=async(p,sel,nth=0)=>{
  const r=await p.evaluate((sel,nth)=>{const e=[...document.querySelectorAll(sel)].filter(n=>{const r=n.getBoundingClientRect();return r.width>0&&r.height>0&&getComputedStyle(n).visibility!=='hidden';})[nth];
    if(!e)return null;e.scrollIntoView({block:'nearest',inline:'nearest'});const r=e.getBoundingClientRect();return {x:r.left+r.width/2,y:r.top+r.height/2};},sel,nth);
  if(!r)return false;await p.mouse.click(r.x,r.y);return true;
};
const nav=async(p,h)=>{await p.evaluate(h=>{location.hash=h;},h);await wait(3500);};
const bodyOf=p=>p.evaluate(()=>({...document.body.dataset}));
const hashOf=p=>p.evaluate(()=>location.hash);
const wsOpen=p=>p.evaluate(()=>!document.getElementById('maint-view').hidden);
const choice=async(p,c)=>{await clickSel(p,`#sp-${c}`);await wait(1800);};
/** The free part of the map (the window minus the margins the workspace covers) and where the symbol of a building is. */
const freeRect=p=>p.evaluate(()=>{const pad=document.body.dataset.mapPad.split(',').map(Number),c=window.swissfmMap.map.getContainer().getBoundingClientRect();
  return {l:c.left+pad[3],t:c.top+pad[0],r:c.right-pad[1],b:c.bottom-pad[2],pad};});
const sym=(p,id)=>p.evaluate(id=>{const m=window.swissfmMap.map,d=window.swissfmMap.data().buildings.find(x=>x.id===id);const pt=m.project([d.lon,d.lat]);const r=m.getCanvas().getBoundingClientRect();return {x:r.left+pt.x,y:r.top+pt.y};},id);
const inFree=(s,f)=>s.x>=f.l+8&&s.x<=f.r-8&&s.y>=f.t+8&&s.y<=f.b-8;
/** Record every flight of the map with the margins it was given and the time (a spy on the map instance, which is not frozen). */
const spyFlights=p=>p.evaluate(()=>{const m=window.swissfmMap.map;window.__flights=[];if(m.__spied)return;m.__spied=true;const f=m.flyTo.bind(m);
  m.flyTo=(o,...r)=>{window.__flights.push({at:performance.now(),pad:o&&o.padding?{...o.padding}:null,mapPad:document.body.dataset.mapPad});return f(o,...r);};});
const rowIds=p=>p.evaluate(()=>[...new Set([...document.querySelectorAll('#maint-view [data-map-building]')].filter(e=>e.getBoundingClientRect().width>0).map(e=>Number(e.dataset.mapBuilding)))].sort((a,b)=>a-b));
const visibleIds=p=>p.evaluate(()=>window.swissfmMap.link.visibleIds());

try{
  /* ---------- 1 · wide window, «Metà»: the pin of a row flies, the page stays ---------- */
  console.log('## 1 · finestra larga');
  {const p=await login(1360,900);
   await p.evaluate(h=>{location.hash=h;},ODAY);await wait(4500);
   await choice(p,'half');await nav(p,ODAY);
   let bd=await bodyOf(p);
   t('1 «Metà» a 1360 px: mappa e lavoro affiancati',bd.split==='half'&&bd.splitSide==='1'&&bd.splitOpen==='1',JSON.stringify(bd));
   await spyFlights(p);
   const clicked=await clickSel(p,'.mt-today-row[data-map-building] .mt-map-btn');
   t('1 segnaposto di una riga di Oggi trovato e cliccato',clicked);
   await wait(1800);
   const id=await p.evaluate(()=>window.__flights.length?1:0);
   t('1 la mappa vola (nessuna scheda, la pagina resta)',id===1&&(await hashOf(p)).startsWith('#manutenzione')&&await wsOpen(p),await hashOf(p));
   const target=await p.evaluate(()=>{const e=document.querySelector('.mt-today-row[data-map-building] .mt-map-btn');return Number(e?.closest('[data-map-building]')?.dataset.mapBuilding);});
   const f=await freeRect(p),s=await sym(p,target);
   t('1 l’edificio della riga è nella parte libera della mappa',Number.isFinite(target)&&inFree(s,f),JSON.stringify({target,s,f}));

   /* ---------- 2 · «Mappa grande» -> «Metà» with the limit to the map on ---------- */
   console.log('## 2 · cambio di larghezza');
   await choice(p,'map');
   const all=await rowIds(p);
   t('2 Oggi ha righe di più edifici (le prove hanno senso)',all.length>=2,JSON.stringify(all));
   await clickSel(p,'#pm-toggle');await wait(1500);
   t('2 «Solo edifici nella mappa» acceso con «Mappa grande»',(await p.evaluate(()=>document.getElementById('pm-toggle').getAttribute('aria-pressed')))==='true');
   await choice(p,'half');await wait(1200);
   bd=await bodyOf(p);const pad=bd.mapPad.split(',').map(Number);
   t('2 dopo «Metà» i margini della mappa sono quelli nuovi (metà finestra)',bd.split==='half'&&pad[1]>=600&&pad[1]<=700,bd.mapPad);
   const vis=await visibleIds(p),shown=await rowIds(p),expected=all.filter(i=>vis&&vis.includes(i));
   t('2 il filtro della pagina coincide con ciò che la mappa mostra dopo il cambio',JSON.stringify(shown)===JSON.stringify(expected),JSON.stringify({shown,expected,vis}));
   await choice(p,'list');
   t('2 «Solo elenco»: la mappa è coperta, il filtro è spento con la sua frase',
     (await p.evaluate(()=>({off:document.getElementById('pm-toggle').getAttribute('aria-pressed')==='false',note:document.getElementById('pm-note').innerText})))
       .note.includes('La mappa non è visibile: scegliere «Metà» o «Mappa grande».'));
   await choice(p,'half');await wait(800);
   t('2 tornando a «Metà» il filtro riprende',(await p.evaluate(()=>document.getElementById('pm-toggle').getAttribute('aria-pressed')))==='true');
   await clickSel(p,'#pm-toggle');await wait(800);

   /* ---------- clic su un edificio della mappa: la pagina si filtra ---------- */
   const target2=all[0];await p.evaluate(()=>window.swissfmMap.link.visibleIds());
   const s2=await sym(p,target2),f2=await freeRect(p);
   if(inFree(s2,f2)){await p.mouse.click(s2.x,s2.y);await wait(1500);
     t('2 clic su un edificio della mappa con il lavoro aperto: la pagina si filtra, nessuna scheda',(await p.evaluate(()=>!document.getElementById('pm-building').hidden))&&(await hashOf(p)).startsWith('#manutenzione'),await hashOf(p));}
   else console.log('--   clic sulla mappa: edificio fuori dalla parte libera, salto');
   t('1-2 nessun errore di pagina',p.problems.length===0,p.problems.join(' | '));
   await p.close();}

  /* ---------- 3 · phone ---------- */
  console.log('## 3 · telefono 390 x 844');
  {const p=await login(390,844);
   await p.evaluate(h=>{location.hash=h;},ODAY);await wait(5000);
   await p.evaluate(()=>window.swissfmMap.map.jumpTo({center:[8.5,46.5],zoom:6}));await wait(500);
   let bd=await bodyOf(p);
   t('3 telefono: lavoro aperto sulla vista elenco',bd.splitNarrow==='1'&&bd.splitOpen==='1'&&bd.splitView==='list',JSON.stringify(bd));
   await spyFlights(p);
   const target=await p.evaluate(()=>{const e=[...document.querySelectorAll('#maint-view .mt-map-btn')].find(n=>n.getBoundingClientRect().width>0&&!n.disabled);return e?Number(e.closest('[data-map-building]')?.dataset.mapBuilding):null;});
   const t0=Date.now();
   t('3 segnaposto di una riga cliccato',await clickSel(p,'#maint-view .mt-map-btn:not([disabled])'));
   let flights=0;for(let i=0;i<60;i++){flights=await p.evaluate(()=>window.__flights.length);if(flights>=2)break;await wait(50);}
   const took=Date.now()-t0;
   bd=await bodyOf(p);
   t('3 il segnaposto passa alla vista «Mappa»',bd.splitView==='map',JSON.stringify(bd));
   t('3 due voli: quello di prova e quello dopo i margini nuovi',flights>=2,flights);
   await wait(2500);
   const fl=await p.evaluate(()=>window.__flights),last=fl[fl.length-1],first=fl[0];
   const padNow=bd.mapPad.split(',').map(Number);
   t('3 il primo volo è con i margini vecchi (nessuno), l’ultimo con quelli della vista «Mappa» (barre sopra e sotto)',
     first&&last&&first.mapPad==='0,0,0,0'&&last.mapPad===bd.mapPad&&padNow[0]>0&&padNow[2]>0&&last.pad.bottom>first.pad.bottom,JSON.stringify({first,last,padNow}));
   t('3 l’ultimo volo parte subito dopo il cambio di vista, senza attese fisse (meno di 300 ms dopo il primo: nessun timer di 350 o 900 ms)',fl.length>=2&&fl[fl.length-1].at-fl[0].at<300,fl.map(x=>Math.round(x.at)).join(','));
   const f=await freeRect(p),s=await sym(p,target);
   t('3 l’edificio è nella parte libera della mappa',target!==null&&inFree(s,f),JSON.stringify({target,s,f,took}));
   t('3 la striscia «Torna all’elenco» c’è',await p.evaluate(()=>{const e=document.getElementById('sp-strip');return !!e&&e.getBoundingClientRect().height>0;}));
   await clickSel(p,'#sp-strip-back');await wait(1000);
   bd=await bodyOf(p);t('3 «Torna all’elenco» riporta alla lista',bd.splitView==='list',JSON.stringify(bd));
   // position: «Indica sulla mappa» -> click -> back to the list
   await p.evaluate(id=>window.dispatchEvent(new CustomEvent('swissfm:position-open',{detail:{buildingId:id}})),target??1);await wait(1200);
   const dlg=await p.evaluate(()=>!!document.getElementById('pos-dialog')?.open);
   t('3 si apre la finestra della posizione',dlg);
   await p.evaluate(()=>document.getElementById('pos-pick')?.click());await wait(2500);
   bd=await bodyOf(p);
   t('3 «Indica sulla mappa»: vista «Mappa» con la striscia di scelta',bd.splitView==='map'&&await p.evaluate(()=>!!document.querySelector('.fml-pick')),JSON.stringify(bd.splitView));
   const c=await p.evaluate(()=>{const r=window.swissfmMap.map.getCanvas().getBoundingClientRect(),pad=document.body.dataset.mapPad.split(',').map(Number);return {x:r.left+r.width/2,y:r.top+pad[0]+(r.height-pad[0]-pad[2])/2};});
   await p.mouse.click(c.x,c.y);await wait(2000);
   bd=await bodyOf(p);
   t('3 dopo il clic sulla mappa si torna all’elenco',bd.splitView==='list'&&await p.evaluate(()=>!document.querySelector('.fml-pick')),JSON.stringify(bd.splitView));
   await p.evaluate(()=>{const d=document.getElementById('pos-dialog');if(d?.open)(document.getElementById('pos-cancel')??d).click?.();});
   t('3 nessun errore di pagina',p.problems.length===0,p.problems.join(' | '));
   await p.close();}
}catch(e){fails++;console.log('FAIL errore dello script: '+(e&&e.stack||e));}
await browser.close();
console.log(`\n${oks} ok, ${fails} FAIL`);
process.exit(fails?1:0);
