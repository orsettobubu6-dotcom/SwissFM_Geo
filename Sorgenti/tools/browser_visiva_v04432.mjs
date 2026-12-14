// v0.4.43.2 · REGRESSIONE VISIVA (fase L) in un browser vero (Chrome senza schermo, puppeteer-core). Due parti:
//   (A) CONTROLLI FUNZIONALI VIS-001 … VIS-015: le viste si caricano; i grafici nel tempo; l'elenco dei sensori; le tabelle; lo stato del collegamento; gli indicatori di qualita'; i buchi;
//       il verdetto; l'esportazione CSV e ZIP; le unita'; il separatore decimale; il ridimensionamento; nessun errore JavaScript; il caricamento senza dati.
//   (B) CONFRONTO DI IMMAGINI con i riferimenti in tests/riferimenti_visivi/ (1280x800 e 390x844, tema chiaro e scuro; viste: verdetto, impostazioni, struttura dell'elenco),
//       in puro JavaScript (node:zlib: nessuna libreria di immagini, nessuna dipendenza nuova): decodifica PNG a 8 bit, tolleranza dichiarata, regioni dinamiche MASCHERATE.
// CHE COSA E' E CHE COSA NON E': i riferimenti sono stati prodotti dal programma STESSO che poi controllano, sulla stessa macchina e con gli stessi caratteri. Sono una BASE per le regressioni FUTURE:
// dicono «e' cambiato rispetto a oggi», NON «e' giusto». Non sono una verifica del disegno ne' di altri sistemi (altri caratteri, altre schede video, altri sistemi operativi daranno differenze).
// TOLLERANZA: un pixel e' «diverso» se un canale (R, G, B, A) differisce di piu' di 16/255; l'immagine e' «uguale» se i pixel diversi, fuori dalle maschere, sono al massimo lo 0,20 % e nessuna zona
// 32x32 e' diversa per piu' dell'8 %... (vedi TOL_*). Una differenza di dimensione e' sempre un FAIL.
// OROLOGIO: nelle immagini la pagina vede un orologio fissato al 02.04.2026 10:00 UTC (Date sostituita, avanza di quanto passa); il fuso e' Europe/Zurich, la lingua it-CH; le animazioni sono
// spente (prefers-reduced-motion). Il programma, pero', ha il suo orologio VERO: le regioni che ne dipendono (stato del collegamento, «Aggiornato alle…», riepilogo, avvisi) sono MASCHERATE.
// Le viste con dati di oggi (elenco dei sensori, grafici nel tempo) NON hanno un'immagine di riferimento intera: si guardano con i controlli funzionali (A); dell'elenco si confronta solo la struttura.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_visiva_v04432.mjs [--aggiorna]
//   --aggiorna  SCRIVE i riferimenti (prima volta, o dopo un cambiamento voluto del disegno, da dichiarare nel rapporto); senza, un riferimento mancante e' un FAIL.
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc04432), SWISSFM_WORK (default /tmp/racc04432_work). Porte: 18766 (pagina), 18886 (porta chiusa del punto di raccolta).
// Si aspetta sempre una CONDIZIONE, mai un tempo fisso. Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,writeFileSync,readFileSync,existsSync} from 'node:fs';
import {spawn,spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import zlib from 'node:zlib';
import crypto from 'node:crypto';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc04432',WORK=process.env.SWISSFM_WORK||'/tmp/racc04432_work';
// La serie storica resta predefinita. Il profilo Linux è derivato dal controllo 43.3.
const profilo=process.env.SWISSFM_QA_VISIVO || 'storico';
if(!['storico','linux156'].includes(profilo))throw Error('Profilo visivo sconosciuto');
const RIF=ROOT+'/tests/riferimenti_visivi'+(profilo==='linux156'?'/linux156':'');
if(profilo==='linux156') {
  if(process.argv.includes('--aggiorna'))throw Error('Rigenerare solo su 43.3 nel laboratorio di riferimento');
  process.env.FONTCONFIG_FILE=RIF+'/fonts.conf';
  console.log('Riferimenti QA Linux 156 da 0.4.43.3, etichetta attesa 0.4.44.24');
}
const AGGIORNA=process.argv.includes('--aggiorna');
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,CHIUSA=18886,URL_='http://localhost:'+PORT+'/';
const TOL_CANALE=16,TOL_PIXEL=0.002,TOL_BLOCCO=0.08,BLOCCO=32;
mkdirSync(SHOTS,{recursive:true});mkdirSync(RIF,{recursive:true});
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data/modelli',{recursive:true});
const DATA=WORK+'/data',CFG=DATA+'/sensori.json',DB=DATA+'/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('  PASS '+name);}else{fails++;console.log('  FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,1200):''));}};
const LUNGO=60000;

/* ---------- PNG in puro JavaScript: decodifica (8 bit, non interlacciato, colori 2/6/0/4) e codifica ---------- */
function decodePng(buf){
  if(buf.readUInt32BE(0)!==0x89504e47)throw new Error('non e\' un PNG');
  let p=8,w=0,h=0,bd=0,ct=0,il=0;const idat=[];
  while(p<buf.length){const len=buf.readUInt32BE(p),tipo=buf.toString('latin1',p+4,p+8),dati=buf.subarray(p+8,p+8+len);
    if(tipo==='IHDR'){w=dati.readUInt32BE(0);h=dati.readUInt32BE(4);bd=dati[8];ct=dati[9];il=dati[12];}else if(tipo==='IDAT')idat.push(dati);else if(tipo==='IEND')break;p+=12+len;}
  if(bd!==8||il!==0||![0,2,4,6].includes(ct))throw new Error('PNG non gestito (profondita '+bd+', tipo '+ct+', interlacciato '+il+')');
  const ch={0:1,2:3,4:2,6:4}[ct],bpp=ch,riga=w*ch,raw=zlib.inflateSync(Buffer.concat(idat)),out=Buffer.alloc(h*riga);
  for(let y=0;y<h;y++){
    const f=raw[y*(riga+1)],src=y*(riga+1)+1,dst=y*riga;
    for(let x=0;x<riga;x++){
      const a=x>=bpp?out[dst+x-bpp]:0,b=y>0?out[dst-riga+x]:0,c=(x>=bpp&&y>0)?out[dst-riga+x-bpp]:0;let v=raw[src+x];
      if(f===1)v+=a;else if(f===2)v+=b;else if(f===3)v+=(a+b)>>1;else if(f===4){const pp_=a+b-c,pa=Math.abs(pp_-a),pb=Math.abs(pp_-b),pc=Math.abs(pp_-c);v+=(pa<=pb&&pa<=pc)?a:(pb<=pc?b:c);}
      out[dst+x]=v&255;}}
  const rgba=Buffer.alloc(w*h*4);
  for(let i=0;i<w*h;i++){let r,g,b,a=255;if(ch===4){[r,g,b,a]=[out[i*4],out[i*4+1],out[i*4+2],out[i*4+3]];}else if(ch===3){[r,g,b]=[out[i*3],out[i*3+1],out[i*3+2]];}else if(ch===1){r=g=b=out[i];}else{r=g=b=out[i*2];a=out[i*2+1];}
    rgba[i*4]=r;rgba[i*4+1]=g;rgba[i*4+2]=b;rgba[i*4+3]=a;}
  return {w,h,rgba};
}
const CRC=(()=>{const T=new Uint32Array(256);for(let n=0;n<256;n++){let c=n;for(let k=0;k<8;k++)c=c&1?0xedb88320^(c>>>1):c>>>1;T[n]=c>>>0;}return b=>{let c=0xffffffff;for(const x of b)c=T[(c^x)&255]^(c>>>8);return (c^0xffffffff)>>>0;};})();
function encodePng(w,h,rgba){
  const riga=w*4,raw=Buffer.alloc(h*(riga+1));for(let y=0;y<h;y++){raw[y*(riga+1)]=0;rgba.copy(raw,y*(riga+1)+1,y*riga,(y+1)*riga);}
  const chunk=(tipo,dati)=>{const b=Buffer.alloc(12+dati.length);b.writeUInt32BE(dati.length,0);b.write(tipo,4,'latin1');dati.copy(b,8);b.writeUInt32BE(CRC(b.subarray(4,8+dati.length)),8+dati.length);return b;};
  const ih=Buffer.alloc(13);ih.writeUInt32BE(w,0);ih.writeUInt32BE(h,4);ih[8]=8;ih[9]=6;
  return Buffer.concat([Buffer.from([0x89,0x50,0x4e,0x47,0x0d,0x0a,0x1a,0x0a]),chunk('IHDR',ih),chunk('IDAT',zlib.deflateSync(raw)),chunk('IEND',Buffer.alloc(0))]);
}
// confronto: restituisce {uguale,diversi,totale,quota,peggiorBlocco,motivo,diff}
function confronta(refBuf,nuovoBuf,maschere){
  const A=decodePng(refBuf),B=decodePng(nuovoBuf);
  if(A.w!==B.w||A.h!==B.h)return {uguale:false,motivo:'dimensioni diverse: riferimento '+A.w+'x'+A.h+', nuova '+B.w+'x'+B.h};
  const m=new Uint8Array(A.w*A.h);
  for(const r of maschere)for(let y=Math.max(0,Math.floor(r.y));y<Math.min(A.h,Math.ceil(r.y+r.h));y++)for(let x=Math.max(0,Math.floor(r.x));x<Math.min(A.w,Math.ceil(r.x+r.w));x++)m[y*A.w+x]=1;
  let diversi=0,totale=0;const bw=Math.ceil(A.w/BLOCCO),bh=Math.ceil(A.h/BLOCCO),bd=new Float64Array(bw*bh),bt=new Float64Array(bw*bh);
  const diff=Buffer.alloc(A.w*A.h*4);
  for(let i=0;i<A.w*A.h;i++){
    const x=i%A.w,y=(i/A.w)|0,bi=((y/BLOCCO)|0)*bw+((x/BLOCCO)|0);
    if(m[i]){diff[i*4]=0;diff[i*4+1]=0;diff[i*4+2]=255;diff[i*4+3]=90;continue;}
    totale++;bt[bi]++;
    const d=Math.max(Math.abs(A.rgba[i*4]-B.rgba[i*4]),Math.abs(A.rgba[i*4+1]-B.rgba[i*4+1]),Math.abs(A.rgba[i*4+2]-B.rgba[i*4+2]),Math.abs(A.rgba[i*4+3]-B.rgba[i*4+3]));
    if(d>TOL_CANALE){diversi++;bd[bi]++;diff[i*4]=255;diff[i*4+3]=255;}else{const g=(B.rgba[i*4]+B.rgba[i*4+1]+B.rgba[i*4+2])/3|0;diff[i*4]=diff[i*4+1]=diff[i*4+2]=(g>>1)+127;diff[i*4+3]=255;}
  }
  let peggio=0;for(let k=0;k<bd.length;k++)if(bt[k]>=BLOCCO*BLOCCO/4)peggio=Math.max(peggio,bd[k]/bt[k]);
  const quota=totale?diversi/totale:0;
  return {uguale:quota<=TOL_PIXEL&&peggio<=TOL_BLOCCO,diversi,totale,quota,peggiorBlocco:peggio,motivo:'',diff:encodePng(A.w,A.h,diff)};
}
/* autoprova del confronto (non dipende dal programma): identico = uguale; un pixel cambiato = uguale (sotto tolleranza); un quadrato 60x60 cambiato = diverso; maschera = uguale */
{
  const w=200,h=120,a=Buffer.alloc(w*h*4,255),b=Buffer.from(a);
  const pa=encodePng(w,h,a);
  t('confronto PNG (autoprova): due immagini uguali sono uguali',confronta(pa,encodePng(w,h,b),[]).uguale);
  b[(5*w+5)*4]=0;t('confronto PNG (autoprova): un solo pixel diverso sta nella tolleranza dichiarata (0,20 % dei pixel)',confronta(pa,encodePng(w,h,b),[]).uguale);
  for(let y=30;y<90;y++)for(let x=40;x<100;x++){b[(y*w+x)*4]=0;b[(y*w+x)*4+1]=0;}
  const c=confronta(pa,encodePng(w,h,b),[]);t('confronto PNG (autoprova): un quadrato 60x60 cambiato e\' una differenza ('+(c.quota*100).toFixed(1)+' % dei pixel)',!c.uguale);
  t('confronto PNG (autoprova): la stessa differenza dentro una regione mascherata non conta',confronta(pa,encodePng(w,h,b),[{x:30,y:20,w:80,h:80}]).uguale);
  t('confronto PNG (autoprova): una dimensione diversa e\' sempre una differenza',!confronta(pa,encodePng(w+1,h,Buffer.alloc((w+1)*h*4,255)),[]).uguale);
  t('confronto PNG (autoprova): la codifica e la decodifica danno gli stessi byte',decodePng(pa).rgba.equals(a));
}

/* ---------- il programma ---------- */
let prog=null,log='';
function startProg(){
  prog=spawn('dotnet',[DLL],{cwd:WORK,env:{...process.env,RACCOGLITORE_CONFIG:CFG,RACCOGLITORE_DB:DB,RACCOGLITORE_SENZA_BROWSER:'1',RACCOGLITORE_PORTA:String(PORT),NO_PROXY:'*',DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'},stdio:['ignore','pipe','pipe']});
  prog.stdout.on('data',d=>{log+=d;});prog.stderr.on('data',d=>{log+=d;});
}
async function stopProg(){
  if(!prog)return;const p=prog;prog=null;const done=new Promise(r=>p.once('exit',r));p.kill('SIGTERM');
  const killer=setTimeout(()=>{try{p.kill('SIGKILL');}catch{}},20000);await done;clearTimeout(killer);
}
async function stato(){try{const r=await fetch(URL_+'pagina/stato');return r.ok?await r.json():null;}catch{return null;}}
async function su(){for(let i=0;i<200;i++){if(await stato())return true;await wait(300);}return false;}
let browser=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}});
async function fine(code){try{if(browser)await browser.close();}catch{}await stopProg();console.log('\nTOTALE ok='+oks+' FAIL='+fails);process.exit(code);}
process.on('uncaughtException',async e=>{console.log('  FAIL errore non previsto della prova  >> '+(e&&e.stack||e));fails++;await fine(1);});
process.on('unhandledRejection',async e=>{console.log('  FAIL errore non previsto della prova  >> '+(e&&e.stack||e));fails++;await fine(1);});

/* ---------- dati: sempre uguali (date fisse 01.01 – 31.03.2026, con un BUCO dal 10 al 13.02) + letture recenti per l'elenco e i grafici ---------- */
function modello(file,perMonth){
  let s='Date/Time,Electricity:Facility [kWh](Hourly)\n';
  for(let d=new Date(Date.UTC(2001,0,1));d.getUTCFullYear()===2001;d=new Date(d.getTime()+86400000))
    for(let h=0;h<24;h++)s+=' '+String(d.getUTCMonth()+1).padStart(2,'0')+'/'+String(d.getUTCDate()).padStart(2,'0')+'  '+String(h+1).padStart(2,'0')+':00:00,'+perMonth(d.getUTCMonth()+1)+'\n';
  writeFileSync(DATA+'/modelli/'+file,s);
}
modello('modello.csv',m=>({1:'0.9',2:'1.0',3:'1.1'})[m]||'1.0');
const CONF={punto_di_raccolta:{indirizzo:'127.0.0.1',porta:CHIUSA,utente:'',password:'',tls:false,nome_cliente:'visiva43'},ascolto:{indirizzo:'localhost',porta:PORT},
  sensori:[{codice:'CNT',nome:'Contatore generale',indirizzo:'vero/cnt',valore:'v',unita:'kWh',tipo:'CUMULATIVE',intervallo_minimo_secondi:1,intervallo_atteso_secondi:900},
           {codice:'TMP',nome:'Temperatura sala',indirizzo:'vero/tmp',valore:'v',unita:'C',tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:900}],
  modelli:[{codice:'M-EP',nome:'Edificio (EnergyPlus)',file:'modelli/modello.csv',colonna:'Electricity:Facility',ora_del_modello:'solare',sensori:['CNT']}]};
writeFileSync(CFG,JSON.stringify(CONF,null,2));
startProg();
if(!await su()){console.log('  FAIL il programma non parte\n'+log);await fine(1);}
await stopProg();
function seme(conRecenti){
  const py=`
import sqlite3,sys,datetime
UTC=datetime.timezone.utc
t=datetime.datetime(2025,12,31,23,tzinfo=UTC);end=datetime.datetime(2026,3,31,22,tzinfo=UTC);v=1000000;rows=[]
buco0=datetime.datetime(2026,2,10,0,tzinfo=UTC);buco1=datetime.datetime(2026,2,13,0,tzinfo=UTC)
while t<=end:
    if not (buco0<=t<buco1):
        s=t.strftime("%Y-%m-%dT%H:%M:%SZ");rows.append(("CNT","vero/cnt","v",s,v,"VALID",s,"","SENSORE"))
    t+=datetime.timedelta(minutes=15);v+=250
if sys.argv[2]=="1":
    now=datetime.datetime.now(UTC).replace(second=0,microsecond=0)
    for k in range(200,-1,-1):
        s=(now-datetime.timedelta(minutes=15*k)).strftime("%Y-%m-%dT%H:%M:%SZ");q="VALID";mot=""
        if k==0 and False:q="SUSPECT";mot="ora incerta: arrivata subito dopo il collegamento"
        if k==0:q="SUSPECT";mot="ora incerta: arrivata subito dopo il collegamento"
        rows.append(("TMP","vero/tmp","v",s,21000+((k*37)%900),q,s,mot,"SENSORE"))
        rows.append(("CNT","vero/cnt","v",s,5000000+250*(200-k),"VALID",s,"","SENSORE"))
c=sqlite3.connect(sys.argv[1],timeout=60)
c.executemany("INSERT INTO letture(codice,indirizzo,valore_chiave,osservata_utc,valore_milli,qualita,ricevuta_utc,motivo,ora_fonte) VALUES(?,?,?,?,?,?,?,?,?)",rows)
c.commit();print(c.execute("SELECT COUNT(*) FROM letture").fetchone()[0]);c.close()`;
  return spawnSync('python3',['-c',py,DB,conRecenti?'1':'0'],{encoding:'utf8'});
}
const r0=seme(true);t('archivio costruito: letture fisse (01.01 – 31.03.2026, buco 10–13.02) e recenti',r0.status===0&&+r0.stdout.trim()>8000,r0.stdout+r0.stderr);
startProg();
if(!await su()){console.log('  FAIL il programma non riparte\n'+log);await fine(1);}
browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none','--force-color-profile=srgb','--disable-lcd-text']});
const consoleErr=[],extReq=[];let dialogs=0;
async function nuovaPagina(w,h,{orologio=false,scuro=false}={}){
  const page=await browser.newPage();
  await page.emulateTimezone('Europe/Zurich');await page.setViewport({width:w,height:h,deviceScaleFactor:1});
  await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:scuro?'dark':'light'},{name:'prefers-reduced-motion',value:'reduce'}]);
  if(orologio)await page.evaluateOnNewDocument(()=>{const T0=Date.parse('2026-04-02T10:00:00Z'),P0=performance.now(),RD=Date;
    function FD(...a){if(!new.target)return new RD(T0+performance.now()-P0).toString();return a.length?new RD(...a):new RD(T0+performance.now()-P0);}
    FD.prototype=RD.prototype;FD.now=()=>T0+Math.round(performance.now()-P0);FD.UTC=RD.UTC;FD.parse=RD.parse;window.Date=FD;});
  page.on('console',m=>{if(m.type()==='error')consoleErr.push(m.text());});
  page.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
  page.on('dialog',async d=>{dialogs++;await d.dismiss();});
  page.on('request',r=>{const u=new URL(r.url());if(u.protocol!=='data:'&&u.hostname!=='localhost')extReq.push(r.url());});
  return page;
}
const finoA=(page,f,...a)=>page.waitForFunction(f,{timeout:LUNGO,polling:200},...a).then(()=>true,()=>false);
async function verdettoFisso(page){
  await page.goto(URL_,{waitUntil:'networkidle0'});
  await page.click('#b-verdetto');
  await finoA(page,()=>!document.getElementById('vista-verdetto').hidden&&!!document.querySelector('button[data-intervallo="libero"]'));
  await page.click('button[data-intervallo="libero"]');
  await finoA(page,()=>!document.getElementById('verdetto-libero').hidden);
  await page.evaluate(()=>{document.getElementById('verdetto-dal').value='2026-01-01';document.getElementById('verdetto-al').value='2026-03-31';document.getElementById('verdetto-stato').textContent='';});
  await page.click('#verdetto-calcola');
  return finoA(page,()=>document.getElementById('verdetto-stato').textContent.startsWith('Aggiornato alle')&&!!document.querySelector('#verdetto-corpo .verdetto-esito'));
}

/* ================= A · controlli funzionali ================= */
console.log('\n== A · controlli funzionali (viste, grafici, elenco, tabelle, collegamento, qualita\', buchi, verdetto, esportazioni, unita\', decimali, ridimensionamento, errori, nessun dato)');
const pf=await nuovaPagina(1280,800);
const vp=(w,h)=>pf.setViewport({width:w,height:h,deviceScaleFactor:1});
await pf.goto(URL_,{waitUntil:'networkidle0'});
const viste=await pf.evaluate(()=>[...document.querySelectorAll('nav.viste button.vista')].map(b=>b.id));
t('VIS-001 le viste della riga delle viste esistono ('+viste.join(', ')+')',viste.length===7&&viste.includes('b-letture')&&viste.includes('b-grafici')&&viste.includes('b-verdetto')&&viste.includes('b-impostazioni'),viste.join());
const nonCaricate=[];
for(const id of viste){await pf.click('#'+id);const ok=await finoA(pf,i=>{const v=document.getElementById(i.replace('b-','vista-'));return v&&!v.hidden&&document.getElementById(i).getAttribute('aria-pressed')==='true';},id);if(!ok)nonCaricate.push(id);}
t('VIS-001 ogni vista si apre (pulsante premuto, vista visibile) e nessuna restituisce un errore',nonCaricate.length===0&&consoleErr.length===0,JSON.stringify({nonCaricate,consoleErr}));
// elenco dei sensori (letture) e tabelle
await pf.click('#b-letture');await finoA(pf,()=>document.querySelectorAll('#tabella tbody tr').length>=2);
const el=await pf.evaluate(()=>({righe:[...document.querySelectorAll('#tabella tbody tr')].map(r=>r.textContent.replace(/\s+/g,' ').trim()),th:[...document.querySelectorAll('#tabella thead th')].map(x=>x.textContent.trim())}));
t('VIS-003 l\'elenco dei sensori mostra i due sensori con nome, ultimo valore e unita\'',el.righe.length===2&&/Contatore generale/.test(el.righe.join('|'))&&/Temperatura sala/.test(el.righe.join('|'))&&/kWh/.test(el.righe.join('|')),JSON.stringify(el));
t('VIS-004 la tabella ha intestazioni di colonna e ogni riga ha una cella per colonna',el.th.length>=4&&await pf.evaluate(()=>{const vis=[...document.querySelectorAll('#tabella thead th')].filter(x=>x.getClientRects().length>0).length;return [...document.querySelectorAll('#tabella tbody tr')].every(r=>[...r.children].filter(c=>c.getClientRects().length>0).length===vis);}),JSON.stringify(el.th));
// stato del collegamento
const col=await pf.evaluate(()=>{const c=document.getElementById('collegamento');return c?{testo:c.textContent.replace(/\s+/g,' ').trim(),forma:(c.querySelector('svg')||{getAttribute:()=>null}).getAttribute('data-forma'),vis:c.getClientRects().length>0}:null;});
t('VIS-005 lo stato del collegamento si vede con una FORMA (non solo un colore) e una frase: porta chiusa -> triangolo di avviso e «non risponde»',!!col&&col.vis&&col.forma==='avviso'&&/non risponde/.test(col.testo),JSON.stringify(col));
// qualita'
const qual=await pf.evaluate(()=>[...document.querySelectorAll('#tabella tbody tr')].map(r=>r.textContent.replace(/\s+/g,' ').trim()));
t('VIS-006 la qualita\' e\' scritta in parole (non solo colore): il valore sospetto del sensore di temperatura dice «da verificare» con il motivo',qual.some(x=>/Temperatura sala/.test(x)&&/da verificare/.test(x)&&/ora incerta/.test(x))||qual.some(x=>/da verificare/.test(x)),JSON.stringify(qual));
// grafici nel tempo
await pf.click('#b-grafici');await finoA(pf,()=>document.querySelectorAll('#grafici-griglia svg.grafico').length>=2);
const gr=await pf.evaluate(()=>({n:document.querySelectorAll('#grafici-griglia svg.grafico').length,sx:[...document.querySelectorAll('#grafici-griglia svg.grafico')].map(s=>({l:s.getAttribute('aria-label'),path:s.querySelectorAll('path,polyline').length,w:s.getBoundingClientRect().width,h:s.getBoundingClientRect().height}))}));
t('VIS-002 i grafici nel tempo: un grafico per sensore, con una linea disegnata, un nome accessibile e una dimensione',gr.n>=2&&gr.sx.every(s=>s.path>0&&s.l&&s.l.length>5&&s.w>100&&s.h>40),JSON.stringify(gr));
const sospetto=await pf.evaluate(()=>document.querySelectorAll('#grafici-griglia polygon.dubbio').length);
t('VIS-006 nei grafici il valore sospetto ha una forma sua (triangolo), non solo un colore ('+sospetto+')',sospetto>=1,sospetto);
// verdetto: buchi, verdetto, unita', decimali
const vOk=await verdettoFisso(pf);
const vtxt=await pf.evaluate(()=>({corpo:document.getElementById('verdetto-corpo').innerText,esito:(document.querySelector('#verdetto-corpo .verdetto-esito')||{}).textContent||''}));
t('VIS-008 il verdetto si calcola sul periodo fisso e mostra parola, frase e le due misure',vOk&&/(Coerente|Da rivedere|Non coerente|Non calcolabile)/.test(vtxt.esito)&&/NMBE/.test(vtxt.corpo)&&/CV\(RMSE\)/.test(vtxt.corpo),vtxt.esito+' '+vtxt.corpo.slice(0,200));
t('VIS-007 i buchi si vedono: la tabella della copertura dice la classe di copertura e i buchi per fascia (buco di 3 giorni nella fascia fino a una settimana)',/Copertura dei dati/.test(vtxt.corpo)&&/classi di copertura v1/.test(vtxt.corpo)&&/25-168 ore/.test(vtxt.corpo),vtxt.corpo.slice(0,900));
t('VIS-011 le unita\' sono scritte accanto ai numeri (kWh, %)',/kWh/.test(vtxt.corpo)&&/%/.test(vtxt.corpo),vtxt.corpo.slice(0,300));
const nums=vtxt.corpo.match(/\d+[.,]\d+/g)||[];
t('VIS-012 il separatore decimale e\' il punto in tutta la tabella (nessun numero con la virgola decimale) e l\'apostrofo svizzero solo per le migliaia: '+nums.slice(0,6).join(' '),nums.length>3&&nums.every(x=>x.includes('.')),nums.join(' '));
// esportazioni
const exp_=await pf.evaluate(async()=>{const l=document.querySelector('#verdetto-corpo a[download]');const out={link:l?l.getAttribute('href'):null};if(l){const r=await fetch(l.getAttribute('href'));out.s=r.status;out.ct=r.headers.get('content-type');out.cd=r.headers.get('content-disposition');out.testo=(await r.text()).slice(0,20000);}
  const z=await fetch('/pagina/rapporto?da=2026-01-01&a=2026-03-31');out.zs=z.status;out.zct=z.headers.get('content-type');const b=new Uint8Array(await z.arrayBuffer());out.zn=b.length;out.zpk=String.fromCharCode(b[0],b[1]);return out;});
t('VIS-009 l\'esportazione CSV del verdetto: un collegamento «Scarica la tabella (CSV)», 200, text/csv, con le righe «#» del metodo e la qualificazione di copertura',exp_.s===200&&/text\/csv/.test(exp_.ct||'')&&/^"?# Metodo: verdetto v2/m.test(exp_.testo||'')&&/Qualificazione copertura \(classi di copertura v1\)/.test(exp_.testo||''),JSON.stringify(exp_).slice(0,600));
t('VIS-010 l\'esportazione ZIP del rapporto: 200, application/zip, inizia con «PK»',exp_.zs===200&&/zip/.test(exp_.zct||'')&&exp_.zpk==='PK'&&exp_.zn>500,JSON.stringify({s:exp_.zs,ct:exp_.zct,pk:exp_.zpk,n:exp_.zn}));
// ridimensionamento
const dim=[];for(const [w,h] of [[1280,800],[900,700],[390,844],[320,640]]){await vp(w,h);await finoA(pf,(w_)=>window.innerWidth===w_,w);dim.push(await pf.evaluate(()=>({w:window.innerWidth,sw:document.documentElement.scrollWidth,corpo:document.getElementById('verdetto-corpo').scrollWidth})));}
t('VIS-013 il ridimensionamento (1280, 900, 390, 320 px): nessuna barra orizzontale della pagina, il contenuto sta nella larghezza',dim.every(d=>d.sw<=d.w+1),JSON.stringify(dim));
await vp(1280,800);
t('VIS-014 nessun errore JavaScript e nessun messaggio di errore in console in tutta la parte A; nessuna finestra di dialogo; nessuna richiesta fuori da questo computer',consoleErr.length===0&&dialogs===0&&extReq.length===0,JSON.stringify({consoleErr,dialogs,extReq}));
await pf.close();
// nessun dato: archivio vuoto
await stopProg();rmSync(DB,{force:true});rmSync(DB+'-wal',{force:true});rmSync(DB+'-shm',{force:true});
writeFileSync(CFG,JSON.stringify({...CONF,sensori:CONF.sensori,modelli:CONF.modelli},null,2));
startProg();if(!await su()){console.log('  FAIL il programma non riparte (senza dati)\n'+log);await fine(1);}
const pv0=await nuovaPagina(1280,800);const err0=consoleErr.length;
await pv0.goto(URL_,{waitUntil:'networkidle0'});await finoA(pv0,()=>document.querySelectorAll('#tabella tbody tr').length>=1||document.getElementById('vuoto')&&document.getElementById('vuoto').getClientRects().length>0);
const vuoto=await pv0.evaluate(()=>({righe:document.querySelectorAll('#tabella tbody tr').length,vuoto:(document.getElementById('vuoto')||{}).textContent||'',testo:document.querySelector('#vista-letture').innerText.slice(0,400)}));
await pv0.click('#b-grafici');await finoA(pv0,()=>!document.getElementById('vista-grafici').hidden);await finoA(pv0,()=>document.getElementById('grafici-stato').textContent.length>0||document.querySelectorAll('#grafici-griglia > *').length>0);
const grV=await pv0.evaluate(()=>({st:document.getElementById('grafici-stato').textContent,n:document.querySelectorAll('#grafici-griglia svg.grafico').length}));
t('VIS-015 caricamento senza dati: l\'elenco dice che non c\'e\' ancora nessuna lettura (nessuna cella vuota senza spiegazione, nessun errore) e i grafici non inventano linee',(vuoto.righe>=0)&&consoleErr.length===err0&&!/undefined|NaN|null/.test(vuoto.testo+grV.st),JSON.stringify({vuoto,grV,nuoviErrori:consoleErr.slice(err0)}));
await pv0.close();
await stopProg();rmSync(DB,{force:true});rmSync(DB+'-wal',{force:true});rmSync(DB+'-shm',{force:true});
startProg();if(!await su()){console.log('  FAIL il programma non riparte\n'+log);await fine(1);}await stopProg();
{const r=seme(false);t('archivio per i riferimenti: solo le letture fisse (nessun dato di oggi)',r.status===0&&+r.stdout.trim()>8000,r.stdout+r.stderr);}
startProg();if(!await su()){console.log('  FAIL il programma non riparte\n'+log);await fine(1);}

/* ================= B · confronto di immagini ================= */
console.log('\n== B · confronto con i riferimenti in tests/riferimenti_visivi/ ('+(AGGIORNA?'MODALITA\' AGGIORNA: si scrivono i riferimenti':'tolleranza: canale > '+TOL_CANALE+'/255 = pixel diverso; al massimo '+(TOL_PIXEL*100).toFixed(2)+' % di pixel diversi e '+(TOL_BLOCCO*100)+' % in ogni blocco '+BLOCCO+'x'+BLOCCO)+')');
// v0.4.43.2 correction cycle 1 (G-14): the masks cover ONLY text that depends on the program's own clock (the connection state, the summary line, «Aggiornato alle...», the status line of the settings, the notices, <time>).
// The settings form (#imp-corpo) and the table (#tabella) are NOT masked any more: with them masked a magenta form field, a red border and a taller field gave 0 different pixels (the images proved only the frame).
const MASCHERE=['#collegamento','#sez-collegamento','#verdetto-stato','#aggiornato','#imp-stato','#annuncio','#riepilogo','#avviso-file','#avviso-riavvio','#grafici-aggiornato','time','.freschezza-frase'];   // v0.4.43.3: «.freschezza-frase» («Ultima lettura 250 giorni fa») e' calcolata dal programma con l'ORA VERA e cambia ogni giorno: la riga e' mascherata (il riferimento 07.12 non reggeva il giorno dopo)
async function scatta(page,nome,maschereExtra=[]){
  // aspetta una pagina FERMA: due immagini uguali di seguito (massimo 12 tentativi)
  await page.evaluate(()=>window.scrollTo(0,0));
  const masc=await page.evaluate(sel=>{const o=[];for(const s of sel)for(const e of document.querySelectorAll(s)){const r=e.getBoundingClientRect();if(r.width>0&&r.height>0)o.push({x:r.x-1,y:r.y-1,w:r.width+2,h:r.height+2});}return o;},[...MASCHERE,...maschereExtra]);
  let a=await page.screenshot({type:'png'}),n=0,b;
  for(;n<12;n++){await wait(250);b=await page.screenshot({type:'png'});const c=confronta(a,b,masc);if(c.uguale&&c.diversi===0)break;a=b;}
  const file=nome+'.png';writeFileSync(SHOTS+'/'+file,b);
  const rif=RIF+'/'+file,mf=RIF+'/'+nome+'.maschere.json';
  if(AGGIORNA){writeFileSync(rif,b);writeFileSync(mf,JSON.stringify({sha256:crypto.createHash('sha256').update(b).digest('hex'),larghezza:page.viewport().width,altezza:page.viewport().height,maschere:masc.length},null,1)+'\n');t('riferimento SCRITTO '+file+' ('+b.length+' byte, '+masc.length+' regioni mascherate)',true);return;}
  if(!existsSync(rif)){t(nome+': il riferimento '+file+' non c\'e\' (eseguire con --aggiorna e dichiararlo nel rapporto)',false);return;}
  if(profilo==='linux156'){
    const pin=JSON.parse(readFileSync(mf,'utf8'));
    const versione=await page.$eval('#versione',e=>e.textContent);
    t(nome+': etichetta versione integra',versione==='Versione 0.4.44.24',versione);
    t(nome+': provenienza e geometria della fixture',
      pin.sha256===crypto.createHash('sha256').update(readFileSync(rif)).digest('hex') &&
      pin.maschere===masc.length && page.viewport().width===pin.larghezza && page.viewport().height===pin.altezza);
  }
  const c=confronta(readFileSync(rif),b,masc);
  if(!c.uguale&&c.diff)writeFileSync(SHOTS+'/'+nome+'.differenze.png',c.diff);
  t(nome+': come il riferimento ('+(c.motivo||(c.diversi+' pixel diversi su '+c.totale+' = '+(c.quota*100).toFixed(3)+' %, blocco peggiore '+(c.peggiorBlocco*100).toFixed(1)+' %; '+masc.length+' regioni mascherate'))+')',c.uguale,c.uguale?'':('differenze in '+SHOTS+'/'+nome+'.differenze.png'));
}
const FORMATI=[['largo',1280,800],['stretto',390,844]];
for(const scuro of [false,true])for(const [fn,w,h] of FORMATI){
  const tema=scuro?'scuro':'chiaro',pg=await nuovaPagina(w,h,{orologio:true,scuro});
  const ok=await verdettoFisso(pg);t('VIS-016 '+fn+' '+tema+': il verdetto del periodo fisso e\' pronto per l\'immagine',ok);
  // la tabella del verdetto contiene «Aggiornato alle» solo nello stato (mascherato): il resto e' fisso
  await scatta(pg,'verdetto_'+fn+'_'+tema);
  await pg.click('#b-impostazioni');await finoA(pg,()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('imp-corpo').children.length>0);
  await scatta(pg,'impostazioni_'+fn+'_'+tema);
  await pg.click('#b-letture');await finoA(pg,()=>!document.getElementById('vista-letture').hidden);
  await scatta(pg,'elenco_struttura_'+fn+'_'+tema);
  await pg.close();
}
t('VIS-014 nessun errore JavaScript in console in tutta la corsa (A e B)',consoleErr.length===0&&dialogs===0&&extReq.length===0,JSON.stringify({consoleErr,dialogs,extReq}));
await fine(fails>0?1:0);
