// v0.4.37 · rilievo SP-2 della revisione del 03.12.2026, in un browser vero (Chrome senza schermo, puppeteer-core): un campo cambiato MENTRE «Prova e salva» sta provando
// non deve finire nel file. Il programma vero, un broker vero (amqtt, porta 18885); la risposta di /prova-collegamento e' trattenuta 2 secondi dal copione, e in quel tempo
// la porta nel campo diventa 18886 (chiusa). Atteso: nel file la porta PROVATA (18885), la frase «Collegato e salvato», il campo torna al valore salvato.
// Requisiti: Raccoglitore Release costruito, node >= 22, puppeteer-core, Chrome, python3 con amqtt.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_correzioni_v0437.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_WORK (default /tmp/racc0437_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const WORK=process.env.SWISSFM_WORK||'/tmp/racc0437_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,MQTT=18885,CHIUSA=18886,URL_='http://localhost:'+PORT+'/';
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,700):''));}};
const PY=`
import asyncio
from amqtt.broker import Broker
async def main():
    b=Broker({"listeners":{"default":{"type":"tcp","bind":"127.0.0.1:${MQTT}"}},"plugins":{"amqtt.plugins.authentication.AnonymousAuthPlugin":{"allow_anonymous":True}}})
    await b.start();print("broker pronto",flush=True);await asyncio.Event().wait()
asyncio.run(main())
`;
const broker=spawn('python3',['-c',PY],{stdio:['ignore',1,2]});
const env={...process.env,RACCOGLITORE_CONFIG:CFG,RACCOGLITORE_DB:DB,RACCOGLITORE_SENZA_BROWSER:'1',RACCOGLITORE_PORTA:String(PORT),NO_PROXY:'*',DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'};
let prog=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}try{broker.kill('SIGKILL');}catch{}});
process.on('uncaughtException',e=>{console.log('FAIL errore del copione: '+e.message+'\n'+e.stack);process.exit(2);});
const stopProg=()=>new Promise(res=>{if(!prog||prog.exitCode!==null){res();return;}const k=setTimeout(()=>prog.kill('SIGKILL'),20000);prog.once('exit',()=>{clearTimeout(k);res();});prog.kill('SIGTERM');});
const up=async()=>{try{const r=await fetch(URL_+'pagina/stato');return r.status===200;}catch{return false;}};
await wait(3000);
prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});
let started=false;for(let i=0;i<100&&!started;i++){started=await up();if(!started)await wait(300);}
t('il programma si avvia senza file di configurazione',started&&!existsSync(CFG));
const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH']});
const page=await browser.newPage();await page.setViewport({width:1100,height:900});
const bodies={};let held=0;
await page.setRequestInterception(true);
page.on('request',async r=>{
  const u=new URL(r.url());
  if(r.method()==='POST')bodies[u.pathname]=r.postData();
  if(u.pathname.endsWith('/prova-collegamento')){held++;await wait(2000);}   // the test «is running» for two seconds: time to change a field
  r.continue();
});
await page.goto(URL_,{waitUntil:'networkidle0'});
const ready=async()=>{for(let i=0;i<75;i++){if(await page.evaluate(()=>{const f=document.getElementById('p-indirizzo');return !!f&&f.value!=='';}).catch(()=>false))return true;await wait(200);}return false;};
t('la pagina mostra il modulo del punto di raccolta con localhost gia\' scritto',await ready());
const setPorta=v=>page.evaluate(x=>{const f=document.getElementById('p-porta');f.value=x;f.dispatchEvent(new Event('input',{bubbles:true}));f.dispatchEvent(new Event('change',{bubbles:true}));},String(v));
await setPorta(MQTT);
await page.evaluate(()=>document.getElementById('p-prova-salva').click());
await wait(700);
t('la prova e\' in corso (richiesta trattenuta dal copione)',held===1&&await page.evaluate(()=>document.getElementById('p-prova-salva').getAttribute('aria-busy')==='true'));
await setPorta(CHIUSA);
t('il campo della porta e\' stato cambiato durante la prova',await page.evaluate(()=>document.getElementById('p-porta').value)===String(CHIUSA));
let esito='';for(let i=0;i<100;i++){esito=await page.evaluate(()=>document.getElementById('p-esito').textContent);if(/Collegato e salvato|Non è stato salvato/.test(esito))break;await wait(200);}
t('la prova riesce e la pagina dice «Collegato e salvato»',/Collegato e salvato/.test(esito),esito);
const provato=JSON.parse(bodies['/pagina/configurazione/prova-collegamento']||'{}'),salvato=JSON.parse(bodies['/pagina/configurazione/punto']||'{}');
t('alla rotta del salvataggio vanno indirizzo, porta, utente e TLS della prova (porta '+MQTT+', non '+CHIUSA+')',String(salvato.porta)===String(MQTT)&&salvato.indirizzo===provato.indirizzo&&salvato.utente===provato.utente&&salvato.tls===provato.tls,JSON.stringify({provato,salvato}));
const file=readFileSync(CFG,'utf8');
t('nel file c\'e\' la porta provata',new RegExp('"porta"\\s*:\\s*'+MQTT+'\\b').test(file)&&!file.includes(String(CHIUSA)),file.slice(0,400));
t('dopo il salvataggio il campo mostra la porta salvata, non quella scritta durante la prova',await page.evaluate(()=>document.getElementById('p-porta').value)===String(MQTT));
let coll=false;for(let i=0;i<150&&!coll;i++){coll=await page.evaluate(()=>/Collegato al punto/.test(document.body.innerText));if(!coll)await wait(200);}
t('il programma si collega davvero al punto di raccolta provato',coll);
console.log('     corpo provato: '+JSON.stringify({...provato,password:undefined})+' · corpo salvato: porta '+salvato.porta);
await browser.close();await stopProg();try{broker.kill('SIGKILL');}catch{}
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
process.exit(fails?1:0);
