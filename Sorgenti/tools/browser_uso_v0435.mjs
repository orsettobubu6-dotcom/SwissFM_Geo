// v0.4.35 · «Uso semplice» del Raccoglitore dei sensori in un browser vero (Chrome senza schermo, puppeteer-core): il primo avvio SENZA file di configurazione, fatto solo da tastiera
// (Tab, Invio, Esc e i campi scritti), dai «Primi passi» alla prima lettura visibile in «Adesso» senza ricaricare la pagina. Poi: l'errore di validazione accanto al campo con il fuoco
// su quel campo, «Togli» con la conferma, la riga di sintesi con i numeri giusti, 390 px e tema scuro (nessuna barra orizzontale, bersagli di almeno 44 px, contrasto), nessun errore
// nella console, etichette vere, pulsanti disattivati con il motivo scritto. CONTA E STAMPA IL NUMERO DI AZIONI dal primo avvio alla prima lettura (Invio e campi riempiti; i Tab si
// contano a parte). Fa tutto da sola: cartella nuova, broker MQTT vero (amqtt, porta 18885, con un sensore che pubblica un JSON ogni secondo), il Raccoglitore sulla porta 18766 con
// RACCOGLITORE_SENZA_BROWSER=1 (il browser non si apre da solo), Chrome. Non avvia SwissFM Geo e non usa la porta fissa di Geo.
// v0.4.36 · adattato alla pagina nuova (sezione 18 del disegno): un solo pulsante «Prova e salva» al posto di «Prova il collegamento» + «Salva il punto di raccolta», indirizzo e porta
// gia' scritti (qui si riscrivono lo stesso: e' la strada «a mano» della 0.4.35, con «Prova» dell'indirizzo), i passi che tornano finche' manca la prima lettura. La strada nuova con
// «Ascolta tutto» e' in tools/browser_uso_v0436.mjs.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_uso_v0435.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0435), SWISSFM_WORK (default /tmp/racc0435_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0435',WORK=process.env.SWISSFM_WORK||'/tmp/racc0435_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,MQTT=18885,URL_='http://localhost:'+PORT+'/';
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});mkdirSync(SHOTS,{recursive:true});
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,700):''));}};
const info=s=>console.log('     '+s);
const until=async(p,fn,ms=20000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(200);}return v;};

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
            p.publish("sala/prova/clima",json.dumps({"co2":812,"temperatura":21.5}),qos=0);time.sleep(1)
    threading.Thread(target=pub,daemon=True).start()
    print("broker pronto",flush=True)
    await asyncio.Event().wait()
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
t('il file di configurazione non esiste: si parte da zero',!existsSync(CFG));
prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});
let started=false;for(let i=0;i<100&&!started;i++){started=await up();if(!started)await wait(300);}
t('il programma si avvia senza file di configurazione e senza aprire il browser',started);

/* ---------- browser ---------- */
const browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const page=await browser.newPage();
await page.setViewport({width:1100,height:900});
const consoleErr=[],expected=[];let exp400=0;
page.on('console',m=>{if(m.type()==='error'){const x=m.text();if(/Failed to load resource: the server responded with a status of (400|409)/.test(x))exp400++;else consoleErr.push(x);}});
page.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
// v0.4.43.3 (RR-27): with unsaved changes the page asks before it is left (beforeunload); the change of viewport reloads the page, so the question is answered «leave» (as the person would).
page.on('dialog',d=>d.accept().catch(()=>{}));
const reqs=[];page.on('request',r=>reqs.push(r.method()+' '+new URL(r.url()).pathname));
const shot=async n=>{await page.screenshot({path:SHOTS+'/'+n+'.png'});};

/* ---------- conteggio delle azioni ---------- */
let invii=0,campi=0,tabs=0;
const focusOk=async(what)=>{await wait(250);const x=await page.evaluate(()=>{const a=document.activeElement;return a&&a!==document.body?(a.id||a.tagName):null;});t('il fuoco non e\' sul corpo dopo: '+what,x!==null,'fuoco: '+x);return x;};
const activeIs=sel=>page.evaluate(s=>{const a=document.activeElement;return !!a&&a.matches(s);},sel);
async function tabTo(sel,max=150){for(let i=0;i<max;i++){if(await activeIs(sel))return true;await page.keyboard.press('Tab');tabs++;}return await activeIs(sel);}
async function invio(what,sel){const ok=await tabTo(sel);t('con la tastiera si arriva a: '+what,ok,sel);await page.keyboard.press('Enter');invii++;}
async function scrivi(what,sel,text){const ok=await tabTo(sel);t('con la tastiera si arriva al campo: '+what,ok,sel);await page.keyboard.type(text);campi++;}

const T0=Date.now();
await page.goto(URL_,{waitUntil:'load'});
await page.evaluate(()=>{window.__nonRicaricata=1;});
await until(page,()=>document.getElementById('imp-corpo')&&document.getElementById('f-punto')!==null,15000);
await shot('01_primi_passi_desktop');

/* ===== B · Primi passi ===== */
const v1=await page.evaluate(()=>({nav:document.getElementById('b-impostazioni').textContent,titolo:document.getElementById('t-impostazioni').textContent,aperta:!document.getElementById('vista-impostazioni').hidden,passi:!document.getElementById('passi').hidden,
  tre:document.querySelectorAll('#passi li').length,riep:document.getElementById('riepilogo').textContent,coll:document.getElementById('collegamento-frase')?document.getElementById('collegamento-frase').textContent:document.body.innerText.slice(0,800)}));
t('al primo avvio la pagina si apre da sola su «Primi passi» (vista aperta, pulsante e titolo)',v1.aperta&&v1.nav==='Primi passi'&&v1.titolo==='Primi passi',JSON.stringify(v1));
t('i passi sono tre e si vedono',v1.passi&&v1.tre===3,JSON.stringify(v1));
t('la riga di sintesi dice che non c\'e\' ancora nessun sensore',/Nessun sensore ancora/.test(v1.riep),v1.riep);
// v0.4.38 (20.E): al primo avvio il riquadro «Collegamento» non e' piu' a schermo (direbbe «Da configurare», che e' cio' che dice il primo passo); lo stato del programma lo dice ancora
const coll0=await page.evaluate(()=>({testo:document.getElementById('collegamento').textContent,vis:document.getElementById('sez-collegamento').getClientRects().length>0,riep:document.getElementById('riepilogo').getClientRects().length>0}));
t('lo stato del programma dice «Da configurare»; dalla 0.4.38 al primo avvio il riquadro «Collegamento» e la riga di sintesi non sono a schermo (lo dice il primo passo)',/Da configurare/.test(coll0.testo)&&!coll0.vis&&!coll0.riep&&(await (await fetch(URL_+'pagina/stato')).json()).collegamento.da_configurare===true,JSON.stringify(coll0));
// v0.4.36 · l'indirizzo e' gia' scritto (localhost), quindi «Prova e salva» e' attivo: lo si svuota per vedere che il pulsante disattivato dice perche', poi lo si rimette
const dis0=await page.evaluate(()=>{const i=document.getElementById('p-indirizzo'),b=document.getElementById('p-prova-salva'),m=document.getElementById('p-motivo');const prima={v:i.value,d:b.disabled};
  i.value='';i.dispatchEvent(new Event('input',{bubbles:true}));const r={prima,p:b.disabled,m:m.textContent,d:b.getAttribute('aria-describedby'),ni:document.getElementById('n-invia').disabled,nm:document.getElementById('n-motivo').textContent,np:document.getElementById('n-prova').disabled,npm:document.getElementById('n-prova-motivo').textContent};
  i.value=prima.v;i.dispatchEvent(new Event('input',{bubbles:true}));r.dopo=b.disabled;return r;});
t('«Prova e salva» senza indirizzo e\' disattivato e dice perche\' (con l\'indirizzo gia\' scritto e\' attivo)',dis0.p&&/indirizzo/.test(dis0.m)&&dis0.d==='p-motivo'&&dis0.prima.v==='localhost'&&!dis0.prima.d&&!dis0.dopo,JSON.stringify(dis0));
t('«Aggiungi il sensore» e «Prova» sono disattivati e dicono perche\' (anche: serve prima il punto di raccolta)',dis0.ni&&/nome/.test(dis0.nm)&&dis0.np&&dis0.npm.length>10,JSON.stringify(dis0));
// etichette vere
const lab=await page.evaluate(()=>{const bad=[];for(const i of document.querySelectorAll('#imp-corpo input,#imp-corpo select')){if(!i.id||!document.querySelector('label[for="'+i.id+'"]'))bad.push(i.name||i.id);if(!i.getAttribute('aria-describedby'))bad.push('descr:'+(i.name||i.id));}return bad;});
t('ogni campo ha una vera <label for> e un aria-describedby',lab.length===0,lab.join(','));

// 1 · il punto di raccolta (il broker di prova e' alla porta 18885: si scrive la porta; con la porta di tutti i giorni, 1883, sarebbe un campo in meno)
await scrivi('indirizzo del punto di raccolta','#p-indirizzo','');   // v0.4.36: «localhost» e' gia' scritto; qui lo si sostituisce (strada «a mano»)
await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type('127.0.0.1');
await scrivi('porta','#p-porta','');           // si cancella il 1883 gia' scritto: vedi sotto
await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type(String(MQTT));
const pv=await page.evaluate(()=>({i:document.getElementById('p-indirizzo').value,p:document.getElementById('p-porta').value,prova:document.getElementById('p-prova-salva').disabled}));
t('indirizzo e porta scritti; «Prova e salva» si puo\' premere',pv.i==='127.0.0.1'&&pv.p===String(MQTT)&&!pv.prova,JSON.stringify(pv));
// v0.4.36 · un solo Invio: prova e, se la prova riesce, salva (prima erano due: «Prova il collegamento» e «Salva il punto di raccolta»)
await invio('«Prova e salva»','#p-prova-salva');
const ok1=await until(page,()=>/Collegato/.test(document.getElementById('p-esito').textContent),20000);
t('«Prova e salva»: «Collegato», con una forma e una parola (non solo il colore)',!!ok1&&await page.evaluate(()=>document.querySelector('#p-esito svg.forma').getAttribute('data-forma')==='fatto'),await page.evaluate(()=>document.getElementById('p-esito').textContent));
const ok2=await until(page,()=>/salvato/.test(document.getElementById('p-esito').textContent)&&/salvato/.test(document.getElementById('imp-stato').textContent),15000);
t('il punto di raccolta e\' salvato, senza riavviare (lo dice l\'esito e, in alto, lo stato della vista)',!!ok2&&existsSync(CFG));
await shot('02_collegamento_provato');
t('il fuoco e\' passato al primo campo del passo 2 (dalla 0.4.38 l\'indirizzo del sensore: 20.B)',await activeIs('#n-indirizzo'));
await focusOk('salvataggio del punto');
const coll=await until(page,()=>/Collegato al punto/.test(document.body.innerText),30000);
t('lo stato in alto passa a «Collegato al punto di raccolta» da solo',!!coll);
t('il file e\' stato scritto, indentato',existsSync(CFG)&&readFileSync(CFG,'utf8').split('\n').length>8);

// 2 · il primo sensore
await scrivi('nome del sensore','#n-nome','CO₂ sala prova');
const cod=await until(page,()=>document.getElementById('n-codice').value==='CO2-SALA-PROVA',5000);
t('il codice e\' proposto dal nome (aperto in «Altre impostazioni»)',!!cod,await page.evaluate(()=>document.getElementById('n-codice').value));
await scrivi('indirizzo del sensore','#n-indirizzo','sala/prova/clima');
await invio('«Prova» dell\'indirizzo','#n-prova');
const nomi=await until(page,()=>[...document.querySelectorAll('#n-esito button[data-nome]')].map(b=>b.dataset.nome).join(',')||null,40000);
t('«Prova»: ascolta, mostra il messaggio e propone i nomi dei valori trovati (co2, temperatura)',!!nomi&&/co2/.test(nomi)&&/temperatura/.test(nomi),nomi);
const mess=await page.evaluate(()=>document.getElementById('n-esito').textContent);
t('il messaggio ricevuto e\' mostrato, in italiano',/messaggio/i.test(mess)&&/co2/.test(mess),mess);
await focusOk('«Prova» dell\'indirizzo');
await shot('03_prova_indirizzo');
await invio('il nome del valore proposto «co2»','#n-esito button[data-nome="co2"]');
const val=await page.evaluate(()=>({v:document.getElementById('n-valore').value,pr:document.querySelector('#n-esito button[data-nome="co2"]').getAttribute('aria-pressed')}));
t('scegliere il nome proposto lo scrive nel campo «Nome del valore nel messaggio»',val.v==='co2'&&val.pr==='true',JSON.stringify(val));
const reqPrima=reqs.length;
const tAggiungi=Date.now();
await invio('«Aggiungi il sensore»','#n-invia');
const riga=await until(page,()=>{const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>/CO₂ sala prova/.test(x.textContent));return r&&/812/.test(r.textContent)?r.textContent:null;},60000);
const tPrima=Date.now()-tAggiungi,tTot=Date.now()-T0;
t('la prima lettura compare in «Adesso» senza ricaricare la pagina (valore 812)',!!riga,riga);
t('la pagina non e\' stata ricaricata (il segno messo prima c\'e\' ancora)',await page.evaluate(()=>window.__nonRicaricata===1));
t('dopo il primo sensore si e\' portati in «Adesso» e il fuoco e\' sul pulsante della vista',await page.evaluate(()=>!document.getElementById('vista-letture').hidden&&document.activeElement.id==='b-letture'));
await focusOk('«Aggiungi il sensore»');
await shot('04_prima_lettura_adesso');
const azioni=invii+campi,invioPrima=invii,campiPrima=campi,tabsPrima=tabs;   // frozen here: the later steps of the script are not part of the first run
info('AZIONI dal primo avvio alla prima lettura visibile: '+azioni+' = '+invii+' Invio + '+campi+' campi riempiti (piu\' '+tabs+' pressioni di Tab per spostarsi, '+(await page.evaluate(()=>0))+' clic del mouse)');
info('tempo dal primo avvio della pagina: '+(tTot/1000).toFixed(1)+' s; dall\'ultimo Invio alla lettura visibile: '+(tPrima/1000).toFixed(1)+' s');
t('numero di azioni misurato sulla strada «a mano» (v0.4.36: 8 = 4 campi + 4 Invio, uno in meno per «Prova e salva»; nella 0.4.35 erano 9)',azioni===8&&invii===4&&campi===4,azioni+' = '+invii+'+'+campi);
t('nessuna scrittura oltre alle richieste della pagina: tutte sotto /pagina/configurazione (mai sotto /api)',!reqs.some(r=>/^POST /.test(r)&&!/\/pagina\/configurazione\//.test(r))&&!reqs.some(r=>/\/api\//.test(r)),reqs.filter(r=>/^POST /.test(r)).join(' | '));

/* ===== la riga di sintesi, con i numeri giusti ===== */
const riep1=await until(page,()=>/^1 sensore trasmette/.test(document.getElementById('riepilogo').textContent.trim())?document.getElementById('riepilogo').textContent.trim():null,30000);
t('riga di sintesi: «1 sensore trasmette»',!!riep1,await page.evaluate(()=>document.getElementById('riepilogo').textContent));
t('la nuova etichetta del pulsante e\' «Impostazioni» (c\'e\' un sensore) e i passi sono spariti',await page.evaluate(()=>document.getElementById('b-impostazioni').textContent==='Impostazioni'));
const nav=await page.evaluate(()=>[...document.querySelectorAll('nav.viste button')].map(b=>b.textContent).join('|'));
t('le viste hanno i nomi semplici (cinque fino alla 0.4.39; dalla 0.4.40 anche «Grafici»; dalla 0.4.42 anche «Misure contro modello»)',nav==='Adesso|Grafici|Qualità dei dati|Letture scartate|Misurato e previsto|Misure contro modello|Impostazioni',nav);
// v0.4.36 (design 18.9) · con una sola lettura non c'e' un disegno ma una frase: l'asse si guarda dalla seconda lettura (distanza minima fra due letture: 60 secondi)
t('con una sola lettura al posto del grafico c\'e\' la frase «Una sola lettura: il grafico compare dalla seconda.»',!!await until(page,()=>/Una sola lettura: il grafico compare dalla seconda\./.test(document.getElementById('grafico').textContent)&&!document.querySelector('#grafico svg'),15000),await page.evaluate(()=>document.getElementById('grafico').textContent));
info('attesa della seconda lettura (circa 60 secondi) per vedere l\'asse del grafico');
const asseT=await until(page,()=>{const x=[...document.querySelectorAll('#grafico svg.grafico text')].map(e=>e.textContent).filter(e=>/^(oggi|ieri|\d\d\.\d\d) \d\d:\d\d$/.test(e));return x.length===2?x:null;},100000);
t('l\'asse del grafico dice il giorno: «oggi hh:mm» / «ieri hh:mm»',!!asseT&&asseT.every(x=>/^(oggi|ieri) \d\d:\d\d$/.test(x)),JSON.stringify(asseT));
await page.evaluate(()=>document.getElementById('b-analisi').click());
const baseT=await until(page,()=>{const b=document.querySelector('#analisi-corpo .base');return b&&b.querySelector('details.base-dettagli summary')?b.firstChild.textContent:null;},20000);
t('«Qualità dei dati»: la riga «Base» è corta e i «dettagli» sono chiusi',!!baseT&&/^Base: \d+ (lettura valida|letture valide) · copertura/.test(baseT)&&await page.evaluate(()=>!document.querySelector('#analisi-corpo .base details').open&&document.querySelector('#analisi-corpo .base details summary').textContent==='dettagli'),baseT);
await page.evaluate(()=>document.getElementById('b-escluse').click());
t('«Letture scartate» si apre e si carica',!!await until(page,()=>/Aggiornato/.test(document.getElementById('escluse-stato').textContent),20000));
await page.evaluate(()=>document.getElementById('b-letture').click());

// il secondo sensore: non ha mai trasmesso
await invio('vista «Impostazioni»','#b-impostazioni');
await until(page,()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('n-nome'),10000);
t('«Impostazioni»: i passi sono spariti (anche davvero: display none) e il titolo e\' «Impostazioni»',await page.evaluate(()=>document.getElementById('passi').hidden&&getComputedStyle(document.getElementById('passi')).display==='none'&&document.getElementById('t-impostazioni').textContent==='Impostazioni'));
await focusOk('apertura di «Impostazioni»');
await scrivi('nome del secondo sensore','#n-nome','Sensore sbagliato');
await scrivi('indirizzo del secondo sensore','#n-indirizzo','sala/prova/mai');
await page.keyboard.press('Enter');   // Invio dentro il campo: invia il modulo
const riep2=await until(page,()=>/non ha mai trasmesso/.test(document.getElementById('riepilogo').textContent)?document.getElementById('riepilogo').textContent.trim():null,30000);
t('riga di sintesi con i numeri giusti: «1 sensore trasmette · 1 sensore non ha mai trasmesso (controllare l\'indirizzo)»',riep2==='1 sensore trasmette · 1 sensore non ha mai trasmesso (controllare l\'indirizzo)',riep2);
const frasemai=await page.evaluate(()=>[...document.querySelectorAll('#tabella tbody tr')].map(r=>r.textContent).join(' | '));
t('il sensore che non ha mai trasmesso ha la sua frase nella tabella',/mai trasmesso|Non ha ancora mai trasmesso/.test(frasemai),frasemai);
await focusOk('invio del modulo con Invio');

/* ===== errore di validazione accanto al campo ===== */
await tabTo('#b-impostazioni').catch(()=>0);
await page.evaluate(()=>document.getElementById('n-nome').focus());
await page.keyboard.press('Control');
await scrivi('nome (prova di errore)','#n-nome','Sbagliato');
await scrivi('indirizzo con un + (prova di errore)','#n-indirizzo','e/+/y');
await page.keyboard.press('Enter');
const err=await until(page,()=>{const i=document.getElementById('n-indirizzo');const e=document.getElementById('n-indirizzo-err');return i.getAttribute('aria-invalid')==='true'&&e.textContent.length>5?{txt:e.textContent,focus:document.activeElement.id,desc:i.getAttribute('aria-describedby')}:null;},10000);
t('indirizzo sbagliato: l\'errore e\' scritto accanto al campo, in italiano, con «Attenzione:»',!!err&&/^Attenzione: /.test(err.txt),JSON.stringify(err));
t('e il fuoco e\' sul primo campo sbagliato',!!err&&err.focus==='n-indirizzo',JSON.stringify(err));
t('il campo e\' legato all\'errore con aria-describedby e aria-invalid',!!err&&/n-indirizzo-err/.test(err.desc),JSON.stringify(err));
t('nulla di quello che era scritto e\' andato perso',await page.evaluate(()=>document.getElementById('n-nome').value==='Sbagliato'&&document.getElementById('n-indirizzo').value==='e/+/y'));
await shot('05_errore_accanto_al_campo');
await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');await page.keyboard.type('e/prova/giusto');
t('correggendo il campo l\'errore sparisce',await page.evaluate(()=>document.getElementById('n-indirizzo-err').textContent===''&&!document.getElementById('n-indirizzo').hasAttribute('aria-invalid')));
await page.evaluate(()=>{document.getElementById('n-nome').value='';document.getElementById('n-nome').dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('n-indirizzo').value='';document.getElementById('n-indirizzo').dispatchEvent(new Event('input',{bubbles:true}));});

/* ===== 390 px e tema scuro ===== */
async function misure(tag){
  const m=await page.evaluate(()=>{
    const vis=e=>{const r=e.getBoundingClientRect();return r.width>0&&r.height>0&&!e.closest('[hidden]');};
    const small=[];for(const e of document.querySelectorAll('#vista-impostazioni button,#vista-impostazioni input:not([type=checkbox]),#vista-impostazioni select,#vista-impostazioni summary,nav button,.base-dettagli summary')){if(!vis(e))continue;const r=e.getBoundingClientRect();if(r.height<43.5||r.width<43.5)small.push((e.id||e.textContent.trim().slice(0,20))+':'+Math.round(r.width)+'x'+Math.round(r.height));}
    const chk=[];for(const e of document.querySelectorAll('#vista-impostazioni input[type=checkbox]')){if(!vis(e))continue;const l=e.closest('label');const r=l.getBoundingClientRect();if(r.height<43.5)chk.push(e.id);}
    const lum=c=>{const v=c.map(x=>{x/=255;return x<=0.03928?x/12.92:Math.pow((x+0.055)/1.055,2.4);});return 0.2126*v[0]+0.7152*v[1]+0.0722*v[2];};
    const rgba=s=>{const m=s.match(/rgba?\(([^)]+)\)/);if(!m)return [0,0,0,1];const p=m[1].split(/[ ,\/]+/).filter(Boolean).map(Number);return [p[0],p[1],p[2],p.length>3?p[3]:1];};
    const bg=e=>{for(let x=e;x;x=x.parentElement){const c=rgba(getComputedStyle(x).backgroundColor);if(c[3]>0.5)return c;}return [255,255,255,1];};
    const low=[];const sel=['#vista-impostazioni label','#vista-impostazioni .aiuto','#vista-impostazioni .motivo','#vista-impostazioni summary','#vista-impostazioni h3','#vista-impostazioni .piccolo','button.azione','#riepilogo','.errore-campo:not(:empty)','.errore-form:not([hidden])','nav button'];
    for(const s of sel)for(const e of document.querySelectorAll(s)){if(!vis(e))continue;const f=rgba(getComputedStyle(e).color),b=bg(e);const L1=lum(f),L2=lum(b);const ratio=(Math.max(L1,L2)+0.05)/(Math.min(L1,L2)+0.05);if(ratio<4.5)low.push(s+' '+(e.id||e.textContent.trim().slice(0,18))+' '+ratio.toFixed(2));}
    return {sw:document.documentElement.scrollWidth,iw:window.innerWidth,small,chk,low,theme:matchMedia('(prefers-color-scheme: dark)').matches};
  });
  t(tag+': nessuna barra di scorrimento orizzontale ('+m.sw+' <= '+m.iw+')',m.sw<=m.iw,JSON.stringify(m));
  t(tag+': tutti i bersagli di almeno 44 px',m.small.length===0&&m.chk.length===0,m.small.concat(m.chk).slice(0,8).join(', '));
  t(tag+': contrasto del testo di almeno 4.5:1',m.low.length===0,m.low.slice(0,8).join(' | '));
  return m;
}
// con un messaggio d'errore sul modulo il controllo del contrasto vede anche l'errore
await page.evaluate(()=>{document.getElementById('n-nome').value='x';document.getElementById('n-nome').dispatchEvent(new Event('input',{bubbles:true}));document.getElementById('n-indirizzo').value='e/+/z';document.getElementById('n-indirizzo').dispatchEvent(new Event('input',{bubbles:true}));});
await page.focus('#n-indirizzo');await page.keyboard.press('Enter');await until(page,()=>document.getElementById('n-indirizzo-err').textContent.length>0,10000);
await page.evaluate(()=>{document.getElementById('n-altre').open=true;document.getElementById('n-soglie-sez').open=true;document.getElementById('n-stima-sez').open=true;});
await misure('desktop chiaro');
await page.setViewport({width:390,height:844,isMobile:true,deviceScaleFactor:2});await wait(500);
await misure('390 px chiaro');await shot('06_impostazioni_390');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);await wait(500);
const md=await misure('390 px scuro');t('il tema scuro e\' attivo',md.theme);await shot('07_impostazioni_390_scuro');
await page.setViewport({width:1100,height:900});await wait(300);await misure('desktop scuro');await shot('08_impostazioni_desktop_scuro');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);
// le altre viste a 390 px
await page.setViewport({width:390,height:844,isMobile:true,deviceScaleFactor:2});
for(const v of ['letture','analisi','escluse','confronto']){await page.evaluate(x=>document.getElementById('b-'+x).click(),v);await wait(900);const sw=await page.evaluate(()=>[document.documentElement.scrollWidth,window.innerWidth]);t('390 px, vista «'+v+'»: nessuna barra orizzontale',sw[0]<=sw[1],sw.join('>'));}
await shot('09_adesso_390');
await page.setViewport({width:1100,height:900});
await page.evaluate(()=>document.getElementById('b-impostazioni').click());await wait(600);
// niente /api/ ne' nomi tecnici sullo schermo
const testoPagina=await page.evaluate(()=>document.body.innerText);
t('sullo schermo non c\'e\' nessun «/api/» e nessun nome tecnico (INSTANT, CUMULATIVE, UNCONFIGURED, _utc)',!/\/api\/|INSTANT|CUMULATIVE|UNCONFIGURED|CONNECTED|_utc|valore_milli/.test(testoPagina),(testoPagina.match(/\/api\/|INSTANT|CUMULATIVE|UNCONFIGURED|CONNECTED|_utc|valore_milli/)||[''])[0]);
// «Altro…» apre unita' e tipo; soglie e stima si aprono
await page.evaluate(()=>{const s=document.getElementById('n-tipo_di_misura');s.value='altro';s.dispatchEvent(new Event('change',{bubbles:true}));});
t('«Altro…» apre unita\' e tipo di lettura',await page.evaluate(()=>!document.getElementById('n-altro').hidden&&document.getElementById('n-unita').options.length>3));
await page.evaluate(()=>{const s=document.getElementById('n-tipo_di_misura');s.value='co2';s.dispatchEvent(new Event('change',{bubbles:true}));});
t('«Altro…» si richiude con un tipo di misura noto',await page.evaluate(()=>document.getElementById('n-altro').hidden));
t('l\'elenco «Tipo di misura» e\' in italiano con le sette scelte e «Altro…»',await page.evaluate(()=>[...document.getElementById('n-tipo_di_misura').options].map(o=>o.textContent).join('|')==='CO₂ (ppm)|Temperatura (°C)|Umidità (%)|Potenza (kW)|Contatore di energia (kWh)|Contatore d\'acqua (m³)|Acceso/spento|Altro…'),await page.evaluate(()=>[...document.getElementById('n-tipo_di_misura').options].map(o=>o.textContent).join('|')));

/* ===== «Togli» con la conferma ===== */
await page.evaluate(()=>{document.getElementById('b-impostazioni').focus();});
const prima=await page.evaluate(()=>document.querySelectorAll('.lista-sensori .voce').length);
await tabTo('#togli-0');await page.keyboard.press('Enter');
const conf=await until(page,()=>{const c=document.getElementById('conf-0');return c&&!c.hidden?{txt:c.textContent,focus:document.activeElement.id}:null;},5000);
t('«Togli»: chiede conferma e dice che «le letture restano»',!!conf&&/Le letture restano/.test(conf.txt),JSON.stringify(conf));
t('il fuoco e\' passato alla conferma',!!conf&&conf.focus==='conf-0',JSON.stringify(conf));
await page.keyboard.press('Escape');await wait(200);
t('Esc annulla: la conferma si chiude e il fuoco torna su «Togli»',await page.evaluate(()=>document.getElementById('conf-0').hidden&&document.activeElement.id==='togli-0'));
t('annullando non e\' stato tolto nulla',await page.evaluate(()=>document.querySelectorAll('.lista-sensori .voce').length)===prima);
await shot('10_togli_conferma');
await page.keyboard.press('Enter');await until(page,()=>!document.getElementById('conf-0').hidden,5000);
const nPrima=readFileSync(CFG,'utf8').includes('CO2-SALA-PROVA');
await tabTo('#togli-si-0');await page.keyboard.press('Enter');
const tolto=await until(page,()=>document.querySelectorAll('.lista-sensori .voce').length===1&&/tolto/.test(document.getElementById('imp-stato').textContent)?document.getElementById('imp-stato').textContent:null,10000);
t('«Sì, togli il sensore»: il sensore sparisce dall\'elenco e la pagina dice che le letture restano',!!tolto&&/letture restano/.test(tolto),tolto);
// v0.4.36 (design 18.10) · il sensore rimasto non ha mai trasmesso: manca la prima lettura, quindi tornano i passi (1 e 2 fatti, 3 in attesa) e il titolo dell'elenco e' la riga del passo 2
t('il fuoco non e\' sul corpo dopo aver tolto un sensore (va al titolo dell\'elenco: la riga del passo dei sensori, che resta aperto)',await page.evaluate(()=>document.activeElement.id==='passo-2-t'&&document.getElementById('passo-2-corpo').getClientRects().length>0),await page.evaluate(()=>document.activeElement.id||document.activeElement.tagName));
t('resta un sensore che non ha mai trasmesso: i passi tornano con «3 · Prima lettura: in attesa»',!!await until(page,()=>!document.getElementById('passi').hidden&&document.getElementById('passo-3-t').textContent==='3 · Prima lettura: in attesa'&&document.getElementById('passo-2-t').textContent==='2 · Primo sensore: fatto',10000),await page.evaluate(()=>document.getElementById('passi').innerText));
t('il sensore non e\' piu\' nel file ma la sua prima lettura si vede ancora nell\'archivio',nPrima&&!readFileSync(CFG,'utf8').includes('CO2-SALA-PROVA'));
await shot('11_dopo_togli');
// togliendo anche l'ultimo, si torna a «Primi passi»
await tabTo('#togli-0');await page.keyboard.press('Enter');await tabTo('#togli-si-0');await page.keyboard.press('Enter');
const torna=await until(page,()=>document.getElementById('b-impostazioni').textContent==='Primi passi'&&!document.getElementById('passi').hidden?'ok':null,20000);
t('senza sensori la vista torna a chiamarsi «Primi passi» e i tre passi riappaiono',!!torna);
await focusOk('«Togli» dell\'ultimo sensore');

/* ===== «Scarica il rapporto» e nessuna richiesta d'altro genere ===== */
const rap=await page.evaluate(async()=>{const d=new Date();const f=x=>x.toISOString().slice(0,10);const r=await fetch('/pagina/rapporto?da='+f(new Date(d.getTime()-2*864e5))+'&a='+f(d));return {s:r.status,t:r.headers.get('content-type'),n:(await r.arrayBuffer()).byteLength};});
t('«Scarica il rapporto»: la pagina ottiene uno zip',rap.s===200&&rap.t==='application/zip'&&rap.n>100,JSON.stringify(rap));
const btnRap=await page.evaluate(()=>{const b=document.getElementById('r-scarica');return b&&!b.disabled;});
t('il pulsante «Scarica il rapporto» c\'e\' ed e\' attivo con le date di tutti i giorni',btnRap);

await page.evaluate(()=>document.getElementById('r-scarica').focus());await page.keyboard.press('Enter');
const scar=await until(page,()=>/stato scaricato/.test(document.getElementById('r-esito').textContent)?document.getElementById('r-esito').textContent:null,30000);
t('«Scarica il rapporto» con la tastiera: la pagina dice che il file e\' stato scaricato, resta dov\'e\' e il fuoco resta sul pulsante',!!scar&&await page.evaluate(()=>document.activeElement.id==='r-scarica'&&!document.getElementById('vista-impostazioni').hidden),scar);
/* ===== console ===== */
t('nessun errore nella console, nessuna violazione della CSP (esclusi i '+exp400+' rifiuti 400/409 voluti)',consoleErr.length===0,consoleErr.join(' | '));
t('i rifiuti 400/409 voluti sono stati almeno 2 (errori di validazione)',exp400>=2,exp400);

await browser.close();await stopProg();try{broker.kill('SIGKILL');}catch{}
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
console.log('AZIONI dal primo avvio alla prima lettura: '+azioni+' (Invio '+invioPrima+' + campi '+campiPrima+'); Tab: '+tabsPrima);
process.exit(fails?1:0);
