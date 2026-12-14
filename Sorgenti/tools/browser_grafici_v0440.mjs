// v0.4.40 · «Grafici in tempo reale, curva del modello, sensori di prova» (docs/designs/analisi-telemetria.md, sezione 22) in un browser vero (Chrome senza schermo, puppeteer-core).
// Che cosa guarda:
//   22.C  dal primissimo avvio (nessuna configurazione, nessun broker) ai grafici che si muovono con i sensori finti, SOLO da tastiera, contando le azioni;
//   22.A  il valore e la linea di una tessera cambiano senza ricaricare la pagina; «Ferma l'aggiornamento» / «Riprendi»; il programma che non risponde; i periodi; la tessera
//         ingrandita da tastiera, le frecce spostano il punto; statistiche, copertura, tabella dei punti; il collegamento a «Qualita' dei dati»;
//   22.B  curva del modello e legenda sul contatore (forma, non solo colore), nessuna curva sugli altri;
//   22.C  avviso «DATI INVENTATI» e segno «finto» in ogni vista; rimozione con la conferma scritta nella pagina e nulla che resti; veri e finti insieme; riavvio;
//   22.D  la tabella «Totali per giorno e per mese» a 390 px; 390 px e schema scuro; prefers-reduced-motion; console pulita; nessuna richiesta fuori da questo computer; CSP di sempre.
// Fa tutto da sola: cartella nuova, il Raccoglitore sulla porta 18766 con RACCOGLITORE_SENZA_BROWSER=1, Chrome. Nessun broker (i sensori finti non ne hanno bisogno; le letture del
// sensore vero sono scritte direttamente nell'archivio, solo aggiunte). Non avvia SwissFM Geo e non usa le porte vietate.
// Scritta per una macchina lenta: si aspetta una CONDIZIONE (con un limite largo), mai un tempo fisso, tranne dove si prova che qualcosa NON succede (li' un tempo piu' lungo puo'
// solo aiutare). Le pagine vengono chiuse PRIMA di fermare il programma.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_grafici_v0440.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0440), SWISSFM_WORK (default /tmp/racc0440_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync,writeFileSync,readdirSync} from 'node:fs';
import {spawn,spawnSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0440',WORK=process.env.SWISSFM_WORK||'/tmp/racc0440_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,URL_='http://localhost:'+PORT+'/';
const CSP="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'";
mkdirSync(SHOTS,{recursive:true});
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});
const DATA=WORK+'/data',CFG=DATA+'/sensori.json',DB=DATA+'/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,1200):''));}};
const info=s=>console.log('     '+s);
const files=()=>readdirSync(DATA).sort();
const sha=p=>existsSync(p)?createHash('sha256').update(readFileSync(p)).digest('hex'):null;
const LUNGO=60000;   // the limit of every wait on a condition

/* ---------- the program ---------- */
let prog=null,log='';
function startProg(){
  prog=spawn('dotnet',[DLL],{cwd:WORK,env:{...process.env,RACCOGLITORE_CONFIG:CFG,RACCOGLITORE_DB:DB,RACCOGLITORE_SENZA_BROWSER:'1',RACCOGLITORE_PORTA:String(PORT),NO_PROXY:'*',DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'},stdio:['ignore','pipe','pipe']});
  prog.stdout.on('data',d=>{log+=d;});prog.stderr.on('data',d=>{log+=d;});
}
async function stopProg(){
  if(!prog)return;
  const p=prog;prog=null;
  const done=new Promise(r=>p.once('exit',r));
  p.kill('SIGTERM');
  const killer=setTimeout(()=>{try{p.kill('SIGKILL');}catch{}},20000);
  await done;clearTimeout(killer);
}
async function stato(){try{const r=await fetch(URL_+'pagina/stato');return r.ok?await r.json():null;}catch{return null;}}
async function su(){for(let i=0;i<200;i++){if(await stato())return true;await wait(300);}return false;}
let browser=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}});
async function fine(code){try{if(browser)await browser.close();}catch{}await stopProg();process.exit(code);}
process.on('uncaughtException',async e=>{console.log('FAIL errore non previsto della prova  >> '+(e&&e.stack||e));fails++;console.log('\nTOTALE ok='+oks+' FAIL='+fails);await fine(1);});
process.on('unhandledRejection',async e=>{console.log('FAIL errore non previsto della prova  >> '+(e&&e.stack||e));fails++;console.log('\nTOTALE ok='+oks+' FAIL='+fails);await fine(1);});
// readings of a REAL sensor written straight into the real archive (only added): five valid ones, one «da verificare», the newest now
function scriviVere(){
  const py=`
import sqlite3,sys,datetime
UTC=datetime.timezone.utc;now=datetime.datetime.now(UTC).replace(microsecond=0)
iso=lambda d:d.strftime("%Y-%m-%dT%H:%M:%SZ")
c=sqlite3.connect(sys.argv[1],timeout=60)
rows=[]
for k,(sec,v,q,m) in enumerate([(300,21000,"VALID",""),(240,21200,"VALID",""),(180,21400,"VALID",""),(150,35000,"SUSPECT","ORA_INCERTA"),(120,21600,"VALID",""),(60,21800,"VALID",""),(0,22000,"VALID","")]):
    t=iso(now-datetime.timedelta(seconds=sec));rows.append(("VERO","vero/temp","v",t,v,q,t,m,"SENSORE"))
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",rows)
c.commit();print(c.execute("SELECT COUNT(*) FROM letture").fetchone()[0]);c.close()`;
  const r=spawnSync('python3',['-c',py,DB],{encoding:'utf8'});
  return r.status===0?parseInt(r.stdout.trim(),10):-1;
}
function contaVere(){
  const r=spawnSync('python3',['-c','import sqlite3,sys\nc=sqlite3.connect("file:"+sys.argv[1]+"?mode=ro",uri=True)\nprint(c.execute("SELECT COUNT(*),COALESCE(SUM(valore_milli),0),(SELECT COUNT(*) FROM modifiche) FROM letture").fetchone())',DB],{encoding:'utf8'});
  return r.stdout.trim();
}

startProg();
if(!await su()){console.log('FAIL il programma non parte\n'+log);await fine(1);}
browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const consoleErr=[];let offlineErr=0,dialogs=0;const reqs=[],reqsHost=[];let nGrafici=0,nNav=0;
async function nuovaPagina(){
  const p=await browser.newPage();
  await p.emulateTimezone('Europe/Zurich');
  p.on('console',m=>{if(m.type()==='error'){const x=m.text();if(/ERR_INTERNET_DISCONNECTED/.test(x))offlineErr++;else consoleErr.push(x);}});
  p.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
  p.on('dialog',async d=>{dialogs++;await d.dismiss();});
  p.on('request',r=>{const u=new URL(r.url());if(u.protocol==='data:')return;reqsHost.push(u.host);reqs.push(r.method()+' '+u.pathname);if(u.pathname==='/pagina/grafici')nGrafici++;if(r.isNavigationRequest()&&r.frame()===p.mainFrame())nNav++;});
  return p;
}
let page=await nuovaPagina();
const Q=(f,...a)=>page.evaluate(f,...a);
const finoA=(f,opt,...a)=>page.waitForFunction(f,{timeout:LUNGO,polling:200,...(opt||{})},...a).then(()=>true,()=>false);
const attivo=()=>Q(()=>{const e=document.activeElement;return e?(e.id||e.className||e.tagName):'';});
async function tabFino(id,max){let n=0;while(n<max){await page.keyboard.press('Tab');n++;if(await Q(i=>document.activeElement&&document.activeElement.id===i,id))return n;}return -1;}
const tessera=c=>'.tessera[data-codice="'+c+'"]';
const FINTI=['PROVA-CO2','PROVA-TEMPERATURA','PROVA-POTENZA','PROVA-ENERGIA','PROVA-ENERGIA-CLIMA','PROVA-ENERGIA-LUCI','PROVA-ENERGIA-PRESE'];   // v0.4.41 (design 23.5): the four of 0.4.40 and three sub-counters
// what is on screen about a tile
const leggiTessera=c=>Q(sel=>{const a=document.querySelector(sel);if(!a)return null;const s=a.querySelector('svg.tessera-svg'),p=a.querySelector('path.serie');
  return {nome:a.querySelector('button.tessera-apri').textContent,tag:!!a.querySelector('.tag-finto'),valore:a.querySelector('.tessera-valore').textContent,stato:a.querySelector('.tessera-stato').textContent,
    forma:(a.querySelector('.tessera-stato .freschezza')||{getAttribute(){return null;}}).getAttribute('data-forma'),d:p?p.getAttribute('d'):'',aria:s?s.getAttribute('aria-label'):'',ruolo:s?s.getAttribute('role'):'',
    testo:a.querySelector('.tessera-testo').textContent,modello:!!a.querySelector('path.modello'),trattoModello:(a.querySelector('path.modello')||{getAttribute(){return null;}}).getAttribute('stroke-dasharray'),
    gradini:!!a.querySelector('path.gradini'),soglia:(a.querySelector('line.soglia')||{getAttribute(){return null;}}).getAttribute('stroke-dasharray'),nomeSoglia:(a.querySelector('text.soglia-nome')||{}).textContent||'',
    legenda:(a.querySelector('.tessera-legenda')||{}).textContent||'',triangoli:a.querySelectorAll('polygon.dubbio').length,ridotto:(a.querySelector('.tessera-ridotto')||{}).textContent||'',
    assi:Array.prototype.slice.call(s?s.querySelectorAll('text'):[],-2).map(x=>x.textContent)};},tessera(c));

/* ================= 1 · the very first start: by keyboard to moving charts ================= */
await page.setViewport({width:1200,height:1000});
await page.goto(URL_,{waitUntil:'networkidle0'});
t('primo avvio: la pagina e\' su «Primi passi», senza riga delle viste e senza avviso dei dati inventati',await finoA(()=>document.getElementById('t-impostazioni').textContent==='Primi passi'&&!document.getElementById('vista-impostazioni').hidden)
  &&await Q(()=>document.querySelector('nav.viste').hidden&&document.getElementById('banner-finti').hidden&&document.querySelectorAll('.tag-finto').length===0));
t('22.C.1 in «Primi passi» c\'e\' il riquadro «Sensori di prova (finti)» con il pulsante «Prova con sensori finti» e la sua spiegazione',await Q(()=>{const b=document.getElementById('finti-avvia');return b&&!b.hidden&&b.getClientRects().length>0&&b.textContent==='Prova con sensori finti'&&/inventate dal programma/.test(document.getElementById('finti-testo').textContent)&&/Non serve nessun punto di raccolta/.test(document.getElementById('finti-testo').textContent);}));
await page.screenshot({path:SHOTS+'/01_primo_avvio.png',fullPage:true});
await Q(()=>{window.__stessaPagina=true;document.body.focus();});
const navPrima=nNav;
const tab1=await tabFino('finti-avvia',120);
t('22.C.9 da tastiera: con Tab si arriva a «Prova con sensori finti»',tab1>0,tab1);
await page.keyboard.press('Enter');   // ACTION 1 (the only one)
const mosso0=await finoA(()=>!document.getElementById('vista-grafici').hidden&&document.querySelectorAll('.tessera svg.tessera-svg').length===7);
t('22.C.9 UNA azione (Invio) e la pagina apre da sola «Grafici» con sette tessere disegnate',mosso0,await Q(()=>document.getElementById('finti-esito').textContent+' | '+document.getElementById('grafici-stato').textContent));
t('il fuoco e\' sul titolo della vista «Grafici»',await Q(()=>document.activeElement&&document.activeElement.id==='t-grafici'),await attivo());
const prima=await leggiTessera('PROVA-CO2'),agg0=await Q(()=>document.getElementById('grafici-aggiornato').textContent);
const mosso=await finoA((d0,a0)=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p&&p.getAttribute('d')!==d0&&document.getElementById('grafici-aggiornato').textContent!==a0;},null,prima.d,agg0);
t('22.A i grafici si muovono: la linea della CO₂ cambia e «Aggiornato alle hh:mm:ss» avanza, senza ricaricare la pagina',mosso&&await Q(()=>window.__stessaPagina===true)&&nNav===navPrima);
const valoreCambia=await finoA(v0=>document.querySelector('.tessera[data-codice="PROVA-CO2"] .tessera-valore').textContent!==v0,null,prima.valore);
t('22.A il valore scritto in grande di una tessera cambia da solo (era «'+prima.valore+'»)',valoreCambia&&await Q(()=>window.__stessaPagina===true));
info('MISURA: dal primissimo avvio ai grafici che si muovono con i sensori finti: 1 azione (un Invio su «Prova con sensori finti»), piu\' '+tab1+' pressioni di Tab per arrivarci; nessun campo da riempire.');
t('«Aggiornato alle hh:mm:ss» e la frase sull\'aggiornamento ogni 5 secondi',/^Aggiornato alle \d\d:\d\d:\d\d\. I grafici si aggiornano da soli ogni 5 secondi\.$/.test(await Q(()=>document.getElementById('grafici-aggiornato').textContent)),await Q(()=>document.getElementById('grafici-aggiornato').textContent));
t('22.C.3 nessun file di configurazione e\' stato creato; i file di prova sono a parte',!existsSync(CFG)&&['prova.json','prova.sqlite','prova_modello.csv'].every(f=>files().includes(f)),files().join());

/* ================= 2 · the tiles ================= */
const T={};for(const c of FINTI)T[c]=await leggiTessera(c);
t('22.A una tessera per sensore: nome (senza «(finto)», che e\' nel segno accanto), ultimo valore con l\'unita\', parola e forma della freschezza (cerchio «Aggiornato»)',
  T['PROVA-CO2'].nome==='CO₂ sala'&&/^[\d’]+ ppm$/.test(T['PROVA-CO2'].valore)&&/°C$/.test(T['PROVA-TEMPERATURA'].valore)&&/ kW$/.test(T['PROVA-POTENZA'].valore)&&/ kWh$/.test(T['PROVA-ENERGIA'].valore)
  &&FINTI.every(c=>T[c].stato==='Aggiornato'&&T[c].forma==='cerchio'),JSON.stringify(FINTI.map(c=>[T[c].nome,T[c].valore,T[c].stato,T[c].forma])));
t('22.C.4 ogni tessera di un sensore finto porta il segno «finto» accanto al nome',FINTI.every(c=>T[c].tag)&&await Q(()=>document.querySelectorAll('#grafici-griglia .tag-finto').length===7&&[...document.querySelectorAll('#grafici-griglia .tag-finto')].every(x=>x.textContent==='finto'&&x.getClientRects().length>0)));
t('22.A ogni disegno ha un riassunto in testo (ruolo img, nome con il sensore, l\'ultimo valore e lo stato) e lo stesso testo sotto la tessera',
  FINTI.every(c=>T[c].ruolo==='img'&&T[c].aria===T[c].testo&&T[c].aria.includes('(finto): ')&&/, aggiornato\./.test(T[c].aria)&&/lettur[ae] valid[ae] nell'ultima ora/.test(T[c].aria)),T['PROVA-CO2'].aria);
t('22.A soglia della CO₂: linea a tratti lunghi con il suo nome scritto (forma e parola, non solo colore)',T['PROVA-CO2'].soglia==='12 5'&&T['PROVA-CO2'].nomeSoglia==='CO₂ sopra 1000 ppm (finto)'&&/Soglia: CO₂ sopra 1000 ppm \(finto\) \(1’000 ppm\)/.test(T['PROVA-CO2'].testo),T['PROVA-CO2'].nomeSoglia+' | '+T['PROVA-CO2'].testo);
t('22.A il contatore e\' disegnato a gradini (consumo all\'ora) e il testo lo dice',T['PROVA-ENERGIA'].gradini&&/Contatore: il disegno è il consumo all'ora \(kWh\/h\)/.test(T['PROVA-ENERGIA'].testo),T['PROVA-ENERGIA'].testo);
t('22.B sul contatore la curva del modello: linea a tratti corti (diversa dalla linea piena delle misure e dai tratti lunghi delle soglie), con la legenda «Previsto dal modello (anno tipo)» e «Famiglia: raffronto»',
  T['PROVA-ENERGIA'].modello&&T['PROVA-ENERGIA'].trattoModello==='3 4'&&/Misurato \(consumo all'ora\)/.test(T['PROVA-ENERGIA'].legenda)&&/Previsto dal modello \(anno tipo\)/.test(T['PROVA-ENERGIA'].legenda)&&/Famiglia: raffronto/.test(T['PROVA-ENERGIA'].legenda)
  &&/Linea a tratti corti: «Previsto dal modello \(anno tipo\)», Modello di prova \(finto\) \(famiglia raffronto\)/.test(T['PROVA-ENERGIA'].testo),T['PROVA-ENERGIA'].legenda+' | '+T['PROVA-ENERGIA'].trattoModello);
t('22.B gli altri sensori (CO₂, temperatura, potenza senza modello) non hanno curva ne\' legenda, e nessun errore',['PROVA-CO2','PROVA-TEMPERATURA','PROVA-POTENZA'].every(c=>!T[c].modello&&T[c].legenda==='')&&await Q(()=>document.getElementById('grafici-errore').hidden));
t('la griglia su uno schermo largo ha piu\' colonne',await Q(()=>{const r=[...document.querySelectorAll('.tessera')].map(a=>a.getBoundingClientRect());return r[0].top===r[1].top&&r[1].left>r[0].left;}));
await page.screenshot({path:SHOTS+'/02_grafici_finti_1200.png',fullPage:true});
t('22.C.4 l\'avviso in alto: «DATI INVENTATI: sensori di prova attivi.», visibile, con «Togli i sensori finti»; la riga di sintesi conta i veri e dice i finti a parte',
  await Q(()=>{const b=document.getElementById('banner-finti');return !b.hidden&&b.getClientRects().length>0&&b.textContent.includes('DATI INVENTATI: sensori di prova attivi.')&&b.textContent.includes('non sono misure')&&!document.getElementById('banner-togli').hidden;})
  &&await Q(()=>document.getElementById('riepilogo').textContent)==='Nessun sensore vero ancora · più 7 sensori finti (di prova).',await Q(()=>document.getElementById('riepilogo').textContent));

/* ================= 3 · stop and resume ================= */
await page.focus('#grafici-ferma');await page.keyboard.press('Enter');
t('«Ferma l\'aggiornamento» da tastiera: il pulsante diventa «Riprendi l\'aggiornamento» e la riga lo dice',await Q(()=>{const b=document.getElementById('grafici-ferma');return b.textContent==="Riprendi l'aggiornamento"&&b.getAttribute('aria-pressed')==='true'&&/Aggiornamento fermo/.test(document.getElementById('grafici-aggiornato').textContent);}),await Q(()=>document.getElementById('grafici-aggiornato').textContent));
await wait(1500);   // a request already on its way may still land
const fermoN=nGrafici,fermoD=(await leggiTessera('PROVA-CO2')).d;
await wait(13000);  // proving that NOTHING happens: a longer time can only help
t('fermo: in 13 secondi nessuna richiesta dei grafici e la linea non cambia',nGrafici===fermoN&&(await leggiTessera('PROVA-CO2')).d===fermoD,nGrafici-fermoN);
await page.keyboard.press('Enter');
t('«Riprendi l\'aggiornamento»: le richieste ripartono e la linea cambia di nuovo',await finoA(d0=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return document.getElementById('grafici-ferma').textContent==="Ferma l'aggiornamento"&&p&&p.getAttribute('d')!==d0;},null,fermoD)&&nGrafici>fermoN);
t('22.A annunci con parsimonia: la zona annunciata della vista dice solo il fermo e la ripresa, non ogni aggiornamento',await Q(()=>document.getElementById('grafici-annuncio').textContent)==='Aggiornamento dei grafici ripreso.',await Q(()=>document.getElementById('grafici-annuncio').textContent));
await wait(11000);  // two more updates
t('… e dopo altri aggiornamenti la zona annunciata non e\' cambiata («Aggiornato alle» non e\' una zona annunciata)',await Q(()=>document.getElementById('grafici-annuncio').textContent==='Aggiornamento dei grafici ripreso.'&&!document.getElementById('grafici-aggiornato').hasAttribute('aria-live')&&document.getElementById('grafici-aggiornato').getAttribute('role')===null));
// the tab hidden: no request (the page asks only when it is looked at)
await Q(()=>{Object.defineProperty(document,'hidden',{configurable:true,get:()=>true});document.dispatchEvent(new Event('visibilitychange'));});
await wait(1500);const nascN=nGrafici;await wait(12000);
t('scheda nascosta: in 12 secondi nessuna richiesta dei grafici',nGrafici===nascN,nGrafici-nascN);
await Q(()=>{Object.defineProperty(document,'hidden',{configurable:true,get:()=>false});document.dispatchEvent(new Event('visibilitychange'));});
t('scheda di nuovo visibile: le richieste ripartono subito',await finoA(()=>true)&&await (async()=>{for(let i=0;i<100;i++){if(nGrafici>nascN)return true;await wait(200);}return false;})());
// another view: no request either
await Q(()=>document.getElementById('b-letture').click());await wait(1500);const altraN=nGrafici;await wait(12000);
t('un\'altra vista aperta («Adesso»): in 12 secondi nessuna richiesta dei grafici',nGrafici===altraN,nGrafici-altraN);
t('22.C.4 «Adesso»: i sette sensori finti con il segno «finto» accanto al nome, e il grafico di «Adesso» porta «(finto)» nel titolo',await finoA(()=>document.querySelectorAll('#tabella tbody tr').length===7&&document.querySelectorAll('#tabella .tag-finto').length===7&&/\(finto\) – ultime 24 ore/.test(document.getElementById('titolo-grafico').textContent)),await Q(()=>document.getElementById('titolo-grafico').textContent));
await page.screenshot({path:SHOTS+'/03_adesso_finti.png',fullPage:true});
await Q(()=>document.getElementById('b-grafici').click());
t('tornando a «Grafici» le richieste ripartono',await (async()=>{for(let i=0;i<150;i++){if(nGrafici>altraN)return true;await wait(200);}return false;})());

/* ================= 4 · the program does not answer ================= */
await page.setOfflineMode(true);
t('22.A il programma non risponde: la pagina lo dice chiaro («Il programma non risponde dalle hh:mm:ss: i grafici restano quelli dell\'ultimo aggiornamento…»)',await finoA(()=>{const e=document.getElementById('grafici-errore');return !e.hidden&&/^Il programma non risponde dalle \d\d:\d\d:\d\d: i grafici restano quelli dell'ultimo aggiornamento\. La pagina riprova da sola\./.test(e.textContent);}),await Q(()=>document.getElementById('grafici-errore').textContent));
t('… e l\'ultimo disegno resta (sette tessere con il loro disegno)',await Q(()=>document.querySelectorAll('.tessera svg.tessera-svg path.serie').length===7));
await page.screenshot({path:SHOTS+'/04_non_risponde.png',fullPage:true});
await page.setOfflineMode(false);
t('quando il programma risponde di nuovo la frase sparisce e i grafici riprendono da soli',await finoA(()=>document.getElementById('grafici-errore').hidden&&/^Aggiornato alle/.test(document.getElementById('grafici-aggiornato').textContent)));

/* ================= 5 · periods ================= */
const tA24=Date.now()-24*3600000;await page.focus('button[data-finestra="24h"]');await page.keyboard.press('Enter');
t('periodo «24 ore» da tastiera: la riga di stato lo dice, il pulsante e\' quello premuto',await finoA(()=>/7 sensori, 24 ore: dalle /.test(document.getElementById('grafici-stato').textContent)&&document.querySelector('button[data-finestra="24h"]').getAttribute('aria-pressed')==='true'&&document.querySelector('button[data-finestra="1h"]').getAttribute('aria-pressed')==='false'&&document.querySelectorAll('.tessera svg.tessera-svg').length===7),await Q(()=>document.getElementById('grafici-stato').textContent));
const G={};for(const c of FINTI)G[c]=await leggiTessera(c);
t('22.A lo stesso asse del tempo su tutte le tessere (le stesse due estremita\')',FINTI.every(c=>G[c].assi.join()===G['PROVA-CO2'].assi.join())&&/^\d\d:\d\d$/.test(G['PROVA-CO2'].assi[0]),JSON.stringify(FINTI.map(c=>G[c].assi)));
t('24 ore: la linea e\' ridotta e lo dice («Grafico ridotto a N punti su M…»)',/^Grafico ridotto a [\d’]+ punti su [\d’]+: restano il primo, l'ultimo e i picchi/.test(G['PROVA-CO2'].ridotto)&&/^Grafico ridotto a [\d’]+ punti su [\d’]+: ogni gradino è il consumo medio/.test(G['PROVA-ENERGIA'].ridotto),G['PROVA-CO2'].ridotto+' | '+G['PROVA-ENERGIA'].ridotto);
// v0.4.43 (O-5, audit cycle 1) · the expectation is COMPUTED, at every hour: the power is silent 01:00-01:20 UTC every day (02:00-02:20 solar time). The line breaks once for every hole that has
// readings on both sides inside the 24-hour window [fine-24h, fine]. The window ends at the instant the page asked (between tA and tB, plus up to 3 minutes of refresh lag), so the count is given
// as a range: the lower bound counts the holes that are inside even if the window is narrowed by 3 minutes at each end, the upper bound the holes that are inside even if it is widened by 3 minutes.
// Far from the hole (almost always) the two bounds are equal and the number of stretches is exact; the old check «at least two stretches, one inside the hole» no longer exists.
const tB=Date.now();const MARGINE=3*60000;
// the window is [e-24h, e] with e between tA-MARGINE and tB+MARGINE; a hole counts when start < its beginning and its end < e
const buchi=(sMax,sMin,eMin,eMax,tutti)=>{let n=0;const g0=new Date(tB);g0.setUTCHours(0,0,0,0);for(let d=g0.getTime()-3*86400000;d<=tB+86400000;d+=86400000){const h0=d+3600000,h1=h0+20*60000;
  if(tutti?(h0>sMax&&h1<eMin):(h0>sMin&&h1<eMax))n++;}return n;};
const tA=tA24+24*3600000;
const lo=buchi(tB+MARGINE-24*3600000,0,tA-MARGINE,0,true),hi=buchi(0,tA-MARGINE-24*3600000,0,tB+MARGINE,false);
const tratti=(G['PROVA-POTENZA'].d.match(/M/g)||[]).length;
t('24 ore: il buco della potenza resta un buco: i tratti della linea sono 1 + i buchi dentro la finestra, calcolati dall\'ora (da '+(1+lo)+' a '+(1+hi)+')',tratti>=1+lo&&tratti<=1+hi,tratti+' tratti, atteso da '+(1+lo)+' a '+(1+hi)+(lo===hi?' (esatto)':' (finestra a cavallo del buco)'));
t('24 ore: la temperatura rifiutata (999 °C) non e\' disegnata ed e\' contata nel testo',/1 rifiutata non disegnata/.test(G['PROVA-TEMPERATURA'].testo),G['PROVA-TEMPERATURA'].testo);
await page.screenshot({path:SHOTS+'/05_grafici_24_ore.png',fullPage:true});

/* ================= 6 · the enlarged tile, by keyboard ================= */
await page.focus(tessera('PROVA-ENERGIA')+' button.tessera-apri');
await page.keyboard.press('Enter');
t('22.A Invio sul nome di una tessera la ingrandisce nella stessa vista: il riquadro si apre, il fuoco va al suo titolo, il pulsante dice «espanso»',
  await finoA(()=>!document.getElementById('grafici-dettaglio').hidden&&document.querySelector('#dettaglio-disegno svg')&&document.getElementById('dettaglio-statistiche').textContent.length>0)
  &&await Q(()=>document.activeElement.id==='dettaglio-titolo'&&document.querySelector('.tessera[data-codice="PROVA-ENERGIA"] button.tessera-apri').getAttribute('aria-expanded')==='true'&&!document.getElementById('vista-grafici').hidden),await attivo());
t('22.C.4 la tessera ingrandita di un sensore finto ha il segno «finto» nel titolo',await Q(()=>{const h=document.getElementById('dettaglio-titolo');return h.textContent.startsWith('Contatore di energia')&&h.querySelector('.tag-finto')!==null;}));
const tabD=await tabFino('dettaglio-disegno',6);
t('con Tab si arriva al disegno (prende il fuoco e ha un nome che spiega le frecce)',tabD>0&&/Con le frecce sinistra e destra si legge un punto alla volta/.test(await Q(()=>document.getElementById('dettaglio-disegno').getAttribute('aria-label'))),tabD);
const punto=()=>Q(()=>document.getElementById('dettaglio-punto').textContent);
await page.keyboard.press('ArrowLeft');
const p1=await punto(),m1=/^Punto ([\d’]+) di ([\d’]+): \d\d\.\d\d dalle \d\d:\d\d:\d\d alle \d\d:\d\d:\d\d · [\d.’]+ kWh\/h · previsto [\d.’]+ kWh\/h\.$/.exec(p1);
t('22.A freccia sinistra: si legge l\'ultimo punto (ora, valore, previsto dal modello) e nel disegno c\'e\' la linea verticale con il riquadro',!!m1&&m1[1]===m1[2]&&await Q(()=>!!document.querySelector('#dettaglio-disegno line.mirino')&&!!document.querySelector('#dettaglio-disegno text.mirino-testo')),p1);
await page.keyboard.press('ArrowLeft');const p2=await punto();
await page.keyboard.press('ArrowRight');const p3=await punto();
await page.keyboard.press('Home');const p4=await punto();
await page.keyboard.press('End');const p5=await punto();
const num=s=>parseInt((/^Punto ([\d’]+) di/.exec(s)||[0,'-1'])[1].replace(/’/g,''),10);
t('22.A le frecce spostano il punto: sinistra va al precedente, destra torna, Inizio va al primo, Fine all\'ultimo',num(p2)===num(p1)-1&&num(p3)===num(p1)&&num(p4)===1&&num(p5)===num(p1)&&p2!==p1,[p1,p2,p3,p4,p5].join(' | '));
const box=await (await page.$('#dettaglio-disegno svg')).boundingBox();
await page.mouse.move(box.x+box.width*0.45,box.y+box.height/2);
t('22.A con il puntatore: il punto sotto il puntatore e\' letto (un altro punto)',await finoA(p=>document.getElementById('dettaglio-punto').textContent!==p,null,p5),await punto());
const det=await Q(()=>({st:document.getElementById('dettaglio-statistiche').textContent,cov:document.getElementById('dettaglio-copertura').textContent,cf:document.getElementById('dettaglio-confronto').textContent,
  leg:document.getElementById('dettaglio-legenda').textContent,scarto:(document.getElementById('dettaglio-scarto')||{}).textContent||'',mod:!!document.querySelector('#dettaglio-disegno path.modello'),link:document.getElementById('dettaglio-qualita').textContent}));
t('22.A minimo, media e massimo sulle letture valide del periodo, con la loro famiglia («dati certi»)',/Famiglia: dati certi/.test(det.st)&&/Letture valide nelle ultime 24 ore[\d’]+/.test(det.st)&&/Minimo[\d’.]+ kWh/.test(det.st)&&/Media[\d’.]+ kWh/.test(det.st)&&/Massimo[\d’.]+ kWh/.test(det.st),det.st);
t('22.A copertura della finestra (copertura v1)',/Copertura nelle ultime 24 ore[\d.]+ %/.test(det.cov)&&/metodo copertura v1/.test(det.cov),det.cov);
t('22.B differenza misurato − previsto nei termini del confronto: ore usate, misurato, previsto, differenza in kWh e in percento; famiglia raffronto; il formato del modello dichiarato; i limiti',
  /Famiglia: raffronto/.test(det.cf)&&/Ore usate: \d+ su 2[34] ore intere del periodo/.test(det.cf)&&/^misurato [\d.’]+ kWh, previsto [\d.’]+ kWh nelle stesse ore: differenza \+[\d.’]+ kWh \(\+[\d.]+ % del previsto\)\.$/.test(det.scarto)&&/Metodo confronto v1\. Modello nel formato di EnergyPlus/.test(det.cf)&&/Limiti del confronto con il modello/.test(det.cf)
  &&det.mod&&/Previsto dal modello \(anno tipo\)/.test(det.leg)&&/Modello nel formato di EnergyPlus: colonna in J portata a kWh/.test(det.leg),det.cf+' || '+det.scarto);
await page.focus('#dettaglio-dettagli summary');await page.keyboard.press('Enter');
await finoA(()=>document.querySelectorAll('#dettaglio-tabella table tbody tr').length>0);
const tab=await Q(()=>{const tb=document.querySelector('#dettaglio-tabella table');if(!tb)return null;return {heads:[...tb.querySelectorAll('thead th')].map(x=>x.textContent),righe:tb.querySelectorAll('tbody tr').length,caption:tb.querySelector('caption').textContent,nota:document.querySelector('#dettaglio-tabella p').textContent,prima:[...tb.querySelectorAll('tbody tr:first-child td')].map(x=>x.textContent)};});
t('22.A «Tabella dei punti disegnati» (aperta da tastiera): l\'alternativa al disegno, con la colonna del previsto; dice che sono dati inventati',
  !!tab&&tab.heads.join('|')==="Dalle|Alle|Consumo all'ora|Previsto dal modello (anno tipo)"&&tab.righe>=100&&tab.righe===num(p1)&&/\(finto\)/.test(tab.caption)&&/dati inventati \(sensore finto\)/.test(tab.nota)&&/kWh\/h$/.test(tab.prima[2])&&/kWh\/h$/.test(tab.prima[3]),JSON.stringify(tab));
await page.screenshot({path:SHOTS+'/06_tessera_ingrandita.png',fullPage:true});
await page.focus('#dettaglio-disegno');await page.keyboard.press('Escape');
t('Esc chiude il riquadro e il fuoco torna al nome della tessera',await Q(()=>document.getElementById('grafici-dettaglio').hidden&&document.activeElement===document.querySelector('.tessera[data-codice="PROVA-ENERGIA"] button.tessera-apri')&&document.activeElement.getAttribute('aria-expanded')==='false'),await attivo());
// a sensor without a model: no curve, no comparison, no error
await page.focus(tessera('PROVA-CO2')+' button.tessera-apri');await page.keyboard.press('Enter');
await finoA(()=>!document.getElementById('grafici-dettaglio').hidden&&document.getElementById('dettaglio-statistiche').textContent.length>0&&document.getElementById('dettaglio-titolo').textContent.startsWith('CO₂ sala'));
t('22.B tessera ingrandita della CO₂: nessuna curva, nessun confronto, nessun errore; la soglia c\'e\'',await Q(()=>!document.querySelector('#dettaglio-disegno path.modello')&&document.getElementById('dettaglio-confronto').textContent===''&&document.getElementById('dettaglio-legenda').textContent===''&&!!document.querySelector('#dettaglio-disegno line.soglia')&&!document.querySelector('#grafici-dettaglio .errore-analisi')));
await page.focus('#dettaglio-disegno');await page.keyboard.press('ArrowLeft');
t('per una linea il punto letto dice ora, valore e qualita\'',/^Punto [\d’]+ di [\d’]+: \d\d\.\d\d \d\d:\d\d:\d\d · [\d’]+ ppm · valida\.$/.test(await punto()),await punto());
await page.focus('#dettaglio-qualita');await page.keyboard.press('Enter');
t('22.A «Apri «Qualita\' dei dati» per questo sensore»: si apre la vista e il fuoco va al blocco di quel sensore',await finoA(()=>!document.getElementById('vista-analisi').hidden&&document.activeElement&&document.activeElement.tagName==='H3'&&document.activeElement.textContent.startsWith('CO₂ sala (finto)')),await attivo());

/* ================= 7 · banner and «finto» in every view ================= */
const bannerVisibile=()=>Q(()=>{const b=document.getElementById('banner-finti');return !b.hidden&&b.getClientRects().length>0&&b.textContent.includes('DATI INVENTATI');});
t('22.C.4 «Qualita\' dei dati»: avviso in alto; i sette sensori hanno «(finto)» nel nome',await bannerVisibile()&&await finoA(()=>{const h=[...document.querySelectorAll('#analisi-corpo article.blocco > h3')].map(x=>x.textContent);return h.length===7&&h.every(x=>/\(finto\)/.test(x));}),await Q(()=>[...document.querySelectorAll('#analisi-corpo article.blocco > h3')].map(x=>x.textContent).join('|')));
await Q(()=>document.getElementById('b-escluse').click());
t('22.C.4 «Letture scartate»: avviso in alto; «(finto)» nei nomi; la lettura rifiutata e quella da verificare ci sono',await finoA(()=>{const h=[...document.querySelectorAll('#escluse-corpo h3')].map(x=>x.textContent).filter(x=>/\(finto\)/.test(x));return h.length===7&&/valore impossibile/.test(document.getElementById('escluse-corpo').textContent)&&/contatore che torna indietro/.test(document.getElementById('escluse-corpo').textContent);})&&await bannerVisibile());
await Q(()=>document.getElementById('b-confronto').click());
t('22.C.4/22.B «Misurato e previsto»: avviso in alto; il modello «Modello di prova (finto)» con il suo formato dichiarato («Modello nel formato di EnergyPlus…»)',await finoA(()=>/Misurato e previsto: Modello di prova \(finto\)/.test(document.getElementById('confronto-corpo').textContent)&&!!document.querySelector('#confronto-corpo .formato-modello')&&/^Modello nel formato di EnergyPlus: colonna in J portata a kWh/.test(document.querySelector('#confronto-corpo .formato-modello').textContent))&&await bannerVisibile(),await Q(()=>document.getElementById('confronto-corpo').textContent.slice(0,300)));
await page.screenshot({path:SHOTS+'/07_misurato_e_previsto_finto.png',fullPage:true});
await Q(()=>document.getElementById('b-impostazioni').click());
t('22.C.4 «Primi passi»: avviso in alto; il riquadro dice che sono attivi, offre «Togli i sensori finti» e il rapporto a parte; «Prova con sensori finti» non c\'e\' piu\'',await finoA(()=>!document.getElementById('finti-togli').hidden&&document.getElementById('finti-avvia').hidden&&/I sensori finti sono attivi: 7 sensori inventati/.test(document.getElementById('finti-testo').textContent)&&!document.getElementById('finti-rapporto').hidden&&/^\/pagina\/rapporto\?finti=si&da=\d{4}-\d\d-\d\d&a=\d{4}-\d\d-\d\d$/.test(document.getElementById('finti-rapporto').getAttribute('href')))&&await bannerVisibile());
t('22.C.8 con i soli sensori finti i tre «Primi passi» restano da fare (guardano solo i sensori veri)',await Q(()=>document.getElementById('t-impostazioni').textContent==='Primi passi'&&/1 · Punto di raccolta: da fare/.test(document.getElementById('imp-corpo').textContent)));

/* ================= 8 · the totals on a phone (22.D), 390 px, dark, reduced motion ================= */
await page.setViewport({width:390,height:844,deviceScaleFactor:2});
await Q(()=>document.getElementById('b-analisi').click());
await finoA(()=>document.querySelectorAll('#analisi-corpo article.blocco').length===7);
await Q(()=>{const b=[...document.querySelectorAll('#analisi-corpo article.blocco')].find(x=>x.getAttribute('data-sensore')==='PROVA-ENERGIA');const s=[...b.querySelectorAll('details.totali > summary')][0];s.scrollIntoView();s.click();});
t('22.D «Totali per giorno e per mese» aperto a 390 px: le tabelle ci sono',await finoA(()=>{const b=[...document.querySelectorAll('#analisi-corpo article.blocco')].find(x=>x.getAttribute('data-sensore')==='PROVA-ENERGIA');return b.querySelectorAll('details.totali table.schede tbody tr').length>=3;}));
const tot=await Q(()=>{const b=[...document.querySelectorAll('#analisi-corpo article.blocco')].find(x=>x.getAttribute('data-sensore')==='PROVA-ENERGIA');
  const tbs=[...b.querySelectorAll('details.totali table.schede')];const out={tabelle:tbs.length,scorre:0,righeAlte:0,maxRiga:0,celle:0,senzaNome:0,nascoste:0,colonne:[],fuori:0,pagina:document.documentElement.scrollWidth,vista:window.innerWidth,testa:0};
  tbs.forEach(tb=>{const w=tb.closest('.scorri');if(w.scrollWidth>w.clientWidth+1)out.scorre++;
    const th=tb.querySelector('thead');if(th.getBoundingClientRect().width>2)out.testa++;
    out.colonne.push([...tb.querySelectorAll('thead th')].map(x=>x.textContent).join('|'));
    tb.querySelectorAll('tbody tr').forEach(tr=>{const h=tr.getBoundingClientRect().height;out.maxRiga=Math.max(out.maxRiga,Math.round(h));
      tr.querySelectorAll('td').forEach(td=>{out.celle++;const cs=getComputedStyle(td),lab=getComputedStyle(td,'::before').content;const r=td.getBoundingClientRect();
        if(td.textContent!==''&&(cs.display==='none'||r.width===0))out.nascoste++;if(td.textContent!==''&&(!td.getAttribute('data-label')||lab.replace(/^"|"$/g,'')!==td.getAttribute('data-label')))out.senzaNome++;
        if(r.right>window.innerWidth+1||r.left<-1)out.fuori++;});});});
  return out;});
t('22.D a 390 px ogni riga dei totali e\' una scheda: nulla scorre di lato (ne\' la tabella ne\' la pagina), nessuna cella esce dallo schermo',tot.tabelle>=2&&tot.scorre===0&&tot.fuori===0&&tot.pagina<=tot.vista&&tot.testa===0,JSON.stringify(tot));
t('22.D nessuna informazione persa: ogni cella non vuota e\' visibile e ha davanti il nome della sua colonna (le stesse colonne di prima: Giorno/Mese, Durata, Consumo, Copertura, Note)',tot.celle>=15&&tot.nascoste===0&&tot.senzaNome===0&&tot.colonne.includes('Giorno|Durata|Consumo|Copertura|Note')&&tot.colonne.includes('Mese|Durata|Consumo|Copertura|Note'),JSON.stringify(tot));
info('MISURA 22.D: a 390 px '+tot.tabelle+' tabelle dei totali, '+tot.celle+' celle, riga (scheda) piu\' alta '+tot.maxRiga+' px, larghezza della pagina '+tot.pagina+' px su '+tot.vista+'.');
await Q(()=>{const b=[...document.querySelectorAll('#analisi-corpo article.blocco')].find(x=>x.getAttribute('data-sensore')==='PROVA-ENERGIA');b.querySelector('details.totali').scrollIntoView();});
await page.screenshot({path:SHOTS+'/08_totali_390_chiaro.png'});
await page.setViewport({width:1200,height:1000});
t('22.D su uno schermo largo la tabella dei totali e\' quella di prima (righe di tabella, intestazione visibile)',await Q(()=>{const tb=[...document.querySelectorAll('#analisi-corpo article.blocco')].find(x=>x.getAttribute('data-sensore')==='PROVA-ENERGIA').querySelector('details.totali table.schede');return getComputedStyle(tb.querySelector('tbody tr')).display==='table-row'&&tb.querySelector('thead').getBoundingClientRect().width>100&&getComputedStyle(tb.querySelector('td'),'::before').content==='none';}));
await page.setViewport({width:390,height:844,deviceScaleFactor:2});
await Q(()=>document.getElementById('b-grafici').click());
await finoA(()=>document.querySelectorAll('.tessera svg.tessera-svg').length===7&&/24 ore/.test(document.getElementById('grafici-stato').textContent));
await wait(400);   // the redraw after the resize (150 ms)
const stretto=await Q(()=>{const r=[...document.querySelectorAll('.tessera')].map(a=>a.getBoundingClientRect());const nav=document.querySelector('nav.viste');
  return {colonna:r.every(x=>Math.abs(x.left-r[0].left)<1)&&r[1].top>r[0].bottom-1,larghe:r.every(x=>x.right<=window.innerWidth+1&&x.width>300),pagina:document.documentElement.scrollWidth,nav:nav.scrollWidth>nav.clientWidth,
    svg:[...document.querySelectorAll('.tessera svg.tessera-svg')].every(s=>s.getBoundingClientRect().right<=window.innerWidth+1),testo:[...document.querySelectorAll('.tessera svg text')].every(x=>parseFloat(getComputedStyle(x).fontSize)>=12),
    bersagli:[...document.querySelectorAll('#vista-grafici button')].filter(b=>b.getClientRects().length>0).every(b=>b.getBoundingClientRect().height>=44),banner:!document.getElementById('banner-finti').hidden&&document.getElementById('banner-finti').getBoundingClientRect().right<=window.innerWidth+1};});
t('22.A a 390 px: una colonna di tessere, nulla esce di lato, la riga delle viste scorre di lato, testi dei disegni di almeno 12 px, pulsanti alti almeno 44 px, l\'avviso dei dati inventati sta nello schermo',stretto.colonna&&stretto.larghe&&stretto.pagina<=390&&stretto.nav&&stretto.svg&&stretto.testo&&stretto.bersagli&&stretto.banner,JSON.stringify(stretto));
await page.screenshot({path:SHOTS+'/09_grafici_390_chiaro.png',fullPage:true});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'},{name:'prefers-reduced-motion',value:'reduce'}]);
await wait(300);
const scuro=await Q(()=>{const lum=c=>{const m=/(\d+), (\d+), (\d+)/.exec(c);const f=v=>{v/=255;return v<=0.03928?v/12.92:Math.pow((v+0.055)/1.055,2.4);};return 0.2126*f(+m[1])+0.7152*f(+m[2])+0.0722*f(+m[3]);};
  const ratio=(a,b)=>{const x=lum(a),y=lum(b);return (Math.max(x,y)+0.05)/(Math.min(x,y)+0.05);};
  const body=getComputedStyle(document.body).backgroundColor,b=document.getElementById('banner-finti'),tag=document.querySelector('.tessera .tag-finto'),val=document.querySelector('.tessera-valore'),tile=document.querySelector('.tessera');
  const anim=[...document.querySelectorAll('.tessera, .tessera path, .tessera svg, #grafici-dettaglio')].every(e=>{const cs=getComputedStyle(e);return cs.transitionDuration.split(',').every(x=>parseFloat(x)===0)&&cs.animationName==='none';});
  return {sfondo:lum(body),banner:ratio(getComputedStyle(b).color,getComputedStyle(b).backgroundColor),tag:ratio(getComputedStyle(tag).color,getComputedStyle(tag).backgroundColor),valore:ratio(getComputedStyle(val).color,getComputedStyle(tile).backgroundColor),
    linea:getComputedStyle(document.querySelector('.tessera path.serie')).stroke,modello:getComputedStyle(document.querySelector('.tessera path.modello')).stroke,anim};});
t('schema scuro a 390 px: sfondo scuro; contrasto di almeno 4,5:1 per l\'avviso, il segno «finto» e il valore; misure e modello con colori diversi (oltre al tratto diverso)',scuro.sfondo<0.05&&scuro.banner>=4.5&&scuro.tag>=4.5&&scuro.valore>=4.5&&scuro.linea!==scuro.modello,JSON.stringify(scuro));
t('prefers-reduced-motion: nessuna animazione e nessuna transizione sulle tessere e sulle linee',scuro.anim);
const dRid=(await leggiTessera('PROVA-CO2')).d;
t('… e con il movimento ridotto i grafici si aggiornano lo stesso (il disegno e\' sostituito, non animato)',await finoA(d0=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p&&p.getAttribute('d')!==d0;},null,dRid));
await page.screenshot({path:SHOTS+'/10_grafici_390_scuro.png',fullPage:true});
await page.focus(tessera('PROVA-ENERGIA')+' button.tessera-apri');await page.keyboard.press('Enter');
await finoA(()=>!document.getElementById('grafici-dettaglio').hidden&&document.querySelector('#dettaglio-disegno svg')&&document.getElementById('dettaglio-confronto').textContent.length>0);
await page.focus('#dettaglio-dettagli summary');await page.keyboard.press('Enter');
t('a 390 px la tessera ingrandita e la sua tabella dei punti (a schede) stanno nello schermo',await finoA(()=>document.querySelectorAll('#dettaglio-tabella table.schede tbody tr').length>10)&&await Q(()=>document.documentElement.scrollWidth<=390&&document.querySelector('#dettaglio-disegno svg').getBoundingClientRect().right<=391&&getComputedStyle(document.querySelector('#dettaglio-tabella td'),'::before').content==='"Dalle"'));
await page.screenshot({path:SHOTS+'/11_ingrandita_390_scuro.png'});
await page.keyboard.press('Escape');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'},{name:'prefers-reduced-motion',value:'no-preference'}]);
await page.setViewport({width:1200,height:1000});

/* ================= 9 · removal, with the confirmation written in the page ================= */
await finoA(()=>document.querySelectorAll('.tessera svg.tessera-svg').length===7);
await page.focus('#banner-togli');await page.keyboard.press('Enter');
t('22.C.6 «Togli i sensori finti» (dall\'avviso in alto): la conferma e\' scritta nella pagina, con la frase esatta, e il fuoco va a «Si\', togli i sensori finti»; nessuna finestra del browser',
  await Q(()=>{const c=document.getElementById('banner-conferma');return !c.hidden&&c.querySelector('p').textContent==='Le letture finte vengono cancellate. Le letture vere non vengono toccate.'&&document.activeElement.textContent==='Sì, togli i sensori finti';})&&dialogs===0,await attivo());
await page.screenshot({path:SHOTS+'/12_conferma_rimozione.png'});
await page.keyboard.press('Tab');await page.keyboard.press('Enter');
t('«Annulla»: la conferma sparisce, il fuoco torna al pulsante, i sensori finti ci sono ancora',await Q(()=>document.getElementById('banner-conferma').hidden&&document.activeElement.id==='banner-togli'&&!document.getElementById('banner-finti').hidden&&document.querySelectorAll('.tessera').length===7)&&files().includes('prova.sqlite'));
await page.keyboard.press('Enter');await page.keyboard.press('Enter');   // «Togli», then «Sì»
t('22.C.6 confermato: l\'avviso sparisce, la riga delle viste non c\'e\' piu\' e la pagina torna a «Primi passi» con «Prova con sensori finti»',await finoA(()=>document.getElementById('banner-finti').hidden&&document.querySelector('nav.viste').hidden&&!document.getElementById('vista-impostazioni').hidden&&!document.getElementById('finti-avvia').hidden&&document.getElementById('finti-togli').hidden),await Q(()=>document.getElementById('finti-esito').textContent));
t('la pagina dice che cosa e\' stato cancellato e che cosa no',await Q(()=>document.getElementById('finti-esito').textContent)==='Sensori finti tolti: le letture finte sono state cancellate. Le letture vere non sono state toccate.',await Q(()=>document.getElementById('finti-esito').textContent));
t('22.C.6 nulla di inventato resta: nessun file di prova, nessun sensore nello stato, nessun segno «finto» ne\' tessera nella pagina',files().every(f=>f.startsWith('sensori.sqlite'))&&(await stato()).sensori.length===0&&(await stato()).sensori_di_prova.attivi===false&&await Q(()=>document.querySelectorAll('.tag-finto').length===0&&document.querySelectorAll('.tessera').length===0),files().join());
t('nessuna finestra di conferma del browser e\' mai stata aperta',dialogs===0,dialogs);
await page.screenshot({path:SHOTS+'/13_dopo_la_rimozione.png',fullPage:true});

/* ================= 10 · real and invented sensors together; restart ================= */
writeFileSync(CFG,JSON.stringify({ascolto:{indirizzo:'localhost',porta:PORT,chiave:''},sensori:[{codice:'VERO',nome:'Temperatura vera',indirizzo:'vero/temp',valore:'v',unita:'C',tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:60}]},null,2));
const cfgSha=sha(CFG);
let okCfg=false;for(let i=0;i<100&&!okCfg;i++){const s=await stato();okCfg=!!s&&s.sensori.length===1;if(!okCfg)await wait(300);}
t('un sensore vero scritto nel file vale subito (senza riavvio)',okCfg);
t('7 letture vere scritte nell\'archivio vero (una «da verificare»)',scriviVere()===7);
const verePrima=contaVere();
await page.goto(URL_,{waitUntil:'networkidle0'});
await finoA(()=>document.querySelectorAll('#tabella tbody tr').length===1);
await Q(()=>document.getElementById('b-impostazioni').click());
await finoA(()=>!document.getElementById('vista-impostazioni').hidden&&!document.getElementById('finti-avvia').hidden&&document.getElementById('finti-avvia').getClientRects().length>0);
await page.focus('#finti-avvia');await page.keyboard.press('Enter');
t('22.C.8 con un sensore vero presente «Prova con sensori finti» apre «Grafici» con 8 tessere: prima quella vera, poi le sette finte',await finoA(()=>!document.getElementById('vista-grafici').hidden&&document.querySelectorAll('.tessera svg.tessera-svg').length===8)&&await Q(()=>[...document.querySelectorAll('.tessera')].map(a=>a.getAttribute('data-codice')).join())==='VERO,'+FINTI.join());
const vero=await leggiTessera('VERO');
t('22.C.8 la tessera vera non ha il segno «finto»; le sette finte si\'; la vera ha il bordo normale',!vero.tag&&vero.nome==='Temperatura vera'&&await Q(()=>document.querySelectorAll('#grafici-griglia .tag-finto').length===7&&!document.querySelector('.tessera[data-codice="VERO"]').classList.contains('tessera-finta')&&document.querySelectorAll('.tessera.tessera-finta').length===7));
t('22.A sulla tessera vera la lettura «da verificare» e\' un TRIANGOLO (forma, non solo colore) e il testo la conta',vero.triangoli===1&&/6 letture valide nell'ultima ora, 1 da verificare \(triangoli\)/.test(vero.testo)&&/22 °C/.test(vero.valore),vero.testo);
t('22.C.8 la riga di sintesi conta solo il sensore vero e dice i finti a parte: «1 sensore trasmette · piu\' 7 sensori finti (di prova)»',await finoA(()=>document.getElementById('riepilogo').textContent==='1 sensore trasmette · più 7 sensori finti (di prova)'),await Q(()=>document.getElementById('riepilogo').textContent));
await page.screenshot({path:SHOTS+'/14_veri_e_finti.png',fullPage:true});
await Q(()=>document.getElementById('b-letture').click());
t('22.C.8 «Adesso» con veri e finti: 8 righe, il segno «finto» solo sulle sette finte',await finoA(()=>document.querySelectorAll('#tabella tbody tr').length===8&&document.querySelectorAll('#tabella .tag-finto').length===7&&!document.querySelector('#tabella tbody tr:first-child .tag-finto')&&document.querySelector('#tabella tbody tr:first-child button.sensore').textContent==='Temperatura vera'));
await page.screenshot({path:SHOTS+'/15_adesso_veri_e_finti.png',fullPage:true});
t('22.C.3 il file dei sensori e le letture vere non sono cambiati (stessa impronta, stesse righe, nessuna riga nel registro delle modifiche)',sha(CFG)===cfgSha&&contaVere()===verePrima,contaVere()+' / '+verePrima);
// restart with the invented sensors active
await page.close();
await stopProg();startProg();
t('il programma riparte',await su());
page=await nuovaPagina();await page.setViewport({width:1200,height:1000});
await page.goto(URL_,{waitUntil:'domcontentloaded'});
await finoA(()=>document.getElementById('versione').textContent!=='');
t('22.C.7 dopo il riavvio i sensori finti sono ancora attivi e l\'avviso c\'e\' dal primo disegno (insieme alla versione e alla tabella)',await Q(()=>!document.getElementById('banner-finti').hidden&&document.getElementById('banner-finti').textContent.includes('DATI INVENTATI: sensori di prova attivi.')&&document.querySelectorAll('#tabella tbody tr').length===8&&document.querySelectorAll('#tabella .tag-finto').length===7),await Q(()=>document.getElementById('banner-finti').hidden+' '+document.querySelectorAll('#tabella tbody tr').length));
await page.goto('about:blank');await page.goto(URL_+'#grafici',{waitUntil:'domcontentloaded'});   // a new load (the address differs only by its last part)
t('aperta direttamente su «Grafici» (/#grafici): 8 tessere e l\'avviso',await finoA(()=>!document.getElementById('vista-grafici').hidden&&document.querySelectorAll('.tessera svg.tessera-svg').length===8&&!document.getElementById('banner-finti').hidden));
// removal from «Impostazioni», with a real sensor present
await Q(()=>document.getElementById('b-impostazioni').click());
await finoA(()=>!document.getElementById('finti-togli').hidden&&document.getElementById('finti-togli').getClientRects().length>0);
await page.focus('#finti-togli');await page.keyboard.press('Enter');
t('«Togli i sensori finti» da «Impostazioni»: la stessa conferma scritta nella pagina',await Q(()=>{const c=document.getElementById('finti-conferma');return !c.hidden&&c.querySelector('p').textContent==='Le letture finte vengono cancellate. Le letture vere non vengono toccate.'&&document.activeElement.textContent==='Sì, togli i sensori finti';}));
await page.keyboard.press('Enter');
t('22.C.6 tolti con un sensore vero presente: l\'avviso sparisce, la riga delle viste resta, la sintesi torna a «1 sensore …» senza finti',await finoA(()=>document.getElementById('banner-finti').hidden&&!document.querySelector('nav.viste').hidden&&!/finti/.test(document.getElementById('riepilogo').textContent)&&/^1 sensore/.test(document.getElementById('riepilogo').textContent)),await Q(()=>document.getElementById('riepilogo').textContent));
await Q(()=>document.getElementById('b-grafici').click());
t('in «Grafici» resta la sola tessera vera, senza segni «finto»; nessun file di prova; file dei sensori e letture vere intatti',await finoA(()=>document.querySelectorAll('.tessera').length===1&&document.querySelector('.tessera').getAttribute('data-codice')==='VERO'&&document.querySelectorAll('.tag-finto').length===0)&&!files().some(f=>f.startsWith('prova'))&&sha(CFG)===cfgSha&&contaVere()===verePrima,files().join()+' '+contaVere());
await page.screenshot({path:SHOTS+'/16_solo_il_vero.png',fullPage:true});

/* ================= 11 · the rules of always ================= */
const resp=await fetch(URL_);
t('la politica dei contenuti (CSP) e\' quella di sempre, carattere per carattere',resp.headers.get('content-security-policy')===CSP,resp.headers.get('content-security-policy'));
t('nessuna richiesta fuori da questo computer',!reqsHost.some(h=>h!=='localhost:'+PORT),[...new Set(reqsHost)].join());
t('nessuna richiesta della pagina sotto /api',!reqs.some(x=>/ \/api\//.test(x)),reqs.filter(x=>/ \/api\//.test(x)).join());
t('la pagina ha usato le rotte nuove: GET /pagina/grafici, GET /pagina/grafici/dettaglio, le due POST dei sensori finti',['GET /pagina/grafici','GET /pagina/grafici/dettaglio','POST /pagina/configurazione/sensori-finti/avvia','POST /pagina/configurazione/sensori-finti/togli'].every(x=>reqs.includes(x)));
t('nessun errore nella console, nessuna violazione della CSP (esclusi i '+offlineErr+' errori di rete voluti, a rete spenta)',consoleErr.length===0,consoleErr.join(' | '));
t('nel registro del programma nessuna eccezione',!/Unhandled exception|fail: |Exception:|   at Swiss/.test(log),log.split('\n').filter(l=>/Unhandled|fail:|Exception:/.test(l)).slice(0,5).join(' | '));

await page.close();   // closed BEFORE the program stops
await browser.close();browser=null;await stopProg();
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
process.exit(fails?1:0);
