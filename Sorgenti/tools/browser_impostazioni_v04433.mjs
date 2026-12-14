// v0.4.43.3 (fase G, RR-27) · «Impostazioni» in un browser vero (Chrome senza schermo, puppeteer-core): UX-001 ... UX-012. Non prova che il test attenda la fine del caricamento: prova che il
// PRODOTTO non perde piu' quello che l'utente scrive. Ogni scenario usa l'intercettazione delle richieste (ritardi, risposte vecchie, errori) o ferma davvero il programma.
//   UX-001 apertura con rete lenta        UX-002 modifica durante il caricamento    UX-003 due richieste concorrenti      UX-004 risposte fuori sequenza
//   UX-005 salvataggio durante l'aggiornamento   UX-006 doppio clic sul salvataggio   UX-007 errore API                     UX-008 timeout (15 s, definito in impostazioni.js)
//   UX-009 disconnessione (programma fermato)    UX-010 chiusura con modifiche non salvate   UX-011 configurazione cambiata da un'altra sessione   UX-012 nessuna perdita silenziosa
// Le righe iniziano con l'ID: «UX-001 PASS ...» / «UX-001 FAIL ... >> dettaglio». UX-012 controlla, su TUTTI gli scenari, che ogni valore scritto sia (a) salvato sul programma, (b) ancora a
// schermo, oppure (c) scartato per una scelta esplicita dell'utente con la frase che lo dice. Fa tutto da sola: cartella nuova, un broker MQTT vero (amqtt, porta 18885: un sensore che pubblica
// ogni secondo serve solo perche' i «Primi passi» siano finiti e le sezioni si vedano; poi nel punto di raccolta si scrivono le porte 18887-18889, dove non ascolta nessuno), il Raccoglitore
// sulla porta 18766 (RACCOGLITORE_SENZA_BROWSER=1), Chrome. Non avvia SwissFM Geo e non usa le porte vietate.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_impostazioni_v04433.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_WORK (default /tmp/racc04433_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,readFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import http from 'node:http';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const WORK=process.env.SWISSFM_WORK||'/tmp/racc04433_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,MQTT=18885,PORTA0=String(MQTT),URL_='http://localhost:'+PORT+'/',P='/pagina/configurazione';
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite';
const TEMPO=15000;   // il limite delle richieste della pagina (impostazioni.js, TEMPO_MAX_MS): il test controlla che il sorgente dica lo stesso
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;const perId={};
const ux=(id,name,cond,detail='')=>{perId[id]??={ok:0,fail:0};if(cond){oks++;perId[id].ok++;console.log(id+' PASS '+name);}else{fails++;perId[id].fail++;console.log(id+' FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,900):''));}};
const sorg=readFileSync(ROOT+'/src/SwissFm.Collector/Presentazione/Pagina/impostazioni.js','utf8');
const tempoSorgente=Number((/var TEMPO_MAX_MS = (\d+);/.exec(sorg)||[])[1]);

const PY=`
import asyncio,threading,time
from amqtt.broker import Broker
import paho.mqtt.client as mqtt
async def main():
    b=Broker({"listeners":{"default":{"type":"tcp","bind":"127.0.0.1:${MQTT}"}},"plugins":{"amqtt.plugins.authentication.AnonymousAuthPlugin":{"allow_anonymous":True}}})
    await b.start()
    def pub():
        time.sleep(2)
        p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",${MQTT});p.loop_start()
        while True:
            p.publish("sala/co2","812",qos=0);time.sleep(1)
    threading.Thread(target=pub,daemon=True).start()
    await asyncio.Event().wait()
asyncio.run(main())
`;
const broker=spawn('python3',['-c',PY],{stdio:['ignore','ignore','ignore']});
const env={...process.env,RACCOGLITORE_CONFIG:CFG,RACCOGLITORE_DB:DB,RACCOGLITORE_SENZA_BROWSER:'1',RACCOGLITORE_PORTA:String(PORT),NO_PROXY:'*',DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'};
let prog=null,browser=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}try{broker.kill('SIGKILL');}catch{}try{browser&&browser.process()&&browser.process().kill('SIGKILL');}catch{}});
process.on('uncaughtException',e=>{console.log('FAIL errore del copione: '+e.message+'\n'+e.stack);process.exit(2);});
process.on('unhandledRejection',e=>{console.log('FAIL errore del copione: '+(e&&e.message)+'\n'+(e&&e.stack));process.exit(2);});
const up=async()=>{try{const r=await fetch(URL_+'pagina/stato');return r.status===200;}catch{return false;}};
const startProg=async()=>{prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore','ignore','ignore']});let ok=false;for(let i=0;i<100&&!ok;i++){ok=await up();if(!ok)await wait(300);}return ok;};
const stopProg=()=>new Promise(res=>{if(!prog||prog.exitCode!==null){res();return;}const k=setTimeout(()=>prog.kill('SIGKILL'),20000);prog.once('exit',()=>{clearTimeout(k);res();});prog.kill('SIGTERM');});
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});
await wait(3000);   // il broker

/* ---------- un'ALTRA sessione: parla con il programma da fuori della pagina (gettone e impronta suoi) ---------- */
function rete(metodo,percorso,corpo,intest={}){return new Promise((ok,no)=>{
  const dati=corpo===undefined?null:JSON.stringify(corpo);
  const h={Host:'localhost:'+PORT,Origin:'http://localhost:'+PORT,'Sec-Fetch-Site':'same-origin',...intest};
  if(dati!==null){h['Content-Type']='application/json';h['Content-Length']=Buffer.byteLength(dati);}
  const r=http.request({host:'127.0.0.1',port:PORT,path:percorso,method:metodo,headers:h},res=>{const b=[];res.on('data',c=>b.push(c));res.on('end',()=>{const t=Buffer.concat(b).toString('utf8');let j=null;try{j=JSON.parse(t);}catch{}ok({stato:res.statusCode,corpo:j,testo:t});});});
  r.on('error',no);if(dati!==null)r.write(dati);r.end();});}
const altra=async()=>{const g=await rete('GET',P);return {gettone:g.corpo.gettone,impronta:g.corpo.impronta,cfg:g.corpo.configurazione};};
const scriviAltra=async(rotta,corpo,usaImpronta=true)=>{const a=await altra();const h={'X-Gettone':a.gettone};if(usaImpronta)h['X-Impronta-Configurazione']=a.impronta;return rete('POST',P+rotta,corpo,h);};
const sensoreBase=(codice,nome,ind)=>({nuovo:true,codice,nome,indirizzo:ind,valore:'',tipo_di_misura:'co2',unita:'ppm',tipo:'INSTANT',intervallo_minimo_secondi:'60',intervallo_atteso_secondi:'300',locale:'',in_servizio_dal:'',soglie:[],silenzio_minuti:'',limite_orario_min:'',limite_orario_max:'',zona:'',padre:'',resto_massimo_percento:'',contatore_associato:''});
const puntoBase=porta=>({indirizzo:'localhost',porta:String(porta),utente:'',tls:false,password_azione:'mantieni'});
const serverPunto=async()=>(await altra()).cfg.punto;
const serverSensori=async()=>(await altra()).cfg.sensori;

/* ---------- il browser, l'intercettazione ---------- */
browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const consoleErr=[];let attesi=0;
let regole=[];   // [{quando:(metodo,percorso)=>bool, fa:async(req)=>void, volte:n}]
const registro=[];   // le richieste fatte alla pagina del programma: {m,p,t}
const aggiungi=r=>{r.usate=0;regole.unshift(r);return r;};
const togli=r=>{regole=regole.filter(x=>x!==r);};
async function nuovaPagina(){
  const p=await browser.newPage();
  await p.setViewport({width:1100,height:900});
  await p.setRequestInterception(true);
  p.on('request',async req=>{
    const u=new URL(req.url());
    if(u.host==='localhost:'+PORT)registro.push({m:req.method(),p:u.pathname,t:Date.now()});
    const r=regole.find(x=>x.quando(req.method(),u.pathname)&&(x.volte===undefined||x.usate<x.volte));
    try{if(r){r.usate++;await r.fa(req);}else await req.continue();}catch{/* richiesta annullata dalla pagina */}
  });
  p.on('console',m=>{if(m.type()==='error'){const x=m.text();if(/Failed to load resource|ERR_/.test(x))attesi++;else consoleErr.push(x);}});
  p.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
  return p;
}
const ritarda=ms=>async req=>{await wait(ms);await req.continue();};
const rispondi=(stato,corpo,ms=0)=>async req=>{if(ms)await wait(ms);await req.respond({status:stato,contentType:'application/json',body:typeof corpo==='string'?corpo:JSON.stringify(corpo)});};
const soloGet=p=>(m,x)=>m==='GET'&&x===p;
const soloPost=p=>(m,x)=>m==='POST'&&x===p;
const conta=(m,p,da=0)=>registro.filter(r=>r.m===m&&r.p===p&&r.t>=da).length;
let page=await nuovaPagina();
const ev=(fn,...a)=>page.evaluate(fn,...a);
const until=async(fn,ms=20000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await page.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(100);}return v;};
const val=sel=>ev(s=>{const e=document.querySelector(s);return e?e.value:null;},sel);
const testo=sel=>ev(s=>{const e=document.querySelector(s);return e?e.textContent:null;},sel);
const visibile=sel=>ev(s=>{const e=document.querySelector(s);return !!e&&!e.hidden&&e.getClientRects().length>0;},sel);
const stato=()=>ev(()=>{const c=document.getElementById('imp-corpo');return c?c.getAttribute('data-stato'):null;});
const aspettaStato=(s,ms=20000)=>until(x=>{const c=document.getElementById('imp-corpo');return !!c&&c.getAttribute('data-stato')===x;},ms,s);
const campi=()=>ev(()=>{const c=document.getElementById('imp-corpo');const x=Array.from(c.querySelectorAll('input,select,textarea'));return {n:x.length,abilitati:x.filter(e=>!e.disabled).length,aria:c.getAttribute('aria-busy'),inert:c.hasAttribute('inert')};});
// Si scrive e si controlla che nel campo ci sia proprio il testo (il programma puo' proporre un nome mentre si scrive l'indirizzo: in quel caso si riscrive).
const scrivi=async(sel,txt)=>{for(let g=0;g<4;g++){await page.focus(sel);await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.press('Backspace');if(txt!=='')await page.keyboard.type(txt);await wait(150);if((await page.$eval(sel,e=>e.value))===txt)return;}};
const aggiungiTesto=async(sel,txt)=>{await page.focus(sel);await page.keyboard.press('End');await page.keyboard.type(txt);};
const vaiA=async v=>{await page.click('#b-'+v);};
const pronta=()=>until(()=>{const c=document.getElementById('imp-corpo');return !!document.getElementById('p-porta')&&c.getAttribute('data-stato')!=='INITIAL_LOADING';},20000);
const apriImp=async p=>{await (p||page).goto(URL_+'#impostazioni',{waitUntil:'load'});await pronta();};
const rilegge=async()=>{await vaiA('letture');await vaiA('impostazioni');};
const diagnosi=()=>ev(()=>{const b=document.getElementById('p-prova-salva');const nascosti=[];for(let e=b;e;e=e.parentElement)if(e.hidden||getComputedStyle(e).display==='none')nascosti.push(e.id||e.tagName);return {passi:!document.getElementById('passi').hidden,nascosti,stato:document.getElementById('imp-corpo').getAttribute('data-stato'),hash:location.hash,vistaImp:!document.getElementById('vista-impostazioni').hidden};});
const salvaLoStesso=async()=>{await page.click('#p-prova-salva').catch(async e=>{console.log('DIAGNOSI '+JSON.stringify(await diagnosi()));throw e;});await until(()=>{const b=document.getElementById('p-salva-lo-stesso');return !!b&&!b.hidden;},15000);await page.click('#p-salva-lo-stesso').catch(async e=>{console.log('DIAGNOSI2 '+JSON.stringify(await ev(()=>{const b=document.getElementById('p-salva-lo-stesso');const r=b.getBoundingClientRect();return {hid:b.hidden,r:[r.x,r.y,r.width,r.height],stato:document.getElementById('imp-corpo').dataset.stato,esito:document.getElementById('p-esito').textContent};})));throw e;});};
const proveEsito=()=>until(()=>{const b=document.getElementById('p-salva-lo-stesso');return !!b&&!b.hidden;},15000);
// Il registro dei valori scritti (UX-012): ogni valore e' controllato NEL MOMENTO in cui lo scenario ha finito, e la sua sorte e' una di tre:
//  'salvato'   il programma ha quel valore (porta del punto, o nome di un sensore);   'schermo'  e' ancora nel campo indicato;   'esplicito'  l'utente ha scelto di scartarlo e la frase lo dice.
const sorti=[];
async function sorte(scenario,valore,tipo,arg){
  let ok=false,dettaglio='';
  if(tipo==='salvato'){const a=await altra();ok=String(a.cfg.punto.porta)===valore||a.cfg.sensori.some(x=>x.nome===valore);dettaglio=JSON.stringify([a.cfg.punto.porta,a.cfg.sensori.map(x=>x.nome)]);}
  else if(tipo==='schermo'){const v=await val(arg);ok=v===valore;dettaglio=String(v);}
  else if(tipo==='esplicito'){const tx=await testo(arg);ok=/scartate|si perdono/.test(tx||'');dettaglio=String(tx);}
  sorti.push({scenario,valore,tipo,ok,dettaglio});
}

/* ---------- messa a punto: un punto di raccolta (il broker) e un sensore, scritti dal programma da fuori ---------- */
ux('UX-000','il programma si avvia senza file di configurazione',await startProg());
ux('UX-000','il limite di tempo delle richieste e\' scritto in un posto solo (impostazioni.js) e vale '+TEMPO+' ms',tempoSorgente===TEMPO,tempoSorgente);
{
  const a=await altra();
  ux('UX-000','la lettura della configurazione porta l\'impronta e il gettone',typeof a.impronta==='string'&&a.impronta.length>0&&typeof a.gettone==='string',a.impronta);
  let r=await scriviAltra('/punto',puntoBase(MQTT));
  ux('UX-000','punto di raccolta scritto da fuori (localhost:'+MQTT+', il broker)',r.stato===200,JSON.stringify(r.corpo));
  r=await scriviAltra('/sensore',sensoreBase('co2-sala','CO2 sala','sala/co2'));
  ux('UX-000','un sensore scritto da fuori',r.stato===200,JSON.stringify(r.corpo));
  let ok=false;for(let i=0;i<80&&!ok;i++){const st=await (await fetch(URL_+'pagina/stato')).json();ok=!!st.primi_passi&&st.primi_passi.in_corso===0;if(!ok)await wait(500);}
  ux('UX-000','i «Primi passi» sono finiti (la prima lettura e\' arrivata dal broker)',ok);
}
await apriImp();
ux('UX-000','la pagina e\' aperta su «Impostazioni» e pronta: stato READY, porta '+PORTA0,await stato()==='READY'&&await val('#p-porta')===PORTA0,await stato()+' '+await val('#p-porta'));
const copiaGet=async()=>(await rete('GET',P)).corpo;   // una risposta VERA del programma, da riusare come risposta vecchia

/* ===================== UX-001 · apertura con rete lenta ===================== */
{
  const lenta=aggiungi({quando:soloGet(P),fa:ritarda(2500),volte:1});
  const vecchia=page,p2=await nuovaPagina();page=p2;   // una pagina nuova: nulla e' ancora costruito
  await page.goto(URL_+'#impostazioni',{waitUntil:'load'});
  await wait(700);
  const st=await ev(()=>({stato:document.getElementById('imp-stato').textContent,vista:document.getElementById('imp-corpo').getAttribute('data-stato'),busy:document.getElementById('imp-corpo').getAttribute('aria-busy'),campi:document.querySelectorAll('#imp-corpo input:not([disabled]),#imp-corpo select:not([disabled])').length}));
  ux('UX-001','mentre carica la riga dice «Caricamento…» e lo stato e\' INITIAL_LOADING con aria-busy',st.stato==='Caricamento…'&&st.vista==='INITIAL_LOADING'&&st.busy==='true',JSON.stringify(st));
  ux('UX-001','durante il primo caricamento non c\'e\' nessun campo che si possa scrivere',st.campi===0,JSON.stringify(st));
  await pronta();
  ux('UX-001','finito il caricamento lo stato e\' READY, i campi si scrivono e la riga «Caricamento…» e\' sparita',await stato()==='READY'&&(await campi()).abilitati>0&&(await testo('#imp-stato'))!=='Caricamento…',JSON.stringify(await campi()));
  // seconda apertura (la vista e' gia' costruita): i campi sono visibili ma disabilitati finche' non risponde, poi tornano com'erano
  const lenta2=aggiungi({quando:soloGet(P),fa:ritarda(2000),volte:1});
  await rilegge();await wait(500);
  const d=await campi();
  ux('UX-001','riaprendo la vista con rete lenta i campi restano visibili ma disabilitati (INITIAL_LOADING)',d.n>0&&d.abilitati===0&&d.aria==='true'&&await stato()==='INITIAL_LOADING',JSON.stringify(d)+await stato());
  await aspettaStato('READY',8000);
  ux('UX-001','poi tornano abilitati con il valore salvato',(await campi()).abilitati>0&&await val('#p-porta')===PORTA0);
  togli(lenta);togli(lenta2);
  page=vecchia;await p2.close();
}

/* ===================== UX-002 · modifica durante il caricamento ===================== */
{
  // (a) il caso di RR-27: aprire la vista e scrivere nel campo della porta mentre la riga dice «Caricamento…»
  await vaiA('letture');
  const lenta=aggiungi({quando:soloGet(P),fa:ritarda(2500),volte:1});
  await vaiA('impostazioni');await wait(400);
  await page.focus('#p-porta').catch(()=>{});await page.keyboard.type('77').catch(()=>{});
  const durante=await val('#p-porta');
  ux('UX-002','mentre carica non si puo\' scrivere nel campo della porta (disabilitato): il valore resta '+PORTA0,durante===PORTA0&&(await campi()).abilitati===0,durante);
  await aspettaStato('READY',8000);
  ux('UX-002','a caricamento finito il campo mostra il valore salvato (nessuna risposta in ritardo ha riscritto qualcosa di diverso) e si puo\' scrivere',await val('#p-porta')===PORTA0&&(await campi()).abilitati>0,await val('#p-porta'));
  togli(lenta);
  // (b) modifiche NON salvate, poi la vista viene riaperta con rete lenta e la risposta porta un valore diverso: il campo non viene riscritto
  await scrivi('#p-porta','18888');
  ux('UX-002','scrivendo nel campo lo stato diventa DIRTY',await stato()==='DIRTY',await stato());
  const vecchiaCopia=await copiaGet();vecchiaCopia.configurazione.punto.porta=1111;vecchiaCopia.impronta='ffffffffffffffffffffffffffffffff';
  const l2=aggiungi({quando:soloGet(P),fa:rispondi(200,vecchiaCopia,2000),volte:1});
  await rilegge();await wait(300);
  const nonBloccato=await campi();
  ux('UX-002','con modifiche non salvate la riapertura NON disabilita i campi (e\' solo un aggiornamento) e lo stato resta DIRTY',nonBloccato.abilitati>0&&await stato()==='DIRTY',JSON.stringify(nonBloccato)+await stato());
  await aggiungiTesto('#p-porta','9');   // si scrive ANCORA mentre la lettura e' in corso
  await wait(2200);
  ux('UX-002','la risposta in ritardo (porta 1111) e\' SCARTATA: nel campo c\'e\' quello che si e\' scritto (188889), anche dopo la risposta',await val('#p-porta')==='188889',await val('#p-porta'));
  ux('UX-002','lo stato e\' ancora DIRTY e la riga di stato non resta su «Caricamento…»',await stato()==='DIRTY'&&(await testo('#imp-stato'))!=='Caricamento…',await stato()+'|'+await testo('#imp-stato'));
  await sorte('UX-002','188889','schermo','#p-porta');
  await scrivi('#p-porta',PORTA0);
  ux('UX-002','riscrivendo il valore salvato non c\'e\' piu\' nessuna modifica in sospeso (READY)',!!(await aspettaStato('READY',3000)));
  togli(l2);
}

/* ===================== UX-003 · due richieste concorrenti ===================== */
{
  const da=Date.now();
  const l1=aggiungi({quando:soloGet(P),fa:ritarda(1800),volte:2});
  const falliti=[];const sentito=r=>{if(r.url().endsWith(P))falliti.push(r.failure()&&r.failure().errorText);};page.on('requestfailed',sentito);
  await vaiA('letture');await vaiA('impostazioni');await wait(250);await vaiA('letture');await vaiA('impostazioni');   // due aperture a distanza di un quarto di secondo
  await wait(300);
  const durante=await campi();
  await aspettaStato('READY',8000);
  page.off('requestfailed',sentito);
  ux('UX-003','due aperture ravvicinate fanno due richieste di lettura',conta('GET',P,da)===2,conta('GET',P,da));
  ux('UX-003','la prima, non piu\' necessaria, e\' ANNULLATA (AbortController): una richiesta fallisce per annullamento',falliti.filter(x=>/ABORTED/.test(x||'')).length>=1,JSON.stringify(falliti));
  ux('UX-003','alla fine lo stato e\' READY, nessun messaggio di errore, la riga «Caricamento…» e\' sparita',await stato()==='READY'&&(await testo('#imp-stato'))!=='Caricamento…'&&!(await visibile('#imp-riprova')),await stato()+'|'+await testo('#imp-stato'));
  ux('UX-003','mentre contava solo l\'ultima i campi erano disabilitati, poi si scrivono',durante.abilitati===0&&(await campi()).abilitati>0,JSON.stringify(durante));
  togli(l1);
}

/* ===================== UX-004 · risposte ricevute fuori sequenza ===================== */
{
  // la lettura VECCHIA (porta 1111, impronta falsa) risponde per ultima, dopo che quella nuova e' gia' stata usata
  const vecchiaCopia=await copiaGet();vecchiaCopia.configurazione.punto.porta=1111;vecchiaCopia.impronta='eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee';
  let n=0;
  const l1=aggiungi({quando:soloGet(P),fa:async req=>{n++;if(n===1)await rispondi(200,vecchiaCopia,2200)(req);else await ritarda(200)(req);},volte:2});
  await vaiA('letture');await vaiA('impostazioni');await wait(150);await vaiA('letture');await vaiA('impostazioni');
  await aspettaStato('READY',8000);await wait(2400);
  ux('UX-004','la risposta nuova e\' usata e quella vecchia, arrivata dopo, non riscrive la porta (resta '+PORTA0+', non 1111)',await val('#p-porta')===PORTA0,await val('#p-porta'));
  // e la scrittura dopo non e' rifiutata per un'impronta falsa: quella della risposta vecchia non e' stata adottata
  await scrivi('#p-porta','18888');await salvaLoStesso();
  ux('UX-004','si salva senza conflitto: l\'impronta usata e\' quella della lettura giusta',!!(await aspettaStato('SAVED',10000))&&(await serverPunto()).porta===18888,await stato()+'|'+JSON.stringify(await serverPunto()));
  await sorte('UX-004','18888','salvato');
  togli(l1);
}

/* ===================== UX-005 · salvataggio durante un aggiornamento ===================== */
{
  await scrivi('#p-porta','18889');
  const da=Date.now();
  const vecchiaCopia=await copiaGet();   // la risposta VECCHIA: ha la porta 18888 e l'impronta di prima del salvataggio
  const l1=aggiungi({quando:soloGet(P),fa:rispondi(200,vecchiaCopia,5000),volte:1});
  await rilegge();await wait(200);   // la lettura e' in corso e restera' in corso piu' a lungo del salvataggio
  await salvaLoStesso();
  await aspettaStato('SAVED',8000);
  ux('UX-005','il salvataggio riesce mentre la lettura e\' ancora in corso: una sola scrittura, porta 18889 sul programma',conta('POST',P+'/punto',da)===1&&(await serverPunto()).porta===18889,conta('POST',P+'/punto',da)+' '+JSON.stringify(await serverPunto()));
  await sorte('UX-005','18889','salvato');
  await wait(Math.max(0,5400-(Date.now()-da)));
  ux('UX-005','la risposta vecchia (porta 18888), che arriverebbe dopo il salvataggio, e\' obsoleta: lo stato resta SAVED e il campo 18889',await stato()==='SAVED'&&await val('#p-porta')==='18889',await stato()+'|'+await val('#p-porta'));
  // un secondo salvataggio subito dopo non e' rifiutato: l'impronta e' quella del salvataggio, non quella della risposta vecchia
  await scrivi('#p-porta','18887');await salvaLoStesso();
  ux('UX-005','il salvataggio successivo non da\' conflitto',!!(await aspettaStato('SAVED',8000))&&(await serverPunto()).porta===18887,await stato());
  await sorte('UX-005','18887','salvato');
  togli(l1);
}

/* ===================== UX-006 · doppio clic sul salvataggio ===================== */
{
  await scrivi('#p-porta','18888');await page.click('#p-prova-salva');await proveEsito();
  const da=Date.now();
  const l1=aggiungi({quando:soloPost(P+'/punto'),fa:ritarda(1500),volte:1});
  await page.click('#p-salva-lo-stesso',{clickCount:2,delay:20});await page.click('#p-salva-lo-stesso',{delay:20}).catch(()=>{});
  await wait(300);
  const durante=await ev(()=>{const b=document.getElementById('p-salva-lo-stesso');return {stato:document.getElementById('imp-corpo').getAttribute('data-stato'),aria:b?b.getAttribute('aria-disabled'):null,testo:document.getElementById('imp-vista').textContent};});
  ux('UX-006','durante il salvataggio lo stato e\' SAVING, il pulsante dice di non essere premibile (aria-disabled) e la riga dice «Salvataggio in corso»',durante.stato==='SAVING'&&durante.aria==='true'&&/Salvataggio in corso/.test(durante.testo),JSON.stringify(durante));
  await aspettaStato('SAVED',8000);
  ux('UX-006','doppio clic (e un terzo) = UNA sola richiesta di scrittura',conta('POST',P+'/punto',da)===1,conta('POST',P+'/punto',da));
  ux('UX-006','il valore e\' salvato',(await serverPunto()).porta===18888);
  await sorte('UX-006','18888','salvato');
  togli(l1);
  // lo stesso per il sensore nuovo
  await scrivi('#n-indirizzo','prova/doppio');await wait(800);await scrivi('#n-nome','Doppio clic');await wait(2500);await scrivi('#n-nome','Doppio clic');await wait(300);   // il codice lo propone il programma
  const da2=Date.now();
  const l2=aggiungi({quando:soloPost(P+'/sensore'),fa:ritarda(1500),volte:1});
  await page.click('#n-invia',{clickCount:2,delay:20});
  await aspettaStato('SAVED',8000);
  ux('UX-006','doppio clic su «Aggiungi il sensore» = UNA sola richiesta e un solo sensore nuovo',conta('POST',P+'/sensore',da2)===1&&(await serverSensori()).filter(x=>x.nome==='Doppio clic').length===1,conta('POST',P+'/sensore',da2));
  await sorte('UX-006','Doppio clic','salvato');
  togli(l2);
  // scritto DOPO l'invio: non viene riempito di nuovo ne' perso, e la frase lo dice
  await scrivi('#p-porta','18889');await page.click('#p-prova-salva');await proveEsito();
  const l3=aggiungi({quando:soloPost(P+'/punto'),fa:ritarda(1500),volte:1});
  await page.click('#p-salva-lo-stesso');await wait(300);
  await ev(()=>{document.getElementById('p-altre').open=true;});
  await aggiungiTesto('#p-utente','mario');   // scritto mentre la richiesta e' in viaggio
  await wait(1800);
  ux('UX-006','quello che si scrive DOPO l\'invio resta nel campo («mario») e lo stato torna DIRTY: la frase dice che NON e\' salvato',await val('#p-utente')==='mario'&&await stato()==='DIRTY'&&/NON è salvato/.test(await testo('#p-esito')),await val('#p-utente')+'|'+await stato()+'|'+await testo('#p-esito'));
  ux('UX-006','la porta inviata e\' salvata (18889), «mario» NON e\' sul programma',(await serverPunto()).porta===18889&&(await serverPunto()).utente==='');
  await sorte('UX-006','mario','schermo','#p-utente');await sorte('UX-006','18889','salvato');
  togli(l3);
  await scrivi('#p-utente','');   // torna al valore salvato
}

/* ===================== UX-007 · errore API ===================== */
{
  await scrivi('#p-porta','18888');await page.click('#p-prova-salva');await proveEsito();
  const l1=aggiungi({quando:soloPost(P+'/punto'),fa:rispondi(500,{errore:'Errore interno simulato dalla prova.'}),volte:1});
  await page.click('#p-salva-lo-stesso');await aspettaStato('ERROR',5000);
  const st=await ev(()=>({vista:document.getElementById('imp-vista').textContent,err:document.getElementById('p-errore').textContent,porta:document.getElementById('p-porta').value}));
  ux('UX-007','un errore del programma dice in parole che NON e\' salvato e perche\' (stato ERROR)',/Non salvato/.test(st.vista)&&/Errore interno simulato/.test(st.vista)&&/Errore interno simulato/.test(st.err),JSON.stringify(st));
  ux('UX-007','quello che e\' scritto resta nel campo (18888) e sul programma c\'e\' ancora il valore di prima (18889)',st.porta==='18888'&&(await serverPunto()).porta===18889);
  await sorte('UX-007','18888','schermo','#p-porta');
  togli(l1);
  // errore con un corpo che non e' JSON (un guasto vero di un proxy o del programma)
  const l2=aggiungi({quando:soloPost(P+'/punto'),fa:async req=>{await req.respond({status:502,contentType:'text/html',body:'<html>Bad Gateway</html>'});},volte:1});
  await page.click('#p-salva-lo-stesso');
  await wait(700);
  ux('UX-007','anche una risposta che non e\' JSON (HTTP 502) da\' una frase con il numero e dice che il salvataggio e\' incerto',/HTTP 502/.test(await testo('#imp-vista'))&&/non è certo/i.test(await testo('#imp-vista')),await testo('#imp-vista'));
  togli(l2);
  // errore API nella LETTURA, alla prima apertura: frase e pulsante «Riprova»
  const vecchia=page,p2=await nuovaPagina();page=p2;
  const l3=aggiungi({quando:soloGet(P),fa:async req=>{await req.respond({status:500,contentType:'text/html',body:'<html>errore</html>'});},volte:1});
  await page.goto(URL_+'#impostazioni',{waitUntil:'load'});
  await aspettaStato('ERROR',8000);
  ux('UX-007','la lettura che da\' errore dice «HTTP 500», lo stato e\' ERROR e c\'e\' il pulsante «Riprova a caricare»',/HTTP 500/.test(await testo('#imp-stato'))&&await visibile('#imp-riprova')&&await stato()==='ERROR',await testo('#imp-stato')+'|'+await stato());
  await page.click('#imp-riprova');
  await pronta();
  ux('UX-007','«Riprova» ricarica: la vista e\' READY, il pulsante sparisce e i campi mostrano il valore del programma',await stato()==='READY'&&!(await visibile('#imp-riprova'))&&await val('#p-porta')==='18889',await stato()+'|'+await val('#p-porta'));
  togli(l3);page=vecchia;await p2.close();
  await scrivi('#p-porta','18889');
}

/* ===================== UX-008 · timeout (15 s) ===================== */
{
  // scrittura: nessuna risposta entro il limite
  await scrivi('#p-porta','18888');await page.click('#p-prova-salva');await proveEsito();
  const l1=aggiungi({quando:soloPost(P+'/punto'),fa:async req=>{await wait(TEMPO+3000);try{await req.abort();}catch{}},volte:1});
  const t0=Date.now();
  await page.click('#p-salva-lo-stesso');
  await aspettaStato('ERROR',TEMPO+4000);
  const dt=Date.now()-t0;
  ux('UX-008','dopo '+TEMPO/1000+' secondi senza risposta la pagina dice che il programma non ha risposto in tempo e che il salvataggio e\' incerto',dt>=TEMPO-500&&dt<TEMPO+2500&&/entro 15 secondi/.test(await testo('#imp-vista'))&&/non è certo/i.test(await testo('#imp-vista')),dt+' '+await testo('#imp-vista'));
  ux('UX-008','il valore scritto resta nel campo e il pulsante si puo\' premere di nuovo (non e\' piu\' SAVING)',await val('#p-porta')==='18888'&&await ev(()=>!document.getElementById('p-salva-lo-stesso').hasAttribute('aria-disabled')),await val('#p-porta'));
  await sorte('UX-008','18888','schermo','#p-porta');
  togli(l1);
  // dopo il timeout si puo' riprovare: la prima scrittura non e' arrivata, la seconda riesce senza conflitto
  await salvaLoStesso();
  ux('UX-008','riprovando dopo il timeout il salvataggio riesce',!!(await aspettaStato('SAVED',8000))&&(await serverPunto()).porta===18888,await stato()+'|'+await testo('#imp-vista'));
  await sorte('UX-008','18888','salvato');
  // lettura: nessuna risposta entro il limite (la vista non ha modifiche: INITIAL_LOADING)
  const l2=aggiungi({quando:soloGet(P),fa:async req=>{await wait(TEMPO+3000);try{await req.abort();}catch{}},volte:1});
  await rilegge();const d=await campi();const t1=Date.now();
  await aspettaStato('ERROR',TEMPO+4000);const dt2=Date.now()-t1;
  ux('UX-008','una lettura che non risponde: durante l\'attesa i campi sono disabilitati, dopo 15 secondi c\'e\' la frase del timeout e il pulsante «Riprova»',d.abilitati===0&&dt2>=TEMPO-1500&&/entro 15 secondi/.test(await testo('#imp-stato'))&&await visibile('#imp-riprova'),JSON.stringify(d)+' '+dt2+' '+await testo('#imp-stato'));
  ux('UX-008','dopo l\'errore di lettura i campi sono di nuovo utilizzabili e la riga dice che i valori possono non essere aggiornati',(await campi()).abilitati>0&&/non aggiornat/i.test(await testo('#imp-vista')),await testo('#imp-vista'));
  togli(l2);await page.click('#imp-riprova');await pronta();
}

/* ===================== UX-009 · disconnessione (il programma viene fermato davvero) ===================== */
{
  await scrivi('#p-porta','18889');
  await stopProg();
  ux('UX-009','il programma e\' fermato',!(await up()));
  await page.click('#p-prova-salva');
  await until(()=>/Non è stato salvato nulla/.test(document.getElementById('p-esito').textContent),15000);
  ux('UX-009','«Prova e salva» a programma fermo dice che il programma non risponde e che non e\' stato salvato nulla',/non risponde/.test(await testo('#p-esito'))&&/Non è stato salvato nulla/.test(await testo('#p-esito')),await testo('#p-esito'));
  // il salvataggio vero: «Salva lo stesso» compare solo dopo un esito; qui lo si rende visibile per provare la scrittura
  await ev(()=>{document.getElementById('p-salva-lo-stesso').hidden=false;});
  await page.click('#p-salva-lo-stesso');await aspettaStato('ERROR',8000);
  ux('UX-009','il salvataggio a programma fermo dice che la connessione e\' interrotta e che non e\' certo che sia salvato (stato ERROR)',/connessione è interrotta o il programma è fermo/.test(await testo('#imp-vista'))&&/non è certo/i.test(await testo('#imp-vista')),await testo('#imp-vista'));
  ux('UX-009','il valore scritto resta nel campo',await val('#p-porta')==='18889');
  await sorte('UX-009','18889','schermo','#p-porta');
  await rilegge();await until(()=>/non si possono caricare/.test(document.getElementById('imp-stato').textContent),8000);
  ux('UX-009','riaprire la vista a programma fermo: frase «non risponde», pulsante «Riprova», il valore resta',/non risponde/.test(await testo('#imp-stato'))&&await visibile('#imp-riprova')&&await val('#p-porta')==='18889',await testo('#imp-stato'));
  ux('UX-009','e la riga non resta bloccata su «Caricamento…», i campi si possono usare',(await testo('#imp-stato'))!=='Caricamento…'&&(await campi()).abilitati>0);
  ux('UX-009','il programma riparte (stessa cartella)',await startProg());
  await page.click('#imp-riprova');
  await until(()=>{const s=document.getElementById('imp-corpo').getAttribute('data-stato'),r=document.getElementById('imp-stato').textContent;return s!=='INITIAL_LOADING'&&s!=='ERROR'&&!/Caricamento|non si possono caricare/.test(r);},15000);   // con una modifica non salvata lo stato e' DIRTY subito: si aspetta che la riga non dica piu' «Caricamento…» (la lettura e' finita e ha portato il gettone)
  ux('UX-009','«Riprova» a programma ripartito: legge, e con una modifica non salvata la vista resta DIRTY con il valore scritto (la risposta e\' scartata)',await stato()==='DIRTY'&&await val('#p-porta')==='18889',await stato()+'|'+await val('#p-porta'));
  await salvaLoStesso();   // il gettone e' nuovo (il programma e' ripartito): la lettura l'ha preso
  ux('UX-009','dopo la riconnessione si salva davvero (gettone nuovo, impronta ancora valida perche\' il file non e\' cambiato)',!!(await aspettaStato('SAVED',8000))&&(await serverPunto()).porta===18889,await stato()+'|'+await testo('#imp-vista'));
  await sorte('UX-009','18889','salvato');
}

/* ===================== UX-010 · chiusura / uscita con modifiche non salvate ===================== */
{
  // (a) dentro la pagina: cambiare vista NON perde nulla e lo dice
  await scrivi('#p-porta','18888');
  await vaiA('letture');
  const av=await ev(()=>{const a=document.getElementById('avviso-modifiche');return {visibile:!a.hidden&&a.getClientRects().length>0,testo:a.textContent,annuncio:document.getElementById('annuncio').textContent};});
  ux('UX-010','uscendo da «Impostazioni» con modifiche non salvate compare l\'avviso scritto in alto, e viene annunciato',av.visibile&&/modifiche non salvate/.test(av.testo)&&/modifiche non salvate/.test(av.annuncio),JSON.stringify(av));
  await vaiA('impostazioni');
  ux('UX-010','tornando a «Impostazioni» il valore scritto c\'e\' ancora, lo stato e\' DIRTY e l\'avviso e\' sparito',await val('#p-porta')==='18888'&&await stato()==='DIRTY'&&!(await visibile('#avviso-modifiche')),await val('#p-porta')+'|'+await stato());
  await sorte('UX-010','18888','schermo','#p-porta');
  // senza modifiche, uscire dalla vista non fa comparire nessun avviso
  await scrivi('#p-porta','18889');await vaiA('letture');
  ux('UX-010','uscire dalla vista SENZA modifiche non mostra nessun avviso',!(await visibile('#avviso-modifiche')));
  await vaiA('impostazioni');
  // (b) chiudere la scheda: beforeunload
  const vecchia=page,p2=await nuovaPagina();page=p2;
  await apriImp(p2);
  let dialoghi=[];p2.on('dialog',async d=>{dialoghi.push(d.type());await d.accept();});
  await p2.click('#p-indirizzo');   // un gesto dell'utente, come in una sessione vera
  await p2.close({runBeforeUnload:true});
  ux('UX-010','chiudere la scheda SENZA modifiche non chiede nulla',dialoghi.length===0,JSON.stringify(dialoghi));
  const p3=await nuovaPagina();page=p3;
  await apriImp(p3);
  dialoghi=[];p3.on('dialog',async d=>{dialoghi.push(d.type());await d.dismiss();});
  await scrivi('#p-porta','18887');
  await p3.close({runBeforeUnload:true}).catch(()=>{});
  await wait(600);
  ux('UX-010','chiudere la scheda CON modifiche non salvate fa comparire la domanda del browser (beforeunload)',dialoghi.includes('beforeunload'),JSON.stringify(dialoghi));
  if(!p3.isClosed()){p3.removeAllListeners('dialog');p3.on('dialog',async d=>{await d.accept();});await p3.close({runBeforeUnload:true}).catch(()=>{});}
  page=vecchia;
}

/* ===================== UX-011 · configurazione cambiata da un'altra sessione ===================== */
{
  await rilegge();await aspettaStato('READY',8000);
  // (a) un'altra pagina cambia la porta; questa pagina ha scritto un altro valore: il salvataggio NON sovrascrive in silenzio
  await scrivi('#p-porta','18888');
  let r=await scriviAltra('/punto',puntoBase(18887));
  ux('UX-011','l\'altra sessione scrive la porta 18887',r.stato===200,JSON.stringify(r.corpo));
  const dopoAltra=(await altra()).impronta;
  await page.click('#p-prova-salva');await proveEsito();
  await page.click('#p-salva-lo-stesso');await aspettaStato('CONFLICT',8000);
  const c=await ev(()=>({pannello:!document.getElementById('imp-conflitto').hidden,frase:document.getElementById('imp-conflitto-frase').textContent,elenco:document.getElementById('imp-conflitto-elenco').textContent,porta:document.getElementById('p-porta').value,bottoni:['imp-conflitto-ricarica','imp-conflitto-sovrascrivi','imp-conflitto-continua'].map(i=>!!document.getElementById(i))}));
  ux('UX-011','il salvataggio con la configurazione cambiata da un\'altra sessione da\' 409 e lo stato CONFLICT con una frase chiara',c.pannello&&/è cambiata dopo che questa pagina l'ha letta/.test(c.frase),JSON.stringify(c));
  ux('UX-011','la pagina mostra ENTRAMBE le versioni: sul programma 18887, scritto qui 18888',/Porta: sul programma ora «18887», scritto qui «18888»/.test(c.elenco),c.elenco);
  ux('UX-011','sono offerte tre scelte: ricaricare, sovrascrivere, continuare a modificare',c.bottoni.every(Boolean),JSON.stringify(c.bottoni));
  ux('UX-011','nulla e\' stato scritto: l\'impronta sul programma e\' ancora quella dell\'altra sessione e la porta e\' 18887',(await altra()).impronta===dopoAltra&&(await serverPunto()).porta===18887);
  ux('UX-011','il valore scritto qui e\' ancora nel campo',c.porta==='18888');
  await sorte('UX-011','18888','schermo','#p-porta');
  // continuare a modificare: il pannello si chiude, la modifica resta
  await page.click('#imp-conflitto-continua');
  ux('UX-011','«Continua a modificare» chiude il pannello, resta DIRTY con il valore scritto',await stato()==='DIRTY'&&await val('#p-porta')==='18888'&&!(await visibile('#imp-conflitto')),await stato());
  // riaprire la vista con modifiche non salvate mentre l'altra sessione ha cambiato: la risposta e' scartata e la pagina lo dice
  await rilegge();await wait(800);
  ux('UX-011','riaprendo la vista la risposta e\' scartata (resta 18888) e la riga dice che la configurazione e\' cambiata altrove',await val('#p-porta')==='18888'&&/configurazione sul programma è cambiata/.test(await testo('#imp-vista')),await val('#p-porta')+'|'+await testo('#imp-vista'));
  // «Ricarica»: le modifiche si perdono, e la frase lo dice; il campo mostra quello del programma
  await page.click('#p-prova-salva');await proveEsito();
  await page.click('#p-salva-lo-stesso');await aspettaStato('CONFLICT',8000);
  await page.click('#imp-conflitto-ricarica');
  await aspettaStato('READY',5000);
  ux('UX-011','«Ricarica»: il campo mostra la porta del programma (18887), lo stato e\' READY e la frase dice che le modifiche sono state scartate',await val('#p-porta')==='18887'&&/scartate/.test(await testo('#imp-stato')),await val('#p-porta')+'|'+await testo('#imp-stato'));
  sorti.push({scenario:'UX-011',valore:'18888 (scartato con «Ricarica»)',tipo:'esplicito',ok:/scartate/.test(await testo('#imp-stato')),dettaglio:await testo('#imp-stato')});
  // «Sovrascrivi»: di proposito
  await scrivi('#p-porta','18889');
  await scriviAltra('/punto',puntoBase(18888));
  await page.click('#p-prova-salva');await proveEsito();
  await page.click('#p-salva-lo-stesso');await aspettaStato('CONFLICT',8000);
  await page.click('#imp-conflitto-sovrascrivi');
  ux('UX-011','«Salva lo stesso, sovrascrivendo»: il valore scritto qui (18889) e\' ora sul programma e lo stato e\' SAVED',!!(await aspettaStato('SAVED',8000))&&(await serverPunto()).porta===18889,await stato()+'|'+JSON.stringify(await serverPunto()));
  await sorte('UX-011','18889','salvato');
  // (b) un sensore rinominato da un'altra sessione mentre qui se ne modifica il nome
  await page.click('#mod-0');await until(()=>!!document.getElementById('m0-nome'),5000);
  await scrivi('#m0-nome','CO2 sala NUOVO');
  const s0=(await serverSensori())[0];
  r=await scriviAltra('/sensore',{...sensoreBase(s0.codice,'CO2 sala (altra sessione)',s0.indirizzo),nuovo:false});
  ux('UX-011','l\'altra sessione rinomina lo stesso sensore',r.stato===200,JSON.stringify(r.corpo));
  await page.click('#m0-invia');await aspettaStato('CONFLICT',8000);
  const e2=await ev(()=>document.getElementById('imp-conflitto-elenco').textContent);
  ux('UX-011','per il sensore il conflitto mostra il nome sul programma e quello scritto qui',/Nome: sul programma ora «CO2 sala \(altra sessione\)», scritto qui «CO2 sala NUOVO»/.test(e2),e2);
  ux('UX-011','il modulo del sensore resta aperto con il nome scritto',await val('#m0-nome')==='CO2 sala NUOVO');
  await page.click('#imp-conflitto-sovrascrivi');await aspettaStato('SAVED',8000);
  ux('UX-011','sovrascrivendo il sensore il nome scritto qui e\' sul programma',(await serverSensori())[0].nome==='CO2 sala NUOVO',JSON.stringify((await serverSensori())[0].nome));
  await sorte('UX-011','CO2 sala NUOVO','salvato');
  // (c) un client senza impronta continua a funzionare come prima (nessuna precondizione)
  r=await scriviAltra('/punto',puntoBase(18889),false);
  ux('UX-011','una scrittura SENZA impronta (un altro client) funziona come prima, anche con la configurazione cambiata',r.stato===200,JSON.stringify(r.corpo));
}

/* ===================== UX-012 · nessuna perdita silenziosa ===================== */
{
  // un modulo di sensore con testo non salvato NON viene chiuso da un salvataggio altrove (il punto di raccolta), ne' da una rilettura, ne' dal pulsante «Modifica»
  await rilegge();await aspettaStato('READY',8000);
  await page.click('#mod-0');await until(()=>!!document.getElementById('m0-nome'),5000);
  await scrivi('#m0-nome','Scritto e non salvato');
  await scrivi('#p-porta','18888');await salvaLoStesso();await wait(1200);
  await sorte('UX-012','18888','salvato');
  ux('UX-012','salvando il punto di raccolta il modulo del sensore con testo non salvato resta aperto con il testo',await val('#m0-nome')==='Scritto e non salvato'&&await visibile('#f-m0'),await val('#m0-nome'));
  ux('UX-012','e lo stato dice DIRTY (c\'e\' ancora una modifica in sospeso)',await stato()==='DIRTY',await stato());
  await rilegge();await wait(600);
  ux('UX-012','riaprire la vista non chiude ne\' riscrive il modulo del sensore',await val('#m0-nome')==='Scritto e non salvato'&&await visibile('#f-m0'),await val('#m0-nome'));
  await page.click('#mod-0');
  ux('UX-012','«Modifica» su un modulo con modifiche non lo chiude e dice come scartarle',await val('#m0-nome')==='Scritto e non salvato'&&/Chiudi senza salvare/.test(await testo('#imp-stato')),await testo('#imp-stato'));
  await sorte('UX-012','Scritto e non salvato','schermo','#m0-nome');
  // un'altra sessione AGGIUNGE un sensore: la lettura scartata non cambia la lista, il salvataggio da' CONFLICT e il testo resta
  await scriviAltra('/sensore',sensoreBase('temp-sala','Temperatura sala','sala/temp'));
  const prima=await ev(()=>document.querySelectorAll('#imp-corpo .voce').length);
  await rilegge();await wait(600);
  const dopo=await ev(()=>document.querySelectorAll('#imp-corpo .voce').length);
  ux('UX-012','la lettura scartata non ha aggiunto il nuovo sensore alla lista: la lista e\' quella di prima e il modulo resta',dopo===prima&&dopo===(await serverSensori()).length-1&&await val('#m0-nome')==='Scritto e non salvato',prima+' '+dopo);
  await page.click('#m0-invia');await aspettaStato('CONFLICT',8000);
  ux('UX-012','salvare dopo che l\'altra sessione ha aggiunto un sensore da\' CONFLICT e il testo resta',await val('#m0-nome')==='Scritto e non salvato'&&await stato()==='CONFLICT',await stato());
  await page.click('#imp-conflitto-sovrascrivi');await aspettaStato('SAVED',8000);
  ux('UX-012','sovrascrivendo, il nome e\' sul programma e l\'altro sensore (aggiunto altrove) non e\' stato tolto',(await serverSensori()).some(x=>x.nome==='Scritto e non salvato')&&(await serverSensori()).some(x=>x.codice==='temp-sala'));
  await sorte('UX-012','Scritto e non salvato','salvato');
  // togliere un sensore mentre un ALTRO ha un modulo non salvato e' rifiutato con una frase (gli indici della lista cambierebbero)
  await page.click('#mod-0');await until(()=>!!document.getElementById('m0-nome'),5000);
  await scrivi('#m0-nome','Da non perdere');
  await page.click('#togli-1');await page.click('#togli-si-1');await wait(500);
  ux('UX-012','togliere un altro sensore con un modulo non salvato aperto non invia nulla e dice di salvare o chiudere prima',/modifiche non salvate in un altro sensore/.test(await testo('#conf-e-1'))&&(await serverSensori()).some(x=>x.codice==='temp-sala')&&await val('#m0-nome')==='Da non perdere',await testo('#conf-e-1'));
  await sorte('UX-012','Da non perdere','schermo','#m0-nome');
  // «Chiudi senza salvare» e' lo scarto esplicito
  await page.click('#m0-chiudi');
  ux('UX-012','«Chiudi senza salvare» scarta di proposito (il modulo si chiude) e lo stato torna READY',!(await visibile('#f-m0'))&&!!(await aspettaStato('READY',3000)),await stato());
  sorti.push({scenario:'UX-012',valore:'Da non perdere (scartato con «Chiudi senza salvare»)',tipo:'esplicito',ok:!(await visibile('#f-m0')),dettaglio:'il pulsante dice «senza salvare»'});
  // PROVA FINALE: tutti i valori scritti in questo file
  const persi=sorti.filter(x=>!x.ok).map(x=>x.scenario+': '+JSON.stringify(x.valore)+' ('+x.tipo+') '+x.dettaglio);
  ux('UX-012','su TUTTI gli scenari ogni valore scritto e\' salvato, ancora a schermo, oppure scartato per scelta esplicita con la frase che lo dice: nessuna perdita silenziosa ('+sorti.length+' valori controllati: '+sorti.filter(x=>x.tipo==='salvato').length+' salvati, '+sorti.filter(x=>x.tipo==='schermo').length+' a schermo, '+sorti.filter(x=>x.tipo==='esplicito').length+' scartati per scelta)',persi.length===0,persi.join(' ;; '));
  ux('UX-012','la riga di stato non e\' rimasta su «Caricamento…»',(await testo('#imp-stato'))!=='Caricamento…');
}

/* ===================== finale ===================== */
ux('UX-000','nessun errore imprevisto della console ('+attesi+' risposte di errore o connessioni cadute attese)',consoleErr.length===0,consoleErr.join(' | '));
for(const id of Object.keys(perId).sort())console.log(id+' RISULTATO '+(perId[id].fail===0?'PASS':'FAIL')+' ('+perId[id].ok+' controlli riusciti, '+perId[id].fail+' falliti)');
console.log('TOTALE '+oks+' riusciti, '+fails+' falliti');
await browser.close();await stopProg();
process.exit(fails>0?1:0);
