// v0.4.42 · «Misure contro modello: il verdetto» (docs/designs/analisi-telemetria.md, sezione 24) in un browser vero (Chrome senza schermo, puppeteer-core).
// Che cosa guarda:
//   24.6  la vista «Misure contro modello» su uno schermo largo: aperta da tastiera dalla riga delle viste; verdetto grande con forma e parola («Coerente», cerchio pieno)
//         sull'archivio costruito di tre mesi (l'esempio E di 24.8: NMBE 0.0 %, CV(RMSE) 8.4 %); le due misure contro i limiti; il grafico dei mesi (misurato pieno,
//         modello a tratti corti «3 4», legenda, «Famiglia: raffronto»); la tabella dei mesi e dei giorni; il CSV scaricabile; gli indizi; i limiti;
//         i periodi «Anno civile scorso» (non calcolabile, cerchio vuoto), «Personalizzato» (giorni, provvisorio) e il secondo modello («Da rivedere», indizio ×1000);
//         tutto da tastiera (Tab e Invio), il fuoco resta sul pulsante scelto;
//   24.6  a 390 px: niente esce dallo schermo, le tabelle sono schede, il grafico sta nello schermo; nel tema scuro la parola del verdetto ha contrasto >= 4.5:1;
//   24.7  con i sensori finti (v4, correzioni dopo l'audit): «Modello di prova (finto)» fra i modelli, l'avviso DATI INVENTATI, il verdetto sui giorni calcolabile subito (21 giorni di
//         passato) e la nota dei sensori finti;
//   SP-2  i periodi e i pulsanti rapidi sono in giorni SVIZZERI (Europe/Zurich) qualunque sia il fuso del computer: la pagina aperta con il fuso America/New_York e Asia/Tokyo,
//         con un orologio fissato in tre istanti (vicino a mezzanotte svizzera, di pomeriggio, a cavallo del cambio dell'ora), chiede le mezzanotti svizzere calcolate qui in un altro modo.
//   Le prove NON dipendono dalla data di oggi: l'archivio e' di date fisse (01.01–31.03.2026) e si guarda con il periodo «Personalizzato»; i pulsanti legati a oggi si confrontano
//   con la risposta del programma per lo stesso periodo.
//   Console pulita; nessuna richiesta fuori da questo computer; CSP di sempre; nessuna finestra del browser.
// Fa tutto da sola: cartella nuova, il Raccoglitore sulla porta 18766 con RACCOGLITORE_SENZA_BROWSER=1, Chrome. Nessun broker. Non usa le porte vietate.
// Si aspetta sempre una CONDIZIONE (con un limite largo), mai un tempo fisso. Le pagine vengono chiuse PRIMA di fermare il programma.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_verdetto_v0442.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0442), SWISSFM_WORK (default /tmp/racc0442_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,writeFileSync} from 'node:fs';
import {spawn,spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0442',WORK=process.env.SWISSFM_WORK||'/tmp/racc0442_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,URL_='http://localhost:'+PORT+'/';
const CSP="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'";
mkdirSync(SHOTS,{recursive:true});
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data/modelli',{recursive:true});
const DATA=WORK+'/data',CFG=DATA+'/sensori.json',DB=DATA+'/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,1200):''));}};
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

/* ---------- data: the archive of tools/test_verdetto_v0442.py (example E of 24.8) ---------- */
function modello(file,unit,perMonth){
  let s='Date/Time,Electricity:Facility ['+unit+'](Hourly)\n';
  for(let d=new Date(Date.UTC(2001,0,1));d.getUTCFullYear()===2001;d=new Date(d.getTime()+86400000))
    for(let h=0;h<24;h++)s+=' '+String(d.getUTCMonth()+1).padStart(2,'0')+'/'+String(d.getUTCDate()).padStart(2,'0')+'  '+String(h+1).padStart(2,'0')+':00:00,'+perMonth(d.getUTCMonth()+1)+'\n';
  writeFileSync(DATA+'/modelli/'+file,s);
}
modello('eplusout.csv','Wh',m=>({1:'900',2:'1000',3:'1100'})[m]||'1000');
modello('mille.csv','kWh',m=>({1:'0.0009',2:'0.001',3:'0.0011'})[m]||'0.001');
writeFileSync(CFG,JSON.stringify({ascolto:{indirizzo:'localhost',porta:PORT},sensori:[{codice:'CNT',nome:'Contatore generale',indirizzo:'vero/cnt',valore:'v',unita:'kWh',tipo:'CUMULATIVE',intervallo_minimo_secondi:1,intervallo_atteso_secondi:900}],
  modelli:[{codice:'M-EP',nome:'Edificio (EnergyPlus)',file:'modelli/eplusout.csv',colonna:'Electricity:Facility',ora_del_modello:'solare',sensori:['CNT']},
           {codice:'M-MILLE',nome:'Edificio (unità sbagliata)',file:'modelli/mille.csv',colonna:'Electricity:Facility',ora_del_modello:'solare',sensori:['CNT']}]},null,2));
startProg();
if(!await su()){console.log('FAIL il programma non parte\n'+log);await fine(1);}
await stopProg();
{
  const py=`
import sqlite3,sys,datetime
UTC=datetime.timezone.utc
t=datetime.datetime(2025,12,31,23,tzinfo=UTC);end=datetime.datetime(2026,3,31,22,tzinfo=UTC);v=1000000;rows=[]
while t<=end:
    s=t.strftime("%Y-%m-%dT%H:%M:%SZ");rows.append(("CNT","vero/cnt","v",s,v,"VALID",s,"","SENSORE"));t+=datetime.timedelta(minutes=15);v+=250
c=sqlite3.connect(sys.argv[1],timeout=60)
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",rows)
c.commit();print(c.execute("SELECT COUNT(*) FROM letture").fetchone()[0]);c.close()`;
  const r=spawnSync('python3',['-c',py,DB],{encoding:'utf8'});
  t('archivio costruito: 8\'637 letture valide del contatore (01.01 – 31.03.2026)',r.status===0&&r.stdout.trim()==='8637',r.stdout+r.stderr);
}
startProg();
if(!await su()){console.log('FAIL il programma non riparte\n'+log);await fine(1);}
browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const consoleErr=[];let dialogs=0;const reqsHost=[];let csp=null;
const page=await browser.newPage();
await page.emulateTimezone('Europe/Zurich');
page.on('console',m=>{if(m.type()==='error')consoleErr.push(m.text());});
page.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
page.on('dialog',async d=>{dialogs++;await d.dismiss();});
page.on('request',r=>{const u=new URL(r.url());if(u.protocol!=='data:')reqsHost.push(u.host);});
page.on('response',r=>{if(new URL(r.url()).pathname==='/')csp=r.headers()['content-security-policy'];});
const Q=(f,...a)=>page.evaluate(f,...a);
const finoA=(f,...a)=>page.waitForFunction(f,{timeout:LUNGO,polling:200},...a).then(()=>true,()=>false);
async function tabFino(sel,max){let n=0;while(n<max){await page.keyboard.press('Tab');n++;if(await Q(s=>document.activeElement&&document.activeElement.matches(s),sel))return n;}return -1;}
const esito=()=>Q(()=>{const b=document.querySelector('#verdetto-corpo .verdetto-esito');return b?{esito:b.getAttribute('data-esito'),parola:b.querySelector('.verdetto-parola').textContent,forma:(b.querySelector('svg.forma')||{getAttribute:()=>null}).getAttribute('data-forma'),
  frase:(document.querySelector('#verdetto-corpo .verdetto-frase')||{}).textContent}:null;});
// the page clears its status line before every action and waits for a new «Aggiornato alle…» (never the same text twice in the same minute)
const azzera=async()=>{await Q(()=>{document.getElementById('verdetto-stato').textContent='';});return '';};
const dopo=async()=>finoA(()=>document.getElementById('verdetto-stato').textContent.startsWith('Aggiornato alle'));
const fisso=async(dal,al)=>{   // «Personalizzato» on fixed days
  await page.click('button[data-intervallo="libero"]');
  await finoA(()=>!document.getElementById('verdetto-libero').hidden);
  await Q((x,y)=>{document.getElementById('verdetto-dal').value=x;document.getElementById('verdetto-al').value=y;},dal,al);
  await azzera();await page.click('#verdetto-calcola');
  return dopo();
};
// Swiss days worked out HERE in another way than the page: the midnight is searched among the UTC hours around the civil date
const FMTZ=new Intl.DateTimeFormat('en-CA',{timeZone:'Europe/Zurich',year:'numeric',month:'2-digit',day:'2-digit',hour:'2-digit',minute:'2-digit',second:'2-digit',hourCycle:'h23'});
const parti=ms=>{const o={};for(const p of FMTZ.formatToParts(new Date(ms)))if(p.type!=='literal')o[p.type]=+p.value;return o;};
function mezzanotteZ(y,m0,d){
  const base=Date.UTC(y,m0,d),w=new Date(base),Y=w.getUTCFullYear(),M=w.getUTCMonth()+1,D=w.getUTCDate();
  for(let h=-14;h<=14;h++){const ms=base+h*3600000,x=parti(ms);if(x.year===Y&&x.month===M&&x.day===D&&x.hour===0&&x.minute===0&&x.second===0)return ms;}
  throw new Error('nessuna mezzanotte svizzera per '+Y+'-'+M+'-'+D);
}
const isoZ=ms=>new Date(ms).toISOString().replace(/\.\d{3}Z$/,'Z');
const gg=ms=>{const x=parti(ms);return String(x.day).padStart(2,'0')+'.'+String(x.month).padStart(2,'0')+'.'+x.year;};
function periodiAttesi(nowMs){
  const n=parti(nowMs);
  return {'30g':[mezzanotteZ(n.year,n.month-1,n.day-29),mezzanotteZ(n.year,n.month-1,n.day+1)],'12m':[mezzanotteZ(n.year,n.month-1-11,1),mezzanotteZ(n.year,n.month-1,n.day+1)],'anno':[mezzanotteZ(n.year-1,0,1),mezzanotteZ(n.year,0,1)]};
}

/* ================= 1 · wide screen, keyboard ================= */
await page.setViewport({width:1280,height:900});
await page.goto(URL_,{waitUntil:'networkidle0'});
t('la riga delle viste ha sette viste, «Misure contro modello» dopo «Misurato e previsto»',await Q(()=>[...document.querySelectorAll('nav.viste button.vista')].map(b=>b.id).join(','))==='b-letture,b-grafici,b-analisi,b-escluse,b-confronto,b-verdetto,b-impostazioni');
await page.focus('#b-confronto');
await page.keyboard.press('Tab');
t('da tastiera: Tab da «Misurato e previsto» arriva a «Misure contro modello»',await Q(()=>document.activeElement.id)==='b-verdetto');
await page.keyboard.press('Enter');
t('Invio apre la vista; titolo della scheda e indirizzo #verdetto',await finoA(()=>!document.getElementById('vista-verdetto').hidden&&document.getElementById('b-verdetto').getAttribute('aria-pressed')==='true'&&location.hash==='#verdetto'&&document.title.startsWith('Misure contro modello')));
t('il verdetto arriva (Ultimi 12 mesi, il periodo d\'apertura)',await finoA(()=>!!document.querySelector('#verdetto-corpo .verdetto-esito')&&document.getElementById('verdetto-stato').textContent.startsWith('Aggiornato alle')));
// the presets tied to TODAY are checked against the program's own answer for the same period (never against a fixed verdict: the archive is of fixed dates, today moves)
{
  const atteso=periodiAttesi(Date.now());
  const url=await Q(()=>performance.getEntriesByType('resource').map(r=>r.name).filter(n=>n.includes('/pagina/verdetto?')&&!n.includes('formato=')).pop());
  const u=new URL(url);
  const j=await Q(async x=>(await fetch(x)).json(),url);
  const mostrato=await esito();
  t('«Ultimi 12 mesi» (all\'apertura): il periodo e\' quello svizzero di oggi, e il verdetto mostrato e\' quello del programma per lo stesso periodo',u.searchParams.get('da')===isoZ(atteso['12m'][0])&&u.searchParams.get('a')===isoZ(atteso['12m'][1])&&mostrato.esito===j.esito&&mostrato.parola.toLowerCase()===j.parola,url+' '+JSON.stringify(mostrato)+' '+j.esito);
}
// from here on the FIXED days of the archive: «Personalizzato» 01.01 – 30.04.2026 (January – March have data, April none)
await fisso('2026-01-01','2026-04-30');
let e1=await esito();
t('24.6 verdetto grande con forma e parola: «Coerente», cerchio pieno; la frase dei mesi (NMBE 0.0 %, CV(RMSE) 10.3 %: «verdetto v2», divisore n−1; con v1 era 8.4 %)',e1&&e1.esito==='COERENTE'&&e1.parola==='Coerente'&&e1.forma==='fatto'&&e1.frase.includes('NMBE 0.0 %, CV(RMSE) 10.3 %')&&e1.frase.includes('3 mesi contati'),JSON.stringify(e1));
t('la parola del verdetto e\' grande (almeno 1.6 volte il testo)',await Q(()=>parseFloat(getComputedStyle(document.querySelector('.verdetto-parola')).fontSize)>=1.6*parseFloat(getComputedStyle(document.body).fontSize)));
const met=await Q(()=>[...document.querySelectorAll('#verdetto-corpo table')][0].innerText);
t('le due misure contro i limiti: mesi 3 (ne servono 3) +0.0 / 10.3 % (v2: 8.4 % con v1), giorni con «limiti provvisori»',/Totali mensili\t3 \(ne servono 3\)\t0\.0 % \(limite ±5 %\)\t10\.3 % \(limite 15 %\)\tcoerente/.test(met)&&/Totali giornalieri \(limiti provvisori\)\t90 \(ne servono 14\)/.test(met)&&met.includes('8.3 % (limite 30 %)'),met);
const gr=await Q(()=>{const s=document.querySelector('.verdetto-grafico svg.verdetto-svg');if(!s)return null;const m=s.querySelector('path.modello'),v=s.querySelector('path.serie');
  return {modello:m&&m.getAttribute('stroke-dasharray'),serie:v&&!v.getAttribute('stroke-dasharray'),passiM:m?(m.getAttribute('d').match(/H/g)||[]).length:0,passiV:v?(v.getAttribute('d').match(/H/g)||[]).length:0,
    nome:s.getAttribute('aria-label'),ruolo:s.getAttribute('role'),leg:(document.querySelector('.verdetto-grafico .tessera-legenda')||{}).textContent};});
t('24.6 grafico dei mesi: modello a tratti corti «3 4», misurato pieno, un gradino per ogni mese contato (3 di 4), nome per chi non vede, legenda con «Famiglia: raffronto»',
  gr&&gr.modello==='3 4'&&gr.serie&&gr.passiM===3&&gr.passiV===3&&gr.ruolo==='img'&&gr.nome.startsWith('Totali mensili contati: 3 su 4.')&&gr.leg.includes('Previsto dal modello (anno tipo)')&&gr.leg.includes('Famiglia: raffronto'),JSON.stringify(gr));
const tab=await Q(()=>{const t=[...document.querySelectorAll('#verdetto-corpo table')][2];return {righe:t.tBodies[0].rows.length,prima:t.tBodies[0].rows[0].innerText,quarta:t.tBodies[0].rows[3].innerText,schede:t.classList.contains('schede')};});
t('tabella dei mesi: 4 righe; gennaio 744.000 / 669.600 / +74.400 kWh, sì; aprile «no» con il motivo',tab.righe===4&&tab.schede&&tab.prima.startsWith('01.2026\t744.000 kWh\t669.600 kWh\t+74.400 kWh\tsì\t31 giorni su 31')&&/^04\.2026\t—\t—\t—\tno\tgiorni contati: 0 su 30, meno della metà/.test(tab.quarta),JSON.stringify(tab));
// v0.4.43.1 (MAT431-019) the coverage table: what the program calculated (the page calculates nothing), with the version of the method
const cop=await Q(()=>{const t=[...document.querySelectorAll('#verdetto-corpo table')][1];return t?t.innerText:'';});
t('MAT431-019 la tabella «Copertura dei dati»: ore, copertura complessiva con la soglia DA CONFERMARE, giorni e mesi contati, buchi, osservazioni utili, versione «verdetto v2»',/Ore del periodo \(teoriche\)\t2.879/.test(cop)&&/Ore comparabili[^\n]*\t2.159/.test(cop)&&/Copertura oraria complessiva\t75\.0 % \(soglia 50 %, DA CONFERMARE DAL PROPRIETARIO: raggiunta\)/.test(cop)&&/Giorni contati\t90 su 120/.test(cop)&&/Mesi contati\t3 su 4/.test(cop)&&/Buchi[^\n]*\t1, il più lungo 720 ore/.test(cop)&&/Osservazioni utili\t2.159/.test(cop)&&/Versione del metodo\tverdetto v2/.test(cop),cop);
const csvHref=await Q(()=>{const a=document.querySelector('.verdetto-scarica a');return a?a.getAttribute('href'):null;});
const csv=await Q(async h=>{const r=await fetch(h);return {s:r.status,ct:r.headers.get('content-type'),txt:await r.text()};},csvHref);
t('«Scarica la tabella (CSV)»: la stessa rotta con formato=csv, 200 text/csv, la riga di gennaio grezza',csvHref&&csvHref.startsWith('/pagina/verdetto?modello=M-EP&')&&csvHref.endsWith('&formato=csv')&&csv.s===200&&csv.ct.startsWith('text/csv')&&csv.txt.includes('\nmese;2026-01;2025-12-31T23:00:00Z;2026-01-31T23:00:00Z;31;31;si;744;669.6;74.4;\n'),csvHref+' '+csv.s);
t('indizi: nessuno, detto in parole; limiti con «PROVVISORIA» e gli arrotondamenti',await Q(()=>document.querySelector('.verdetto-indizi').textContent.includes('Nessun indizio')&&document.querySelector('.verdetto-limiti').textContent.includes('PROVVISORIA')&&document.querySelector('.verdetto-limiti').textContent.includes('un decimale')));
await page.screenshot({path:SHOTS+'/01_verdetto_largo.png',fullPage:true});

// «Anno civile scorso» from the keyboard (today-based: its verdict is the program's own for that period); the focus stays on the button
let n=await tabFino('button[data-intervallo="anno"]',40);
let prima=await azzera();
await page.keyboard.press('Enter');
await dopo();
{
  const atteso=periodiAttesi(Date.now());
  const url=await Q(()=>performance.getEntriesByType('resource').map(r=>r.name).filter(n=>n.includes('/pagina/verdetto?')&&!n.includes('formato=')).pop());
  const u=new URL(url),j=await Q(async x=>(await fetch(x)).json(),url);e1=await esito();
  t('da tastiera «Anno civile scorso»: il periodo e\' l\'anno svizzero scorso, il verdetto mostrato e\' quello del programma; il fuoco resta sul pulsante, che e\' premuto',n>0&&u.searchParams.get('da')===isoZ(atteso['anno'][0])&&u.searchParams.get('a')===isoZ(atteso['anno'][1])&&e1.esito===j.esito
    &&await Q(()=>document.activeElement.getAttribute('data-intervallo')==='anno'&&document.activeElement.getAttribute('aria-pressed')==='true'),JSON.stringify(e1)+' '+j.esito+' tab '+n);
}
// «Personalizzato»: the fields appear, the focus goes to «Dal»
await page.keyboard.press('Tab');await page.keyboard.press('Enter');
t('«Personalizzato» mostra «Dal» e «Al» e porta il fuoco su «Dal»',await finoA(()=>!document.getElementById('verdetto-libero').hidden&&document.activeElement.id==='verdetto-dal'));
// a year with no data (2025): «non calcolabile», empty circle, the two reasons
await fisso('2025-01-01','2025-12-31');
e1=await esito();
t('un anno senza dati (2025): «Non calcolabile», cerchio vuoto, i due motivi',e1.esito==='NON_CALCOLABILE'&&e1.parola==='Non calcolabile'&&e1.forma==='da-fare'&&e1.frase.startsWith('Non calcolabile: la copertura oraria complessiva è 0.0 % (0 ore con un')&&e1.frase.includes('Mesi: servono almeno 3 mesi contati: ne contano 0.'),JSON.stringify(e1));
t('senza mesi contati il grafico lo dice in parole (nessun disegno vuoto)',await Q(()=>!document.querySelector('.verdetto-grafico svg')&&document.querySelector('.verdetto-grafico').textContent.includes('Nessun giorno contato')));
// 01.01 – 20.01.2026 → days, provisional (January: NMBE +10.0 %, CV 10.0 %: the limit is inside); typed in the fields, «Calcola» pressed from the keyboard
await Q(()=>{document.getElementById('verdetto-dal').value='2026-01-01';document.getElementById('verdetto-al').value='2026-01-20';});
await page.focus('#verdetto-calcola');prima=await azzera();await page.keyboard.press('Enter');await dopo();
e1=await esito();
t('dal 01.01 al 20.01.2026 (gennaio conta: 20 giorni su 31, ma e\' un mese solo): giudizio sui giorni, provvisorio: «Coerente» con NMBE +10.0 % (il limite e\' dentro)',e1.esito==='COERENTE'&&e1.frase.startsWith('I mesi non bastano (servono almeno 3 mesi contati: ne conta 1.): il giudizio è sui giorni ed è provvisorio.')&&e1.frase.includes('NMBE +10.0 %, CV(RMSE) 10.3 %')&&e1.frase.includes('Limiti provvisori'),JSON.stringify(e1));
t('il periodo e\' scritto in giorni: «dal 01.01.2026 al 20.01.2026»; il grafico e\' dei giorni',await Q(()=>document.getElementById('verdetto-periodo').textContent.startsWith('Periodo: dal 01.01.2026 al 20.01.2026')&&document.querySelector('.verdetto-grafico svg').getAttribute('aria-label').startsWith('Totali giornalieri contati: 20 su 20.')));
// the second model: «Da rivedere» with the hint ×1000
await fisso('2026-01-01','2026-04-30');
await page.focus('button[data-verdetto-modello="M-MILLE"]');prima=await azzera();await page.keyboard.press('Enter');await dopo();
e1=await esito();
t('secondo modello: «Da rivedere», triangolo; l\'indizio «×1000» nella lista degli indizi',e1.esito==='DA_RIVEDERE'&&e1.parola==='Da rivedere'&&e1.forma==='avviso'&&await Q(()=>{const li=document.querySelector('.verdetto-indizi li[data-indizio="UNITA"]');return !!li&&li.textContent.includes('×1000');})
  &&await Q(()=>document.activeElement.getAttribute('data-verdetto-modello')==='M-MILLE'&&document.activeElement.getAttribute('aria-pressed')==='true'),JSON.stringify(e1));
await page.screenshot({path:SHOTS+'/02_da_rivedere_largo.png',fullPage:true});
await azzera();await page.click('button[data-verdetto-modello="M-EP"]');await dopo();

/* ================= 2 · 390 px and the dark scheme ================= */
await page.setViewport({width:390,height:844});
await fisso('2026-01-01','2026-04-30');
const tel=await Q(()=>{const tb=[...document.querySelectorAll('#verdetto-corpo table')][2],td=tb.tBodies[0].rows[0].cells[1],s=document.querySelector('.verdetto-grafico svg').getBoundingClientRect();
  return {larga:document.documentElement.scrollWidth,schede:getComputedStyle(td).display,testa:getComputedStyle(tb.tHead).position,etichetta:getComputedStyle(td,'::before').content,grafico:s.right,
    bottoni:[...document.querySelectorAll('#verdetto-periodi button')].every(b=>b.getBoundingClientRect().height>=44)};});
t('24.6 a 390 px nulla esce dallo schermo, le tabelle sono schede con il nome della colonna, il grafico sta nello schermo, bersagli di 44 px',tel.larga<=390&&tel.schede==='flex'&&tel.testa==='absolute'&&tel.etichetta==='"Misurato"'&&tel.grafico<=390&&tel.bottoni,JSON.stringify(tel));
await page.screenshot({path:SHOTS+'/03_verdetto_390.png',fullPage:true});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);
const scuro=await Q(()=>{function rgb(c){const m=c.match(/\d+(\.\d+)?/g).map(Number);return m.slice(0,3);}function L(c){const a=rgb(c).map(v=>{v/=255;return v<=0.03928?v/12.92:Math.pow((v+0.055)/1.055,2.4);});return 0.2126*a[0]+0.7152*a[1]+0.0722*a[2];}
  const fg=getComputedStyle(document.querySelector('.verdetto-parola')).color,bg=getComputedStyle(document.querySelector('#verdetto-corpo .blocco')).backgroundColor,body=getComputedStyle(document.body).backgroundColor;
  const a=L(fg),b=L(bg);return {fg,bg,body,c:(Math.max(a,b)+0.05)/(Math.min(a,b)+0.05),scuro:L(body)<0.05};});
t('24.6 tema scuro: sfondo scuro, la parola del verdetto con contrasto almeno 4.5:1',scuro.scuro&&scuro.c>=4.5,JSON.stringify(scuro));
await page.screenshot({path:SHOTS+'/04_verdetto_390_scuro.png',fullPage:true});
await page.setViewport({width:1280,height:900});
await page.screenshot({path:SHOTS+'/05_verdetto_largo_scuro.png',fullPage:true});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);

/* ================= 3b · SP-2: the periods are Swiss days whatever the time zone of the computer ================= */
{
  const X1=Date.UTC(2026,11,5,23,30),X2=Date.UTC(2026,11,6,16,0),X3=Date.UTC(2026,10,10,12,0);   // 06.12 00:30 Swiss (New York still on 05.12) · 06.12 17:00 Swiss (Tokyo already on 07.12) · 10.11 13:00 Swiss (30 days back span the end of summer time)
  let prove=0,errs=[];
  for(const tz of ['Europe/Zurich','America/New_York','Asia/Tokyo'])for(const [nome,X] of [['23:30Z',X1],['16:00Z',X2],['10.11',X3]]){
    const pg=await browser.newPage();
    try{
      await pg.emulateTimezone(tz);await pg.setViewport({width:1280,height:900});
      pg.on('pageerror',e=>errs.push(tz+': '+e.message));pg.on('console',m=>{if(m.type()==='error')errs.push(tz+': '+m.text());});
      await pg.evaluateOnNewDocument(fixed=>{const R=Date,t0=R.now();class F extends R{constructor(...a){if(a.length)super(...a);else super(fixed+(R.now()-t0));}static now(){return fixed+(R.now()-t0);}}window.Date=F;},X);
      const urls=[];pg.on('request',r=>{const u=new URL(r.url());if(u.pathname==='/pagina/verdetto'&&!u.searchParams.has('formato'))urls.push(u);});
      const pq=(f,...a)=>pg.evaluate(f,...a);
      const nuova=async(azione)=>{const n0=urls.length;await azione();for(let i=0;i<200&&urls.length===n0;i++)await wait(100);await wait(200);return urls[urls.length-1];};
      await pg.goto(URL_+'#verdetto',{waitUntil:'networkidle0'});
      await pg.waitForFunction(()=>!!document.querySelector('button[data-verdetto-modello]'),{timeout:LUNGO});
      const att=periodiAttesi(X);
      const chiede=u=>u?[u.searchParams.get('da'),u.searchParams.get('a')].join(' → '):'(nessuna richiesta)';
      const vuole=k=>isoZ(att[k][0])+' → '+isoZ(att[k][1]);
      const testo=()=>pq(()=>document.getElementById('verdetto-periodo').textContent);
      // the opening period (12 months)
      let u=urls[urls.length-1];
      t('SP-2 '+tz+' / '+nome+': all\'apertura «Ultimi 12 mesi» chiede le mezzanotti svizzere ('+vuole('12m')+')',chiede(u)===vuole('12m'),chiede(u));
      for(const k of ['30g','anno','12m']){
        u=await nuova(()=>pg.click('button[data-intervallo="'+k+'"]'));
        const tx=await testo();
        t('SP-2 '+tz+' / '+nome+': «'+k+'» chiede '+vuole(k)+' e scrive «dal '+gg(att[k][0])+' al '+gg(att[k][1]-1)+'»',chiede(u)===vuole(k)&&tx.startsWith('Periodo: dal '+gg(att[k][0])+' al '+gg(att[k][1]-1)+' (giorni interi, ora svizzera'),chiede(u)+' | '+tx);
      }
      // custom days: the midnight of Swiss days, also across a change of the clock (25.10.2026 has 25 hours)
      await pg.click('button[data-intervallo="libero"]');
      await pq(()=>{document.getElementById('verdetto-dal').value='2026-10-24';document.getElementById('verdetto-al').value='2026-10-25';});
      u=await nuova(()=>pg.click('#verdetto-calcola'));
      const e0=mezzanotteZ(2026,9,24),e1=mezzanotteZ(2026,9,26);
      t('SP-2 '+tz+' / '+nome+': «Personalizzato» 24.10–25.10.2026 chiede '+isoZ(e0)+' → '+isoZ(e1)+' (49 ore: il 25.10 ha 25 ore)',chiede(u)===isoZ(e0)+' → '+isoZ(e1)&&(e1-e0)/3600000===49,chiede(u)+' '+((e1-e0)/3600000));
      // the dates proposed in the fields when «Personalizzato» is opened for the first time are the Swiss ones too
      const pg2=await browser.newPage();
      try{
        await pg2.emulateTimezone(tz);await pg2.evaluateOnNewDocument(fixed=>{const R=Date,t0=R.now();class F extends R{constructor(...a){if(a.length)super(...a);else super(fixed+(R.now()-t0));}static now(){return fixed+(R.now()-t0);}}window.Date=F;},X);
        await pg2.goto(URL_+'#verdetto',{waitUntil:'networkidle0'});await pg2.waitForFunction(()=>!!document.querySelector('button[data-verdetto-modello]'),{timeout:LUNGO});
        await pg2.click('button[data-intervallo="libero"]');
        const campi=await pg2.evaluate(()=>[document.getElementById('verdetto-dal').value,document.getElementById('verdetto-al').value]);
        const n=parti(X),ie=mezzanotteZ(n.year,n.month-1,n.day-29),oggi=String(n.year)+'-'+String(n.month).padStart(2,'0')+'-'+String(n.day).padStart(2,'0'),dal=parti(ie);
        t('SP-2 '+tz+' / '+nome+': i giorni proposti in «Personalizzato» sono svizzeri ('+dal.year+'-'+String(dal.month).padStart(2,'0')+'-'+String(dal.day).padStart(2,'0')+' … '+oggi+')',campi[1]===oggi&&campi[0]===dal.year+'-'+String(dal.month).padStart(2,'0')+'-'+String(dal.day).padStart(2,'0'),campi.join(' … '));
      }finally{await pg2.close();}
      prove++;
    }finally{await pg.close();}
  }
  t('SP-2 nove pagine (tre fusi × tre istanti) provate, nessun errore nella console',prove===9&&errs.length===0,errs.slice(0,3).join(' || '));
}

/* ================= 3 · 24.7 the invented sensors ================= */
const avvio=await Q(async()=>{const c=await (await fetch('/pagina/configurazione')).json();const r=await fetch('/pagina/configurazione/sensori-finti/avvia',{method:'POST',headers:{'Content-Type':'application/json','X-Gettone':c.gettone},body:'{}'});return r.status;});
t('sensori finti avviati dalla pagina',avvio===200,avvio);
await page.focus('#b-letture');await page.keyboard.press('Enter');
await finoA(()=>!document.getElementById('banner-finti').hidden);
await page.focus('#b-verdetto');await page.keyboard.press('Enter');
t('riaprendo la vista, «Modello di prova (finto)» e\' fra i modelli e l\'avviso DATI INVENTATI e\' in alto',await finoA(()=>!!document.querySelector('button[data-verdetto-modello="PROVA-MODELLO"]')&&!document.getElementById('banner-finti').hidden&&document.getElementById('banner-finti-testo').textContent.startsWith('DATI INVENTATI')));
await dopo();
await azzera();await page.click('button[data-intervallo="30g"]');await dopo();   // the last 30 days: they hold the invented past of 21 days
prima=await azzera();
await page.focus('button[data-verdetto-modello="PROVA-MODELLO"]');await page.keyboard.press('Enter');await dopo();
e1=await esito();
t('24.7 il modello finto (v4): il verdetto sui giorni e\' calcolabile subito ed e\' provvisorio («Coerente» o «Da rivedere», mai «Non calcolabile»), con la nota dei sensori finti',(e1.esito==='COERENTE'||e1.esito==='DA_RIVEDERE')&&e1.frase.includes('il giudizio è sui giorni ed è provvisorio.')&&!e1.frase.includes('servono almeno 14 giorni')
  &&await Q(()=>(document.querySelector('#verdetto-corpo .nota-finti')||{textContent:''}).textContent.startsWith('Sensori finti: l\'archivio inventato contiene gli ultimi 21 giorni')),JSON.stringify(e1));
{
  const j=await Q(async()=>{const u=performance.getEntriesByType('resource').map(r=>r.name).filter(n=>n.includes('/pagina/verdetto?')&&!n.includes('formato=')).pop();return (await fetch(u)).json();});
  const mis=await Q(()=>[...document.querySelectorAll('#verdetto-corpo table')][0].innerText);
  t('i giorni contati della tabella sono quelli del programma (almeno 14), e le due misure scritte sono le sue',j.giornaliero.contati>=14&&mis.includes('Totali giornalieri (limiti provvisori)\t'+j.giornaliero.contati+' (ne servono 14)'),mis);
}
await page.screenshot({path:SHOTS+'/06_verdetto_finti.png',fullPage:true});

/* ================= 4 · the whole run ================= */
t('la politica dei contenuti e\' quella di sempre, carattere per carattere',csp===CSP,csp);
t('nessuna richiesta fuori da questo computer',reqsHost.length>0&&reqsHost.every(h=>h==='localhost:'+PORT),[...new Set(reqsHost)].join(','));
t('nessuna finestra di conferma del browser',dialogs===0,dialogs);
t('nessun errore nella console del browser in tutta la prova',consoleErr.length===0,consoleErr.slice(0,5).join(' || '));
await page.close();
await browser.close();browser=null;
await stopProg();
t('nessuna eccezione non gestita nel registro del programma',!/Unhandled exception|fail: |Exception:|   at Swiss/.test(log),log.split('\n').filter(l=>/Unhandled|fail:|Exception:/.test(l)).slice(0,5).join(' || '));
rmSync(WORK,{recursive:true,force:true});
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
process.exit(fails?1:0);
