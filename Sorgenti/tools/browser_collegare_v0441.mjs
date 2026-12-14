// v0.4.41 · «Collegare i sensori: albero dei contatori, bilancio, coerenza, zone» (docs/designs/analisi-telemetria.md, sezione 23) in un browser vero (Chrome senza schermo, puppeteer-core).
// Che cosa guarda:
//   23.E  il pulsante «Vai a «Prova con sensori finti»» sotto i tre passi: visibile al primo avvio a 390 px e su uno schermo largo, Invio porta il fuoco su «Prova con sensori
//         finti», che e' in vista; dal primo avvio ai grafici che si muovono passando di li': 2 Invio; nascosto quando i passi sono nascosti;
//   23.C  «Raggruppa per zona» in «Grafici» e in «Adesso», da tastiera, ricordato dopo aver ricaricato la pagina; una riga di riepilogo per zona;
//   23.A  la sezione «Albero dei contatori» con i sensori finti (albero rientrato, resto, bilancio per giorno e per mese, raffronto), schede a 390 px, schema scuro;
//   23.B  la sezione «Coerenza potenza–contatore»: esito con forma e parola; la riga del resto nella tessera ingrandita del contatore principale e il suo collegamento;
//   23.A  il modulo con sensori VERI: «Contatore principale» offre i soli candidati validi, scelta e salvataggio da tastiera; «Zona» con le proposte; i campi seguono il tipo.
//   Console pulita; nessuna richiesta fuori da questo computer; CSP di sempre; nessuna finestra del browser.
// Fa tutto da sola: cartella nuova, il Raccoglitore sulla porta 18766 con RACCOGLITORE_SENZA_BROWSER=1, Chrome. Nessun broker. Non avvia SwissFM Geo e non usa le porte vietate.
// Si aspetta sempre una CONDIZIONE (con un limite largo), mai un tempo fisso. Le pagine vengono chiuse PRIMA di fermare il programma.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_collegare_v0441.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0441), SWISSFM_WORK (default /tmp/racc0441_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync,writeFileSync,readdirSync,renameSync} from 'node:fs';
import {spawn,spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0441',WORK=process.env.SWISSFM_WORK||'/tmp/racc0441_work';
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
const LUNGO=60000;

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
// one valid reading of a REAL sensor written straight into the real archive (only added): the third step («prima lettura») is done
function scriviVera(codice,indirizzo,milli){
  const py=`
import sqlite3,sys,datetime
now=datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).strftime("%Y-%m-%dT%H:%M:%SZ")
c=sqlite3.connect(sys.argv[1],timeout=60)
c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",(sys.argv[2],sys.argv[3],"v",now,int(sys.argv[4]),"VALID",now,"","SENSORE"))
c.commit();print(c.execute("SELECT COUNT(*) FROM letture").fetchone()[0]);c.close()`;
  const r=spawnSync('python3',['-c',py,DB,codice,indirizzo,String(milli)],{encoding:'utf8'});
  return r.status===0?parseInt(r.stdout.trim(),10):-1;
}

startProg();
if(!await su()){console.log('FAIL il programma non parte\n'+log);await fine(1);}
browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const consoleErr=[];let dialogs=0;const reqsHost=[];let csp=null;
async function nuovaPagina(){
  const p=await browser.newPage();
  await p.emulateTimezone('Europe/Zurich');
  p.on('console',m=>{if(m.type()==='error')consoleErr.push(m.text());});
  p.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
  p.on('dialog',async d=>{dialogs++;await d.dismiss();});
  p.on('request',r=>{const u=new URL(r.url());if(u.protocol!=='data:')reqsHost.push(u.host);});
  p.on('response',r=>{if(new URL(r.url()).pathname==='/')csp=r.headers()['content-security-policy'];});
  return p;
}
let page=await nuovaPagina();
const Q=(f,...a)=>page.evaluate(f,...a);
const finoA=(f,opt,...a)=>page.waitForFunction(f,{timeout:LUNGO,polling:200,...(opt||{})},...a).then(()=>true,()=>false);
const attivo=()=>Q(()=>{const e=document.activeElement;return e?(e.id||e.className||e.tagName):'';});
async function tabFino(id,max){let n=0;while(n<max){await page.keyboard.press('Tab');n++;if(await Q(i=>document.activeElement&&document.activeElement.id===i,id))return n;}return -1;}
const inVista=id=>Q(i=>{const e=document.getElementById(i);if(!e||e.hidden||e.getClientRects().length===0)return false;const r=e.getBoundingClientRect();return r.top>=0&&r.bottom<=window.innerHeight&&r.left>=0&&r.right<=window.innerWidth;},id);
const visibile=id=>Q(i=>{const e=document.getElementById(i);return !!e&&!e.hidden&&e.getClientRects().length>0;},id);
const primoAvvio=()=>finoA(()=>document.getElementById('t-impostazioni').textContent==='Primi passi'&&!document.getElementById('vista-impostazioni').hidden&&!!document.getElementById('invito-finti-vai'));

/* ================= 1 · 23.E the button under the three steps, at the very first start ================= */
await page.setViewport({width:390,height:844});
await page.goto(URL_,{waitUntil:'networkidle0'});
t('primo avvio a 390 px: la pagina e\' su «Primi passi»',await primoAvvio());
t('23.E a 390 px il pulsante «Vai a «Prova con sensori finti»» e\' visibile sotto i tre passi, con la sua frase',await visibile('invito-finti-vai')&&await Q(()=>{const p=document.getElementById('invito-finti'),b=document.getElementById('invito-finti-vai'),passi=document.querySelector('#imp-corpo ol, #imp-corpo .passi');
  return p.textContent.startsWith('Nessun sensore e nessun punto di raccolta? ')&&b.textContent==='Vai a «Prova con sensori finti»'&&b.tagName==='BUTTON'&&b.getBoundingClientRect().height>=44&&(!passi||passi.getBoundingClientRect().bottom<=p.getBoundingClientRect().top+1);}),await Q(()=>document.getElementById('invito-finti').outerHTML));
t('23.E a 390 px il pulsante non fa uscire nulla dallo schermo',await Q(()=>document.documentElement.scrollWidth<=390),await Q(()=>document.documentElement.scrollWidth));
await page.screenshot({path:SHOTS+'/01_invito_390.png',fullPage:true});
await Q(()=>document.body.focus());
const tab390=await tabFino('invito-finti-vai',80);
t('23.E a 390 px con Tab si arriva al pulsante',tab390>0,tab390);
const hashPrima=await Q(()=>location.href);
await page.keyboard.press('Enter');
t('23.E a 390 px Invio porta il fuoco su «Prova con sensori finti», che e\' in vista',await finoA(()=>document.activeElement&&document.activeElement.id==='finti-avvia')&&await inVista('finti-avvia'),await attivo());
t('23.E il pulsante non cambia l\'indirizzo della pagina e non avvia nulla da solo',await Q(h=>location.href===h,hashPrima)&&(await stato()).sensori_di_prova.attivi===false,await Q(()=>location.href));
await page.screenshot({path:SHOTS+'/02_invito_390_dopo_invio.png'});

await page.setViewport({width:1200,height:1000});
await page.goto(URL_,{waitUntil:'networkidle0'});
t('primo avvio su uno schermo largo: «Primi passi» e il pulsante visibile',await primoAvvio()&&await visibile('invito-finti-vai'));
await page.screenshot({path:SHOTS+'/03_invito_largo.png',fullPage:true});
await Q(()=>document.body.focus());
const tabLargo=await tabFino('invito-finti-vai',80);
const tabDiretto=await (async()=>{const p2=await nuovaPagina();await p2.setViewport({width:1200,height:1000});await p2.goto(URL_,{waitUntil:'networkidle0'});await p2.waitForFunction(()=>!!document.getElementById('invito-finti-vai'),{timeout:LUNGO});
  await p2.evaluate(()=>document.body.focus());let n=0;while(n<200){await p2.keyboard.press('Tab');n++;if(await p2.evaluate(()=>document.activeElement&&document.activeElement.id==='finti-avvia'))break;}await p2.close();return n;})();
await page.keyboard.press('Enter');   // ACTION 1: «Vai a «Prova con sensori finti»»
t('23.E su uno schermo largo Invio porta il fuoco su «Prova con sensori finti», che e\' in vista',await finoA(()=>document.activeElement&&document.activeElement.id==='finti-avvia')&&await inVista('finti-avvia'),await attivo());
await page.keyboard.press('Enter');   // ACTION 2: «Prova con sensori finti»
t('23.E dal primo avvio ai grafici passando dal pulsante: 2 Invio, e la pagina apre «Grafici» con sette tessere disegnate',await finoA(()=>!document.getElementById('vista-grafici').hidden&&document.querySelectorAll('.tessera svg.tessera-svg').length===7),await Q(()=>document.getElementById('finti-esito').textContent+' | '+document.getElementById('grafici-stato').textContent));
const d0=await Q(()=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p?p.getAttribute('d'):'';});
t('… e i grafici si muovono (la linea della CO₂ cambia senza ricaricare la pagina)',await finoA(x=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p&&p.getAttribute('d')!==x;},null,d0));
info('MISURA (23.E): dal primo avvio ai grafici che si muovono passando dal pulsante sotto i passi: 2 azioni (2 Invio), con '+tabLargo+' pressioni di Tab per arrivare al pulsante (senza il pulsante: '+tabDiretto+' pressioni di Tab per arrivare a «Prova con sensori finti»); nessun campo da riempire.');
t('23.E il pulsante accorcia la strada da tastiera',tabLargo>0&&tabLargo<tabDiretto,tabLargo+' / '+tabDiretto);

/* ================= 2 · 23.C «Raggruppa per zona» ================= */
t('23.C «Raggruppa per zona» c\'e\' in «Grafici» (i sensori finti hanno una zona), e\' un interruttore con il suo nome, spento all\'inizio; le tessere non sono raggruppate',
  await visibile('zona-comando-grafici')&&await Q(()=>{const i=document.getElementById('raggruppa-grafici'),l=document.querySelector('label[for="raggruppa-grafici"]');
    return i.type==='checkbox'&&i.getAttribute('role')==='switch'&&!i.checked&&l.textContent.trim()==='Raggruppa per zona'&&l.getBoundingClientRect().height>=44&&document.querySelectorAll('#grafici-griglia .zona-testata').length===0;}));
await page.focus('#raggruppa-grafici');await page.keyboard.press('Space');
const gruppi=()=>Q(()=>[...document.querySelectorAll('#grafici-griglia .zona-testata')].map(d=>({nome:d.querySelector('h3').textContent,riga:d.querySelector('.zona-riepilogo').textContent})));
t('23.C da tastiera (Spazio): tre zone in ordine alfabetico, ciascuna con il titolo e una riga di riepilogo',await finoA(()=>document.querySelectorAll('#grafici-griglia .zona-testata').length===3)
  &&JSON.stringify((await gruppi()).map(g=>g.nome))===JSON.stringify(['Centrale tecnica (finta)','Sala riunioni (finta)','Uffici (finti)']),JSON.stringify(await gruppi()));
const G=await gruppi();
t('23.C il riepilogo dice quanti sensori, quanti aggiornati, in ritardo e fermi (3 + 2 + 2 = 7 sensori, tutti aggiornati)',G.length===3&&G[0].riga==='3 sensori: 3 aggiornati, 0 in ritardo, 0 fermi'&&G[1].riga==='2 sensori: 2 aggiornati, 0 in ritardo, 0 fermi'&&G[2].riga==='2 sensori: 2 aggiornati, 0 in ritardo, 0 fermi',JSON.stringify(G));
t('23.C le sette tessere ci sono tutte, ciascuna sotto la sua zona, disegnate; il nome di una tessera e\' un titolo un livello sotto quello della zona; il fuoco e\' rimasto sull\'interruttore',
  await Q(()=>{const kids=[...document.getElementById('grafici-griglia').children],ord=kids.map(k=>k.classList.contains('zona-testata')?'Z':k.getAttribute('data-codice'));
    return document.querySelectorAll('.tessera svg.tessera-svg').length===7&&ord.join(' ')==='Z PROVA-POTENZA PROVA-ENERGIA PROVA-ENERGIA-CLIMA Z PROVA-CO2 PROVA-TEMPERATURA Z PROVA-ENERGIA-LUCI PROVA-ENERGIA-PRESE'
      &&[...document.querySelectorAll('.tessera .tessera-nome')].every(h=>h.getAttribute('aria-level')==='4')&&document.activeElement.id==='raggruppa-grafici';}),await Q(()=>[...document.getElementById('grafici-griglia').children].map(k=>k.getAttribute('data-codice')||'Z').join(' ')));
await page.screenshot({path:SHOTS+'/04_grafici_per_zona.png',fullPage:true});
t('23.C raggruppati, i grafici continuano ad aggiornarsi',await finoA(x=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p&&p.getAttribute('d')!==x;},null,await Q(()=>document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie').getAttribute('d'))));
await page.goto(URL_+'#grafici',{waitUntil:'networkidle0'});
t('23.C ricaricata la pagina la scelta e\' ricordata: interruttore acceso e tre zone in «Grafici»',await finoA(()=>document.getElementById('raggruppa-grafici').checked&&document.querySelectorAll('#grafici-griglia .zona-testata').length===3&&document.querySelectorAll('.tessera svg.tessera-svg').length===7));
await page.focus('#b-letture');await page.keyboard.press('Enter');
t('23.C «Adesso»: lo stesso interruttore, acceso; la tabella ha una riga di titolo per zona (3) e le sette righe dei sensori sotto la loro zona',await finoA(()=>!document.getElementById('vista-letture').hidden&&document.getElementById('raggruppa-letture').checked&&document.querySelectorAll('#tabella tbody tr.zona-riga').length===3&&document.querySelectorAll('#tabella tbody tr:not(.zona-riga)').length===7)
  &&await Q(()=>[...document.querySelectorAll('#tabella tbody tr')].map(r=>r.classList.contains('zona-riga')?'Z':r.querySelector('button.sensore').getAttribute('data-codice')).join(' ')==='Z PROVA-POTENZA PROVA-ENERGIA PROVA-ENERGIA-CLIMA Z PROVA-CO2 PROVA-TEMPERATURA Z PROVA-ENERGIA-LUCI PROVA-ENERGIA-PRESE'),
  await Q(()=>[...document.querySelectorAll('#tabella tbody tr')].map(r=>r.className||'r').join(' ')));
t('23.C la riga di una zona in «Adesso»: nome e riepilogo («Sala riunioni (finta)», «2 sensori: 2 aggiornati, 0 in ritardo, 0 fermi»)',await Q(()=>{const th=[...document.querySelectorAll('#tabella th.zona-titolo')].find(x=>x.getAttribute('data-zona')==='Sala riunioni (finta)');
  return !!th&&th.querySelector('.zona-nome').textContent==='Sala riunioni (finta)'&&th.querySelector('.zona-riepilogo').textContent==='2 sensori: 2 aggiornati, 0 in ritardo, 0 fermi';}));
await page.screenshot({path:SHOTS+'/05_adesso_per_zona.png',fullPage:true});
await page.setViewport({width:390,height:844});
t('23.C a 390 px la tabella raggruppata sta nello schermo (le righe delle zone sono larghe quanto le schede)',await finoA(()=>document.querySelectorAll('#tabella tbody tr.zona-riga').length===3)&&await Q(()=>document.documentElement.scrollWidth<=390&&[...document.querySelectorAll('#tabella tr.zona-riga')].every(r=>r.getBoundingClientRect().width<=390)),await Q(()=>document.documentElement.scrollWidth));
await page.screenshot({path:SHOTS+'/06_adesso_per_zona_390.png',fullPage:true});
await page.setViewport({width:1200,height:1000});
await page.focus('#raggruppa-letture');await page.keyboard.press('Space');
t('23.C spento da tastiera in «Adesso»: la tabella di prima (sette righe, nessun titolo di zona), il fuoco resta sull\'interruttore, e anche quello di «Grafici» e\' spento',
  await finoA(()=>document.querySelectorAll('#tabella tbody tr').length===7&&document.querySelectorAll('#tabella tr.zona-riga').length===0)&&await Q(()=>document.activeElement.id==='raggruppa-letture'&&!document.getElementById('raggruppa-grafici').checked&&window.localStorage.getItem('raccoglitore.raggruppa-per-zona')==='0'));

/* ================= 3 · 23.A «Albero dei contatori», 23.B «Coerenza potenza–contatore» ================= */
await page.focus('#b-analisi');await page.keyboard.press('Enter');
t('23.A in «Qualita\' dei dati» c\'e\' la sezione «Albero dei contatori», prima dei sensori, con la sua famiglia («dati certi»)',await finoA(()=>!!document.getElementById('albero-contatori')&&document.querySelectorAll('#analisi-corpo article.blocco').length===7)
  &&await Q(()=>{const s=document.getElementById('albero-contatori'),b=document.querySelector('#analisi-corpo article.blocco');return s.querySelector('h3').textContent==='Albero dei contatori'&&s.querySelector('.famiglia').textContent==='Famiglia: dati certi'
    &&(s.compareDocumentPosition(b)&Node.DOCUMENT_POSITION_FOLLOWING)!==0;}));
const albero=await Q(()=>{const ul=document.querySelector('#albero-contatori ul.albero'),radice=ul.querySelector(':scope > li');
  const figli=[...radice.querySelectorAll(':scope > ul > li')];
  return {aria:ul.getAttribute('aria-label'),radice:radice.getAttribute('data-contatore'),nomeRadice:radice.querySelector('.albero-nome').textContent,numeroRadice:(radice.querySelector(':scope > .albero-voce .albero-numero')||{}).textContent||'',
    notaRadice:(radice.querySelector(':scope > p.nota-bilancio')||{}).textContent||'',
    figli:figli.map(li=>({codice:li.getAttribute('data-contatore'),resto:li.classList.contains('albero-resto'),nome:li.querySelector('.albero-nome').textContent,numero:(li.querySelector('.albero-numero')||{}).textContent||'',nota:(li.querySelector(':scope > p.nota-bilancio')||{}).textContent||''})),
    rientro:figli.length?figli[0].getBoundingClientRect().left-radice.getBoundingClientRect().left:0};});
t('23.A l\'albero e\' rientrato: principale → tre sottocontatori → «Resto (non attribuito)» per ultimo',albero.radice==='PROVA-ENERGIA'&&albero.nomeRadice==='Contatore di energia (finto)'&&albero.figli.map(f=>f.resto?'RESTO':f.codice).join(' ')==='PROVA-ENERGIA-CLIMA PROVA-ENERGIA-LUCI PROVA-ENERGIA-PRESE RESTO'
  &&albero.figli[3].nome==='Resto (non attribuito)'&&albero.rientro>=20&&/^Albero di Contatore di energia \(finto\), giorno \d\d\.\d\d\.\d{4}$/.test(albero.aria),JSON.stringify(albero));
// v0.4.42 (correction cycle 1, SP-1): the test does NOT depend on the time of day. What the page writes for every voice is compared with what the JSON of the program says:
// a number when the JSON says «calcolabile» (with its total), the word «non calcolabile» AND the cause when it says it is not (never a number with a coverage of 100 % for a counter that begins late).
const jAlbero=await Q(async()=>(await fetch('/pagina/analisi/albero')).json());
const nodoJ=jAlbero.contatori.find(n=>n.codice==='PROVA-ENERGIA'),bJ=nodoJ.bilancio;
const vociJ=[bJ.principale,...bJ.sottocontatori],vociPag=[{numero:albero.numeroRadice,nota:albero.notaRadice},...albero.figli.slice(0,3)];
const num=x=>parseFloat(String(x).split(' kWh')[0].replace(/’/g,'').replace('−','-'));
t('23.A accanto a ogni voce quello che dice il JSON: un numero in kWh (con la quota del principale) se «calcolabile», altrimenti «non calcolabile» con la causa sotto il nome',
  vociJ.length===4&&vociJ.every((v,i)=>v.calcolabile?(/^[\d’.]+ kWh( · [\d.]+ % del principale)?$/.test(vociPag[i].numero)&&Math.abs(num(vociPag[i].numero)-parseFloat(v.totale))<=0.051&&(i===0||/ % del principale$/.test(vociPag[i].numero)))
    :(vociPag[i].numero==='non calcolabile'&&v.totale===null&&v.copertura_pct===null&&!!v.motivo&&vociPag[i].nota===v.motivo)),JSON.stringify({vociJ,vociPag}));
t('23.10 punto 1 una voce che «ha letture solo dalle…» non e\' mai un numero: nel JSON e nella pagina e\' «non calcolabile», senza totale e senza copertura del 100 %',
  vociJ.every((v,i)=>!/ha letture solo dalle/.test(v.motivo||'')||(v.calcolabile===false&&v.totale===null&&v.copertura_pct===null&&vociPag[i].numero==='non calcolabile')),JSON.stringify(vociJ.map(v=>[v.codice,v.calcolabile,v.motivo])));
const restoJ=bJ.calcolabile;
t('23.A il resto: un numero con la sua quota se il bilancio del giorno e\' calcolabile, altrimenti «non calcolabile» con la frase; e un bilancio e\' calcolabile solo se lo sono tutte le sue voci',
  (restoJ?(/^[\d’.]+ kWh · [\d.]+ % del principale$/.test(albero.figli[3].numero)&&vociJ.every(v=>v.calcolabile)):(albero.figli[3].numero==='non calcolabile'&&/^Non calcolabile: /.test(albero.figli[3].nota)&&albero.figli[3].nota.includes(bJ.motivo.slice(0,40))))
    &&(!restoJ||vociJ.every(v=>v.calcolabile)),JSON.stringify({restoJ,resto:albero.figli[3],motivo:bJ.motivo}));
const RESTO_NC=!restoJ;
// 23.10 punto 11a: three decimals below 10, one decimal from 10 up, always written; the lines of the tree visibly add up (the rounding of a line is at most 0.05)
const numeri=[albero.numeroRadice,...albero.figli.map(f=>f.numero)].filter(x=>x!=='non calcolabile').map(x=>x.split(' kWh')[0]);
const valoriAlbero=numeri.map(x=>parseFloat(x.replace(/’/g,'').replace('−','-')));
t('23.10 11a le energie dell\'albero hanno tre decimali sotto 10 e un decimale da 10 in su, scritti sempre (mai «3» per 3.000)',numeri.every(x=>{const v=Math.abs(parseFloat(x.replace(/’/g,'')));const dec=(x.split('.')[1]||'').length;return v<10?dec===3:dec===1;}),numeri.join(' | '));
t('23.10 11a le righe dell\'albero tornano a vista: quando tutte le voci e il resto sono numeri, principale = somma dei tre sottocontatori + resto, entro l\'arrotondamento (0.25 kWh al massimo); altrimenti non c\'e\' nessuna somma da controllare',
  RESTO_NC||(valoriAlbero.length===5&&Math.abs(valoriAlbero[0]-(valoriAlbero[1]+valoriAlbero[2]+valoriAlbero[3]+valoriAlbero[4]))<=0.25),numeri.join(' | '));
t('23.10 11a le energie sono di un piccolo ufficio, non di mezzo kWh: se il principale del giorno intero e\' un numero, e\' di circa 173 kWh (fra 150 e 200)',!vociJ[0].calcolabile||(valoriAlbero[0]>=150&&valoriAlbero[0]<=200),numeri.join(' | '));
t('23.10 11b il nome del contatore principale compare UNA volta sola nel suo albero (titolo e prima riga non si ripetono)',await Q(()=>{const u=document.querySelector('#albero-contatori .albero-uno[data-contatore="PROVA-ENERGIA"]');return [...u.querySelectorAll('h4, .albero-nome')].filter(x=>x.textContent==='Contatore di energia (finto)').length;})===1,await Q(()=>document.querySelector('#albero-contatori .albero-uno').textContent.slice(0,200)));
info('albero (ultimo giorno intero): '+albero.numeroRadice+' = '+albero.figli.map(f=>f.nome+' '+f.numero).join(' + '));
await page.screenshot({path:SHOTS+'/07_albero_dei_contatori.png',fullPage:true});
await page.focus('#albero-contatori details.bilancio > summary');await page.keyboard.press('Enter');
t('23.A «Bilancio per giorno e per mese» si apre da tastiera: due tabelle delle voci (giorni, mesi) e due del raffronto, tutte a schede',await finoA(()=>document.querySelectorAll('#albero-contatori .bilancio-corpo table.schede').length===4));
const bil=await Q(()=>{const tb=document.querySelector('#albero-contatori .bilancio-passo table');const righe=[...tb.querySelectorAll('tbody tr')].map(r=>({cls:r.className,celle:[...r.children].map(c=>c.textContent)}));
  return {teste:[...tb.querySelectorAll('thead th')].map(x=>x.textContent),righe,caption:tb.querySelector('caption').textContent,famiglie:[...document.querySelectorAll('#albero-contatori .bilancio-passo .famiglia')].map(x=>x.textContent)};});
t('23.A la tabella del bilancio: colonne Giorno, Voce, Consumo, Quota del principale, Copertura, Note; per ogni giorno la riga del principale, tre righe «└ …» e la riga del resto',
  bil.teste.join('|')==='Giorno|Voce|Consumo|Quota del principale|Copertura|Note'&&bil.righe.length%5===0&&bil.righe.length>=5&&bil.righe.slice(0,5).map(r=>r.cls).join(' ')==='voce-principale voce-figlio voce-figlio voce-figlio voce-resto'
  &&bil.righe[0].celle[1]==='Principale: Contatore di energia (finto)'&&bil.righe[1].celle[1]==='└ Sottocontatore clima (finto)'&&bil.righe[4].celle[1]==='Resto (non attribuito)'&&/^\d\d\.\d\d\.\d{4}$/.test(bil.righe[0].celle[0]),JSON.stringify(bil).slice(0,900));
t('23.10 11a anche le tabelle del bilancio scrivono i consumi con tre decimali sotto 10 e uno da 10 in su',bil.righe.filter(r=>/ kWh$/.test(r.celle[2])).every(r=>{const x=r.celle[2].replace(' kWh','').replace(/’/g,'').replace('−','');const dec=(x.split('.')[1]||'').length;return parseFloat(x)<10?dec===3:dec===1;}),JSON.stringify(bil.righe.map(r=>r.celle[2])));
const calc=bil.righe.filter(r=>r.cls==='voce-resto'&&/ kWh$/.test(r.celle[2]));
t('23.A almeno un giorno ha il resto calcolato, in kWh con la sua quota in percento; un giorno senza dati dice «non calcolabile» in parole, mai zero',calc.length>=1&&calc.every(r=>/^[\d.]+ %$/.test(r.celle[3]))&&bil.righe.filter(r=>r.cls==='voce-resto'&&!/ kWh$/.test(r.celle[2])).every(r=>r.celle[2]==='non calcolabile'&&/^Non calcolabile: /.test(r.celle[5])),JSON.stringify(bil.righe.filter(r=>r.cls==='voce-resto')));
t('23.A le famiglie sono scritte: «dati certi» sulle voci, «raffronto» sul gemello con tutte le letture',bil.famiglie.includes('Famiglia: dati certi')&&bil.famiglie.includes('Famiglia: raffronto')&&await Q(()=>[...document.querySelectorAll('#albero-contatori .totali-raffronto thead')].every(h=>h.textContent==='GiornoResto, solo valideResto, tutte le lettureEffetto delle escluse'||h.textContent==='MeseResto, solo valideResto, tutte le lettureEffetto delle escluse')));
await page.screenshot({path:SHOTS+'/08_bilancio_largo.png',fullPage:true});
t('23.B la sezione sorella «Coerenza potenza–contatore» (famiglia raffronto) nomina la coppia',await Q(()=>{const s=document.getElementById('coerenza-potenza');return !!s&&s.querySelector('h3').textContent==='Coerenza potenza–contatore'&&s.querySelector('.famiglia').textContent==='Famiglia: raffronto'&&s.querySelector('h4').textContent==='Potenza elettrica (finto) e Contatore di energia (finto)';}));
await page.focus('#coerenza-potenza details.coerenza > summary');await page.keyboard.press('Enter');
t('23.B «Coerenza per giorno e per mese» si apre da tastiera: due tabelle a schede',await finoA(()=>document.querySelectorAll('#coerenza-potenza .coerenza-corpo table.schede').length===2));
const coe=await Q(()=>{const tb=document.querySelector('#coerenza-potenza .coerenza-passo table');return {teste:[...tb.querySelectorAll('thead th')].map(x=>x.textContent),
  esiti:[...tb.querySelectorAll('tbody tr')].map(r=>{const e=r.querySelector('.esito');return {codice:e.getAttribute('data-esito'),parola:e.textContent,forma:e.querySelector('svg').getAttribute('data-forma'),celle:[...r.children].map(c=>c.textContent)};})};});
t('23.B la tabella: energia dalla potenza, energia dal contatore, differenza, copertura della potenza, tolleranza, esito, note',coe.teste.join('|')==='Giorno|Energia dalla potenza|Energia dal contatore|Differenza|Copertura della potenza|Tolleranza|Esito|Note',coe.teste.join('|'));
const FORME={COERENTI:['coerenti','cerchio'],DA_CONTROLLARE:['da controllare','triangolo'],NON_CALCOLABILE:['non calcolabile','vuoto']};
t('23.B ogni esito ha una FORMA e una parola (cerchio «coerenti», triangolo «da controllare», cerchio vuoto «non calcolabile»): mai solo colore',coe.esiti.length>=2&&coe.esiti.every(e=>FORME[e.codice]&&FORME[e.codice][0]===e.parola&&FORME[e.codice][1]===e.forma)&&coe.esiti.some(e=>e.codice!=='NON_CALCOLABILE'),JSON.stringify(coe.esiti));
t('23.B un giorno calcolabile scrive le due energie in kWh, la differenza con il segno e la percentuale, la tolleranza; uno non calcolabile dice perche\'',
  coe.esiti.filter(e=>e.codice!=='NON_CALCOLABILE').every(e=>/ kWh$/.test(e.celle[1])&&/ kWh$/.test(e.celle[2])&&/^[+−][\d.]+ kWh \([+−][\d.]+ %\)$/.test(e.celle[3])&&/^[\d.]+ %$/.test(e.celle[4])&&/^[\d.]+ kWh \([\d.]+ % più 0\.200 kWh\)$/.test(e.celle[5]))
  &&coe.esiti.filter(e=>e.codice==='NON_CALCOLABILE').every(e=>e.celle[7].length>20),JSON.stringify(coe.esiti.filter(e=>e.codice!=='NON_CALCOLABILE')));
info('coerenza per giorno: '+coe.esiti.map(e=>e.celle[0]+' '+e.parola+' ('+e.celle[3]+')').join('; '));
await page.screenshot({path:SHOTS+'/09_coerenza_largo.png',fullPage:true});

/* ---- 390 px: the new tables are cards; dark scheme ---- */
await page.setViewport({width:390,height:844});
await finoA(()=>document.querySelectorAll('#albero-contatori .bilancio-corpo table.schede').length===4);
const schede=await Q(()=>{const tb=document.querySelector('#albero-contatori .bilancio-passo table'),tr=tb.querySelector('tbody tr'),td=tr.children[2],th=tb.querySelector('thead');
  const tc=document.querySelector('#coerenza-potenza .coerenza-passo table'),rc=tc.querySelector('tbody tr');
  return {larghezza:document.documentElement.scrollWidth,riga:getComputedStyle(tr).display,cella:getComputedStyle(td).display,prima:getComputedStyle(td,'::before').content,testata:th.getBoundingClientRect().width,
    etichette:[...tr.children].map(c=>c.getAttribute('data-label')).join('|'),celleUnaSottoLAltra:[...tr.children].filter(c=>c.getClientRects().length>0).every((c,i,a)=>i===0||c.getBoundingClientRect().top>=a[i-1].getBoundingClientRect().bottom-1),
    coerenza:getComputedStyle(rc).display,coerenzaCelle:[...rc.children].filter(c=>c.getClientRects().length>0).every(c=>c.getBoundingClientRect().right<=390),alberoDentro:[...document.querySelectorAll('#albero-contatori ul.albero li')].every(li=>li.getBoundingClientRect().right<=390)};});
t('23.A a 390 px le tabelle del bilancio sono una scheda per riga: ogni cella su una riga sua con il nome della colonna davanti, intestazione nascosta alla vista, nulla esce dallo schermo',
  schede.larghezza<=390&&schede.riga==='block'&&schede.cella==='flex'&&schede.prima==='"Consumo"'&&schede.testata<=1&&schede.etichette==='Giorno|Voce|Consumo|Quota del principale|Copertura|Note'&&schede.celleUnaSottoLAltra,JSON.stringify(schede));
t('23.B a 390 px anche la tabella della coerenza e\' a schede e l\'albero rientrato sta nello schermo',schede.coerenza==='block'&&schede.coerenzaCelle&&schede.alberoDentro,JSON.stringify(schede));
await Q(()=>document.getElementById('albero-contatori').scrollIntoView());
await page.screenshot({path:SHOTS+'/10_albero_e_bilancio_390.png',fullPage:true});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);
t('schema scuro a 390 px: la sezione si legge (il testo e lo sfondo sono diversi) e nulla esce dallo schermo',await Q(()=>{const s=document.getElementById('albero-contatori'),c=getComputedStyle(s);return c.color!==c.backgroundColor&&document.documentElement.scrollWidth<=390;}));
await page.screenshot({path:SHOTS+'/11_albero_e_bilancio_390_scuro.png',fullPage:true});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);
await page.setViewport({width:1200,height:1000});

/* ---- the enlarged tile of the main counter ---- */
await page.focus('#b-grafici');await page.keyboard.press('Enter');
await finoA(()=>!document.getElementById('vista-grafici').hidden&&document.querySelectorAll('.tessera svg.tessera-svg').length===7);
await page.focus('.tessera[data-codice="PROVA-ENERGIA"] button.tessera-apri');await page.keyboard.press('Enter');
t('23.A tessera ingrandita del contatore principale: «Resto dell\'ultimo giorno intero (gg.mm.aaaa): … kWh (… % del principale).», famiglia «dati certi», e il collegamento al bilancio',
  await finoA(()=>!!document.getElementById('dettaglio-resto'))&&await Q(()=>/^Resto dell'ultimo giorno intero \(\d\d\.\d\d\.\d{4}\): ([\d’.]+ kWh \([\d.]+ % del principale\)\.|non calcolabile\. .+)$/.test(document.getElementById('dettaglio-resto').textContent)
    &&document.querySelector('#dettaglio-bilancio .famiglia').textContent==='Famiglia: dati certi'&&document.getElementById('dettaglio-apri-bilancio').textContent==='Apri il bilancio in «Qualità dei dati»'),await Q(()=>document.getElementById('dettaglio-bilancio').textContent));
info('tessera ingrandita: '+await Q(()=>document.getElementById('dettaglio-resto').textContent));
await page.screenshot({path:SHOTS+'/12_tessera_ingrandita_resto.png',fullPage:true});
await page.keyboard.press('Escape');
await page.focus('.tessera[data-codice="PROVA-ENERGIA-LUCI"] button.tessera-apri');await page.keyboard.press('Enter');
t('la tessera ingrandita di un sottocontatore non ha la riga del resto',await finoA(()=>!document.getElementById('grafici-dettaglio').hidden&&document.getElementById('dettaglio-copertura').textContent.length>0)&&await Q(()=>document.getElementById('dettaglio-bilancio').textContent===''));
await page.keyboard.press('Escape');
await page.focus('.tessera[data-codice="PROVA-ENERGIA"] button.tessera-apri');await page.keyboard.press('Enter');
await finoA(()=>!!document.getElementById('dettaglio-apri-bilancio'));
await page.focus('#dettaglio-apri-bilancio');await page.keyboard.press('Enter');
t('il collegamento apre «Qualita\' dei dati» con il bilancio di quel contatore aperto e il fuoco sul suo titolo apribile',await finoA(()=>!document.getElementById('vista-analisi').hidden&&(()=>{const d=document.querySelector('#albero-contatori details.bilancio[data-contatore="PROVA-ENERGIA"]');return !!d&&d.open&&document.activeElement===d.querySelector('summary');})()),await attivo());

/* ================= 4 · the form, with REAL sensors; 23.E the button is hidden with the steps ================= */
await page.close();page=null;
await stopProg();
const S=(codice,unita,tipo,altro)=>({codice,nome:'Sensore '+codice,indirizzo:'edificio/'+codice.toLowerCase(),valore:'v',unita,tipo,intervallo_minimo_secondi:1,intervallo_atteso_secondi:300,...(altro||{})});
writeFileSync(CFG,JSON.stringify({punto_di_raccolta:{indirizzo:'localhost',porta:18885},ascolto:{indirizzo:'localhost',porta:PORT,chiave:''},sensori:[
  S('G','kWh','CUMULATIVE',{zona:'Centrale termica'}),S('S1','kWh','CUMULATIVE',{padre:'G',zona:'Piano 1'}),S('S2','kWh','CUMULATIVE'),S('ALTRO','kWh','CUMULATIVE'),
  S('ACQUA','m3','CUMULATIVE'),S('POT','kW','INSTANT'),S('CO2','ppm','INSTANT',{zona:'Piano 1'})]},null,2));
startProg();
if(!await su()){console.log('FAIL il programma non riparte\n'+log);await fine(1);}
t('una lettura vera scritta nell\'archivio vero (il terzo passo e\' fatto)',scriviVera('G','edificio/g',1000000)===1);
page=await nuovaPagina();
await page.setViewport({width:1200,height:1000});
await page.goto(URL_,{waitUntil:'networkidle0'});
await finoA(()=>document.querySelectorAll('#tabella tbody tr').length===14||document.querySelectorAll('#tabella tbody tr').length>=7);
t('i sensori finti di prima ci sono ancora dopo il riavvio (sette) accanto ai sette veri',await finoA(()=>document.querySelectorAll('#tabella tbody tr').length===14&&document.querySelectorAll('#tabella .tag-finto').length===7));
await page.focus('#b-impostazioni');await page.keyboard.press('Enter');
t('23.E con i tre passi fatti la vista si chiama «Impostazioni», i passi non si vedono e nemmeno il pulsante «Vai a «Prova con sensori finti»»',await finoA(()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('t-impostazioni').textContent==='Impostazioni'&&document.querySelectorAll('[id^="mod-"]').length===7)
  &&await Q(()=>{const p=document.getElementById('invito-finti'),b=document.getElementById('invito-finti-vai');return !!p&&p.getClientRects().length===0&&b.getClientRects().length===0;}),await Q(()=>document.getElementById('t-impostazioni').textContent+' | '+(document.getElementById('invito-finti')||{}).outerHTML));
const idx=n=>Q(nome=>{const b=[...document.querySelectorAll('[id^="mod-"]')].find(x=>x.getAttribute('aria-label')==='Modifica '+nome);return b?b.id.slice(4):null;},'Sensore '+n);
async function apriModifica(n){const i=await idx(n);await page.focus('#mod-'+i);await page.keyboard.press('Enter');await finoA(k=>!!document.getElementById('f-m'+k),null,i);await page.focus('#m'+i+'-altre > summary');await page.keyboard.press('Enter');await finoA(k=>document.getElementById('m'+k+'-altre').open,null,i);return 'm'+i;}
const opzioni=id=>Q(i=>[...document.getElementById(i).options].map(o=>o.value),id);
const nascosto=id=>Q(i=>{const e=document.getElementById(i);return !e||e.closest('.campo').hidden||e.getClientRects().length===0;},id);
let m=await apriModifica('S2');
t('23.A modulo di un contatore: «Contatore principale» e\' una scelta con il suo nome e il suo aiuto; offre «Nessuno» e i SOLI candidati validi (G, S1, ALTRO: stessa unita\', non se\' stesso, non l\'acqua in m³)',
  await Q(p=>{const s=document.getElementById(p+'-padre'),l=document.querySelector('label[for="'+p+'-padre"]');return s.tagName==='SELECT'&&l.textContent==='Contatore principale'&&!!s.getAttribute('aria-describedby')&&s.options[0].textContent==='Nessuno'&&s.value==='';},m)
  &&JSON.stringify(await opzioni(m+'-padre'))===JSON.stringify(['','G','S1','ALTRO']),JSON.stringify(await opzioni(m+'-padre')));
t('23.A per un contatore si vedono anche «Resto massimo atteso (%)» e «Zona»; «Contatore dello stesso circuito» no (non e\' una potenza)',!await nascosto(m+'-resto_massimo_percento')&&!await nascosto(m+'-zona')&&await nascosto(m+'-contatore_associato'));
t('23.C il campo «Zona» propone le zone gia\' usate (Centrale termica, Piano 1)',JSON.stringify(await Q(p=>[...document.querySelectorAll('#'+p+'-zone option')].map(o=>o.value),m))===JSON.stringify(['Centrale termica','Piano 1'])&&await Q(p=>document.getElementById(p+'-zona').getAttribute('list')===p+'-zone',m));
await page.focus('#'+m+'-padre');await page.keyboard.press('ArrowDown');
t('scelta da tastiera (freccia giu\'): «Contatore principale» = G',await Q(p=>document.getElementById(p+'-padre').value,m)==='G',await Q(p=>document.getElementById(p+'-padre').value,m));
await page.focus('#'+m+'-zona');await page.keyboard.type('Piano 2');
await page.focus('#'+m+'-resto_massimo_percento');await page.keyboard.type('7.5');
await page.screenshot({path:SHOTS+'/13_modulo_contatore_principale.png',fullPage:true});
await page.focus('#'+m+'-invia');await page.keyboard.press('Enter');
let scritto=false;for(let i=0;i<200&&!scritto;i++){const c=JSON.parse(readFileSync(CFG,'utf8')).sensori.find(x=>x.codice==='S2');scritto=c.padre==='G'&&c.zona==='Piano 2'&&c.resto_massimo_percento===7.5;if(!scritto)await wait(150);}
t('salvato da tastiera (Invio): nel file S2 ha «padre» G, «zona» Piano 2 e «resto_massimo_percento» 7.5',scritto,JSON.stringify(JSON.parse(readFileSync(CFG,'utf8')).sensori.find(x=>x.codice==='S2')));
await finoA(()=>!document.querySelector('form.f-sensore[id^="f-m"]'));
m=await apriModifica('G');
t('23.A dopo il salvataggio i candidati di G non comprendono i suoi sottocontatori (S1, S2): resta solo ALTRO',JSON.stringify(await opzioni(m+'-padre'))===JSON.stringify(['','ALTRO']),JSON.stringify(await opzioni(m+'-padre')));
await page.keyboard.press('Escape');
await page.goto(URL_+'#impostazioni',{waitUntil:'networkidle0'});
await finoA(()=>document.querySelectorAll('[id^="mod-"]').length===7);
m=await apriModifica('POT');
t('23.B modulo di una potenza: «Contatore dello stesso circuito» offre «Nessuno» e i contatori in kWh (non l\'acqua); «Contatore principale» e «Resto massimo» non si vedono',
  JSON.stringify(await opzioni(m+'-contatore_associato'))===JSON.stringify(['','G','S1','S2','ALTRO'])&&await Q(p=>document.querySelector('label[for="'+p+'-contatore_associato"]').textContent==='Contatore dello stesso circuito',m)&&await nascosto(m+'-padre')&&await nascosto(m+'-resto_massimo_percento'),JSON.stringify(await opzioni(m+'-contatore_associato')));
await page.focus('#'+m+'-contatore_associato');await page.keyboard.press('ArrowDown');
await page.focus('#'+m+'-invia');await page.keyboard.press('Enter');
scritto=false;for(let i=0;i<200&&!scritto;i++){scritto=JSON.parse(readFileSync(CFG,'utf8')).sensori.find(x=>x.codice==='POT').contatore_associato==='G';if(!scritto)await wait(150);}
t('scelto e salvato da tastiera: nel file POT ha «contatore_associato» G',scritto);
await page.goto(URL_+'#impostazioni',{waitUntil:'networkidle0'});
await finoA(()=>document.querySelectorAll('[id^="mod-"]').length===7);
m=await apriModifica('CO2');
t('modulo di un sensore che non e\' ne\' un contatore ne\' una potenza: solo «Zona» (gia\' «Piano 1»); niente «Contatore principale», niente «Contatore dello stesso circuito»',await nascosto(m+'-padre')&&await nascosto(m+'-contatore_associato')&&await nascosto(m+'-resto_massimo_percento')&&await Q(p=>document.getElementById(p+'-zona').value,m)==='Piano 1');
// a new sensor: the candidates follow the kind chosen
await page.goto(URL_+'#impostazioni',{waitUntil:'networkidle0'});
await finoA(()=>!!document.getElementById('n-tipo_di_misura'));
await page.select('#n-tipo_di_misura','energia');
t('modulo di un sensore nuovo, «Contatore di energia»: i candidati sono i contatori in kWh entro i livelli (G, S1, S2, ALTRO)',JSON.stringify(await opzioni('n-padre'))===JSON.stringify(['','G','S1','S2','ALTRO']),JSON.stringify(await opzioni('n-padre')));
await page.select('#n-tipo_di_misura','acqua');
t('… «Contatore d\'acqua»: solo il contatore in m³; «CO₂»: il campo non c\'e\'',JSON.stringify(await opzioni('n-padre'))===JSON.stringify(['','ACQUA'])&&(await page.select('#n-tipo_di_misura','co2'),await Q(()=>document.getElementById('n-padre').closest('.campo').hidden)));
// the tree of the real sensors and of the invented ones, side by side, never mixed
await page.focus('#b-analisi');await page.keyboard.press('Enter');
t('«Albero dei contatori» con veri e finti: due alberi distinti (G con S1 e S2; il contatore finto con i suoi tre), e due coppie in «Coerenza potenza–contatore»',
  await finoA(()=>document.querySelectorAll('#albero-contatori .albero-uno').length===2)&&await Q(()=>{const a=[...document.querySelectorAll('#albero-contatori .albero-uno')].map(d=>d.getAttribute('data-contatore')+':'+[...d.querySelectorAll('ul.albero > li > ul > li[data-contatore]')].map(li=>li.getAttribute('data-contatore')).join(','));
    return a.join(' | ')==='G:S1,S2 | PROVA-ENERGIA:PROVA-ENERGIA-CLIMA,PROVA-ENERGIA-LUCI,PROVA-ENERGIA-PRESE'&&[...document.querySelectorAll('#coerenza-potenza .albero-uno')].map(d=>d.getAttribute('data-potenza')).join(',')==='POT,PROVA-POTENZA';}),await Q(()=>[...document.querySelectorAll('#albero-contatori .albero-uno')].map(d=>d.getAttribute('data-contatore')).join(',')));
t('l\'albero dei sensori veri senza letture di ieri dice «non calcolabile» con la causa, mai un resto',await Q(()=>{const r=document.querySelector('#albero-contatori .albero-uno[data-contatore="G"] li.albero-resto');return /non calcolabile/.test(r.querySelector('.albero-numero').textContent)&&/^Non calcolabile: /.test(r.querySelector('.nota-bilancio').textContent);}),await Q(()=>document.querySelector('#albero-contatori .albero-uno[data-contatore="G"] li.albero-resto').textContent));
await page.screenshot({path:SHOTS+'/14_alberi_veri_e_finti.png',fullPage:true});

/* ================= 3b · v0.4.43 (O-3, O-4) · a main counter that starts late: the page says «non calcolabile» and why ================= */
// Real readings of yesterday (Swiss day), written straight into the real archive (only added): the two sub-counters S1 and S2 read every five minutes the WHOLE day (00:00 to 24:00),
// the main counter G only from 12:00. By hand: a reading every 300 s from 00:00 to 24:00 is 289 readings = 288 steps; S1 rises 0.010 kWh a step (2.880 kWh the day), S2 0.020 (5.760 kWh).
// G starts 12 hours into the day (far more than twice the expected interval of 300 s): its day is «non calcolabile», with the sentence «ha letture solo dalle 12:00», and so is the balance
// (the rest is never calculated from a partial main counter, and a missing total is never a zero).
{
  const py=`
import sqlite3,sys,datetime
from zoneinfo import ZoneInfo
Z=ZoneInfo("Europe/Zurich");U=datetime.timezone.utc
ieri=datetime.datetime.now(Z).date()-datetime.timedelta(days=1)
def utc(h):return (datetime.datetime(ieri.year,ieri.month,ieri.day,tzinfo=Z)+datetime.timedelta(hours=h)).astimezone(U)
c=sqlite3.connect(sys.argv[1],timeout=60)
for cod,ind,h0,incr in (("S1","edificio/s1",0,10),("S2","edificio/s2",0,20),("G","edificio/g",12,30)):
    n=int((24-h0)*12)+1;t0=utc(h0)
    for k in range(n):
        at=(t0+datetime.timedelta(seconds=300*k)).strftime("%Y-%m-%dT%H:%M:%SZ")
        c.execute("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",(cod,ind,"v",at,7000000+k*incr,"VALID",at,"","SENSORE"))
c.commit();print(c.execute("SELECT COUNT(*) FROM letture").fetchone()[0]);c.close()`;
  const r=spawnSync('python3',['-c',py,DB],{encoding:'utf8'});
  t('23.10 O-4 preparazione: le letture di ieri dei due sottocontatori (tutto il giorno) e del principale (da mezzogiorno) sono nell\'archivio vero',r.status===0,r.stderr);
  await page.reload({waitUntil:'networkidle0'});
  await page.focus('#b-analisi');await page.keyboard.press('Enter');
  const albero=()=>Q(()=>{const a=document.querySelector('#albero-contatori .albero-uno[data-contatore="G"]');if(!a)return null;
    const li=c=>a.querySelector('li[data-contatore="'+c+'"]');
    const voce=c=>{const x=li(c);return x?{numero:x.querySelector(':scope > .albero-voce .albero-numero').textContent,nota:[...x.querySelectorAll(':scope > p.nota-bilancio')].map(p=>p.textContent).join(' | ')}:null;};
    const resto=a.querySelector('li.albero-resto[data-resto-di="G"]');
    return {G:voce('G'),S1:voce('S1'),S2:voce('S2'),resto:resto?{numero:resto.querySelector('.albero-numero').textContent,nota:[...resto.querySelectorAll('p.nota-bilancio')].map(p=>p.textContent).join(' | ')}:null};});
  const letto=await finoA(()=>{const a=document.querySelector('#albero-contatori .albero-uno[data-contatore="G"] li[data-contatore="S1"] .albero-numero');return !!a&&!/^—/.test(a.textContent)&&/kWh/.test(a.textContent);});
  const A=await albero();
  info('albero di G con il principale in ritardo: '+JSON.stringify(A));
  t('23.10 O-3 la pagina dice «non calcolabile» per il principale che comincia tardi, con la frase «ha letture solo dalle 12:00» sotto il suo nome (mai un numero con il 100 %)',
    letto&&!!A&&/^non calcolabile/.test(A.G.numero)&&/ha letture solo dalle 12:00/.test(A.G.nota),JSON.stringify(A));
  t('23.10 O-4 i due sottocontatori che coprono tutto il giorno hanno il loro numero (2.88 e 5.76 kWh, senza quota, perche\' il bilancio non si calcola)',
    !!A&&/2[.’]88/.test(A.S1.numero)&&/5[.’]76/.test(A.S2.numero)&&!/non calcolabile/.test(A.S1.numero)&&!/non calcolabile/.test(A.S2.numero),JSON.stringify(A));
  t('23.10 O-4 il resto e\' «non calcolabile» con la causa (il principale in ritardo) e NON e\' calcolato dai dati parziali: nessun numero, nessuno zero',
    !!A&&!!A.resto&&/non calcolabile/.test(A.resto.numero)&&!/\d/.test(A.resto.numero.replace(/non calcolabile/,''))&&/^Non calcolabile: /.test(A.resto.nota)&&/G/.test(A.resto.nota)&&/12:00/.test(A.resto.nota),JSON.stringify(A));
  await page.screenshot({path:SHOTS+'/14b_principale_in_ritardo.png',fullPage:true});
}

/* ================= 4b · 23.10 punto 5: names like __proto__, constructor, toString are just names of zones; «Senza zona» is the group without a zone ================= */
{
  const c=JSON.parse(readFileSync(CFG,'utf8'));const Z={G:'__proto__',S1:'__proto__',CO2:'Atrio',POT:'constructor',ALTRO:'toString',S2:''};
  for(const s of c.sensori){if(Object.prototype.hasOwnProperty.call(Z,s.codice)){if(Z[s.codice])s.zona=Z[s.codice];else delete s.zona;}}
  writeFileSync(CFG+'.tmp',JSON.stringify(c,null,2));renameSync(CFG+'.tmp',CFG);
  let letta=false;for(let i=0;i<150&&!letta;i++){const st=await stato();letta=!!st&&st.sensori.some(x=>x.codice==='CO2'&&x.zona==='Atrio')&&st.sensori.some(x=>x.codice==='G'&&x.zona==='__proto__');if(!letta)await wait(200);}
  t('il file con zone «__proto__», «constructor», «toString» e\' riletto a caldo, senza errori',letta);
  await page.setViewport({width:1200,height:1000});
  await page.focus('#b-letture');await page.keyboard.press('Enter');
  await finoA(()=>!document.getElementById('vista-letture').hidden&&document.querySelectorAll('#tabella tbody tr').length===14);
  await page.focus('#raggruppa-letture');await page.keyboard.press('Space');
  const titoli=()=>Q(()=>[...document.querySelectorAll('#tabella th.zona-titolo')].map(th=>({nome:th.querySelector('.zona-nome').textContent,riga:th.querySelector('.zona-riepilogo').textContent})));
  t('23.10 5 «Adesso» raggruppato: otto gruppi, uno per nome (le tre parole speciali sono nomi come gli altri) e «Senza zona» per ultimo, una volta sola',await finoA(()=>document.querySelectorAll('#tabella th.zona-titolo').length===8),JSON.stringify(await titoli()));
  const T0=await titoli();
  t('23.10 5 i nomi sono quelli scritti e ogni gruppo ha i suoi sensori: «__proto__» 2 (G, S1), «Atrio» 1, «constructor» 1, «toString» 1, «Senza zona» 2 (S2, ACQUA)',
    JSON.stringify(T0.map(x=>x.nome).slice().sort())===JSON.stringify(['Atrio','Centrale tecnica (finta)','Sala riunioni (finta)','Senza zona','Uffici (finti)','__proto__','constructor','toString'].sort())
    &&T0[T0.length-1].nome==='Senza zona'&&T0.filter(x=>x.nome==='Senza zona').length===1&&T0.find(x=>x.nome==='__proto__').riga.startsWith('2 sensori:')&&T0.find(x=>x.nome==='Atrio').riga.startsWith('1 sensore:')
    &&T0.find(x=>x.nome==='constructor').riga.startsWith('1 sensore:')&&T0.find(x=>x.nome==='toString').riga.startsWith('1 sensore:')&&T0[T0.length-1].riga.startsWith('2 sensori:'),JSON.stringify(T0));
  await page.screenshot({path:SHOTS+'/15_zone_nomi_speciali.png',fullPage:true});
  await page.focus('#b-grafici');await page.keyboard.press('Enter');
  t('23.10 5 «Grafici» raggruppato: otto titoli di zona, i riepiloghi sono quelli di ogni gruppo (nessuno ne sovrascrive un altro)',await finoA(()=>!document.getElementById('vista-grafici').hidden&&document.querySelectorAll('#grafici-griglia .zona-testata').length===8&&document.querySelectorAll('.tessera svg.tessera-svg').length>=7));
  const riepG=()=>Q(()=>[...document.querySelectorAll('#grafici-griglia .zona-testata')].map(d=>d.querySelector('h3').textContent+' = '+d.querySelector('.zona-riepilogo').textContent).join(' | '));
  const R0=await riepG();
  const dd=await Q(()=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p?p.getAttribute('d'):'';});
  await finoA(x=>{const p=document.querySelector('.tessera[data-codice="PROVA-CO2"] path.serie');return p&&p.getAttribute('d')!==x;},null,dd);   // an update of the tiles went by
  const R1=await riepG();
  const per=Object.fromEntries(R1.split(' | ').map(x=>x.split(' = ')).map(([n,r])=>[n,r.split(':')[0]]));
  t('23.10 5 dopo un aggiornamento i riepiloghi restano quelli del loro gruppo: «__proto__» 2 sensori, «Senza zona» 2 sensori, «Atrio» 1 sensore',per['__proto__']==='2 sensori'&&per['Senza zona']==='2 sensori'&&per['Atrio']==='1 sensore'&&per['constructor']==='1 sensore'&&per['toString']==='1 sensore',R0+' >>> '+R1);
  await page.focus('#raggruppa-grafici');await page.keyboard.press('Space');   // off again
  await finoA(()=>document.querySelectorAll('#grafici-griglia .zona-testata').length===0);
}

/* ================= 5 · the whole run ================= */
t('la politica dei contenuti e\' quella di sempre, carattere per carattere',csp===CSP,csp);
t('nessuna richiesta fuori da questo computer',reqsHost.length>0&&reqsHost.every(h=>h==='localhost:'+PORT),[...new Set(reqsHost)].join(','));
t('nessuna finestra di conferma del browser',dialogs===0,dialogs);
t('nessun errore nella console del browser in tutta la prova',consoleErr.length===0,consoleErr.slice(0,5).join(' || '));
await page.close();
await browser.close();browser=null;
await stopProg();
t('nessuna eccezione non gestita nel registro del programma',!/Unhandled exception|fail: |Exception:|   at Swiss/.test(log),log.split('\n').filter(l=>/Unhandled|fail:|Exception:/.test(l)).slice(0,5).join(' || '));
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
process.exit(fails?1:0);
