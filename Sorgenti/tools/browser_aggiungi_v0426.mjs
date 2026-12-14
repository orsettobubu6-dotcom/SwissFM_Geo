// v0.4.26 · Aggiungere edifici dalla ricerca: browser checks for docs/designs/aggiungi-edifici.md (Verifica, punto 3).
// Searches an address, chooses three rows, adds them, checks the summary, the state of the rows, the buildings on the map and that a row
// already in the portfolio has no box. Prints ok / FAIL for each check and a total. Run against a started program, as administrator:
//   node tools/browser_aggiungi_v0426.mjs
// Variables: SWISSFM_URL (default http://localhost:8765), SWISSFM_USER / SWISSFM_PASSWORD (default capo / Passw0rd-lunga-3!),
//   SWISSFM_PORTFOLIO (default 1), SWISSFM_QUERY (default «Mendrisio»; it must give at least three buildings not yet in the portfolio on its first page),
//   SWISSFM_PUPPETEER (path of puppeteer-core; default below), SWISSFM_CHROME (default /usr/bin/google-chrome).
// Contract used: GET /api/portfolio/{pid}/egid-status (state of the rows), POST /api/buildings/add (one per EGID, Idempotency-Key).
const PUPPETEER=process.env.SWISSFM_PUPPETEER||'puppeteer-core';
import {createRequire} from 'node:module';
const pp=createRequire(import.meta.url)(PUPPETEER),puppeteer=pp.default??pp;
const URL_=process.env.SWISSFM_URL||'http://localhost:8765',USER=process.env.SWISSFM_USER||'capo',PASS=process.env.SWISSFM_PASSWORD||'Passw0rd-lunga-3!',PF=process.env.SWISSFM_PORTFOLIO||'1',QUERY=process.env.SWISSFM_QUERY||'Mendrisio';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,400):''));}};
/** Waits until `fn` (run in the page) is true; returns its last value. */
const until=async(p,fn,ms=15000,...args)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...args).catch(()=>null);if(v)return v;await wait(250);}return v;};

const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:'new',args:['--no-sandbox','--proxy-bypass-list=localhost;127.0.0.1']});
try{
  const ctx=await browser.createBrowserContext(),p=await ctx.newPage();
  await p.setViewport({width:1360,height:1000,deviceScaleFactor:1});
  p.problems=[];p.on('pageerror',e=>p.problems.push(e.message.slice(0,160)));
  const posts=[];p.on('request',r=>{if(r.method()==='POST'&&r.url().includes('/api/buildings/add'))posts.push({body:r.postData(),key:r.headers()['idempotency-key']});});
  await p.goto(URL_+'/',{waitUntil:'domcontentloaded'});await wait(3000);
  await p.evaluate(()=>document.getElementById('sh-login-open')?.click());await wait(500);
  await p.type('#username',USER);await p.type('#password',PASS);
  await p.evaluate(()=>document.querySelector('#login-form button[type=submit]').click());await wait(4500);
  for(let i=0;i<30;i++){if(await p.evaluate(()=>!!window.swissfmMap?.data()).catch(()=>false))break;
    if(i===6)await p.evaluate(v=>{const s=document.getElementById('portfolio');if(s&&!s.value){s.value=v;s.dispatchEvent(new Event('change',{bubbles:true}));}},PF);await wait(500);}
  const mapBefore=await p.evaluate(()=>new Set(window.swissfmMap.data().buildings.map(b=>b.egid).filter(e=>e!==null)).size);

  /* ---------- 1 · search: boxes and states on the rows ---------- */
  console.log('## 1 · ricerca');
  await p.evaluate(()=>{const b=document.getElementById('sh-panel-toggle');if(b&&b.getAttribute('aria-expanded')!=='true')b.click();});await wait(600);
  await p.evaluate(()=>document.querySelector('[data-sh-pane-btn="search"]')?.click());await wait(400);
  await p.type('#egid-search',QUERY);
  const ready=await until(p,()=>!!document.getElementById('add-bar')&&document.querySelectorAll('.search-row.add-row').length>0&&
    ![...document.querySelectorAll('.search-row.add-row')].some(r=>r.dataset.addState===''),30000);
  t('1 i risultati hanno la barra «Aggiungi» e lo stato di ogni riga',!!ready);
  const rows=await p.evaluate(()=>[...document.querySelectorAll('.search-row.add-row')].map(r=>({egid:Number(r.querySelector('.item')?.dataset.egid),state:r.dataset.addState,
    box:(()=>{const l=r.querySelector('.add-pick');return !!l&&!l.hidden&&l.getBoundingClientRect().width>0;})(),
    label:r.querySelector('.add-state')?.textContent??''})));
  t('1 la pagina ha almeno tre righe',rows.length>=3,rows.length);
  t('1 ogni riga ha uno stato: nel portafoglio, condiviso o nuovo',rows.every(r=>['in_portfolio','shared','new'].includes(r.state)),JSON.stringify(rows.map(r=>r.state)));
  t('1 una riga già nel portafoglio non ha casella e dice «Nel portafoglio»',rows.filter(r=>r.state==='in_portfolio').every(r=>!r.box&&r.label==='Nel portafoglio'));
  t('1 una riga in un altro portafoglio ha la casella e dice «sarà condiviso»',rows.filter(r=>r.state==='shared').every(r=>r.box&&/sarà condiviso/.test(r.label)));
  const bar0=await p.evaluate(()=>document.querySelector('.add-bar-text')?.textContent);
  t('1 senza scelta la barra invita a sceglierli',/^Scegli uno o più edifici/.test(bar0??''),bar0);
  t('1 il pulsante «Aggiungi» è spento senza scelta',await p.evaluate(()=>document.querySelector('#add-bar button[type=submit]').disabled));
  // targets of 44 px
  const small=await p.evaluate(()=>[...document.querySelectorAll('.search-row.add-row .add-pick,.search-row.add-row .add-plus,#add-bar button')].filter(e=>e.getBoundingClientRect().width>0&&(e.getBoundingClientRect().height<43.5||e.getBoundingClientRect().width<43.5)).length);
  t('1 caselle e pulsanti sono almeno 44 px',small===0,small);

  /* ---------- 2 · three rows, one batch ---------- */
  console.log('## 2 · tre edifici in un passo');
  const pick=[];for(const r of rows){if(r.state!=='in_portfolio'&&!pick.includes(r.egid)&&pick.length<3)pick.push(r.egid);}
  t('2 ci sono tre edifici non ancora nel portafoglio (SWISSFM_QUERY)',pick.length===3,JSON.stringify(pick));
  if(pick.length===3){
    for(const e of pick){
      await p.evaluate(e=>{const r=[...document.querySelectorAll('.search-row.add-row')].find(x=>Number(x.querySelector('.item')?.dataset.egid)===e);r.querySelector('.add-pick input').click();},e);
    }
    await wait(300);
    const bar3=await p.evaluate(()=>document.querySelector('.add-bar-text')?.textContent);
    t('2 la barra dice «Aggiungi 3 edifici a «…»»',/^Aggiungi 3 edifici a «.+»$/.test(bar3??''),bar3);
    const date=await p.evaluate(()=>document.querySelector('#add-bar input[type=date]').value);
    t('2 la data d’ingresso è il 1° gennaio dell’anno in corso',date===`${new Date().getFullYear()}-01-01`,date);
    // the box can be reached and used from the keyboard
    await p.evaluate(()=>document.querySelector('#add-bar button[type=submit]').focus());
    await p.keyboard.press('Enter');
    const done=await until(p,()=>{const s=document.querySelector('.add-summary');return !!s&&!s.hidden&&!!s.querySelector('li');},90000);
    t('2 compare il riepilogo',!!done);
    const sum=await p.evaluate(()=>({head:document.querySelector('.add-summary-title')?.textContent,items:[...document.querySelectorAll('.add-summary li')].map(l=>({o:l.dataset.outcome,t:l.firstChild?.textContent??''})),retry:!!document.querySelector('.add-summary button')}));
    t('2 il riepilogo dice «Fatto: 3 edifici elaborati.»',sum.head==='Fatto: 3 edifici elaborati.'&&!sum.retry,JSON.stringify(sum));
    t('2 aggiunti, condivisi o già presenti sono tre in tutto',sum.items.filter(i=>['added','shared','already'].includes(i.o)).reduce((a,i)=>a+Number(/^(\d+)/.exec(i.t)?.[1]??0),0)===3,JSON.stringify(sum.items));
    t('2 un solo invio per edificio, ognuno con la propria chiave',posts.length===3&&new Set(posts.map(x=>x.key)).size===3&&posts.every(x=>x.key&&JSON.parse(x.body).portfolio_id===Number(PF)&&pick.includes(JSON.parse(x.body).egid)),JSON.stringify(posts));
    t('2 l’avanzamento è finito e il fuoco è sul riepilogo',await p.evaluate(()=>document.querySelector('.add-progress').hidden&&document.activeElement===document.querySelector('.add-summary')));

    /* ---------- 3 · after: rows, selection, map ---------- */
    console.log('## 3 · dopo');
    const after=await p.evaluate(ids=>ids.map(e=>{const r=[...document.querySelectorAll('.search-row.add-row')].find(x=>Number(x.querySelector('.item')?.dataset.egid)===e);
      const l=r.querySelector('.add-pick');return {state:r.dataset.addState,box:!l.hidden&&l.getBoundingClientRect().width>0,label:r.querySelector('.add-state').textContent};}),pick);
    t('3 le tre righe sono «Nel portafoglio» e senza casella',after.every(a=>a.state==='in_portfolio'&&!a.box&&a.label==='Nel portafoglio'),JSON.stringify(after));
    t('3 la barra non ha più scelte',/^Scegli uno o più edifici/.test(await p.evaluate(()=>document.querySelector('.add-bar-text').textContent)));
    const onMap=await until(p,ids=>{const eg=new Set(window.swissfmMap.data().buildings.map(b=>b.egid));return ids.every(e=>eg.has(e));},20000,pick);
    t('3 i tre edifici sono nei dati della mappa',!!onMap,mapBefore);
    console.log('info edifici con posizione fra i tre: '+await p.evaluate(ids=>window.swissfmMap.data().buildings.filter(b=>ids.includes(b.egid)&&b.located).length,pick));
    // a second search drops the selection and the summary
    // the old bar is marked, so the wait below sees the bar of the new search, not the one still on screen
    await p.evaluate(()=>{document.getElementById('add-bar')?.setAttribute('data-old','1');const i=document.getElementById('egid-search');i.value='';});await p.type('#egid-search',QUERY);
    await until(p,()=>!!document.getElementById('add-bar')&&!document.getElementById('add-bar').hasAttribute('data-old')&&![...document.querySelectorAll('.search-row.add-row')].some(r=>r.dataset.addState===''),30000);
    t('3 una nuova ricerca azzera riepilogo e scelta',await p.evaluate(()=>!document.querySelector('.add-summary:not([hidden])')&&document.querySelectorAll('.add-pick input:checked').length===0));
    t('3 le righe appena aggiunte risultano «Nel portafoglio» anche dopo una nuova ricerca (stato dal server)',
      await p.evaluate(ids=>ids.every(e=>{const r=[...document.querySelectorAll('.search-row.add-row')].find(x=>Number(x.querySelector('.item')?.dataset.egid)===e);return !r||r.dataset.addState==='in_portfolio';}),pick));
  }
  t('nessun errore di pagina',p.problems.length===0,p.problems.join(' | '));
  await p.close();
}catch(e){fails++;console.log('FAIL errore dello script: '+(e&&e.stack||e));}
await browser.close();
console.log(`\n${oks} ok, ${fails} FAIL`);
process.exit(fails?1:0);
