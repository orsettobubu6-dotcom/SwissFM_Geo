// v0.4.34 · La pagina del Raccoglitore dei sensori dopo le revisioni (accessibilita, prestazioni): prova in un browser vero.
// Punto 8 (accessibilita 1, 2, 3, 4, 5, 6, 7, 8, 11 e la pagina quando il servizio di ricezione si ferma) e punto 9 (nessuna richiesta quando la scheda e'
// nascosta o non e' aperta la vista «Ultime letture»; una sola richiesta per la vista «Letture escluse»), con numeri misurati.
// Fa tutto da sola: prepara una cartella nuova, avvia il Raccoglitore (porta 18766, senza broker: lo stato e' «in attesa», e' voluto), scrive le letture
// nell'archivio, apre Chrome, esegue le prove, ferma il programma. Non avvia SwissFM Geo e non usa la porta fissa di Geo.
// Requisiti: Raccoglitore Release costruito, node >= 22 (node:sqlite), puppeteer-core, Chrome.
// Uso:  SWISSFM_PUPPETEER=/opt/npm-tools/node_modules/puppeteer-core node tools/browser_raccoglitore_v0434.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0434), SWISSFM_WORK (default /tmp/racc0434_work).
// Esce con 1 se c'e' almeno un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,writeFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
import {DatabaseSync} from 'node:sqlite';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/opt/npm-tools/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0434',WORK=process.env.SWISSFM_WORK||'/tmp/racc0434_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,URL_='http://localhost:'+PORT+'/';
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data/modelli',{recursive:true});mkdirSync(SHOTS,{recursive:true});
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,700):''));}};
const info=s=>console.log('     '+s);
const until=async(p,fn,ms=15000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(200);}return v;};

/* ---------- dati: sensori, modelli, archivio ---------- */
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite';
const sens=(codice,nome,unita,extra={})=>({codice,nome,indirizzo:'e/'+codice.toLowerCase(),valore:'v',unita,tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:300,...extra});
const SENSORI=[sens('CO2-A','CO2 sala A','ppm',{soglie:[{codice:'S-1000',nome:'CO2 sopra 1000 ppm',confronto:'sopra',valore:1000,durata_minima_minuti:0}]}),sens('TEMP-A','Temperatura sala A','C'),sens('UMID-A','Umidita sala A','pct'),sens('POT-A','Potenza A','kW'),sens('POT-B','Potenza B','kW')];
const conf=()=>({punto_di_raccolta:{indirizzo:'127.0.0.1',porta:18885,utente:'',password:'',tls:false,nome_cliente:'raccoglitore-brw34'},ascolto:{indirizzo:'localhost',porta:PORT,chiave:''},
  sensori:SENSORI,stime_occupanti:[],modelli:[{codice:'MOD-1',nome:'Edificio uno',file:'modelli/m1.csv',colonna:'E_sys_kWh',sensori:['POT-A']},{codice:'MOD-2',nome:'Edificio due',file:'modelli/m2.csv',colonna:'E_sys_kWh',sensori:['POT-B']}]});
writeFileSync(CFG,JSON.stringify(conf(),null,1));
for(const f of ['m1.csv','m2.csv']){const rows=['DATE,E_sys_kWh'];for(let d=new Date(Date.UTC(2005,0,1));d.getUTCFullYear()===2005;d=new Date(d.getTime()+3600e3))rows.push(d.toISOString().slice(0,19).replace('T',' ')+',1.500');writeFileSync(WORK+'/data/modelli/'+f,rows.join('\n')+'\n');}
const env={...process.env,RACCOGLITORE_CONFIG:CFG,RACCOGLITORE_DB:DB,RACCOGLITORE_PORTA:String(PORT),NO_PROXY:'*',DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'};
let prog=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}});process.on('uncaughtException',e=>{console.log('FAIL errore del copione: '+e.message);process.exit(2);});
const startProg=()=>{prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});return prog;};
const stopProg=()=>new Promise(res=>{if(!prog||prog.exitCode!==null){res();return;}const k=setTimeout(()=>prog.kill('SIGKILL'),20000);prog.once('exit',()=>{clearTimeout(k);res();});prog.kill('SIGTERM');});
const up=async()=>{try{const r=await fetch(URL_+'pagina/stato');return r.status===200;}catch{return false;}};
const waitUp=async()=>{for(let i=0;i<100;i++){if(await up())return true;await wait(300);}return false;};
startProg();t('il programma si avvia (crea l\'archivio)',await waitUp());await stopProg();
const iso=ms=>new Date(Math.floor(ms/1000)*1000).toISOString().replace('.000Z','Z');
const NOW=Date.now();
{
  const db=new DatabaseSync(DB);
  const ins=db.prepare("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,'v',?,?,?,?,?,?)");
  db.exec('BEGIN');
  const fill=(code,base,fn,rej=[])=>{for(let i=0;i<288;i++){const at=iso(NOW-(288-i)*300e3);const q=rej.includes(i)?'REJECTED':'VALID';ins.run(code,'e/'+code.toLowerCase(),at,q==='REJECTED'?-5000:fn(i),q,at,q==='REJECTED'?'VALORE_IMPOSSIBILE':'','SENSORE');}};
  fill('CO2-A',0,i=>568511+(i%40)*1000,[10,11,100,101,102]);fill('TEMP-A',0,i=>19628+(i%20)*10);fill('UMID-A',0,i=>47396+(i%10)*100);fill('POT-A',0,i=>1676+(i%5)*100);fill('POT-B',0,i=>900+(i%7)*50);
  const sc=db.prepare("INSERT INTO scarti(ricevuto_utc,indirizzo,motivo,contenuto) VALUES(?,?,?,?)");
  for(let i=0;i<30;i++)sc.run(iso(NOW-i*600e3),'e/co2-a','ILLEGGIBILE','??abc');
  db.exec('COMMIT');db.close();
}
startProg();t('riavvio con le letture scritte',await waitUp());

/* ---------- browser ---------- */
const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const reqs=[];const rules=[];
async function newPage(w,h,scheme='light'){
  const p=await browser.newPage();await p.setViewport({width:w,height:h,deviceScaleFactor:1});
  await p.emulateMediaFeatures([{name:'prefers-color-scheme',value:scheme}]);
  await p.evaluateOnNewDocument(()=>{   // gli intervalli si possono far scattare a mano; la scheda si puo' dire nascosta
    window.__iv=[];const si=window.setInterval.bind(window);window.setInterval=(f,ms,...a)=>{window.__iv.push({f,ms});return si(f,ms,...a);};
    window.__fire=()=>window.__iv.forEach(x=>x.f());window.__hid=false;
    Object.defineProperty(document,'hidden',{configurable:true,get:()=>window.__hid});Object.defineProperty(document,'visibilityState',{configurable:true,get:()=>window.__hid?'hidden':'visible'});
    window.__setHidden=v=>{window.__hid=v;document.dispatchEvent(new Event('visibilitychange'));};
  });
  await p.setRequestInterception(true);
  p.on('request',async rq=>{
    const u=new URL(rq.url());reqs.push({t:Date.now(),path:u.pathname,q:u.search});
    const rule=rules.find(r=>r.test(u));
    if(!rule){rq.continue();return;}
    try{await rule.act(rq,u);}catch(e){try{rq.continue();}catch{}}
  });
  return p;
}
const since=(t0,re)=>reqs.filter(r=>r.t>=t0&&re.test(r.path));
const real=async(url)=>{const r=await fetch(url);return r.json();};
const goView=async(p,id)=>{await p.click('#b-'+id);await wait(300);};
const shot=async(p,name)=>{await p.screenshot({path:SHOTS+'/'+name+'.png',fullPage:true});};

const page=await newPage(1280,900);
await page.goto(URL_,{waitUntil:'networkidle0'});
await until(page,()=>document.querySelectorAll('#tabella tbody tr').length>=5,15000);
await shot(page,'01_letture_1280');

/* ===== punto 9: nessuna richiesta di nascosto o fuori dalla vista «Ultime letture» ===== */
console.log('\n== punto 9 · prestazioni');
await page.evaluate(()=>document.querySelector('#tabella tbody tr button, #tabella tbody tr [role=button]')?.click());await wait(500);
let t0=Date.now();
await page.evaluate(()=>window.__fire());await wait(700);
let n=since(t0,/^\/pagina\/(stato|serie)$/);
info('vista «Ultime letture» visibile, intervalli fatti scattare a mano: '+n.map(r=>r.path).join(', '));
t('vista Ultime letture visibile: un giro del timer chiede lo stato (e la serie del sensore scelto)',n.some(r=>r.path==='/pagina/stato')&&n.some(r=>r.path==='/pagina/serie'),JSON.stringify(n));
await page.evaluate(()=>window.__setHidden(true));await wait(300);
t0=Date.now();await page.evaluate(()=>window.__fire());await wait(700);
n=since(t0,/^\/pagina\//);
t('scheda nascosta: un giro del timer non fa nessuna richiesta (0 richieste)',n.length===0,JSON.stringify(n));
t0=Date.now();
info('attendo 35 s reali con la scheda nascosta...');await wait(35000);
n=since(t0,/^\/pagina\//);
t('scheda nascosta per 35 secondi veri (piu\' di un giro del timer da 30 s): 0 richieste, misurate '+n.length,n.length===0,JSON.stringify(n));
t0=Date.now();await page.evaluate(()=>window.__setHidden(false));await wait(900);
n=since(t0,/^\/pagina\/stato$/);
t('quando la scheda torna visibile chiede subito lo stato (1 richiesta, misurate '+n.length+')',n.length===1,JSON.stringify(n));
await goView(page,'analisi');await until(page,()=>/Aggiornato/.test(document.querySelector('#analisi-stato')?.textContent||''),20000);
t0=Date.now();await page.evaluate(()=>window.__fire());await wait(700);
n=since(t0,/^\/pagina\/(stato|serie)$/);
t('vista «Analisi» aperta: un giro del timer non chiede lo stato ne\' la serie (0 richieste, misurate '+n.length+')',n.length===0,JSON.stringify(n));
await goView(page,'letture');await wait(600);
t0=Date.now();
info('attendo 33 s reali con la vista Letture visibile (il timer vero)...');await wait(33000);
n=since(t0,/^\/pagina\/stato$/);
t('vista Ultime letture visibile per 33 secondi veri: almeno 1 richiesta di stato dal timer (misurate '+n.length+')',n.length>=1,JSON.stringify(n));
// una sola richiesta per la vista «Letture escluse»
t0=Date.now();await goView(page,'escluse');
const doneEsc=await until(page,()=>/Aggiornato/.test(document.querySelector('#escluse-stato')?.textContent||''),30000);
await wait(500);
n=since(t0,/^\/pagina\//);
info('richieste dopo l\'apertura delle Letture escluse: '+n.map(r=>r.path).join(', '));
t('vista «Letture escluse»: UNA sola richiesta (riepilogo), nessuna per sensore, nessuna di stato (misurate '+n.length+')',doneEsc&&n.length===1&&n[0].path==='/pagina/analisi/escluse/riepilogo',JSON.stringify(n));
const nSens=await page.evaluate(()=>document.querySelectorAll('#escluse-corpo details, #escluse-corpo section, #escluse-corpo table').length);
const txtEsc=await page.evaluate(()=>document.querySelector('#escluse-corpo').innerText);
t('la vista mostra tutti e 5 i sensori e i messaggi scartati con quell\'unica richiesta',['CO2 sala A','Temperatura sala A','Umidita sala A','Potenza A','Potenza B'].every(s=>txtEsc.includes(s))&&/scartat/i.test(txtEsc),txtEsc.slice(0,500));
await shot(page,'02_escluse_1280');
t0=Date.now();await page.click('#aggiorna-escluse');await until(page,()=>/Aggiornato/.test(document.querySelector('#escluse-stato')?.textContent||''),30000);await wait(400);
n=since(t0,/^\/pagina\//);t('«Aggiorna» nelle escluse: ancora una sola richiesta (misurate '+n.length+')',n.length===1,JSON.stringify(n));

/* ===== punto 8 ===== */
console.log('\n== punto 8 · accessibilita');
// 1. il segno di un tempo negativo
rules.push({name:'neg',test:u=>u.pathname==='/pagina/analisi/raffronto',act:async(rq,u)=>{
  const j=await real(URL_+'pagina/analisi/raffronto'+u.search);
  j.copertura.effetto.calcolabile=true;j.copertura.effetto.tempo_coperto_secondi=-300;
  for(const s of j.soglie||[])if(s.effetto){s.effetto.calcolabile=true;s.effetto.tempo_oltre_soglia_secondi=-300;}
  await rq.respond({status:200,contentType:'application/json',body:JSON.stringify(j)});}});
await goView(page,'analisi');await until(page,()=>/Aggiornato/.test(document.querySelector('#analisi-stato')?.textContent||''),30000);
await page.evaluate(()=>{const d=[...document.querySelectorAll('#analisi-corpo details.raffronto')][0];if(d){d.open=true;d.dispatchEvent(new Event('toggle'));}});
await until(page,()=>/in meno/.test(document.querySelector('#analisi-corpo').innerText),15000);
const rafText=await page.evaluate(()=>document.querySelector('#analisi-corpo').innerText);
const m1=rafText.match(/[^\n\t]*in meno[^\n\t]*/);info('effetto delle escluse, a schermo: «'+(m1?m1[0]:'-')+'»');
t('1. un tempo negativo (-300 s) si legge «−5 min (5 min in meno)» con il segno U+2212 e la parola',/−5 min \(5 min in meno\)/.test(rafText),rafText.slice(0,600));
t('1. e non si legge «23 h» ne\' «5 min» senza segno nella colonna dell\'effetto',!/\b23 h\b/.test(rafText)&&!/\t5 min\b(?! in)/.test(rafText));
rules.pop();
// 2. il fuoco non cade sul corpo quando la tabella si ridisegna
await goView(page,'letture');await until(page,()=>document.querySelectorAll('#tabella tbody tr').length>=5,15000);
await page.focus('#tabella tbody tr:nth-child(2) button');await page.keyboard.press('Enter');await wait(700);
let f=await page.evaluate(()=>({tag:document.activeElement.tagName,txt:(document.activeElement.textContent||'').trim().slice(0,30),inTable:!!document.activeElement.closest('#tabella')}));
t('2. dopo Invio su un sensore il fuoco e\' ancora su un pulsante della tabella ('+f.tag+' «'+f.txt+'»)',f.tag==='BUTTON'&&f.inTable,JSON.stringify(f));
const before=f.txt;
for(let k=0;k<3;k++){await page.evaluate(()=>window.__fire());await wait(700);}
f=await page.evaluate(()=>({tag:document.activeElement.tagName,txt:(document.activeElement.textContent||'').trim().slice(0,30),inTable:!!document.activeElement.closest('#tabella')}));
t('2. dopo 3 ridisegni della tabella (timer) il fuoco e\' sullo stesso sensore, non sul corpo ('+f.tag+' «'+f.txt+'»)',f.tag==='BUTTON'&&f.inTable&&f.txt===before,JSON.stringify([f,before]));
// 7. un decimale
const tabText=await page.evaluate(()=>document.querySelector('#tabella').innerText);
info('tabella dei sensori: '+tabText.replace(/\s+/g,' ').slice(0,260));
t('7. nessun numero con tre decimali nella tabella («568.511» non c\'e\')',!/\d\.\d{3}\b/.test(tabText)&&/\d/.test(tabText),tabText);
t('7. al massimo un decimale in ogni numero della tabella',![...tabText.matchAll(/(?<![\d.])\d+\.(\d+)(?![\d.])/g)].some(m=>m[1].length>1),tabText);
// 11. annuncio e titolo
const titles={};
for(const v of ['letture','analisi','escluse','confronto']){await goView(page,v);await wait(900);titles[v]={title:await page.title(),ann:await page.evaluate(()=>document.getElementById('annuncio').textContent)};}
info('titoli: '+JSON.stringify(Object.fromEntries(Object.entries(titles).map(([k,x])=>[k,x.title]))));
t('11. il titolo della scheda cambia con la vista (4 titoli diversi)',new Set(Object.values(titles).map(x=>x.title)).size===4,JSON.stringify(titles));
// v0.4.35: the views are renamed (Letture scartate, Qualità dei dati, Misurato e previsto); the check is the same
t('11. la zona viva dice la vista aperta',/Letture scartate/.test(titles.escluse.ann)&&/Qualità dei dati/.test(titles.analisi.ann)&&/Misurato e previsto/.test(titles.confronto.ann),JSON.stringify(titles));
await goView(page,'analisi');await until(page,()=>/Aggiornato/.test(document.querySelector('#analisi-stato')?.textContent||''),20000);
const btn=await page.evaluate(()=>[...document.querySelectorAll('#periodi button.periodo')].filter(b=>b.getAttribute('aria-pressed')==='false'&&b.id!=='aggiorna-analisi').map(b=>b.id||b.textContent)[0]);
await page.evaluate(()=>{const b=[...document.querySelectorAll('#periodi button.periodo')].find(b=>b.getAttribute('aria-pressed')==='false'&&b.id!=='aggiorna-analisi');b.click();});
await wait(300);const live1=await page.evaluate(()=>document.getElementById('analisi-stato').textContent);
await until(page,()=>/Aggiornato/.test(document.querySelector('#analisi-stato')?.textContent||''),20000);const live2=await page.evaluate(()=>document.getElementById('analisi-stato').textContent);
info('zona viva dell\'Analisi dopo il cambio di periodo: «'+live1+'» poi «'+live2+'»');
t('11. cambiando periodo (Oggi) la zona viva dice QUALE periodo, con le date, e non solo «Aggiornato alle…»',/Oggi, dal \d\d\.\d\d\.\d{4} al \d\d\.\d\d\.\d{4}/.test(live2),live1+' | '+live2);
// 3. fuoco nel confronto con il modello
await goView(page,'confronto');await until(page,()=>document.querySelectorAll('#confronto-scelta button').length>=2,15000);
await page.focus('#confronto-scelta button:nth-child(2)');await page.keyboard.press('Enter');await wait(1500);
f=await page.evaluate(()=>({tag:document.activeElement.tagName,txt:(document.activeElement.textContent||'').trim(),inside:!!document.activeElement.closest('#confronto-scelta'),pressed:document.activeElement.getAttribute('aria-pressed'),n:document.querySelectorAll('#confronto-scelta button').length}));
t('3. scelto un modello con la tastiera il fuoco resta sul suo pulsante (aria-pressed true), non sul corpo ('+f.tag+' «'+f.txt+'»)',f.tag==='BUTTON'&&f.inside&&f.pressed==='true'&&f.n===2,JSON.stringify(f));
await page.keyboard.down('Shift');await page.keyboard.press('Tab');await page.keyboard.up('Shift');await page.keyboard.press('Enter');await wait(1200);
f=await page.evaluate(()=>({tag:document.activeElement.tagName,inside:!!document.activeElement.closest('#confronto-scelta'),pressed:document.activeElement.getAttribute('aria-pressed'),other:document.querySelector('#confronto-scelta button:nth-child(2)').getAttribute('aria-pressed')}));
t('3. e tornando al primo modello: il fuoco resta nel gruppo, un solo pulsante premuto',f.tag==='BUTTON'&&f.inside&&f.pressed==='true'&&f.other==='false',JSON.stringify(f));
await page.close();

// 4, 5, 6: il telefono (390 px)
const ph=await newPage(390,800);await ph.goto(URL_,{waitUntil:'networkidle0'});await until(ph,()=>document.querySelectorAll('#tabella tbody tr').length>=5,15000);
await ph.click('#tabella tbody tr:nth-child(1) button');await wait(1200);
const m=await ph.evaluate(()=>{const w=document.querySelector('#tabella').closest('.scorri')||document.querySelector('#tabella').parentElement;const ths=[...document.querySelectorAll('#tabella thead th')].map(x=>x.textContent.trim());
  const row=document.querySelector('#tabella tbody tr');const cells=[...row.children].map(c=>({txt:c.textContent.trim().slice(0,20),vis:c.getBoundingClientRect().right<=window.innerWidth+1&&c.getBoundingClientRect().width>0,lab:c.getAttribute('data-etichetta')||c.getAttribute('data-label')||''}));
  return {doc:document.documentElement.scrollWidth,win:window.innerWidth,wrap:[w.scrollWidth,w.clientWidth],ths,cells,display:getComputedStyle(document.querySelector('#tabella tbody tr')).display};});
info('telefono 390 px: pagina '+m.doc+'/'+m.win+', riquadro della tabella '+m.wrap.join('/')+', colonne '+m.ths.join(', ')+', riga: display '+m.display);
t('4. a 390 px nessuna colonna e\' fuori vista: ogni cella della prima riga e\' dentro lo schermo ('+m.cells.length+' celle)',m.cells.length>=3&&m.cells.every(c=>c.vis),JSON.stringify(m.cells));
t('4. a 390 px il riquadro della tabella non scorre di lato ('+m.wrap.join(' contro ')+') e la pagina nemmeno ('+m.doc+' contro '+m.win+')',m.wrap[0]<=m.wrap[1]+1&&m.doc<=m.win,JSON.stringify(m));
const cellLabels=await ph.evaluate(()=>{const row=document.querySelector('#tabella tbody tr');return [...row.children].map(c=>getComputedStyle(c,'::before').content);});
t('4. ogni scheda dice il nome di ogni dato (etichetta davanti al valore)',cellLabels.filter(c=>c&&c!=='none'&&c!=='normal'&&c!=='""').length>=3,JSON.stringify(cellLabels));
await shot(ph,'03_letture_390');
const g=await ph.evaluate(()=>{const s=document.querySelector('svg.grafico');if(!s)return null;const vb=s.viewBox.baseVal;const r=s.getBoundingClientRect();const tx=s.querySelector('text');return {vbw:vb.width,w:r.width,scale:r.width/vb.width,font:parseFloat(getComputedStyle(tx).fontSize),shown:parseFloat(getComputedStyle(tx).fontSize)*r.width/vb.width};});
info('grafico a 390 px: disegno '+(g&&g.vbw)+' px, mostrato '+(g&&g.w.toFixed(0))+' px, scala '+(g&&g.scale.toFixed(2))+', testo disegnato '+(g&&g.font)+' px, reso '+(g&&g.shown.toFixed(1))+' px');
t('5. le assi del grafico a 390 px sono rese a 12 px o piu\' (reso '+(g&&g.shown.toFixed(1))+' px; prima 5,5 px)',!!g&&g.shown>=11.8,JSON.stringify(g));
await ph.setViewport({width:1280,height:900});await wait(600);
const g2=await ph.evaluate(()=>{const s=document.querySelector('svg.grafico');const vb=s.viewBox.baseVal;return {vbw:vb.width,w:s.getBoundingClientRect().width};});
t('5. a 1280 px il disegno ('+g2.vbw+' px) non e\' mai mostrato piu\' piccolo di com\'e\' disegnato: testi resi '+(12*g2.w/g2.vbw).toFixed(1)+' px (almeno 12)',g2.vbw<=720&&g2.w>=g2.vbw-1,JSON.stringify(g2));
await ph.setViewport({width:390,height:800});
await ph.click('#b-analisi');await until(ph,()=>/Aggiornato/.test(document.querySelector('#analisi-stato')?.textContent||''),30000);
await ph.evaluate(()=>document.querySelectorAll('#analisi-corpo details').forEach(d=>{d.open=true;d.dispatchEvent(new Event('toggle'));}));await wait(2500);
await ph.click('#b-escluse');await until(ph,()=>/Aggiornato/.test(document.querySelector('#escluse-stato')?.textContent||''),30000);
const sc=await ph.evaluate(()=>{const all=[...document.querySelectorAll('.scorri')];const wide=all.filter(e=>e.scrollWidth>e.clientWidth+1);
  return {tot:all.length,wide:wide.length,bad:wide.filter(e=>!(e.getAttribute('role')==='region'&&(e.getAttribute('aria-label')||'').length>3&&e.tabIndex===0)).length,labels:wide.map(e=>e.getAttribute('aria-label')).slice(0,3),
    noTabWhenNarrow:all.filter(e=>e.scrollWidth<=e.clientWidth+1&&e.tabIndex>=0).length};});
info('zone che scorrono ('+sc.tot+' in totale, '+sc.wide+' piu\' larghe del riquadro): etichette '+JSON.stringify(sc.labels));
t('6. ogni zona che scorre di lato e\' una regione con nome e raggiungibile con Tab (0 senza, su '+sc.wide+')',sc.bad===0,JSON.stringify(sc));
info('zone con tabindex 0: '+(sc.wide+sc.noTabWhenNarrow)+' su '+sc.tot+' (come prescrive la revisione: tabindex 0 esplicito su ogni zona con nome; una sola scorre di lato a 390 px)');
await shot(ph,'04_escluse_390');
// 8. un problema di rete o una risposta che non e' JSON diventa una frase italiana
await ph.click('#b-letture');await wait(500);
rules.push({name:'abort',test:u=>u.pathname==='/pagina/stato',act:async rq=>{await rq.abort('connectionreset');}});
await ph.evaluate(()=>window.__fire());await wait(1500);
let st=await ph.evaluate(()=>document.querySelector('#collegamento').innerText+' || '+document.querySelector('#aggiornato').innerText);
info('rete interrotta: «'+st.replace(/\s+/g,' ').slice(0,200)+'»');
t('8. rete interrotta: una frase in italiano, senza «Failed to fetch», «TypeError» o «NetworkError»',/[a-zà-ù]{4,} [a-zà-ù]{3,}/i.test(st)&&!/Failed to fetch|TypeError|NetworkError|undefined|null/i.test(st)&&st.trim().length>10,st);
rules.pop();
rules.push({name:'html',test:u=>u.pathname==='/pagina/stato',act:async rq=>{await rq.respond({status:200,contentType:'text/html',body:'<html><body>Proxy</body></html>'});}});
await ph.evaluate(()=>window.__fire());await wait(1500);
st=await ph.evaluate(()=>document.querySelector('#collegamento').innerText+' || '+document.querySelector('#aggiornato').innerText);
t('8. risposta che non e\' JSON: una frase in italiano, senza «Unexpected token» o «JSON»',st.trim().length>10&&!/Unexpected|JSON|SyntaxError|<html|undefined/i.test(st),st);
rules.pop();
// pagina quando il servizio di ricezione si ferma
rules.push({name:'stopped',test:u=>u.pathname==='/pagina/stato',act:async(rq,u)=>{const j=await real(URL_+'pagina/stato');j.collegamento.stato='STOPPED';j.collegamento.frase='Il servizio di ricezione si è fermato per un errore: le letture non arrivano più. Chiudere il programma e avviarlo di nuovo.';
  await rq.respond({status:200,contentType:'application/json',body:JSON.stringify(j)});}});
await ph.evaluate(()=>window.__fire());await wait(1500);
const stp=await ph.evaluate(()=>{const c=document.querySelector('#collegamento');return {txt:c.innerText,cls:c.className,shape:c.querySelector('svg,.forma,[class*=forma]')?c.querySelector('svg,.forma,[class*=forma]').outerHTML.slice(0,80):''};});
info('servizio fermato, a schermo: «'+stp.txt.replace(/\s+/g,' ').slice(0,160)+'» classe '+stp.cls);
t('pagina con il servizio di ricezione fermato: lo dice con la frase del programma (non «collegato»)',/si è fermato/.test(stp.txt)&&!/Collegato al punto/.test(stp.txt),JSON.stringify(stp));
await shot(ph,'05_servizio_fermato');
rules.pop();
await ph.close();

// tema scuro: la pagina si vede e il telefono non scorre di lato
const dk=await newPage(390,800,'dark');await dk.goto(URL_,{waitUntil:'networkidle0'});await until(dk,()=>document.querySelectorAll('#tabella tbody tr').length>=5,15000);
const dm=await dk.evaluate(()=>({doc:document.documentElement.scrollWidth,win:window.innerWidth,bg:getComputedStyle(document.body).backgroundColor}));
t('tema scuro a 390 px: sfondo scuro e nessuno scorrimento laterale ('+dm.bg+', '+dm.doc+'/'+dm.win+')',dm.doc<=dm.win&&/rgb\((\d+), (\d+), (\d+)\)/.test(dm.bg)&&Number(dm.bg.match(/\d+/)[0])<80,JSON.stringify(dm));
await shot(dk,'06_letture_390_scuro');await dk.close();

await browser.close();await stopProg();
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
process.exit(fails?1:0);
