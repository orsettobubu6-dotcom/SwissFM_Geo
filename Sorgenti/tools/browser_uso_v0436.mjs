// v0.4.36 · «Uso semplice, secondo giro» (docs/designs/analisi-telemetria.md, sezione 18) in un browser vero (Chrome senza schermo, puppeteer-core). Il primo avvio SENZA file di
// configurazione, fatto solo da tastiera (Tab, Invio, Esc e i campi scritti) con le novita' della 0.4.36: indirizzo e porta gia' scritti (localhost, 1883), un solo pulsante «Prova e salva»,
// «Ascolta tutto per 30 secondi» per trovare l'indirizzo del sensore, i passi compatti. CONTA E STAMPA IL NUMERO DI AZIONI dal primo avvio alla prima lettura visibile in «Adesso»
// (Invio e campi riempiti; i Tab si contano a parte) e MISURA, a 390 px, la posizione Y del primo campo del passo in corso (prima: 1176 px, misurata allo stesso modo sulla 0.4.35).
// Poi, punto per punto: i passi dicono la verita' (18.10), «da fare» col cerchio vuoto (18.2), «Prima lettura: in attesa / arrivata» (18.1), il motivo di «da verificare» in «Adesso»
// con una lettura vera dopo un riavvio (18.3), il grafico con una sola lettura (18.9), la frase «su questo computer nessun punto di raccolta risponde» e «Salva lo stesso» (18.6, 18.7),
// «Ascolta tutto» annullato, 390 px e tema scuro, console pulita. Fa tutto da sola: cartella nuova, broker MQTT vero (amqtt, porta 18885, due sensori che pubblicano ogni secondo),
// il Raccoglitore sulla porta 18766 con RACCOGLITORE_SENZA_BROWSER=1, Chrome. Non avvia SwissFM Geo e non usa le porte vietate.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_uso_v0436.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0436), SWISSFM_WORK (default /tmp/racc0436_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import net from 'node:net';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0436',WORK=process.env.SWISSFM_WORK||'/tmp/racc0436_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,MQTT=18885,CHIUSA=18886,URL_='http://localhost:'+PORT+'/';
const Y_PRIMA=1176;   // v0.4.35, misurata con lo stesso metodo (390 px, primo avvio, #p-indirizzo: getBoundingClientRect().top+scrollY)
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});mkdirSync(SHOTS,{recursive:true});
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,700):''));}};
const info=s=>console.log('     '+s);
const until=async(p,fn,ms=20000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(200);}return v;};
// v0.4.43 (O-6) · the same with a short pause: for the one reading that shows its reason for only 30 seconds after a connection (18.3)
const untilFast=async(p,fn,ms=20000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(50);}return v;};

/* ---------- il broker vero e un sensore che pubblica (un solo processo python) ---------- */
const PY=`
import asyncio,threading,time,json,sys
from amqtt.broker import Broker
import paho.mqtt.client as mqtt
async def main():
    b=Broker({"listeners":{"default":{"type":"tcp","bind":"127.0.0.1:${MQTT}"}},"plugins":{"amqtt.plugins.authentication.AnonymousAuthPlugin":{"allow_anonymous":True}}})
    await b.start()
    def pub():
        time.sleep(2)
        p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",${MQTT});p.loop_start()
        while True:
            p.publish("sala/prova/clima",json.dumps({"co2":812,"temperatura":21.5}),qos=0);p.publish("sala/prova/num","19.5",qos=0);time.sleep(1)
    threading.Thread(target=pub,daemon=True).start()
    print("broker pronto",flush=True)
    await asyncio.Event().wait()
asyncio.run(main())
`;
// v0.4.42 (correction cycle 1): the ports the test relies on are VERIFIED, not assumed: 18885 must be free (the broker will take it), 18886 must be closed (nobody listens: «Prova e salva» must fail there)
const portaLibera=p=>new Promise(res=>{const sv=net.createServer();sv.once('error',()=>res(false));sv.listen(p,'127.0.0.1',()=>sv.close(()=>res(true)));});
const portaChiusa=p=>new Promise(res=>{const c=net.connect(p,'127.0.0.1');c.once('connect',()=>{c.destroy();res(false);});c.once('error',()=>res(true));});
if(!await portaLibera(MQTT)||!await portaChiusa(CHIUSA)||!await portaLibera(PORT)){console.log('FAIL le porte non sono come servono: '+MQTT+' libera='+await portaLibera(MQTT)+', '+CHIUSA+' chiusa='+await portaChiusa(CHIUSA)+', '+PORT+' libera='+await portaLibera(PORT));process.exit(2);}
t('prima di cominciare la porta '+MQTT+' (broker) e la '+PORT+' sono libere e la '+CHIUSA+' e\' chiusa',true);
let brokerOut='';let brokerPronto=null;
const broker=spawn('python3',['-c',PY],{stdio:['ignore','pipe',2]});
brokerPronto=new Promise(res=>{broker.stdout.on('data',d=>{brokerOut+=d;if(/broker pronto/.test(brokerOut))res(true);});broker.once('exit',()=>res(false));setTimeout(()=>res(false),30000);});
const env={...process.env,RACCOGLITORE_CONFIG:CFG,RACCOGLITORE_DB:DB,RACCOGLITORE_SENZA_BROWSER:'1',RACCOGLITORE_PORTA:String(PORT),NO_PROXY:'*',DOTNET_CLI_TELEMETRY_OPTOUT:'1',DOTNET_NOLOGO:'1'};
let prog=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}try{broker.kill('SIGKILL');}catch{}});
process.on('uncaughtException',e=>{console.log('FAIL errore del copione: '+e.message+'\n'+e.stack);process.exit(2);});
const startProg=()=>{prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});};
const stopProg=()=>new Promise(res=>{if(!prog||prog.exitCode!==null){res();return;}const k=setTimeout(()=>prog.kill('SIGKILL'),20000);prog.once('exit',()=>{clearTimeout(k);res();});prog.kill('SIGTERM');});
const up=async()=>{try{const r=await fetch(URL_+'pagina/stato');return r.status===200;}catch{return false;}};
// the broker is ready when it SAYS so («broker pronto»), not after a fixed time; then its port is really open and the closed one is still closed
const pronto=await brokerPronto;
t('il broker dice «broker pronto» e la sua porta '+MQTT+' e\' aperta; la '+CHIUSA+' resta chiusa',pronto&&!await portaLibera(MQTT)&&await portaChiusa(CHIUSA),brokerOut);
if(!pronto){process.exit(2);}
t('il file di configurazione non esiste: si parte da zero',!existsSync(CFG));
prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});
let started=false;for(let i=0;i<100&&!started;i++){started=await up();if(!started)await wait(300);}
t('il programma si avvia senza file di configurazione e senza aprire il browser',started);

/* ---------- browser ---------- */
const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const page=await browser.newPage();
await page.setViewport({width:1100,height:900});
const consoleErr=[],expected=[];let exp400=0;
let riavvio=false,expGiu=0;   // while the script itself closes and opens the program again, a request of the page that finds nobody is expected (counted, not hidden)
page.on('console',m=>{if(m.type()==='error'){const x=m.text();if(/Failed to load resource: the server responded with a status of (400|409)/.test(x))exp400++;else if(riavvio&&/ERR_CONNECTION_REFUSED/.test(x))expGiu++;else consoleErr.push(x);}});
page.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
page.on('response',r=>{if(r.status()>=400&&![400,409].includes(r.status()))consoleErr.push('risposta '+r.status()+' '+new URL(r.url()).pathname+new URL(r.url()).search);});
const reqs=[],reqsHost=[];page.on('request',r=>{const u=new URL(r.url());reqs.push(r.method()+' '+u.pathname);if(u.protocol!=='data:')reqsHost.push(u.host);});
const shot=async n=>{await page.screenshot({path:SHOTS+'/'+n+'.png'});};

/* ---------- conteggio delle azioni ---------- */
let invii=0,campi=0,tabs=0;
const focusOk=async(what)=>{await wait(250);const x=await page.evaluate(()=>{const a=document.activeElement;return a&&a!==document.body?(a.id||a.tagName):null;});t('il fuoco non e\' sul corpo dopo: '+what,x!==null,'fuoco: '+x);return x;};
const activeIs=sel=>page.evaluate(s=>{const a=document.activeElement;return !!a&&a.matches(s);},sel);
async function tabTo(sel,max=150){for(let i=0;i<max;i++){if(await activeIs(sel))return true;await page.keyboard.press('Tab');tabs++;}return await activeIs(sel);}
async function invio(what,sel){const ok=await tabTo(sel);t('con la tastiera si arriva a: '+what,ok,sel);await page.keyboard.press('Enter');invii++;}
async function scrivi(what,sel,text){const ok=await tabTo(sel);t('con la tastiera si arriva al campo: '+what,ok,sel);await page.keyboard.type(text);campi++;}

const pronta=()=>until(page,()=>document.getElementById('imp-corpo')&&document.getElementById('f-punto')!==null&&document.getElementById('p-indirizzo').value!=='',15000);
await page.goto(URL_,{waitUntil:'load'});
await pronta();

/* ===== 18.8 · passi compatti e posizione del primo campo a 390 px (prima di toccare qualunque cosa) ===== */
// (come nella misura della 0.4.35: telefono emulato, 390 px. Passare al telefono emulato e tornare indietro ricarica la pagina: il primo avvio contato comincia DOPO)
await page.setViewport({width:390,height:844,isMobile:true,deviceScaleFactor:2});await wait(500);await pronta();
const y390=await page.evaluate(()=>{const f=document.getElementById('p-indirizzo');return {y:Math.round(f.getBoundingClientRect().top+scrollY),h:Math.round(document.getElementById('passi').getBoundingClientRect().height)};});
info('POSIZIONE Y del primo campo del passo in corso a 390 px: prima (0.4.35) '+Y_PRIMA+' px, dopo (0.4.36) '+y390.y+' px; differenza '+(Y_PRIMA-y390.y)+' px');
t('18.8 a 390 px il primo campo del passo in corso si raggiunge scorrendo meno di prima ('+y390.y+' < '+Y_PRIMA+')',y390.y<Y_PRIMA,JSON.stringify(y390));
await shot('01_primi_passi_390');
await page.setViewport({width:1100,height:900});await wait(300);
const T0=Date.now();
await page.goto(URL_,{waitUntil:'load'});
await page.evaluate(()=>{window.__nonRicaricata=1;});
await pronta();
await shot('02_primi_passi_desktop');

/* ===== primo avvio: che cosa si vede ===== */
const stPassi=()=>page.evaluate(()=>{const vis=e=>!!e&&e.getClientRects().length>0;const out={mostrati:getComputedStyle(document.getElementById('passi')).display!=='none',righe:[],aperti:[],forme:[],alt:[],modifica:[]};
  for(const n of [1,2,3]){const li=document.getElementById('passo-'+n);out.righe.push(document.getElementById('passo-'+n+'-t').textContent);out.aperti.push(vis(document.getElementById('passo-'+n+'-corpo')));
    out.forme.push(li.querySelector('.passo-forma svg').getAttribute('data-forma'));out.alt.push(Math.round(li.getBoundingClientRect().height));const b=document.getElementById('passo-'+n+'-apri');out.modifica.push(!!b&&vis(b));}
  out.titolo=document.getElementById('t-impostazioni').textContent;out.nav=document.getElementById('b-impostazioni').textContent;return out;});
const v1=await stPassi();
t('al primo avvio la pagina si apre da sola su «Primi passi» (vista aperta, pulsante e titolo)',await page.evaluate(()=>!document.getElementById('vista-impostazioni').hidden)&&v1.nav==='Primi passi'&&v1.titolo==='Primi passi',JSON.stringify(v1));
t('18.1 i tre passi: «1 · Punto di raccolta: da fare», «2 · Primo sensore: da fare», «3 · Prima lettura: in attesa» (mai «Fatto: da fare»)',v1.mostrati&&v1.righe.join('|')==='1 · Punto di raccolta: da fare|2 · Primo sensore: da fare|3 · Prima lettura: in attesa',v1.righe.join('|'));
t('18.8 solo il passo in corso (il primo) e\' aperto con il suo modulo; gli altri due sono una riga ciascuno',v1.aperti.join()==='true,false,false'&&v1.alt[1]<=60&&v1.alt[2]<=60&&await page.evaluate(()=>document.getElementById('passo-1-corpo').contains(document.getElementById('f-punto'))),JSON.stringify(v1));
t('18.8 i passi che vengono dopo non hanno un modulo raggiungibile (i campi del sensore non sono a schermo)',await page.evaluate(()=>document.getElementById('n-nome').getClientRects().length===0&&document.getElementById('passo-2-apri').getClientRects().length===0));
const forme=await page.evaluate(()=>({passi:[...document.querySelectorAll('#passi .passo-forma svg')].map(s=>({k:s.getAttribute('data-forma'),pol:s.querySelectorAll('polygon').length,fill:s.querySelector('circle')?s.querySelector('circle').getAttribute('fill'):null,stroke:s.querySelector('circle')?getComputedStyle(s.querySelector('circle')).stroke:null})),
  riep:{k:document.querySelector('#riepilogo svg').getAttribute('data-forma'),pol:document.querySelectorAll('#riepilogo polygon').length,txt:document.getElementById('riepilogo').textContent},
  coll:{k:document.querySelector('#collegamento svg').getAttribute('data-forma'),pol:document.querySelectorAll('#collegamento polygon').length,txt:document.getElementById('collegamento').textContent}}));
t('18.2 «da fare» e «in attesa»: cerchio vuoto grigio (nessun riempimento, nessun triangolo) con la parola accanto',forme.passi.length===3&&forme.passi.every(f=>f.k==='da-fare'&&f.pol===0&&f.fill==='none'&&/rgb/.test(f.stroke)),JSON.stringify(forme.passi));
t('18.2 la riga «Nessun sensore ancora: cominciare dai «Primi passi»» non usa il triangolo di avviso',/Nessun sensore ancora/.test(forme.riep.txt)&&forme.riep.pol===0&&forme.riep.k==='da-fare',JSON.stringify(forme.riep));
t('18.2 lo stato «Da configurare» non usa il triangolo di avviso',/Da configurare/.test(forme.coll.txt)&&forme.coll.pol===0&&forme.coll.k==='da-fare',JSON.stringify(forme.coll));
const p0=await page.evaluate(()=>({i:document.getElementById('p-indirizzo').value,p:document.getElementById('p-porta').value,ph:document.getElementById('p-indirizzo').getAttribute('placeholder'),uno:[...document.querySelectorAll('#f-punto .azioni-form button')].filter(b=>b.getClientRects().length>0).map(b=>b.textContent),
  vecchi:!!document.getElementById('p-prova')||!!document.getElementById('p-salva'),tipo:document.getElementById('p-prova-salva').type,dis:document.getElementById('p-prova-salva').disabled,stesso:document.getElementById('p-salva-lo-stesso').getClientRects().length,cose:document.getElementById('p-cose').textContent}));
t('18.5 indirizzo e porta sono gia\' scritti come valori veri: «localhost» e «1883» (non un esempio in grigio)',p0.i==='localhost'&&p0.p==='1883'&&p0.ph===null,JSON.stringify(p0));
t('18.5 nulla e\' salvato finche\' non si salva: il file di configurazione non esiste ancora',!existsSync(CFG));
t('18.6 un solo pulsante «Prova e salva» (niente «Prova il collegamento» + «Salva il punto di raccolta»), gia\' attivo; «Salva lo stesso» non si vede',p0.uno.join('|')==='Prova e salva'&&!p0.vecchi&&p0.tipo==='submit'&&!p0.dis&&p0.stesso===0,JSON.stringify(p0));
t('18.7 sotto il titolo una riga fissa: il punto di raccolta e\' un «broker MQTT, per esempio Mosquitto»',/broker MQTT, per esempio Mosquitto/.test(p0.cose),p0.cose);
const lab=await page.evaluate(()=>{const bad=[];for(const i of document.querySelectorAll('#imp-corpo input,#imp-corpo select')){if(!i.id||!document.querySelector('label[for="'+i.id+'"]'))bad.push(i.name||i.id);if(!i.getAttribute('aria-describedby'))bad.push('descr:'+(i.name||i.id));}return bad;});
t('ogni campo ha una vera <label for> e un aria-describedby',lab.length===0,lab.join(','));

/* ===== IL PRIMO AVVIO, SOLO DA TASTIERA (contato) ===== */
// 1 · il punto di raccolta: l'indirizzo «localhost» e' gia' scritto. Il broker di prova e' alla porta 18885, quindi QUI si riscrive la porta: con la porta di tutti i giorni (1883,
//     gia' scritta) questo campo non si tocca e l'azione non c'e'.
const ok0=await tabTo('#p-porta');t('con la tastiera si arriva al campo: porta',ok0);
await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type(String(MQTT));campi++;
const campiPorta=1;
await invio('«Prova e salva»','#p-prova-salva');
const salvato=await until(page,()=>/fatto$/.test(document.getElementById('passo-1-t').textContent)&&document.activeElement.id==='n-indirizzo',25000);   // v0.4.38 (20.B): il primo campo del passo 2 e' l'indirizzo, non piu' il nome
t('18.6 «Prova e salva»: la prova riesce e il punto e\' salvato con UNA azione; il passo 1 diventa «fatto»',!!salvato&&existsSync(CFG),await page.evaluate(()=>document.getElementById('passo-1-t').textContent+' / fuoco '+document.activeElement.id+' / '+document.getElementById('p-esito').textContent));
const d1=JSON.parse(readFileSync(CFG,'utf8'));
t('nel file: «localhost» (proposto, mai scritto a mano) e la porta di prova',d1.punto_di_raccolta.indirizzo==='localhost'&&d1.punto_di_raccolta.porta===MQTT,JSON.stringify(d1.punto_di_raccolta));
const v2=await stPassi();
t('18.8 il passo 1 si chiude in una riga con «Modifica», il passo 2 si apre con il suo modulo e il fuoco e\' sul suo primo campo',v2.aperti.join()==='false,true,false'&&v2.modifica[0]&&v2.alt[0]<=60&&await activeIs('#n-indirizzo'),JSON.stringify(v2));   // v0.4.38 (20.B)
t('18.2 il passo fatto ha il cerchio pieno, gli altri il cerchio vuoto',v2.forme.join()==='fatto,da-fare,da-fare',v2.forme.join());
t('l\'esito del salvataggio e\' scritto in alto nella vista (il passo 1 si e\' chiuso) con una frase',/Collegato e salvato/.test(await page.evaluate(()=>document.getElementById('imp-stato').textContent)));
await focusOk('«Prova e salva»');
const coll=await until(page,()=>/Collegato al punto/.test(document.body.innerText),30000);
t('lo stato in alto passa a «Collegato al punto di raccolta» da solo',!!coll);

// 2 · il primo sensore: il nome, poi «Ascolta tutto per 30 secondi» (l'indirizzo non si scrive)
await scrivi('nome del sensore','#n-nome','CO₂ sala prova');
const a0=await page.evaluate(()=>({asc:document.getElementById('n-ascolta').disabled,prova:document.getElementById('n-prova').disabled,m:document.getElementById('n-prova-motivo').textContent,d:document.getElementById('n-prova').getAttribute('aria-describedby')}));
t('18.4 «Ascolta tutto per 30 secondi» si puo\' premere senza indirizzo; «Prova» e\' disattivato e dice perche\'',!a0.asc&&a0.prova&&/Ascolta tutto/.test(a0.m)&&a0.d==='n-prova-motivo',JSON.stringify(a0));
const nLet0=reqs.length;
await invio('«Ascolta tutto per 30 secondi»','#n-ascolta');
const tAsc=Date.now();
const inCorso=await until(page,()=>/in corso/.test(document.getElementById('n-ascolto-stato').textContent)&&/Ancora \d+ secondi/.test(document.getElementById('n-ascolto-tempo').textContent)&&document.getElementById('n-annulla').getClientRects().length>0?document.getElementById('n-ascolto-tempo').textContent:null,5000);
t('18.4 durante l\'ascolto: lo dice (regione viva), mostra i secondi che restano e offre «Annulla l\'ascolto»',!!inCorso&&await page.evaluate(()=>document.getElementById('n-annulla').textContent==='Annulla l\'ascolto'&&document.getElementById('n-ascolto-stato').getAttribute('aria-live')==='polite'&&!document.getElementById('n-ascolto-tempo').hasAttribute('aria-live')),inCorso);
const elenco=await until(page,()=>{const b=[...document.querySelectorAll('#n-elenco button[data-indirizzo]')];return b.length?b.map(x=>({a:x.dataset.indirizzo,d:document.getElementById(x.getAttribute('aria-describedby')).textContent,l:x.getAttribute('aria-label')})):null;},45000);
const durata=(Date.now()-tAsc)/1000;
t('18.4 dopo 30 secondi (misurati: '+durata.toFixed(1)+' s) compare l\'elenco degli indirizzi che hanno trasmesso',!!elenco&&durata>=28&&durata<=40,JSON.stringify(elenco));
// v0.4.38 (20.D): accanto all'indirizzo non c'e' piu' il messaggio grezzo ma che cosa dice, in parole («co2 = 812, temperatura = 21,5», «19,5»)
t('18.4 l\'elenco ha i due indirizzi che trasmettono, ciascuno con il numero di messaggi e l\'ultimo messaggio (dalla 0.4.38 in parole)',!!elenco&&elenco.map(x=>x.a).join('|')==='sala/prova/clima|sala/prova/num'&&/^\d+ messaggi · ultimo: co2 = 812, temperatura = 21,5$/.test(elenco[0].d)&&/^\d+ messaggi · ultimo: 19,5$/.test(elenco[1].d)&&elenco.every(x=>/^Usa l'indirizzo /.test(x.l)),JSON.stringify(elenco));
t('18.4 la frase dice quanti indirizzi (regione viva) e il conto alla rovescia e\' sparito',/In 30 secondi hanno trasmesso 2 indirizzi/.test(await page.evaluate(()=>document.getElementById('n-ascolto-stato').textContent))&&await page.evaluate(()=>document.getElementById('n-ascolto-tempo').textContent===''&&document.getElementById('n-annulla').getClientRects().length===0));
await focusOk('«Ascolta tutto per 30 secondi»');
await shot('03_ascolta_tutto_elenco');
await invio('l\'indirizzo trovato «sala/prova/clima»','#n-elenco button[data-indirizzo="sala/prova/clima"]');
const scelto=await page.evaluate(()=>({ind:document.getElementById('n-indirizzo').value,fuoco:document.activeElement.id,elenco:document.getElementById('n-elenco').getClientRects().length,nomi:[...document.querySelectorAll('#n-esito button[data-nome]')].map(b=>b.dataset.nome).join(','),testo:document.getElementById('n-esito').textContent,stato:document.getElementById('n-ascolto-stato').textContent,prova:document.getElementById('n-prova').disabled}));
t('18.4 scegliere un indirizzo lo scrive nel campo «Indirizzo del sensore» (e ora «Prova» si puo\' premere)',scelto.ind==='sala/prova/clima'&&!scelto.prova&&/Scelto l'indirizzo «sala\/prova\/clima»/.test(scelto.stato),JSON.stringify(scelto));
t('18.4 e prosegue come il risultato di «Prova»: il messaggio ricevuto e i nomi dei valori proposti (co2, temperatura)',/messaggio/i.test(scelto.testo)&&/co2/.test(scelto.nomi)&&/temperatura/.test(scelto.nomi),JSON.stringify(scelto));
t('18.4 l\'elenco se ne va e il fuoco passa al risultato (mai sul corpo)',scelto.elenco===0&&scelto.fuoco==='n-esito',JSON.stringify(scelto));
await invio('il nome del valore proposto «co2»','#n-esito button[data-nome="co2"]');
const val=await page.evaluate(()=>({v:document.getElementById('n-valore').value,pr:document.querySelector('#n-esito button[data-nome="co2"]').getAttribute('aria-pressed'),tipo:document.getElementById('n-tipo_di_misura').value,nota:document.getElementById('n-tipo-proposto').textContent}));
t('scegliere il nome proposto lo scrive nel campo «Nome del valore nel messaggio» e propone il tipo di misura «CO₂ (ppm)»',val.v==='co2'&&val.pr==='true'&&val.tipo==='co2'&&/CO₂ \(ppm\)/.test(val.nota),JSON.stringify(val));
await shot('04_indirizzo_scelto');
const tAggiungi=Date.now();
await invio('«Aggiungi il sensore»','#n-invia');
const riga=await until(page,()=>{const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>/CO₂ sala prova/.test(x.textContent));return r&&/812/.test(r.textContent)?r.textContent:null;},60000);
const tPrima=Date.now()-tAggiungi,tTot=Date.now()-T0;
t('la prima lettura compare in «Adesso» senza ricaricare la pagina (valore 812)',!!riga,riga);
t('la pagina non e\' stata ricaricata (il segno messo prima c\'e\' ancora)',await page.evaluate(()=>window.__nonRicaricata===1));
t('dopo il primo sensore si e\' portati in «Adesso» e il fuoco e\' sul pulsante della vista',await page.evaluate(()=>!document.getElementById('vista-letture').hidden&&document.activeElement.id==='b-letture'));
await focusOk('«Aggiungi il sensore»');
const azioni=invii+campi,invioPrima=invii,campiPrima=campi,tabsPrima=tabs;   // frozen here: the later steps of the script are not part of the first run
info('AZIONI dal primo avvio alla prima lettura visibile: '+azioni+' = '+invii+' Invio + '+campi+' campi riempiti (piu\' '+tabs+' pressioni di Tab per spostarsi, 0 clic del mouse)');
info('con la porta di tutti i giorni (1883, gia\' scritta) il campo della porta non si tocca: '+(azioni-campiPorta)+' azioni = '+invii+' Invio + '+(campi-campiPorta)+' campo. Nella 0.4.35: 9 con la porta di prova, 8 con la 1883.');
info('tempo dal primo avvio della pagina: '+(tTot/1000).toFixed(1)+' s (di cui 30 s di ascolto); dall\'ultimo Invio alla lettura visibile: '+(tPrima/1000).toFixed(1)+' s');
t('numero di azioni misurato: 7 (5 Invio + 2 campi: la porta di prova e il nome); 6 con la porta 1883',azioni===7&&invii===5&&campi===2,azioni+' = '+invii+'+'+campi);
t('nessuna scrittura oltre alle richieste della pagina: tutte sotto /pagina/configurazione (mai sotto /api)',!reqs.some(r=>/^POST /.test(r)&&!/\/pagina\/configurazione\//.test(r))&&!reqs.some(r=>/\/api\//.test(r)),reqs.filter(r=>/^POST /.test(r)).join(' | '));
t('18.4 «Ascolta tutto» e\' UNA richiesta POST a /pagina/configurazione/ascolta-tutto',reqs.slice(nLet0).filter(r=>r==='POST /pagina/configurazione/ascolta-tutto').length===1);
t('18.4 «Ascolta tutto» non ha scritto nulla nel file (un solo sensore, quello aggiunto dopo)',JSON.parse(readFileSync(CFG,'utf8')).sensori.length===1&&JSON.parse(readFileSync(CFG,'utf8')).sensori[0].indirizzo==='sala/prova/clima');

/* ===== 18.9 · una sola lettura: la frase al posto del grafico ===== */
const una=await until(page,()=>{const g=document.getElementById('grafico');return /Una sola lettura: il grafico compare dalla seconda\./.test(g.textContent)?{t:g.textContent,svg:g.querySelectorAll('svg').length}:null;},15000);
t('18.9 con una sola lettura: «Una sola lettura: il grafico compare dalla seconda.» al posto del disegno',!!una&&una.svg===0&&una.t.trim()==='Una sola lettura: il grafico compare dalla seconda.',JSON.stringify(una)+' / '+await page.evaluate(()=>document.getElementById('grafico').textContent));
await shot('05_prima_lettura_adesso');

/* ===== 18.10 · i passi dicono la verita' ===== */
const riep1=await until(page,()=>/^1 sensore trasmette/.test(document.getElementById('riepilogo').textContent.trim())?document.getElementById('riepilogo').textContent.trim():null,30000);
t('riga di sintesi: «1 sensore trasmette», con il cerchio pieno',!!riep1&&await page.evaluate(()=>document.querySelector('#riepilogo svg').getAttribute('data-forma')==='fatto'),riep1);
await invio('vista «Impostazioni»','#b-impostazioni');
await until(page,()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('n-nome').getClientRects().length>0,10000);
const nascosti=()=>page.evaluate(()=>{const p=document.getElementById('passi');return {attr:p.hidden,display:getComputedStyle(p).display,alt:Math.round(p.getBoundingClientRect().height),titolo:document.getElementById('t-impostazioni').textContent,nav:document.getElementById('b-impostazioni').textContent,
  punto:document.getElementById('sez-punto').parentNode.id,sens:document.getElementById('sez-sensori').parentNode.id,h3:document.getElementById('t-punto').getClientRects().length>0&&document.getElementById('t-sensori-imp').getClientRects().length>0};});
const n1=await nascosti();
t('18.10 con un sensore e una lettura i passi sono spariti DAVVERO (display none, altezza 0: nella 0.4.35 restavano a schermo con «da fare»)',n1.attr&&n1.display==='none'&&n1.alt===0,JSON.stringify(n1));
t('18.10 la vista si chiama «Impostazioni», con le due sezioni intere e i loro titoli',n1.titolo==='Impostazioni'&&n1.nav==='Impostazioni'&&n1.punto==='imp-sezioni'&&n1.sens==='imp-sezioni'&&n1.h3,JSON.stringify(n1));
await focusOk('apertura di «Impostazioni»');
// il secondo sensore: non trasmette mai (lo stato della schermata 06 della 0.4.35)
await scrivi('nome del secondo sensore','#n-nome','Sensore sbagliato');
await scrivi('indirizzo del secondo sensore','#n-indirizzo','sala/prova/mai');
await page.keyboard.press('Enter');
const riep2=await until(page,()=>/non ha mai trasmesso/.test(document.getElementById('riepilogo').textContent)?document.getElementById('riepilogo').textContent.trim():null,30000);
t('riga di sintesi: «1 sensore trasmette · 1 sensore non ha mai trasmesso (controllare l\'indirizzo)», con il triangolo (e\' un avviso)',riep2==='1 sensore trasmette · 1 sensore non ha mai trasmesso (controllare l\'indirizzo)'&&await page.evaluate(()=>document.querySelector('#riepilogo svg').getAttribute('data-forma')==='avviso'),riep2);
const n2=await nascosti();
t('18.10 lo stato della schermata 06: un sensore trasmette e uno no; i passi NON si vedono (sono tutti fatti)',n2.display==='none'&&n2.alt===0&&n2.titolo==='Impostazioni',JSON.stringify(n2));
await focusOk('invio del modulo con Invio');
// 18.9 · il sensore senza letture: la frase di prima
await page.evaluate(()=>document.getElementById('b-letture').click());
await until(page,()=>document.querySelectorAll('#tabella button.sensore').length===2,10000);
await page.evaluate(()=>[...document.querySelectorAll('#tabella button.sensore')].find(b=>/sbagliato/.test(b.textContent)).click());
const zero=await until(page,()=>/Nessuna lettura valida nelle ultime 24 ore\./.test(document.getElementById('grafico').textContent)?document.getElementById('grafico').textContent:null,10000);
t('18.9 con zero letture resta la frase di prima: «Nessuna lettura valida nelle ultime 24 ore.»',!!zero,await page.evaluate(()=>document.getElementById('grafico').textContent));
await page.evaluate(()=>[...document.querySelectorAll('#tabella button.sensore')].find(b=>/CO₂/.test(b.textContent)).click());
// si toglie il sensore che trasmette: resta solo quello che non ha mai trasmesso -> tornano i passi, 1 e 2 fatti, il 3 in attesa
await page.evaluate(()=>document.getElementById('b-impostazioni').click());
await until(page,()=>!document.getElementById('vista-impostazioni').hidden&&document.querySelectorAll('.lista-sensori .voce').length===2,10000);
await page.evaluate(()=>document.getElementById('b-impostazioni').focus());
await tabTo('#togli-0');await page.keyboard.press('Enter');await tabTo('#togli-si-0');await page.keyboard.press('Enter');
const v3=await until(page,()=>getComputedStyle(document.getElementById('passi')).display!=='none'&&/in attesa/.test(document.getElementById('passo-3-t').textContent)?1:null,15000)&&await stPassi();
t('18.10 un sensore che non ha mai trasmesso: «1 · … fatto», «2 · Primo sensore: fatto», «3 · Prima lettura: in attesa» (non piu\' «da fare» con un sensore presente)',!!v3&&v3.righe.join('|')==='1 · Punto di raccolta: fatto|2 · Primo sensore: fatto|3 · Prima lettura: in attesa'&&v3.forme.join()==='fatto,fatto,da-fare',JSON.stringify(v3));
t('18.10 finche\' manca la prima lettura la vista si chiama di nuovo «Primi passi»',!!v3&&v3.titolo==='Primi passi'&&v3.nav==='Primi passi',JSON.stringify(v3));
t('dopo «Togli» il fuoco e\' sulla riga del passo dei sensori (mai sul corpo) e il passo resta aperto',await page.evaluate(()=>document.activeElement.id==='passo-2-t'&&document.getElementById('passo-2-corpo').getClientRects().length>0),await page.evaluate(()=>document.activeElement.id||document.activeElement.tagName));
const riep3=await until(page,()=>/^Nessun sensore trasmette · 1 sensore non ha mai trasmesso/.test(document.getElementById('riepilogo').textContent.trim())?1:null,15000);
t('riga di sintesi coerente con i passi: «Nessun sensore trasmette · 1 sensore non ha mai trasmesso…»',!!riep3,await page.evaluate(()=>document.getElementById('riepilogo').textContent));
await shot('06_passo_3_in_attesa');
// si corregge l'indirizzo del sensore (da tastiera): la lettura arriva e il passo 3 diventa «arrivata» sotto gli occhi
await tabTo('#mod-0');await page.keyboard.press('Enter');
await until(page,()=>document.activeElement.id==='m0-nome',5000);
await tabTo('#m0-indirizzo');await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type('sala/prova/num');await page.keyboard.press('Enter');
const arr=await until(page,()=>/^3 · Prima lettura: arrivata$/.test(document.getElementById('passo-3-t').textContent)?1:null,40000)&&await stPassi();
t('18.1 quando la lettura arriva il terzo passo dice «3 · Prima lettura: arrivata», con il cerchio pieno, senza ricaricare',!!arr&&arr.forme.join()==='fatto,fatto,fatto'&&arr.mostrati,JSON.stringify(arr));
t('18.1 la pagina lo annuncia (regione viva) e scrive che tutto e\' fatto',/Prima lettura arrivata/.test(await page.evaluate(()=>document.getElementById('annuncio').textContent))&&/Tutto fatto/.test(await page.evaluate(()=>document.getElementById('passo-3-corpo').textContent)),await page.evaluate(()=>document.getElementById('annuncio').textContent+' / '+document.getElementById('passo-3-corpo').textContent));
await focusOk('modifica dell\'indirizzo');
await shot('07_prima_lettura_arrivata');
await page.evaluate(()=>document.getElementById('b-letture').click());await wait(300);await page.evaluate(()=>document.getElementById('b-impostazioni').click());
const n3=await until(page,()=>getComputedStyle(document.getElementById('passi')).display==='none'&&document.getElementById('t-impostazioni').textContent==='Impostazioni'?1:null,10000);
t('18.10 riaprendo la vista i passi (tutti fatti) non ci sono piu\' e la vista e\' «Impostazioni»',!!n3,JSON.stringify(await nascosti()));

/* ===== 18.6 e 18.7 · la prova che non riesce: la frase, «Salva lo stesso», nulla salvato prima ===== */
const cfgPrima=readFileSync(CFG,'utf8');
await page.evaluate(()=>document.getElementById('b-impostazioni').focus());
await tabTo('#p-porta');await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type(String(CHIUSA));
await page.keyboard.press('Enter');   // Invio nel campo: «Prova e salva»
const ko=await until(page,()=>{const e=document.getElementById('p-esito');return /nessun punto di raccolta risponde/.test(e.textContent)?{txt:e.textContent,forma:e.querySelector('svg').getAttribute('data-forma'),stesso:document.getElementById('p-salva-lo-stesso').getClientRects().length>0,desc:document.getElementById('p-salva-lo-stesso').getAttribute('aria-describedby'),live:e.getAttribute('aria-live'),fuoco:document.activeElement.id}:null;},20000);
t('18.7 localhost con la porta chiusa: «Su questo computer nessun punto di raccolta risponde a quella porta» e dice di installarne e avviarne uno, «per esempio Mosquitto»',!!ko&&/Su questo computer nessun punto di raccolta risponde a quella porta/.test(ko.txt)&&/installare e avviare/.test(ko.txt)&&/Mosquitto/.test(ko.txt),JSON.stringify(ko));
t('18.7 solo testo: nessun collegamento esterno nella frase e nessuna richiesta fuori da questo computer',await page.evaluate(()=>document.querySelectorAll('#p-esito a,#sez-punto a').length===0)&&!reqsHost.some(h=>h!=='localhost:'+PORT),[...new Set(reqsHost)].join(','));
t('18.6 la prova non riuscita NON salva nulla (file identico) e lo dice',readFileSync(CFG,'utf8')===cfgPrima&&!!ko&&/Non è stato salvato nulla/.test(ko.txt),ko&&ko.txt);
t('18.6 offre «Salva lo stesso» (seconda azione esplicita), legato al motivo con aria-describedby; l\'esito e\' una regione viva con forma e parola',!!ko&&ko.stesso&&ko.desc==='p-esito'&&ko.live==='polite'&&ko.forma==='avviso',JSON.stringify(ko));
await focusOk('prova non riuscita');
await shot('08_prova_non_riuscita');
// cambiare un campo toglie «Salva lo stesso» (vale per i dati appena provati)
await tabTo('#p-salva-lo-stesso');
t('con la tastiera si arriva a «Salva lo stesso»',await activeIs('#p-salva-lo-stesso'));
await page.keyboard.press('Enter');
const st2=await until(page,()=>/Salvato senza una prova riuscita/.test(document.getElementById('p-esito').textContent)?{f:document.activeElement.id,v:document.getElementById('p-salva-lo-stesso').getClientRects().length}:null,15000);
t('18.6 «Salva lo stesso» salva (il file ha la porta chiusa) e lo dice; il pulsante sparisce e il fuoco non cade sul corpo',!!st2&&JSON.parse(readFileSync(CFG,'utf8')).punto_di_raccolta.porta===CHIUSA&&st2.v===0&&st2.f==='p-prova-salva',JSON.stringify(st2));
const giu=await until(page,()=>!/Collegato al punto/.test(document.getElementById('collegamento').textContent)&&document.querySelector('#collegamento svg').getAttribute('data-forma')==='avviso'?document.getElementById('collegamento').textContent:null,40000);
t('18.2 il punto di raccolta che non risponde e\' un guasto: lo stato in alto ha il triangolo di avviso',!!giu,await page.evaluate(()=>document.getElementById('collegamento').textContent));
// un campo non valido: l'errore accanto al campo, nulla salvato, nessun «Salva lo stesso»
await tabTo('#p-porta');await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type('99999');await page.keyboard.press('Enter');
const ep=await until(page,()=>{const i=document.getElementById('p-porta'),e=document.getElementById('p-porta-err');return i.getAttribute('aria-invalid')==='true'&&e.textContent.length>5?{txt:e.textContent,f:document.activeElement.id,d:i.getAttribute('aria-describedby'),s:document.getElementById('p-salva-lo-stesso').getClientRects().length}:null;},10000);
t('18.6 la validazione del programma non cambia: porta non valida -> errore accanto al campo (aria-describedby, aria-invalid, fuoco sul campo), nessun «Salva lo stesso»',!!ep&&/^Attenzione: /.test(ep.txt)&&ep.f==='p-porta'&&/p-porta-err/.test(ep.d)&&ep.s===0&&JSON.parse(readFileSync(CFG,'utf8')).punto_di_raccolta.porta===CHIUSA,JSON.stringify(ep));
// si rimette la porta giusta: prova e salva in un colpo
await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type(String(MQTT));await page.keyboard.press('Enter');
const st3=await until(page,()=>/Collegato e salvato/.test(document.getElementById('p-esito').textContent)?document.querySelector('#p-esito svg').getAttribute('data-forma'):null,20000);
t('18.6 con la porta giusta «Prova e salva» (Invio nel campo) prova e salva: «Collegato e salvato», cerchio pieno',st3==='fatto'&&JSON.parse(readFileSync(CFG,'utf8')).punto_di_raccolta.porta===MQTT,st3);
t('lo stato in alto torna «Collegato al punto di raccolta»',!!await until(page,()=>/Collegato al punto/.test(document.getElementById('collegamento').textContent),40000));

/* ===== 18.4 · «Ascolta tutto» annullato; poi «Prova» funziona subito (un ascolto alla volta, posto liberato) ===== */
await page.evaluate(()=>document.getElementById('n-nome').focus());
await tabTo('#n-ascolta');await page.keyboard.press('Enter');
await until(page,()=>document.getElementById('n-annulla').getClientRects().length>0,5000);
await wait(1500);
await tabTo('#n-annulla');await page.keyboard.press('Enter');
const ann=await until(page,()=>/Ascolto annullato/.test(document.getElementById('n-ascolto-stato').textContent)?{f:document.activeElement.id,a:document.getElementById('n-annulla').getClientRects().length,e:document.getElementById('n-elenco').getClientRects().length}:null,8000);
t('18.4 «Annulla l\'ascolto»: si ferma subito, lo dice, nessun elenco, e il fuoco torna su «Ascolta tutto» (mai sul corpo)',!!ann&&ann.f==='n-ascolta'&&ann.a===0&&ann.e===0,JSON.stringify(ann));
await page.evaluate(()=>{const i=document.getElementById('n-indirizzo');i.value='sala/prova/clima';i.dispatchEvent(new Event('input',{bubbles:true}));});
await tabTo('#n-prova');await page.keyboard.press('Enter');
const dopo=await until(page,()=>[...document.querySelectorAll('#n-esito button[data-nome]')].map(b=>b.dataset.nome).join(',')||(/già in corso/.test(document.getElementById('n-esito').textContent)?'OCCUPATO':null),20000);
t('18.4 annullato l\'ascolto il posto e\' libero: «Prova» dell\'indirizzo risponde subito con i nomi dei valori',!!dopo&&dopo!=='OCCUPATO'&&/co2/.test(dopo),dopo);
await tabTo('#n-esito button[data-nome="temperatura"]');await page.keyboard.press('Enter');
const prop=await page.evaluate(()=>({tipo:document.getElementById('n-tipo_di_misura').value,nota:document.getElementById('n-tipo-proposto').textContent,ann:document.getElementById('annuncio').textContent}));
t('«Prova» propone anche il tipo di misura: scegliendo «temperatura» il campo «Che cosa misura» passa a «Temperatura (°C)» e lo dice',prop.tipo==='temperatura'&&/Temperatura \(°C\)/.test(prop.nota)&&/Temperatura/.test(prop.ann),JSON.stringify(prop));
await page.evaluate(()=>{const s=document.getElementById('n-tipo_di_misura');s.value='umidita';s.dispatchEvent(new Event('change',{bubbles:true}));});
await page.evaluate(()=>document.querySelector('#n-esito button[data-nome="co2"]').click());
t('la proposta non scavalca una scelta fatta a mano: dopo aver scelto «Umidità» resta quella',await page.evaluate(()=>document.getElementById('n-tipo_di_misura').value==='umidita'));

/* ===== 390 px e tema scuro, con i passi a schermo e con l'elenco di «Ascolta tutto» ===== */
async function misure(tag){
  const m=await page.evaluate(()=>{
    const vis=e=>{const r=e.getBoundingClientRect();return r.width>0&&r.height>0&&!e.closest('[hidden]');};
    const small=[];for(const e of document.querySelectorAll('#vista-impostazioni button,#vista-impostazioni input:not([type=checkbox]),#vista-impostazioni select,#vista-impostazioni summary,nav button,.base-dettagli summary')){if(!vis(e))continue;const r=e.getBoundingClientRect();if(r.height<43.5||r.width<43.5)small.push((e.id||e.textContent.trim().slice(0,20))+':'+Math.round(r.width)+'x'+Math.round(r.height));}
    const chk=[];for(const e of document.querySelectorAll('#vista-impostazioni input[type=checkbox]')){if(!vis(e))continue;const l=e.closest('label');const r=l.getBoundingClientRect();if(r.height<43.5)chk.push(e.id);}
    const lum=c=>{const v=c.map(x=>{x/=255;return x<=0.03928?x/12.92:Math.pow((x+0.055)/1.055,2.4);});return 0.2126*v[0]+0.7152*v[1]+0.0722*v[2];};
    const rgba=s=>{const m=s.match(/rgba?\(([^)]+)\)/);if(!m)return [0,0,0,1];const p=m[1].split(/[ ,\/]+/).filter(Boolean).map(Number);return [p[0],p[1],p[2],p.length>3?p[3]:1];};
    const bg=e=>{for(let x=e;x;x=x.parentElement){const c=rgba(getComputedStyle(x).backgroundColor);if(c[3]>0.5)return c;}return [255,255,255,1];};
    const low=[];const sel=['#vista-impostazioni label','#vista-impostazioni .aiuto','#vista-impostazioni .motivo','#vista-impostazioni summary','#vista-impostazioni h3','#vista-impostazioni .piccolo','#vista-impostazioni strong','#vista-impostazioni code','button.azione','#riepilogo','.errore-campo:not(:empty)','.errore-form:not([hidden])','nav button','#tabella td','.motivo-lettura'];
    for(const s of sel)for(const e of document.querySelectorAll(s)){if(!vis(e))continue;const f=rgba(getComputedStyle(e).color),b=bg(e);const L1=lum(f),L2=lum(b);const ratio=(Math.max(L1,L2)+0.05)/(Math.min(L1,L2)+0.05);if(ratio<4.5)low.push(s+' '+(e.id||e.textContent.trim().slice(0,18))+' '+ratio.toFixed(2));}
    // the empty circle of «da fare» is not text: at least 3:1 against what is behind it
    const anelli=[];for(const c of document.querySelectorAll('svg[data-forma="da-fare"] circle')){if(!vis(c))continue;const f=rgba(getComputedStyle(c).stroke),b=bg(c.closest('svg').parentElement);const L1=lum(f),L2=lum(b);const ratio=(Math.max(L1,L2)+0.05)/(Math.min(L1,L2)+0.05);if(ratio<3)anelli.push(ratio.toFixed(2));}
    return {sw:document.documentElement.scrollWidth,iw:window.innerWidth,small,chk,low,anelli,theme:matchMedia('(prefers-color-scheme: dark)').matches};
  });
  t(tag+': nessuna barra di scorrimento orizzontale ('+m.sw+' <= '+m.iw+')',m.sw<=m.iw,JSON.stringify(m));
  t(tag+': tutti i bersagli di almeno 44 px',m.small.length===0&&m.chk.length===0,m.small.concat(m.chk).slice(0,8).join(', '));
  t(tag+': contrasto del testo di almeno 4.5:1 e del cerchio vuoto di almeno 3:1',m.low.length===0&&m.anelli.length===0,m.low.concat(m.anelli).slice(0,8).join(' | '));
  return m;
}
// stato per le misure: si toglie il sensore rimasto (tornano i «Primi passi», passo 2 in corso), poi «Ascolta tutto» fino all'elenco
await page.evaluate(()=>{const s=document.getElementById('n-tipo_di_misura');s.value='co2';s.dispatchEvent(new Event('change',{bubbles:true}));document.getElementById('b-impostazioni').focus();});
t('prima di togliere c\'e\' un solo sensore nell\'elenco',await page.evaluate(()=>document.querySelectorAll('.lista-sensori .voce').length)===1);
t('con la tastiera si arriva a «Togli»',await tabTo('#togli-0'));await page.keyboard.press('Enter');t('e a «Sì, togli il sensore»',await tabTo('#togli-si-0'));await page.keyboard.press('Enter');
await until(page,()=>document.querySelectorAll('.lista-sensori .voce').length===0,10000);await focusOk('«Togli» dell\'ultimo sensore');
const v4=await until(page,()=>/^2 · Primo sensore: da fare$/.test(document.getElementById('passo-2-t').textContent)&&document.getElementById('b-impostazioni').textContent==='Primi passi'?1:null,15000)&&await stPassi();
t('senza sensori tornano i «Primi passi»: passo 1 fatto (una riga), passo 2 in corso e aperto, passo 3 una riga',!!v4&&v4.righe.join('|')==='1 · Punto di raccolta: fatto|2 · Primo sensore: da fare|3 · Prima lettura: in attesa'&&v4.aperti.join()==='false,true,false',JSON.stringify(v4));
// un passo fatto si riapre e si richiude con «Modifica» / «Chiudi» da tastiera
await page.evaluate(()=>document.getElementById('b-impostazioni').focus());
await tabTo('#passo-1-apri');await page.keyboard.press('Enter');
const ap=await page.evaluate(()=>({e:document.getElementById('passo-1-apri').getAttribute('aria-expanded'),t:document.getElementById('passo-1-apri').textContent,c:document.getElementById('passo-1-apri').getAttribute('aria-controls'),f:document.activeElement.id,v:document.getElementById('f-punto').getClientRects().length>0,i:document.getElementById('p-indirizzo').value}));
t('18.8 «Modifica» riapre il passo fatto (aria-expanded, aria-controls), con i valori salvati, e il fuoco va al suo primo campo',ap.e==='true'&&ap.t==='Chiudi'&&ap.c==='passo-1-corpo'&&ap.f==='p-indirizzo'&&ap.v&&ap.i==='localhost',JSON.stringify(ap));
await page.keyboard.down('Shift');await tabTo('#passo-1-apri',10);await page.keyboard.up('Shift');await page.keyboard.press('Enter');
t('18.8 «Chiudi» lo richiude e il fuoco resta sul pulsante',await page.evaluate(()=>document.getElementById('passo-1-apri').getAttribute('aria-expanded')==='false'&&document.getElementById('f-punto').getClientRects().length===0&&document.activeElement.id==='passo-1-apri'));
await page.evaluate(()=>{const i=document.getElementById('n-indirizzo');i.value='';i.dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('n-ascolta').focus();});
await page.keyboard.press('Enter');
await until(page,()=>document.querySelectorAll('#n-elenco button[data-indirizzo]').length===2,45000);
await page.evaluate(()=>{document.getElementById('n-altre').open=true;});
await misure('desktop chiaro');
// 390 px senza il telefono emulato: la pagina non si ricarica e l'elenco resta a schermo
await page.setViewport({width:390,height:844,deviceScaleFactor:2});await wait(500);
t('a 390 px l\'elenco di «Ascolta tutto» e\' ancora a schermo (la pagina non e\' stata ricaricata)',await page.evaluate(()=>window.__nonRicaricata===1&&document.querySelectorAll('#n-elenco button[data-indirizzo]').length===2&&innerWidth===390));
await misure('390 px chiaro');await page.evaluate(()=>document.getElementById('n-ascolta').scrollIntoView());await shot('09_ascolta_tutto_390');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);await wait(500);
const md=await misure('390 px scuro');t('il tema scuro e\' attivo',md.theme);await shot('10_ascolta_tutto_390_scuro');
await page.evaluate(()=>window.scrollTo(0,0));await shot('11_primi_passi_390_scuro');
await page.setViewport({width:1100,height:900});await wait(300);await misure('desktop scuro');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);
const testoPagina=await page.evaluate(()=>document.body.innerText);
t('sullo schermo non c\'e\' nessun «/api/» e nessun nome tecnico (INSTANT, CUMULATIVE, UNCONFIGURED, ORA_INCERTA, _utc)',!/\/api\/|INSTANT|CUMULATIVE|UNCONFIGURED|CONNECTED|ORA_INCERTA|_utc|valore_milli/.test(testoPagina),(testoPagina.match(/\/api\/|INSTANT|CUMULATIVE|UNCONFIGURED|CONNECTED|ORA_INCERTA|_utc|valore_milli/)||[''])[0]);

/* ===== 18.3 · il motivo di «da verificare» in «Adesso», con una lettura VERA: dopo un riavvio la prima lettura arriva subito dopo il collegamento ===== */
// si aggiunge di nuovo il sensore (stesso codice: le sue letture sono rimaste), poi si chiude e si riapre il programma
// (distanza minima fra due letture: 1 secondo, cosi' la prima lettura dopo il riavvio viene scritta; con 60 secondi sarebbe «troppo ravvicinata» all'ultima di prima)
await page.evaluate(()=>{const s=(id,v)=>{const i=document.getElementById(id);i.value=v;i.dispatchEvent(new Event('input',{bubbles:true}));};s('n-nome','CO₂ sala prova');s('n-indirizzo','sala/prova/clima');s('n-valore','co2');s('n-intervallo_minimo_secondi','1');});
await wait(600);
await page.evaluate(()=>document.getElementById('n-indirizzo').focus());await page.keyboard.press('Enter');
await until(page,()=>document.querySelectorAll('.lista-sensori .voce').length===1||!document.getElementById('vista-letture').hidden,15000);
await page.evaluate(()=>document.getElementById('b-letture').click());
const due=await until(page,()=>{const g=document.getElementById('grafico');return g.querySelector('svg.grafico')?g.querySelector('svg.grafico').getAttribute('aria-label'):null;},120000);
t('18.9 dalla seconda lettura il grafico compare (disegno con il suo nome accessibile)',!!due&&/Grafico di CO₂ sala prova: [2-9] valori/.test(due),due||await page.evaluate(()=>document.getElementById('grafico').textContent));
riavvio=true;await stopProg();await wait(1000);startProg();
let su=false;for(let i=0;i<100&&!su;i++){su=await up();if(!su)await wait(300);}
riavvio=false;   // v0.4.43 (O-6): no fixed wait here: the reason of «da verificare» is on the screen only for the 30 seconds that follow the connection (a slow machine that spends them waiting misses it)
t('il programma e\' stato chiuso e riaperto',su);
await page.reload({waitUntil:'load'});
const mot=await untilFast(page,()=>{const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>/CO₂ sala prova/.test(x.textContent));if(!r)return null;const q=r.querySelector('td[data-label="Qualità"]');return q&&q.querySelector('.motivo-lettura')?{txt:q.innerText.replace(/\s+/g,' '),motivo:q.querySelector('.motivo-lettura').textContent,parola:q.querySelector('.qualita-parola').textContent}:null;},90000);   // v0.4.38 (20.I): la parola e il motivo sono due righe della cella, non piu' dentro «.qualita-motivo»
t('18.3 in «Adesso», accanto a «da verificare», il motivo in parole: «ora incerta: arrivata subito dopo il collegamento; le prossime saranno valide»',!!mot&&mot.parola==='da verificare'&&mot.motivo==='ora incerta: arrivata subito dopo il collegamento; le prossime saranno valide',JSON.stringify(mot));
await shot('12_adesso_da_verificare');
await page.setViewport({width:390,height:844,deviceScaleFactor:2});await wait(600);
const sw=await page.evaluate(()=>[document.documentElement.scrollWidth,window.innerWidth]);t('390 px, «Adesso» con il motivo: nessuna barra orizzontale',sw[0]<=sw[1],sw.join('>'));
await shot('13_adesso_da_verificare_390');
await page.setViewport({width:1100,height:900});
const poi=await until(page,()=>{const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>/CO₂ sala prova/.test(x.textContent));const q=r&&r.querySelector('td[data-label="Qualità"]');return q&&q.textContent==='valida'?1:null;},70000);
t('18.3 «le prossime saranno valide» e\' vero: passati i 30 secondi l\'ultima lettura e\' «valida» e il motivo non c\'e\' piu\'',!!poi,await page.evaluate(()=>[...document.querySelectorAll('#tabella tbody tr')].map(r=>r.innerText.replace(/\s+/g,' ')).join(' | ')));
await page.evaluate(()=>document.getElementById('b-escluse').click());
const voc=await until(page,()=>/Aggiornato/.test(document.getElementById('escluse-stato').textContent)?document.getElementById('escluse-corpo').innerText:null,30000);
t('18.3 un solo vocabolario: la vista «Letture scartate» usa le stesse parole dei motivi («ora incerta: …», «valore impossibile», …) e si carica',!!voc&&/ora incerta: arrivata subito dopo un ricollegamento/.test(voc)&&/valore impossibile/.test(voc)&&!/ORA_INCERTA/.test(voc),(voc||'').slice(0,300));

/* ===== console ===== */
t('nessun errore nella console, nessuna violazione della CSP (esclusi i '+exp400+' rifiuti 400/409 voluti e '+expGiu+' richieste cadute mentre il copione riavviava il programma)',consoleErr.length===0,consoleErr.join(' | '));
t('i rifiuti 400/409 voluti sono stati almeno 1 (la porta non valida)',exp400>=1,exp400);

await browser.close();await stopProg();try{broker.kill('SIGKILL');}catch{}
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
console.log('AZIONI dal primo avvio alla prima lettura: '+azioni+' (Invio '+invioPrima+' + campi '+campiPrima+'); Tab: '+tabsPrima+'. Con la porta 1883: '+(azioni-campiPorta)+'.');
console.log('POSIZIONE Y del primo campo a 390 px: prima '+Y_PRIMA+' px, dopo '+y390.y+' px.');
process.exit(fails?1:0);
