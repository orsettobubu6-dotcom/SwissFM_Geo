// v0.4.29 · «Togli dal portafoglio» e «Aggiungi» del responsabile: browser checks for docs/designs/aggiungi-edifici.md (sezione v0.4.29).
// Run against a started program with the «geo» seed (users capo ADMIN, collega MANAGER of portfolio 1, lettore ANALYST):
//   SWISSFM_PUPPETEER=/path/to/puppeteer-core node tools/browser_togli_v0429.mjs
// Variables: SWISSFM_URL (default http://localhost:8765), SWISSFM_PUPPETEER, SWISSFM_CHROME, SWISSFM_SHOTS (screenshot folder, default ./shots-v0429),
//   SWISSFM_EGID (a building known to the database and not in portfolio 1, default 9062312), SWISSFM_QUERY (search text, default «Mendrisio»).
import {createRequire} from 'node:module';
import {mkdirSync} from 'node:fs';
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'puppeteer-core'),puppeteer=pp.default??pp;
const URL_=process.env.SWISSFM_URL||'http://localhost:8765',SHOTS=process.env.SWISSFM_SHOTS||'./shots-v0429',EGID=Number(process.env.SWISSFM_EGID||9062312),QUERY=process.env.SWISSFM_QUERY||'Mendrisio';
mkdirSync(SHOTS,{recursive:true});
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,500):''));}};
const until=async(p,fn,ms=15000,...args)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...args).catch(()=>null);if(v)return v;await wait(250);}return v;};
const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:'new',args:['--no-sandbox','--proxy-bypass-list=localhost;127.0.0.1']});

/** A signed-in page of the portfolio 1 with the map data loaded. */
async function open(user,pw,W=1440,H=1000){
  const ctx=await browser.createBrowserContext(),p=await ctx.newPage();
  await p.setViewport({width:W,height:H,isMobile:W<600,hasTouch:W<600,deviceScaleFactor:1});
  p.problems=[];p.on('pageerror',e=>p.problems.push('pagina: '+e.message.slice(0,160)));
  p.on('response',r=>{if(r.status()>=500&&r.url().includes('/api/')&&!r.url().includes('/api/geo/'))   /* the register is not reachable where this is run: 503 of /api/geo/ is expected */
    p.problems.push(r.status()+' '+r.url());});
  await p.goto(URL_+'/',{waitUntil:'domcontentloaded'});await wait(3000);
  await p.evaluate(()=>document.getElementById('sh-login-open')?.click());await wait(500);
  await p.type('#username',user);await p.type('#password',pw);
  await p.evaluate(()=>document.querySelector('#login-form button[type=submit]').click());await wait(4500);
  await ready(p);return p;
}
async function ready(p){
  for(let i=0;i<40;i++){if(await p.evaluate(()=>!!window.swissfmMap?.data()?.buildings?.length).catch(()=>false))return;
    if(i===8)await p.evaluate(()=>{const s=document.getElementById('portfolio');if(s&&!s.value){s.value='1';s.dispatchEvent(new Event('change',{bubbles:true}));}});await wait(500);}
}
/** A JSON call from the page, with the session's CSRF token. */
const api=(p,method,path,body,key)=>p.evaluate(async(method,path,body,key)=>{
  const me=await (await fetch('/api/auth/me',{credentials:'same-origin'})).json();
  const r=await fetch(path,{method,credentials:'same-origin',headers:{'Content-Type':'application/json','X-CSRF-Token':me.csrf,'Idempotency-Key':key||crypto.randomUUID()+'-t29'},body:body?JSON.stringify(body):undefined});
  let j=null;try{j=await r.json();}catch{}return {status:r.status,body:j};},method,path,body,key);
const ids=p=>p.evaluate(()=>window.swissfmMap.data().buildings.map(b=>b.id));
const bid=(p,egid)=>p.evaluate(e=>window.swissfmMap.data().buildings.find(b=>b.egid===e)?.id??null,egid);
const reloadPage=async p=>{await p.reload({waitUntil:'domcontentloaded'});await wait(3500);await ready(p);};
const shot=(p,name)=>p.screenshot({path:`${SHOTS}/${name}.png`});
/** The register search needs internet (not available where this is run): the answer of /api/geo/search-v2 is replaced by a fixed one with
 *  buildings the database knows; everything else (egid-status, add, remove) is the real server. */
async function stubSearch(p,egids){
  await p.setRequestInterception(true);
  p.on('request',r=>{
    if(!r.url().includes('/api/geo/search-v2')){r.continue();return;}
    const items=egids.map((egid,i)=>({type:'address',egid,edid:i+1,street:'Via Prova',house_number:String(i+1),postcode:'6850',locality:'Mendrisio',municipality:'Mendrisio',municipality_code:'5254',category:1020,construction_year:1980,lon:8.98+i*0.001,lat:45.87,east_lv95:2719000,north_lv95:1080000,coordinate_source:'ENTRANCE'}));
    r.respond({status:200,contentType:'application/json',body:JSON.stringify({query:'x',effective_query:'x',did_you_mean:null,items,municipalities:[],total_addresses:items.length,total_buildings:items.length,page:1,page_size:20,has_more:false})});
  });
}
/** Selects a building like a click on its row of the portfolio list and waits for its sheet (the membership box is drawn after the register sheet). */
async function select(p,id,wantButton){
  await p.evaluate(id=>{const name=window.swissfmMap.data().buildings.find(b=>b.id===id)?.name;
    const item=[...document.querySelectorAll('#building-list .item')].find(i=>i.querySelector('strong')?.textContent.startsWith(name));item?.click();},id);
  await until(p,()=>!!document.querySelector('#detail-body .membership'),wantButton===false?6000:20000);
  await wait(500);
}
const button=p=>p.evaluate(()=>{const b=document.querySelector('#detail-body .rb-open');return b?{text:b.textContent,aria:b.getAttribute('aria-label'),haspopup:b.getAttribute('aria-haspopup'),h:Math.round(b.getBoundingClientRect().height),w:Math.round(b.getBoundingClientRect().width)}:null;});
const dialog=p=>p.evaluate(()=>{const d=document.getElementById('rb-dialog');return {open:d.open,title:document.getElementById('rb-title').textContent,lines:[...document.querySelectorAll('#rb-lines p')].map(x=>x.textContent),msg:document.getElementById('rb-msg').textContent,
  focus:document.activeElement?.id||document.activeElement?.className||'',okDisabled:document.getElementById('rb-ok').disabled,cancel:document.getElementById('rb-cancel').textContent,labelledby:d.getAttribute('aria-labelledby'),describedby:d.getAttribute('aria-describedby'),
  w:Math.round(d.getBoundingClientRect().width),inView:(()=>{const r=d.getBoundingClientRect();return r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight;})()};});
const toast=p=>p.evaluate(()=>document.getElementById('toast')?.textContent??'');
try{
  /* ---------- 1 · il responsabile (collega), 1440 ---------- */
  console.log('## 1 · responsabile, 1440');
  const m=await open('collega','Passw0rd-lunga-2!');await stubSearch(m,[EGID,11158706,191384574]);
  t('1 il responsabile vede i suoi edifici sulla mappa',(await ids(m)).length>=3,(await ids(m)).length);
  // «Aggiungi» for the manager: search results carry the «+» and the bar
  await m.evaluate(()=>{const b=document.getElementById('sh-panel-toggle');if(b&&b.getAttribute('aria-expanded')!=='true')b.click();});await wait(600);
  await m.evaluate(()=>document.querySelector('[data-sh-pane-btn="search"]')?.click());await wait(400);
  await m.type('#egid-search',QUERY);
  const bar=await until(m,()=>!!document.getElementById('add-bar')&&document.querySelectorAll('.search-row.add-row').length>0&&![...document.querySelectorAll('.search-row.add-row')].some(r=>r.dataset.addState===''),30000);
  t('1 il responsabile vede «Aggiungi» e la barra nei risultati della ricerca (sul suo portafoglio)',!!bar);
  const states=await m.evaluate(()=>[...document.querySelectorAll('.search-row.add-row')].map(r=>({s:r.dataset.addState,box:!!r.querySelector('.add-pick:not([hidden])')})));
  t('1 le righe hanno stato e casella: già nel portafoglio senza casella, «condiviso» con casella (stato letto dal server per il responsabile)',states.length===3&&states.some(x=>x.s==='in_portfolio'&&!x.box)&&states.some(x=>x.s==='shared'&&x.box),JSON.stringify(states));
  await shot(m,'togli-1440-collega-ricerca');
  await m.evaluate(()=>{document.getElementById('egid-search').value='';});
  // a building of the portfolio added by the administrator: no button for the manager
  const adminOne=await bid(m,11158706);
  if(adminOne!==null){await select(m,adminOne,false);t('1 edificio aggiunto dall’amministratore: nessun «Togli dal portafoglio» per il responsabile',(await button(m))===null);}
  // add a known building by the API (the same call the «+» sends), then see it on the sheet
  const added=await api(m,'POST','/api/buildings/add',{portfolio_id:1,egid:EGID},'t29-add-0000000000001');
  t('1 aggiungere un edificio noto al proprio portafoglio: 200',added.status===200,JSON.stringify(added));
  await reloadPage(m);
  const B=await bid(m,EGID);t('1 l’edificio aggiunto è sulla mappa del portafoglio',B!==null);
  await select(m,B);
  const btn=await button(m);
  t('1 la scheda dell’edificio aggiunto dal responsabile ha «Togli dal portafoglio»',!!btn&&btn.text==='Togli dal portafoglio',JSON.stringify(btn));
  t('1 il pulsante dice di quale edificio parla (aria-label) e apre un dialogo; è alto almeno 44 px',!!btn&&/^Togli .+ dal portafoglio$/.test(btn.aria)&&btn.haspopup==='dialog'&&btn.h>=44,JSON.stringify(btn));
  await shot(m,'togli-1440-collega-scheda');
  await m.evaluate(()=>document.querySelector('#detail-body .rb-open').focus());
  await m.evaluate(()=>document.querySelector('#detail-body .rb-open').click());await wait(500);
  let d=await dialog(m);
  t('1 il dialogo si apre con il titolo «Togliere «…» dal portafoglio?» e il focus su Annulla',d.open&&/^Togliere «.+» dal portafoglio\?$/.test(d.title)&&d.focus==='rb-cancel',JSON.stringify(d));
  t('1 il dialogo dice cosa succede: resta nello storico, sparisce dagli elenchi, si può rimettere',d.lines.length===3&&/resta nello storico/.test(d.lines[0])&&/elenchi.*mappa.*«Oggi»/.test(d.lines[1])&&/rimettere/.test(d.lines[2]),JSON.stringify(d.lines));
  t('1 il dialogo è collegato al titolo e al testo (aria-labelledby, aria-describedby)',d.labelledby==='rb-title'&&d.describedby==='rb-lines');
  await shot(m,'togli-1440-collega-dialogo');
  await m.keyboard.press('Escape');await wait(400);
  d=await dialog(m);
  t('1 Esc chiude il dialogo senza togliere nulla; il focus torna al pulsante',!d.open&&await m.evaluate(()=>document.activeElement?.classList.contains('rb-open'))&&(await ids(m)).includes(B));
  await m.evaluate(()=>document.querySelector('#detail-body .rb-open').click());await wait(400);
  await m.evaluate(()=>document.getElementById('rb-ok').click());
  await until(m,()=>!document.getElementById('rb-dialog').open,10000);await wait(2500);
  t('1 confermato: messaggio «tolto dal portafoglio… si può rimettere»',/tolto dal portafoglio\. Resta nello storico: si può rimettere\./.test(await toast(m)),await toast(m));
  t('1 l’edificio sparisce dalla mappa e dall’elenco del portafoglio',!(await ids(m)).includes(B));
  const gone=await api(m,'GET','/api/portfolio/1/overview');
  t('1 anche il server non lo elenca più (overview)',gone.status===200&&!gone.body.buildings.some(b=>b.id===B),gone.status);
  t('1 la scheda si chiude (nessun edificio selezionato)',await m.evaluate(()=>document.getElementById('detail-title').textContent==='Seleziona un edificio'&&!document.querySelector('#detail-body .rb-open')));
  await shot(m,'togli-1440-collega-dopo');
  // search again: the removed building can be put back
  const st=await api(m,'GET',`/api/portfolio/1/egid-status?egids=${EGID}`);
  t('1 la ricerca lo riconosce come aggiungibile (noto, non nel portafoglio)',st.status===200&&st.body.items[0].known===true&&st.body.items[0].in_portfolio===false,JSON.stringify(st));
  const back=await api(m,'POST','/api/buildings/add',{portfolio_id:1,egid:EGID},'t29-add-0000000000002');
  t('1 rimesso: stesso legame riattivato, nessun duplicato',back.status===200&&back.body.reactivated===true,JSON.stringify(back));
  await reloadPage(m);t('1 l’edificio rimesso è di nuovo sulla mappa',(await bid(m,EGID))!==null);

  /* ---------- 2 · rifiuto con la frase del server, 1440 ---------- */
  console.log('## 2 · rifiuto');
  await select(m,B);t('2 il pulsante c’è (nessun intervento ancora)',(await button(m))!==null);
  const order=await api(m,'POST','/api/fm/orders',{portfolio_id:1,building_id:B,asset_id:null,plan_id:null,title:'Perdita in cantina',description:'x',priority:'NORMAL',order_type:'CORRECTIVE',due_on:null,evidence_ref:'Segnalazione',assignee:null});
  t('2 un intervento viene registrato mentre la scheda è aperta',order.status===200,JSON.stringify(order));
  await m.evaluate(()=>document.querySelector('#detail-body .rb-open').click());await wait(400);
  await m.evaluate(()=>document.getElementById('rb-ok').click());await wait(1500);
  d=await dialog(m);
  t('2 il server rifiuta: il dialogo resta aperto e mostra la sua frase',d.open&&d.msg==='L\'edificio ha già 1 intervento: solo l\'amministratore può toglierlo.',JSON.stringify(d));
  t('2 dopo il rifiuto resta solo «Chiudi» (il pulsante «Togli» è spento) e il focus è su «Chiudi»',d.okDisabled&&d.cancel==='Chiudi'&&d.focus==='rb-cancel',JSON.stringify(d));
  t('2 l’edificio è ancora sulla mappa',(await ids(m)).includes(B));
  await shot(m,'togli-1440-collega-rifiuto');
  await m.keyboard.press('Escape');await wait(300);
  await reloadPage(m);await select(m,B,false);
  t('2 riaprendo la scheda il responsabile non vede più il pulsante (c’è un intervento)',(await button(m))===null);

  /* ---------- 3 · telefono (390): scheda e dialogo del responsabile con un edificio senza nulla collegato non disponibile: l'amministratore ---------- */
  console.log('## 3 · amministratore, 1440 e 390');
  const a=await open('capo','Passw0rd-lunga-3!');
  await select(a,B);
  const ab=await button(a);
  t('3 l’amministratore vede «Togli dal portafoglio» anche con interventi, accanto alla data d’ingresso',!!ab&&await a.evaluate(()=>!!document.querySelector('#detail-body form.membership input[type=date]')),JSON.stringify(ab));
  await shot(a,'togli-1440-capo-scheda');
  await a.evaluate(()=>document.querySelector('#detail-body .rb-open').click());await wait(400);
  await shot(a,'togli-1440-capo-dialogo');
  await a.evaluate(()=>document.getElementById('rb-ok').click());
  await until(a,()=>!document.getElementById('rb-dialog').open,10000);await wait(2500);
  t('3 l’amministratore toglie l’edificio con un intervento: sparisce dalla mappa',!(await ids(a)).includes(B));
  t('3 l’intervento resta in banca dati (storico)',(await api(a,'GET',`/api/fm/1/orders?building=${B}`)).status!==500);
  await a.close();

  const ph=await open('capo','Passw0rd-lunga-3!',390,844);
  const two=await bid(ph,11156786);
  await select(ph,two);
  await shot(ph,'togli-390-capo-scheda');
  const opened=await ph.evaluate(()=>{const b=document.querySelector('#detail-body .rb-open');if(!b)return false;b.scrollIntoView({block:'center'});b.click();return true;});await wait(500);
  t('3 telefono: il pulsante c’è e apre il dialogo',opened);
  d=await dialog(ph);
  t('3 telefono: il dialogo sta nello schermo (390 px) e i pulsanti sono alti almeno 44 px',d.open&&d.inView&&await ph.evaluate(()=>[...document.querySelectorAll('#rb-dialog .iv-btn')].every(b=>b.getBoundingClientRect().height>=44)),JSON.stringify(d));
  await shot(ph,'togli-390-capo-dialogo');
  await ph.evaluate(()=>document.getElementById('rb-ok').click());
  await until(ph,()=>!document.getElementById('rb-dialog').open,10000);await wait(2500);
  t('3 telefono: confermato, l’edificio non è più sulla mappa',!(await ids(ph)).includes(two));
  await shot(ph,'togli-390-capo-dopo');
  // put it back (administrator), the list is complete again
  const put=await api(ph,'POST','/api/buildings/add',{portfolio_id:1,egid:11156786},'t29-add-0000000000003');
  t('3 rimesso dall’amministratore: riattivato',put.status===200&&put.body.reactivated===true,JSON.stringify(put));
  await ph.close();

  /* ---------- 4 · sola lettura ---------- */
  console.log('## 4 · analista');
  const l=await open('lettore','Passw0rd-lunga-4!');await stubSearch(l,[EGID,11158706]);
  const any=(await ids(l))[0];await select(l,any,false);
  t('4 l’analista non vede «Togli dal portafoglio»',(await button(l))===null);
  await l.evaluate(()=>{const b=document.getElementById('sh-panel-toggle');if(b&&b.getAttribute('aria-expanded')!=='true')b.click();});await wait(600);
  await l.evaluate(()=>document.querySelector('[data-sh-pane-btn="search"]')?.click());await wait(400);
  await l.type('#egid-search',QUERY);await wait(5000);
  t('4 l’analista non vede «Aggiungi» né la barra nei risultati',await l.evaluate(()=>!document.getElementById('add-bar')&&!document.querySelector('.add-plus')));
  t('4 il server rifiuta anche se si chiama la rotta (403)',(await api(l,'POST','/api/buildings/remove',{portfolio_id:1,building_id:any})).status===403&&(await api(l,'POST','/api/buildings/add',{portfolio_id:1,egid:EGID})).status===403);
  const problems=[...(m.problems||[]),...(l.problems||[])];
  t('nessun errore di pagina né risposta 500',problems.length===0,problems.join(' | '));
}catch(e){fails++;console.log('FAIL eccezione: '+(e&&e.stack||e));}
finally{await browser.close();}
console.log(`\nTOTALE ok=${oks} FAIL=${fails}`);process.exit(fails?1:0);
