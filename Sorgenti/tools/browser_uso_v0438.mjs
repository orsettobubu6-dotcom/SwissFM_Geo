// v0.4.38 · «Uso semplice, terzo giro» (docs/designs/analisi-telemetria.md, sezione 20) in un browser vero (Chrome senza schermo, puppeteer-core). Il primo avvio SENZA file di
// configurazione, fatto solo da tastiera (Tab, Invio, Spazio e i campi scritti), DUE volte da zero: a schermo largo e a 390 px. CONTA E STAMPA IL NUMERO DI AZIONI dal primo avvio a
// DUE sensori (CO₂ e temperatura dallo stesso messaggio) ciascuno con la prima lettura visibile in «Adesso», usando «Ascolta tutto» e «Registra entrambi» (Invio e campi riempiti; i Tab
// si contano a parte) e MISURA, a 390 px, la posizione Y del primo campo al primo avvio (prima: 829 px, misurata sulla 0.4.37 il 04.12.2026 con lo stesso metodo).
// Poi, punto per punto (20.A … 20.J): «Registra entrambi» (elenco prima di salvare, una scrittura), ordine dei campi e nome proposto, quale pulsante conta, le parole del risultato e
// «Dettagli», che cosa si vede in alto al primo avvio, la riga delle viste che scorre, l'aiuto dell'indirizzo e l'errore del campo, «Cosa fare», «Persone presenti» e il motivo della
// qualita' in «Adesso», l'interruttore «Avvia con Windows» (qui non e' Windows: si prova che NON c'e', e la pagina dell'interruttore con risposte del programma SIMULATE, dichiarate).
// Fa tutto da sola: cartella nuova, broker MQTT vero (amqtt, porta 18885, un sensore che pubblica ogni secondo co2 e temperatura), il Raccoglitore sulla porta 18766 con
// RACCOGLITORE_SENZA_BROWSER=1, Chrome. Non avvia SwissFM Geo e non usa le porte vietate.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_uso_v0438.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0438), SWISSFM_WORK (default /tmp/racc0438_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync,writeFileSync,readdirSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0438',WORK=process.env.SWISSFM_WORK||'/tmp/racc0438_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,MQTT=18885,CHIUSA=18886,URL_='http://localhost:'+PORT+'/';
const Y_PRIMA=829;          // v0.4.37, misurata il 04.12.2026 prima delle modifiche (390 px, primo avvio, #p-indirizzo: getBoundingClientRect().top+scrollY)
const AZIONI_PRIMA=14;      // v0.4.37, misurate il 04.12.2026 prima delle modifiche, solo tastiera, stessi due sensori: 11 Invio + 3 campi (13 con la porta 1883)
const CSP="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'";
mkdirSync(SHOTS,{recursive:true});
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,900):''));}};
const info=s=>console.log('     '+s);

/* ---------- il broker vero e un sensore che pubblica due numeri nello stesso messaggio (un solo processo python) ---------- */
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
let prog=null,browser=null;
process.on('exit',()=>{try{prog&&prog.kill('SIGKILL');}catch{}try{broker.kill('SIGKILL');}catch{}try{browser&&browser.process()&&browser.process().kill('SIGKILL');}catch{}});
process.on('uncaughtException',e=>{console.log('FAIL errore del copione: '+e.message+'\n'+e.stack);process.exit(2);});
process.on('unhandledRejection',e=>{console.log('FAIL errore del copione: '+(e&&e.message)+'\n'+(e&&e.stack));process.exit(2);});
const up=async()=>{try{const r=await fetch(URL_+'pagina/stato');return r.status===200;}catch{return false;}};
const startProg=async()=>{prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});let ok=false;for(let i=0;i<100&&!ok;i++){ok=await up();if(!ok)await wait(300);}return ok;};
const stopProg=()=>new Promise(res=>{if(!prog||prog.exitCode!==null){res();return;}const k=setTimeout(()=>prog.kill('SIGKILL'),20000);prog.once('exit',()=>{clearTimeout(k);res();});prog.kill('SIGTERM');});
const daZero=()=>{rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});};
await wait(3000);

browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const consoleErr=[];let exp4xx=0,riavvio=false,expGiu=0;const reqs=[],reqsHost=[];
async function nuovaPagina(){
  const p=await browser.newPage();
  p.on('console',m=>{if(m.type()==='error'){const x=m.text();if(/Failed to load resource: the server responded with a status of (400|409)/.test(x))exp4xx++;else if(riavvio&&/ERR_CONNECTION_REFUSED/.test(x))expGiu++;else consoleErr.push(x);}});
  p.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
  p.on('response',r=>{if(r.status()>=400&&![400,409].includes(r.status()))consoleErr.push('risposta '+r.status()+' '+new URL(r.url()).pathname+new URL(r.url()).search);});
  p.on('request',r=>{const u=new URL(r.url());reqs.push(r.method()+' '+u.pathname);if(u.protocol!=='data:')reqsHost.push(u.host);});
  return p;
}
let page=await nuovaPagina();
const shot=async n=>{await page.screenshot({path:SHOTS+'/'+n+'.png'});};
const until=async(fn,ms=20000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await page.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(200);}return v;};

/* ---------- conteggio delle azioni ---------- */
let invii=0,campi=0,tabs=0;
const focusOk=async(what)=>{await wait(250);const x=await page.evaluate(()=>{const a=document.activeElement;return a&&a!==document.body?(a.id||a.tagName):null;});t('il fuoco non e\' sul corpo dopo: '+what,x!==null,'fuoco: '+x);return x;};
const activeIs=sel=>page.evaluate(s=>{const a=document.activeElement;return !!a&&a.matches(s);},sel);
async function tabTo(sel,max=150){for(let i=0;i<max;i++){if(await activeIs(sel))return true;await page.keyboard.press('Tab');tabs++;}return await activeIs(sel);}
async function invio(what,sel){const ok=await tabTo(sel);t('con la tastiera si arriva a: '+what,ok,sel);await page.keyboard.press('Enter');invii++;}
const selTutto=async()=>{await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');};
// v0.4.43.2 · CAUSA DELL'INSTABILITA' (20.H / 20.I): aprire «Impostazioni» faceva rileggere la configurazione e RIEMPIRE di nuovo i campi: una risposta in ritardo rimetteva 18885 e nascondeva «Salva lo stesso». La prova aspettava la FINE del caricamento (riga di stato diversa da «Caricamento…»).
// v0.4.43.3 · RR-27 e' corretto alla radice nella pagina (macchina a stati, numeri di sequenza, campi fermi durante il primo caricamento, risposte in ritardo scartate: docs/designs/analisi-telemetria.md 28.1, prove UX-001 … UX-012): l'attesa della fine del caricamento non serve piu' e non c'e' piu';
// la condizione di pronto e' quella di prima (il modulo c'e' e ha un indirizzo) e nessuna asserzione e' stata tolta. L'asserzione 20.H (piu' sotto) controlla ancora che la riga di stato non dica «Caricamento…» quando la prova scrive.
const caricata=()=>until(()=>{const s=document.getElementById('imp-stato');return !!s&&s.textContent!=='Caricamento…';},20000);
const pronta=()=>until(()=>document.getElementById('imp-corpo')&&document.getElementById('f-punto')!==null&&document.getElementById('p-indirizzo').value!=='',15000);
const vis=sel=>page.evaluate(s=>{const e=document.querySelector(s);return !!e&&e.getClientRects().length>0;},sel);

/* =====================================================================================================================================
   IL PRIMO AVVIO DA ZERO, SOLO DA TASTIERA, fino a DUE sensori con la prima lettura in «Adesso». «stretto»: a 390 px (telefono emulato).
   ===================================================================================================================================== */
async function primoAvvio(stretto){
  const tag=stretto?'[390 px] ':'[largo] ';
  daZero();
  t(tag+'il file di configurazione non esiste: si parte da zero',!existsSync(CFG));
  t(tag+'il programma si avvia senza file di configurazione e senza aprire il browser',await startProg());
  if(stretto)await page.setViewport({width:390,height:844,isMobile:true,deviceScaleFactor:2});else await page.setViewport({width:1100,height:900});
  invii=0;campi=0;tabs=0;
  const T0=Date.now();
  await page.goto(URL_,{waitUntil:'load'});
  await page.evaluate(()=>{window.__nonRicaricata=1;});
  await pronta();await wait(400);

  /* ===== 20.E · che cosa si vede in alto al primo avvio ===== */
  const alto=await page.evaluate(()=>{const v=e=>!!e&&e.getClientRects().length>0;const y=e=>Math.round(e.getBoundingClientRect().top+scrollY);return {
    titolo:v(document.querySelector('header h1')),versione:document.getElementById('versione').textContent,versioneVis:v(document.getElementById('versione')),
    riepilogo:v(document.getElementById('riepilogo')),collegamento:v(document.getElementById('sez-collegamento')),h2coll:v(document.getElementById('t-collegamento')),viste:v(document.querySelector('nav.viste')),
    bottoniViste:[...document.querySelectorAll('nav.viste button')].filter(v).length,passi:v(document.getElementById('passi')),vista:!document.getElementById('vista-impostazioni').hidden,h2:document.getElementById('t-impostazioni').textContent,
    y:y(document.getElementById('p-indirizzo')),yPassi:y(document.getElementById('passi')),testo:document.body.innerText};});
  t(tag+'20.E al primo avvio si vedono il titolo, la versione 0.4.44.24 e la vista «Primi passi» con i tre passi',alto.titolo&&alto.versioneVis&&alto.versione==='Versione 0.4.44.24'&&alto.vista&&alto.passi&&alto.h2==='Primi passi',JSON.stringify({...alto,testo:undefined}));
  t(tag+'20.E NON si vedono: la riga «Nessun sensore ancora», il riquadro «Collegamento» («Da configurare») e la riga delle viste',!alto.riepilogo&&!alto.collegamento&&!alto.h2coll&&!alto.viste&&alto.bottoniViste===0&&!/Nessun sensore ancora: cominciare/.test(alto.testo)&&!/Da configurare/.test(alto.testo),JSON.stringify({...alto,testo:alto.testo.slice(0,300)}));
  const stato0=await (await fetch(URL_+'pagina/stato')).json();
  t(tag+'20.E la regola e\' del programma: lo stato dice in_alto = {riepilogo:false, collegamento:false, viste:false} e i passi (in corso: 1)',stato0.in_alto&&stato0.in_alto.riepilogo===false&&stato0.in_alto.collegamento===false&&stato0.in_alto.viste===false&&stato0.primi_passi.in_corso===1,JSON.stringify(stato0.in_alto));
  if(stretto){
    info('POSIZIONE Y del primo campo al primo avvio a 390 px: prima (0.4.37) '+Y_PRIMA+' px, dopo (0.4.38) '+alto.y+' px; differenza '+(Y_PRIMA-alto.y)+' px (i passi cominciano a '+alto.yPassi+' px)');
    t(tag+'20.E a 390 px il primo campo si raggiunge scorrendo meno di prima ('+alto.y+' < '+Y_PRIMA+')',alto.y<Y_PRIMA,alto.y);
    y390=alto.y;
    await shot('01_primo_avvio_390');
  } else await shot('02_primo_avvio_largo');

  /* ===== 1 · il punto di raccolta (come nella 0.4.36: localhost e 1883 gia' scritti; il broker di prova e' alla 18885, quindi QUI si riscrive la porta) ===== */
  t(tag+'con la tastiera si arriva al campo: porta',await tabTo('#p-porta'));
  await selTutto();await page.keyboard.type(String(MQTT));campi++;
  await invio(tag+'«Prova e salva»','#p-prova-salva');
  const salvato=await until(()=>/fatto$/.test(document.getElementById('passo-1-t').textContent)&&document.activeElement.id==='n-indirizzo',25000);
  t(tag+'20.B dopo «Prova e salva» il passo 2 si apre e il fuoco e\' sul suo PRIMO campo, che e\' l\'indirizzo del sensore',!!salvato&&existsSync(CFG),await page.evaluate(()=>document.getElementById('passo-1-t').textContent+' / fuoco '+document.activeElement.id+' / '+document.getElementById('p-esito').textContent));
  const dopo1=await until(()=>document.getElementById('sez-collegamento').getClientRects().length>0&&/Collegato al punto/.test(document.getElementById('collegamento').textContent)?{r:document.getElementById('riepilogo').getClientRects().length,n:document.querySelector('nav.viste').getClientRects().length}:null,30000);
  t(tag+'20.E con il punto di raccolta impostato il riquadro «Collegamento» compare (dice «Collegato…»); riepilogo e viste ancora no (nessun sensore)',!!dopo1&&dopo1.r===0&&dopo1.n===0,JSON.stringify(dopo1));

  /* ===== 20.B, 20.C, 20.G · il modulo del sensore: ordine, pulsanti, aiuto ===== */
  const mod=await page.evaluate(()=>{const f=document.getElementById('f-n'),v=e=>!!e&&e.getClientRects().length>0;const campi=[...f.querySelectorAll('input,select,button')].filter(v).map(e=>e.id);const a=document.getElementById('n-ascolta'),p=document.getElementById('n-prova');
    return {campi,primo:campi[0],iInd:campi.indexOf('n-indirizzo'),iAsc:campi.indexOf('n-ascolta'),iProva:campi.indexOf('n-prova'),iNome:campi.indexOf('n-nome'),iTipo:campi.indexOf('n-tipo_di_misura'),
      ascTesto:a.textContent,ascPrimario:a.classList.contains('primario'),ascDis:a.disabled,provaTesto:p.textContent,provaPrimario:p.classList.contains('primario'),provaDis:p.disabled,provaDesc:p.getAttribute('aria-describedby'),motivo:document.getElementById('n-prova-motivo').textContent,
      aiuto:document.getElementById('n-indirizzo-aiuto').textContent,desc:document.getElementById('n-indirizzo').getAttribute('aria-describedby'),nome:document.getElementById('n-nome').value,err:document.getElementById('n-indirizzo-err').textContent,
      sfAsc:getComputedStyle(a).backgroundColor,sfProva:getComputedStyle(p).backgroundColor,invia:document.getElementById('n-invia').disabled,motivoInvia:document.getElementById('n-motivo').textContent};});
  t(tag+'20.B l\'ordine a schermo: indirizzo, «Ascolta tutto», «Prova questo indirizzo», poi il nome, poi «Che cosa misura»',mod.primo==='n-indirizzo'&&mod.iInd<mod.iAsc&&mod.iAsc<mod.iProva&&mod.iProva<mod.iNome&&mod.iNome<mod.iTipo,mod.campi.join(','));
  t(tag+'20.C «Ascolta tutto per 30 secondi» e\' il pulsante in evidenza (primario, sfondo pieno) e si puo\' premere senza indirizzo',mod.ascTesto==='Ascolta tutto per 30 secondi'&&mod.ascPrimario&&!mod.ascDis&&mod.sfAsc!==mod.sfProva,JSON.stringify(mod));
  t(tag+'20.C l\'altro si chiama «Prova questo indirizzo», non e\' in evidenza, ed e\' disattivato con il motivo scritto (aria-describedby) finche\' l\'indirizzo e\' vuoto',mod.provaTesto==='Prova questo indirizzo'&&!mod.provaPrimario&&mod.provaDis&&mod.provaDesc==='n-prova-motivo'&&/«Prova questo indirizzo» si può premere quando l'indirizzo è scritto/.test(mod.motivo),JSON.stringify(mod));
  t(tag+'20.G l\'aiuto dell\'indirizzo e\' UNA riga: «Se non lo si conosce, premere «Ascolta tutto».» (le regole non sono scritte), legato al campo',mod.aiuto==='Se non lo si conosce, premere «Ascolta tutto».'&&/n-indirizzo-aiuto/.test(mod.desc)&&/n-indirizzo-err/.test(mod.desc)&&mod.err===''&&!/spazi|\+|#/.test(mod.aiuto),JSON.stringify(mod));
  t(tag+'20.B il nome e\' vuoto finche\' non c\'e\' un indirizzo, e «Aggiungi il sensore» dice che servono indirizzo e nome',mod.nome===''&&mod.invia&&/servono l'indirizzo e il nome/.test(mod.motivoInvia),JSON.stringify(mod));

  /* ===== 2 · «Ascolta tutto per 30 secondi» (azione principale), poi l'indirizzo trovato ===== */
  const nPost0=reqs.length;
  await invio(tag+'«Ascolta tutto per 30 secondi»','#n-ascolta');
  const tAsc=Date.now();
  const elenco=await until(()=>{const b=[...document.querySelectorAll('#n-elenco button[data-indirizzo]')];return b.length?b.map(x=>({a:x.dataset.indirizzo,d:document.getElementById(x.getAttribute('aria-describedby')).textContent,code:document.getElementById(x.getAttribute('aria-describedby')).querySelectorAll('code').length})):null;},45000);
  const durata=(Date.now()-tAsc)/1000;
  t(tag+'dopo 30 secondi (misurati: '+durata.toFixed(1)+' s) compare l\'elenco con l\'indirizzo che trasmette',!!elenco&&durata>=28&&durata<=40&&elenco.length===1&&elenco[0].a==='sala/prova/clima',JSON.stringify(elenco));
  t(tag+'20.D nell\'elenco, accanto all\'indirizzo, il riassunto in parole «co2 = 812, temperatura = 21,5» (non il messaggio grezzo)',!!elenco&&/^\d+ messaggi · ultimo: co2 = 812, temperatura = 21,5$/.test(elenco[0].d)&&elenco[0].code===0&&!/[{}"]/.test(elenco[0].d),elenco&&elenco[0].d);
  await focusOk(tag+'«Ascolta tutto per 30 secondi»');
  await invio(tag+'l\'indirizzo trovato «sala/prova/clima»','#n-elenco button[data-indirizzo="sala/prova/clima"]');
  const ris=await page.evaluate(()=>{const e=document.getElementById('n-esito'),d=document.getElementById('n-dettagli'),v=x=>!!x&&x.getClientRects().length>0;const fuori=[...e.children].filter(c=>c!==d).map(c=>c.textContent).join(' | ');
    return {ind:document.getElementById('n-indirizzo').value,fuoco:document.activeElement.id,frase:e.querySelector('p').textContent,fuori,dettagli:!!d,tag:d&&d.tagName,aperto:d&&d.open,summary:d&&d.querySelector('summary').textContent,grezzo:d&&d.querySelector('code').textContent,grezzoVis:d&&d.querySelector('code').checkVisibility(),
      live:e.getAttribute('aria-live'),scelte:[...e.querySelectorAll('button[data-nome]')].map(b=>b.textContent),insieme:document.getElementById('n-registra-insieme')&&document.getElementById('n-registra-insieme').textContent,insiemeDesc:document.getElementById('n-registra-insieme')&&document.getElementById(document.getElementById('n-registra-insieme').getAttribute('aria-describedby')).textContent,
      nome:document.getElementById('n-nome').value,prova:document.getElementById('n-prova').disabled};});
  t(tag+'20.D la frase del risultato: «…Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5. Quale registrare?» (virgola per i decimali)',/Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5\. Quale registrare\?$/.test(ris.frase),ris.frase);
  t(tag+'20.D fuori da «Dettagli» non c\'e\' «JSON» ne\' il messaggio grezzo (nessuna graffa)',!/JSON/i.test(ris.fuori)&&!/[{}]/.test(ris.fuori),ris.fuori);
  t(tag+'20.D il messaggio grezzo sta dentro «Dettagli», un <details> chiuso; il risultato resta una regione viva',ris.dettagli&&ris.tag==='DETAILS'&&ris.aperto===false&&ris.summary==='Dettagli'&&ris.grezzo==='{"co2": 812, "temperatura": 21.5}'&&!ris.grezzoVis&&ris.live==='polite',JSON.stringify(ris));
  t(tag+'scegliere l\'indirizzo lo scrive nel campo, il fuoco passa al risultato e «Prova questo indirizzo» ora si puo\' premere',ris.ind==='sala/prova/clima'&&ris.fuoco==='n-esito'&&!ris.prova,JSON.stringify(ris));
  t(tag+'20.A accanto a «Il valore si chiama «co2»» e «…«temperatura»» c\'e\' UNA azione «Registra entrambi», che dice che cosa fa',ris.scelte.join('|')==='Il valore si chiama «co2»|Il valore si chiama «temperatura»'&&ris.insieme==='Registra entrambi'&&/Prepara un sensore per ogni numero \(co2, temperatura\)/.test(ris.insiemeDesc),JSON.stringify(ris));
  if(!stretto)await shot('03_risultato_due_numeri');else await shot('04_risultato_due_numeri_390');
  // «Dettagli» si apre da tastiera (solo per vederlo: non e' un'azione del percorso, e viene richiuso)
  if(!stretto){
    await tabTo('#n-dettagli summary');await page.keyboard.press('Enter');
    t(tag+'20.D «Dettagli» si apre da tastiera e mostra il messaggio (al massimo 200 caratteri resi sicuri)',await page.evaluate(()=>document.getElementById('n-dettagli').open&&document.querySelector('#n-dettagli code').checkVisibility()&&document.querySelector('#n-dettagli code').textContent.length<=200));
    await page.keyboard.press('Enter');tabs-=0;
    await page.evaluate(()=>document.getElementById('n-esito').focus());
  }
  const filePrima=readFileSync(CFG,'utf8');
  await invio(tag+'«Registra entrambi»','#n-registra-insieme');
  const codici=await until(()=>{const a=document.getElementById('n-sensori-0-codice'),b=document.getElementById('n-sensori-1-codice');return a&&b&&a.value&&b.value?[a.value,b.value]:null;},10000);
  const pan=await page.evaluate(()=>{const b=document.getElementById('n-insieme'),v=x=>!!x&&x.getClientRects().length>0;const g=id=>document.getElementById(id);
    return {vis:v(b),ruolo:b.getAttribute('role'),nomeGruppo:document.getElementById(b.getAttribute('aria-labelledby')).textContent,righe:b.querySelectorAll('fieldset').length,legende:[...b.querySelectorAll('legend')].map(l=>l.textContent),
      spunte:[g('n-sensori-0-registra').checked,g('n-sensori-1-registra').checked],nomi:[g('n-sensori-0-nome').value,g('n-sensori-1-nome').value],tipi:[g('n-sensori-0-tipo_di_misura').value,g('n-sensori-1-tipo_di_misura').value],
      tipiTesto:[g('n-sensori-0-tipo_di_misura').selectedOptions[0].textContent,g('n-sensori-1-tipo_di_misura').selectedOptions[0].textContent],salva:g('n-insieme-salva').textContent,fuoco:document.activeElement.id,
      singolo:v(g('n-nome'))||v(g('n-invia')),scelte:v(document.querySelector('#n-esito button[data-nome]')),
      etichette:[...b.querySelectorAll('input,select')].every(i=>i.id&&document.querySelector('label[for="'+i.id+'"]')&&i.getAttribute('aria-describedby'))};});
  t(tag+'20.A «Registra entrambi» NON salva: apre un elenco compatto, una riga per numero («co2 = 812», «temperatura = 21,5»), con la spunta messa',pan.vis&&pan.ruolo==='group'&&/Sensori da registrare dall'indirizzo «sala\/prova\/clima»/.test(pan.nomeGruppo)&&pan.righe===2&&pan.legende.join('|')==='co2 = 812|temperatura = 21,5'&&pan.spunte.join()==='true,true'&&readFileSync(CFG,'utf8')===filePrima,JSON.stringify(pan));
  t(tag+'20.A/20.B nomi proposti «CO₂ sala/prova/clima» e «Temperatura sala/prova/clima», misure proposte «CO₂ (ppm)» e «Temperatura (°C)», codici proposti a schermo',pan.nomi.join('|')==='CO₂ sala/prova/clima|Temperatura sala/prova/clima'&&pan.tipi.join()==='co2,temperatura'&&pan.tipiTesto.join('|')==='CO₂ (ppm)|Temperatura (°C)'&&!!codici&&codici.join('|')==='CO2-SALA-PROVA-CLIMA|TEMPERATURA-SALA-PROVA-CLIMA',JSON.stringify(pan)+' '+JSON.stringify(codici));
  t(tag+'20.A ogni campo dell\'elenco ha la sua <label for> e un aria-describedby; mentre l\'elenco e\' aperto il modulo di UN sensore e le scelte singole non sono a schermo',pan.etichette&&!pan.singolo&&!pan.scelte,JSON.stringify(pan));
  t(tag+'20.A il fuoco e\' gia\' su «Salva i 2 sensori» (mai sul corpo)',pan.salva==='Salva i 2 sensori'&&pan.fuoco==='n-insieme-salva',pan.salva+' / '+pan.fuoco);
  if(!stretto)await shot('05_registra_entrambi_elenco');else{await page.evaluate(()=>document.getElementById('n-insieme').scrollIntoView());await shot('06_registra_entrambi_elenco_390');}
  const nSalva0=reqs.length,tSalva=Date.now();
  await invio(tag+'«Salva i 2 sensori»','#n-insieme-salva');
  const due=await until(()=>{const r=[...document.querySelectorAll('#tabella tbody tr')];if(r.length!==2||document.getElementById('vista-letture').hidden)return null;const a=r.find(x=>/CO₂ sala\/prova\/clima/.test(x.textContent)),b=r.find(x=>/Temperatura sala\/prova\/clima/.test(x.textContent));
    return a&&b&&/812 ppm/.test(a.textContent)&&/21\.5 °C/.test(b.textContent)&&a.getClientRects().length>0&&b.getClientRects().length>0?[a.innerText.replace(/\s+/g,' '),b.innerText.replace(/\s+/g,' ')]:null;},60000);
  const tLett=Date.now()-tSalva,tTot=Date.now()-T0;
  t(tag+'DUE sensori, ciascuno con la prima lettura visibile in «Adesso» (812 ppm e 21.5 °C), senza ricaricare la pagina',!!due&&await page.evaluate(()=>window.__nonRicaricata===1),JSON.stringify(due)||await page.evaluate(()=>document.getElementById('tabella').innerText+' / '+document.getElementById('n-insieme-errore').textContent));
  t(tag+'dopo il salvataggio si e\' portati in «Adesso» e il fuoco e\' sul pulsante della vista',await page.evaluate(()=>!document.getElementById('vista-letture').hidden&&document.activeElement.id==='b-letture'));
  const azioni=invii+campi,r={azioni,invii,campi,tabs};
  info(tag+'AZIONI dal primo avvio a DUE sensori con la prima lettura visibile: '+azioni+' = '+invii+' Invio + '+campi+' campo riempito (la porta di prova), piu\' '+tabs+' pressioni di Tab; 0 clic del mouse');
  info(tag+'con la porta di tutti i giorni (1883, gia\' scritta) il campo della porta non si tocca: '+(azioni-1)+' azioni. Nella 0.4.37 (misurate): '+AZIONI_PRIMA+' con la porta di prova, '+(AZIONI_PRIMA-1)+' con la 1883.');
  info(tag+'tempo dal primo avvio della pagina: '+(tTot/1000).toFixed(1)+' s (di cui 30 s di ascolto); dall\'ultimo Invio alle due letture visibili: '+(tLett/1000).toFixed(1)+' s');
  t(tag+'numero di azioni misurato: 6 (5 Invio + 1 campo: la porta di prova); 5 con la porta 1883; nella 0.4.37 erano '+AZIONI_PRIMA,azioni===6&&invii===5&&campi===1,azioni+' = '+invii+'+'+campi);
  const scritture=reqs.slice(nSalva0).filter(x=>/^POST /.test(x));
  t(tag+'20.A UNA richiesta di scrittura per i due sensori: POST /pagina/configurazione/sensori (mai sotto /api)',scritture.join('|')==='POST /pagina/configurazione/sensori'&&!reqs.some(x=>/^POST /.test(x)&&!/^POST \/pagina\/configurazione\//.test(x)),scritture.join(' | '));
  const d=JSON.parse(readFileSync(CFG,'utf8'));
  t(tag+'20.A nel file i due sensori: stesso indirizzo, ciascuno il suo valore, la sua unita\' e il suo codice',d.sensori.length===2&&d.sensori.map(s=>[s.codice,s.indirizzo,s.valore,s.unita,s.tipo].join(';')).join('|')==='CO2-SALA-PROVA-CLIMA;sala/prova/clima;co2;ppm;INSTANT|TEMPERATURA-SALA-PROVA-CLIMA;sala/prova/clima;temperatura;C;INSTANT',JSON.stringify(d.sensori));
  const copie=existsSync(WORK+'/data/copie')?readdirSync(WORK+'/data/copie').length:0;
  t(tag+'20.A una scrittura = UNA copia datata in piu\' (in tutto 1: il file prima dei due sensori; il primo salvataggio non aveva nulla da copiare)',copie===1,copie);
  const dopo2=await until(()=>{const v=e=>!!e&&e.getClientRects().length>0;return v(document.getElementById('riepilogo'))&&v(document.querySelector('nav.viste'))&&/^2 sensori trasmettono/.test(document.getElementById('riepilogo').textContent.trim())?{n:[...document.querySelectorAll('nav.viste button')].filter(v).map(b=>b.textContent)}:null;},40000);
  t(tag+'20.E con i sensori compaiono la riga di riepilogo («2 sensori trasmettono») e la riga delle viste, con le viste di sempre (dalla 0.4.42 anche «Misure contro modello»)',!!dopo2&&dopo2.n.join('|')==='Adesso|Grafici|Qualità dei dati|Letture scartate|Misurato e previsto|Misure contro modello|Impostazioni',JSON.stringify(dopo2)+' '+await page.evaluate(()=>document.getElementById('riepilogo').textContent));
  await focusOk(tag+'«Salva i 2 sensori»');
  return r;
}
let y390=null;

/* ===================== PRIMO GIRO: schermo largo ===================== */
const largo=await primoAvvio(false);

/* ===== 20.I · «Persone presenti» solo dove c'e' una stima; il motivo della qualita' su una riga sua ===== */
const senza=await page.evaluate(()=>({th:document.getElementById('th-persone').getClientRects().length,celle:document.querySelectorAll('#tabella td[data-label="Persone presenti"]').length,colonne:[...document.querySelectorAll('#tabella thead th')].filter(x=>x.getClientRects().length>0).map(x=>x.textContent)}));
t('20.I nessun sensore ha una stima degli occupanti: la colonna «Persone presenti» non c\'e\' (ne\' intestazione ne\' celle)',senza.th===0&&senza.celle===0&&senza.colonne.join('|')==='Sensore|Stato|Ultimo valore|Rilevato il|Qualità',JSON.stringify(senza));
await shot('07_adesso_due_sensori');
// la stima degli occupanti per il solo sensore di CO₂ (scritta nel file: il programma lo rilegge da solo); distanza minima 1 s, cosi' dopo il riavvio la prima lettura viene scritta
{const d=JSON.parse(readFileSync(CFG,'utf8'));d.stime_occupanti=[{codice_co2:'CO2-SALA-PROVA-CLIMA',volume_m3:150,ricambi_ora:1.5}];for(const s of d.sensori)s.intervallo_minimo_secondi=1;writeFileSync(CFG,JSON.stringify(d,null,2));}
const con=await until(()=>{const th=document.getElementById('th-persone');if(th.getClientRects().length===0)return null;const r=[...document.querySelectorAll('#tabella tbody tr')];const a=r.find(x=>/CO₂/.test(x.textContent)),b=r.find(x=>/Temperatura/.test(x.textContent));if(!a||!b)return null;
  const ca=a.querySelector('td[data-label="Persone presenti"]'),cb=b.querySelector('td[data-label="Persone presenti"]');return ca&&cb?{a:ca.textContent,b:cb.textContent,cls:cb.className}:null;},30000);
t('20.I con la stima configurata per il sensore di CO₂: la colonna c\'e\'; la cella del sensore di temperatura (senza stima) e\' vuota',!!con&&con.a.length>0&&con.b===''&&con.cls==='senza-stima',JSON.stringify(con));
const st1=await (await fetch(URL_+'pagina/stato')).json();
t('20.I lo stato dice per ogni sensore se la stima e\' configurata (stima_configurata: campo in piu\')',st1.sensori.map(s=>s.stima_configurata).join()==='true,false'&&st1.sensori.every(s=>'stima_occupanti' in s),JSON.stringify(st1.sensori.map(s=>[s.codice,s.stima_configurata])));
// riavvio: le prime letture arrivano subito dopo il collegamento -> «da verificare», con il motivo
// the console reports a refused request late: the window stays open a few seconds after the program is up again (v0.4.38: seen once as a false FAIL)
const riapri=async()=>{riavvio=true;await stopProg();await wait(1000);const ok=await startProg();await wait(500);setTimeout(()=>{riavvio=false;},5000);return ok;};
const su=await riapri();
t('il programma e\' stato chiuso e riaperto',su);
await page.reload({waitUntil:'load'});
const motivo=()=>until(()=>{const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>/CO₂/.test(x.textContent));if(!r)return null;const q=r.querySelector('td[data-label="Qualità"]'),m=q&&q.querySelector('.motivo-lettura');if(!m)return null;
  const rq=q.getBoundingClientRect(),rm=m.getBoundingClientRect(),rp=q.querySelector('.qualita-parola').getBoundingClientRect(),rr=r.getBoundingClientRect();
  return {parola:q.querySelector('.qualita-parola').textContent,motivo:m.textContent,sotto:rm.top>=rp.bottom-1,sinistra:Math.round(rm.left-rq.left),larg:Math.round(rm.width),largCella:Math.round(rq.width),largRiga:Math.round(rr.width),allinea:getComputedStyle(m).textAlign,righe:Math.round(rm.height/parseFloat(getComputedStyle(m).lineHeight))};},40000);
const mL=await motivo();
t('20.I (largo) sotto «da verificare» il motivo «ora incerta: …», su una riga sua sotto la parola, allineato a sinistra',!!mL&&mL.parola==='da verificare'&&/^ora incerta: arrivata subito dopo il collegamento; le prossime saranno valide$/.test(mL.motivo)&&mL.sotto&&mL.allinea==='left',JSON.stringify(mL));
await shot('08_adesso_motivo_largo');
// «da verificare» lasts 30 seconds after the connection: on a slow machine the first measure used them up (seen once as a false FAIL) -> a fresh start for the narrow measure
await page.setViewport({width:390,height:844,deviceScaleFactor:2});await riapri();await page.reload({waitUntil:'load'});await wait(700);
const mS=await motivo();
t('20.I (390 px) il motivo occupa tutta la larghezza della scheda (non la colonna destra): parte dal bordo sinistro della riga ed e\' largo quanto la riga',!!mS&&mS.sotto&&mS.allinea==='left'&&mS.sinistra<=1&&mS.larg>=mS.largCella-2&&mS.larg>300,JSON.stringify(mS));
const pers=await page.evaluate(()=>{const r=[...document.querySelectorAll('#tabella tbody tr')];const a=r.find(x=>/CO₂/.test(x.textContent)),b=r.find(x=>/Temperatura/.test(x.textContent));const v=e=>!!e&&e.getClientRects().length>0;
  return {a:v(a.querySelector('td[data-label="Persone presenti"]')),b:v(b.querySelector('td[data-label="Persone presenti"]')),righeA:[...a.querySelectorAll('td')].filter(v).length,righeB:[...b.querySelectorAll('td')].filter(v).length,sw:document.documentElement.scrollWidth,iw:innerWidth};});
t('20.I (390 px) la riga «Persone presenti» c\'e\' nella scheda del sensore di CO₂ (con la stima) e NON c\'e\' in quella della temperatura',pers.a&&!pers.b&&pers.righeA===pers.righeB+1&&pers.sw<=pers.iw,JSON.stringify(pers));
await shot('09_adesso_motivo_390');

/* ===== 20.F · la riga delle viste a 390 px: una riga che scorre ===== */
const nav=()=>page.evaluate(()=>{const n=document.querySelector('nav.viste'),b=[...n.querySelectorAll('button')],rn=n.getBoundingClientRect();const cs=getComputedStyle(n);
  return {alt:Math.round(rn.height),wrap:cs.flexWrap,ox:cs.overflowX,sw:n.scrollWidth,cw:n.clientWidth,sl:Math.round(n.scrollLeft),tops:[...new Set(b.map(x=>Math.round(x.getBoundingClientRect().top)))].length,
    bassi:b.filter(x=>x.getBoundingClientRect().height<43.5).map(x=>x.id),nomi:b.map(x=>x.textContent),premuto:b.filter(x=>x.getAttribute('aria-pressed')==='true').map(x=>x.id).join(),
    dentro:b.filter(x=>x.getAttribute('aria-pressed')==='true').every(x=>{const r=x.getBoundingClientRect();return r.left>=rn.left-1&&r.right<=rn.right+1;}),pagina:document.documentElement.scrollWidth<=innerWidth};});
const n0=await nav();
t('20.F a 390 px le viste stanno su UNA riga (alta '+n0.alt+' px; nella 0.4.37: 148 px su tre righe) che scorre di lato con lo scorrimento del browser',n0.tops===1&&n0.alt<=64&&n0.wrap==='nowrap'&&n0.ox==='auto'&&n0.sw>n0.cw&&n0.pagina,JSON.stringify(n0));
t('20.F i pulsanti restano alti almeno 44 px e nessuna vista ha cambiato nome o e\' sparita (dalla 0.4.42 una in piu\', «Misure contro modello»)',n0.bassi.length===0&&n0.nomi.join('|')==='Adesso|Grafici|Qualità dei dati|Letture scartate|Misurato e previsto|Misure contro modello|Impostazioni',JSON.stringify(n0));
await page.evaluate(()=>document.getElementById('b-letture').focus());
const giro=[];for(let i=0;i<7;i++){giro.push(await page.evaluate(()=>{const a=document.activeElement,n=document.querySelector('nav.viste').getBoundingClientRect(),r=a.getBoundingClientRect();const cs=getComputedStyle(a);return {id:a.id,dentro:r.left>=n.left-1&&r.right<=n.right+1,fuoco:cs.outlineStyle!=='none'&&parseFloat(cs.outlineWidth)>=2};}));if(i<6)await page.keyboard.press('Tab');}
t('20.F con Tab si passa da tutte le viste (cinque nella 0.4.38, sei dalla 0.4.40 con «Grafici», sette dalla 0.4.42 con «Misure contro modello»), ciascuna portata in vista dentro la riga, con il fuoco visibile',giro.map(g=>g.id).join()==='b-letture,b-grafici,b-analisi,b-escluse,b-confronto,b-verdetto,b-impostazioni'&&giro.every(g=>g.dentro&&g.fuoco),JSON.stringify(giro));
await page.keyboard.press('Enter');   // l'ultima vista, «Impostazioni»: era fuori dallo schermo
await until(()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('n-indirizzo')&&document.getElementById('n-indirizzo').getClientRects().length>0,10000);
const n1=await nav();
t('20.F la vista scelta («Impostazioni», l\'ultima) e\' portata in vista: la riga e\' scorsa (scrollLeft '+n1.sl+') e il pulsante premuto e\' tutto dentro',n1.premuto==='b-impostazioni'&&n1.dentro&&n1.sl>0,JSON.stringify(n1));
await shot('10_viste_una_riga_390');
// la vista scelta dal programma (non dal fuoco): si torna ad «Adesso» con un clic simulato sulla prima, poi si controlla che la riga sia tornata indietro
await page.evaluate(()=>{document.querySelector('nav.viste').scrollLeft=9999;window.PaginaComune.mostra('letture');});await wait(300);
const n2=await nav();
t('20.F anche quando e\' il programma ad aprire una vista (dopo un salvataggio) il pulsante premuto e\' portato in vista',n2.premuto==='b-letture'&&n2.dentro,JSON.stringify(n2));
await page.evaluate(()=>window.PaginaComune.mostra('impostazioni'));
await until(()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('p-porta').getClientRects().length>0,10000);
t('20.H la vista «Impostazioni» ha finito di caricare prima che la prova scriva nei campi (la riga di stato non dice piu\' «Caricamento…»)',!!await caricata());

/* ===== 20.H · una prova che non riesce: prima corto, poi «Cosa fare» (a 390 px, tema chiaro e scuro) ===== */
const cfgPrima=readFileSync(CFG,'utf8');
await page.evaluate(()=>document.getElementById('p-indirizzo').focus());
await tabTo('#p-porta');await selTutto();await page.keyboard.type(String(CHIUSA));await page.keyboard.press('Enter');
const ko=await until(()=>{const e=document.getElementById('p-esito'),d=e.querySelector('details');if(!d)return null;const v=x=>!!x&&x.getClientRects().length>0;const breve=e.querySelector('.esito-riga span').textContent;
  return {breve,forma:e.querySelector('svg').getAttribute('data-forma'),sommario:d.querySelector('summary').textContent,aperto:d.open,lunga:d.querySelector('p').textContent,lungaVis:d.querySelector('p').checkVisibility(),resta:e.querySelector('p.resta')&&e.querySelector('p.resta').textContent,restaVis:v(e.querySelector('p.resta')),restaDentro:!!e.querySelector('details p.resta'),
    stesso:v(document.getElementById('p-salva-lo-stesso')),stessoDentro:!!document.getElementById('p-salva-lo-stesso').closest('details'),live:e.getAttribute('aria-live'),desc:document.getElementById('p-salva-lo-stesso').getAttribute('aria-describedby')};},20000);
t('20.H «Prova e salva» su una porta chiusa: prima la frase corta «Nessuna risposta su questa porta.» ('+(ko?ko.breve.length:'?')+' caratteri, con la forma di avviso)',!!ko&&ko.breve==='Nessuna risposta su questa porta.'&&ko.breve.length<=60&&ko.forma==='avviso'&&ko.live==='polite',JSON.stringify(ko));
t('20.H poi «Cosa fare», un <details> CHIUSO, con la spiegazione intera di prima («Su questo computer nessun punto di raccolta risponde… per esempio Mosquitto…»)',!!ko&&ko.sommario==='Cosa fare'&&ko.aperto===false&&!ko.lungaVis&&/^Su questo computer nessun punto di raccolta risponde a quella porta\. Bisogna installare e avviare un punto di raccolta \(un broker MQTT, per esempio Mosquitto\)/.test(ko.lunga),JSON.stringify(ko));
t('20.H «Non è stato salvato nulla…» e «Salva lo stesso» restano fuori da «Cosa fare», visibili; nulla e\' stato salvato',!!ko&&/^Non è stato salvato nulla/.test(ko.resta)&&ko.restaVis&&!ko.restaDentro&&ko.stesso&&!ko.stessoDentro&&ko.desc==='p-esito'&&readFileSync(CFG,'utf8')===cfgPrima,JSON.stringify(ko));
await page.evaluate(()=>document.getElementById('p-esito').scrollIntoView({block:'center'}));await shot('11_cosa_fare_chiuso_390');
await tabTo('#p-esito summary');await page.keyboard.press('Enter');
t('20.H «Cosa fare» si apre da tastiera e mostra la spiegazione',await page.evaluate(()=>{const d=document.querySelector('#p-esito details');return d.open&&d.querySelector('p').checkVisibility();}));
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);await wait(400);await shot('12_cosa_fare_aperto_390_scuro');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);
// «Salva lo stesso»: il punto non risponde -> il guasto si vede in alto; «Ascolta tutto» non riesce -> corto + «Cosa fare»
await tabTo('#p-salva-lo-stesso');await page.keyboard.press('Enter');
await until(()=>/Salvato senza una prova riuscita/.test(document.getElementById('p-esito').textContent),15000);
const giu=await until(()=>document.getElementById('sez-collegamento').getClientRects().length>0&&document.querySelector('#collegamento svg').getAttribute('data-forma')==='avviso'&&/non risponde/.test(document.getElementById('collegamento').textContent)?1:null,40000);
t('il punto di raccolta che non risponde si vede in alto (triangolo di avviso, «non risponde da…»)',!!giu,await page.evaluate(()=>document.getElementById('collegamento').textContent));
await page.evaluate(()=>document.getElementById('n-indirizzo').focus());
await tabTo('#n-ascolta');await page.keyboard.press('Enter');
const koA=await until(()=>{const e=document.getElementById('n-ascolto-stato'),d=e.querySelector('details');return d?{breve:e.querySelector('.esito-riga span').textContent,aperto:d.open,sommario:d.querySelector('summary').textContent,lunga:d.querySelector('p').textContent,elenco:document.getElementById('n-elenco').getClientRects().length,fuoco:document.activeElement.id}:null;},20000);
t('20.H «Ascolta tutto» senza punto di raccolta che risponde: «Nessuna risposta su questa porta.» e «Cosa fare» chiuso con la spiegazione intera; nessun elenco; fuoco non sul corpo',!!koA&&koA.breve==='Nessuna risposta su questa porta.'&&koA.sommario==='Cosa fare'&&!koA.aperto&&/Su questo computer nessun punto di raccolta risponde/.test(koA.lunga)&&koA.elenco===0&&koA.fuoco==='n-ascolta',JSON.stringify(koA));
// si rimette la porta giusta
await page.evaluate(()=>document.getElementById('p-indirizzo').focus());
await tabTo('#p-porta');await selTutto();await page.keyboard.type(String(MQTT));await page.keyboard.press('Enter');
const st3=await until(()=>/Collegato e salvato/.test(document.getElementById('p-esito').textContent)?document.querySelector('#p-esito svg').getAttribute('data-forma'):null,20000);
t('con la porta giusta «Prova e salva» prova e salva: «Collegato e salvato», cerchio pieno, nessun «Cosa fare»',st3==='fatto'&&await page.evaluate(()=>document.querySelectorAll('#p-esito details').length===0)&&JSON.parse(readFileSync(CFG,'utf8')).punto_di_raccolta.porta===MQTT,st3);
await page.setViewport({width:1100,height:900});await wait(300);

/* ===== 20.G · le regole dell'indirizzo solo come errore del campo; 20.B il nome proposto e il nome scritto a mano ===== */
await page.evaluate(()=>document.getElementById('n-indirizzo').focus());
await page.keyboard.type('sala prova/+');
const errInd=await until(()=>{const i=document.getElementById('n-indirizzo'),e=document.getElementById('n-indirizzo-err');return i.getAttribute('aria-invalid')==='true'&&e.textContent?{txt:e.textContent,ruolo:e.getAttribute('role'),desc:i.getAttribute('aria-describedby'),fuoco:document.activeElement.id,aiuto:document.getElementById('n-indirizzo-aiuto').textContent}:null;},5000);
t('20.G un indirizzo che infrange le regole («sala prova/+»): le regole compaiono come errore del campo, con la frase del programma (senza spazi, senza + e #), legate con aria-describedby; il fuoco resta nel campo',!!errInd&&/^Attenzione: Indirizzo del sensore non valido: .*senza spazi e senza i segni \+ e #/.test(errInd.txt)&&errInd.ruolo==='alert'&&/n-indirizzo-err/.test(errInd.desc)&&errInd.fuoco==='n-indirizzo',JSON.stringify(errInd));
t('20.G la regola e\' chiesta al programma con una lettura (GET /pagina/configurazione/controlla-indirizzo), non scritta nella pagina',reqs.includes('GET /pagina/configurazione/controlla-indirizzo')&&!/senza spazi e senza i segni/.test(readFileSync(ROOT+'/src/SwissFm.Collector/Presentazione/Pagina/impostazioni.js','utf8')));
await shot('13_errore_indirizzo');
await selTutto();await page.keyboard.type('edificio/sala-1/co2');
const okInd=await until(()=>{const i=document.getElementById('n-indirizzo');return !i.getAttribute('aria-invalid')&&document.getElementById('n-indirizzo-err').textContent===''&&document.getElementById('n-nome').value?{nome:document.getElementById('n-nome').value,invia:document.getElementById('n-invia').disabled}:null;},5000);
t('20.G/20.B corretto l\'indirizzo l\'errore sparisce e il nome e\' gia\' scritto dal programma («CO₂ edificio/sala-1/co2»); ora «Aggiungi il sensore» si puo\' premere',!!okInd&&okInd.nome==='CO₂ edificio/sala-1/co2'&&!okInd.invia,JSON.stringify(okInd));
await tabTo('#n-nome');await page.keyboard.type('Sala riunioni');   // arrivando con Tab il testo proposto e' selezionato: scrivere lo sostituisce
await page.evaluate(()=>document.getElementById('n-indirizzo').focus());await selTutto();await page.keyboard.type('edificio/sala-2/temperatura');await wait(1500);
t('20.B un nome scritto a mano non viene piu\' toccato quando l\'indirizzo cambia',await page.evaluate(()=>document.getElementById('n-nome').value)==='Sala riunioni',await page.evaluate(()=>document.getElementById('n-nome').value));
t('20.B nulla e\' salvato finche\' non si salva: il file ha ancora i due sensori',JSON.parse(readFileSync(CFG,'utf8')).sensori.length===2);
// «Prova questo indirizzo» su un indirizzo che non trasmette: dopo 30 secondi corto + «Cosa fare»
await tabTo('#n-prova');const tP=Date.now();await page.keyboard.press('Enter');
const koP=await until(()=>{const e=document.getElementById('n-esito'),d=e.querySelector('details.cosa-fare');return d?{breve:e.querySelector('.esito-riga span').textContent,aperto:d.open,lunga:d.querySelector('p').textContent,fuoco:document.activeElement.id}:null;},45000);
t('20.H «Prova questo indirizzo» senza messaggi (dopo '+((Date.now()-tP)/1000).toFixed(0)+' s): «Nessun messaggio in 30 secondi su questo indirizzo.» e «Cosa fare» chiuso con la spiegazione intera',!!koP&&koP.breve==='Nessun messaggio in 30 secondi su questo indirizzo.'&&koP.breve.length<=60&&!koP.aperto&&/controllare che sia scritto esattamente come lo usa il sensore/.test(koP.lunga)&&koP.fuoco==='n-prova',JSON.stringify(koP));
// «Prova questo indirizzo» su quello che trasmette: stessa frase, «Dettagli», e da un sensore gia' registrato «Registra entrambi» rifiuta le coppie gia' configurate
await page.evaluate(()=>document.getElementById('n-indirizzo').focus());await selTutto();await page.keyboard.type('sala/prova/clima');
await tabTo('#n-prova');await page.keyboard.press('Enter');
const okP=await until(()=>document.getElementById('n-registra-insieme')?{frase:document.querySelector('#n-esito p').textContent,dett:document.getElementById('n-dettagli').open}:null,20000);
t('20.D/20.A «Prova questo indirizzo» da\' lo stesso risultato: la frase con i numeri, «Dettagli» chiuso e «Registra entrambi»',!!okP&&/Il sensore manda 2 numeri: co2 = 812, temperatura = 21,5\. Quale registrare\?/.test(okP.frase)&&okP.dett===false,JSON.stringify(okP));
await tabTo('#n-registra-insieme');await page.keyboard.press('Enter');
await until(()=>document.activeElement.id==='n-insieme-salva',5000);
const fileDup=readFileSync(CFG,'utf8');
await page.keyboard.press('Enter');
const dup=await until(()=>{const c=document.getElementById('n-sensori-0-registra'),e=document.getElementById('n-sensori-0-registra-err');return e&&e.textContent?{txt:e.textContent,inv:c.getAttribute('aria-invalid'),fuoco:document.activeElement.id,desc:c.getAttribute('aria-describedby')}:null;},10000);
t('20.A una coppia indirizzo + valore gia\' configurata e\' rifiutata: la frase accanto alla riga (aria-invalid, aria-describedby, fuoco sulla riga), nulla scritto (tutti o nessuno)',!!dup&&/^Attenzione: Il valore «co2» di questo indirizzo è già registrato da un altro sensore/.test(dup.txt)&&dup.inv==='true'&&dup.fuoco==='n-sensori-0-registra'&&/n-sensori-0-registra-err/.test(dup.desc)&&readFileSync(CFG,'utf8')===fileDup,JSON.stringify(dup));
// togliere una spunta: il pulsante conta le righe; senza nessuna spunta non si puo' salvare e dice perche'
await page.keyboard.press('Space');
const una=await page.evaluate(()=>({salva:document.getElementById('n-insieme-salva').textContent,dis:document.getElementById('n-sensori-0-nome').disabled}));
await tabTo('#n-sensori-1-registra');await page.keyboard.press('Space');
const zero=await page.evaluate(()=>({dis:document.getElementById('n-insieme-salva').disabled,m:document.getElementById('n-insieme-motivo').textContent,d:document.getElementById('n-insieme-salva').getAttribute('aria-describedby')}));
t('20.A la spunta si toglie da tastiera (Spazio): «Salva 1 sensore» e i campi della riga si spengono; senza spunte «Salva» e\' disattivato e dice perche\'',una.salva==='Salva 1 sensore'&&una.dis&&zero.dis&&/almeno una riga/.test(zero.m)&&zero.d==='n-insieme-motivo',JSON.stringify([una,zero]));
await tabTo('#n-insieme-annulla');await page.keyboard.press('Enter');
t('20.A «Annulla» chiude l\'elenco, il risultato torna a schermo e il fuoco e\' sul risultato (mai sul corpo)',await page.evaluate(()=>document.getElementById('n-insieme').getClientRects().length===0&&document.getElementById('n-registra-insieme').getClientRects().length>0&&document.activeElement.id==='n-esito'&&document.getElementById('n-nome').getClientRects().length>0));

/* ===== accessibilita' della vista con tutto aperto: 390 px e tema scuro ===== */
async function misure(tag){
  const m=await page.evaluate(()=>{
    const vis=e=>{const r=e.getBoundingClientRect();return r.width>0&&r.height>0&&!e.closest('[hidden]');};
    const small=[];for(const e of document.querySelectorAll('#vista-impostazioni button,#vista-impostazioni input:not([type=checkbox]),#vista-impostazioni select,#vista-impostazioni summary,nav button')){if(!vis(e))continue;const r=e.getBoundingClientRect();if(r.height<43.5||r.width<43.5)small.push((e.id||e.textContent.slice(0,20))+' '+Math.round(r.width)+'x'+Math.round(r.height));}
    const chk=[];for(const e of document.querySelectorAll('#vista-impostazioni input[type=checkbox]')){if(!vis(e))continue;const l=e.closest('label');const r=l.getBoundingClientRect();if(r.height<43.5)chk.push(e.id);}
    const lum=c=>{const v=c.map(x=>{x/=255;return x<=0.03928?x/12.92:Math.pow((x+0.055)/1.055,2.4);});return 0.2126*v[0]+0.7152*v[1]+0.0722*v[2];};
    const rgba=s=>{const m=s.match(/rgba?\(([^)]+)\)/);if(!m)return [0,0,0,1];const p=m[1].split(/[ ,\/]+/).filter(Boolean).map(Number);return [p[0],p[1],p[2],p.length>3?p[3]:1];};
    const bg=e=>{for(let x=e;x;x=x.parentElement){const c=rgba(getComputedStyle(x).backgroundColor);if(c[3]>0.5)return c;}return [255,255,255,1];};
    const low=[];const sel=['#vista-impostazioni label','#vista-impostazioni .aiuto','#vista-impostazioni .motivo','#vista-impostazioni summary','#vista-impostazioni legend','#vista-impostazioni .piccolo','#vista-impostazioni strong','#vista-impostazioni p','#vista-impostazioni button','nav button','#riepilogo','#collegamento'];
    for(const s of sel)for(const e of document.querySelectorAll(s)){if(!vis(e))continue;const f=rgba(getComputedStyle(e).color),b=bg(e);const L1=lum(f),L2=lum(b);const ratio=(Math.max(L1,L2)+0.05)/(Math.min(L1,L2)+0.05);if(ratio<4.5)low.push(s+' '+(e.id||e.textContent.slice(0,20))+' '+ratio.toFixed(2));}
    const senza=[];for(const i of document.querySelectorAll('#imp-corpo input,#imp-corpo select')){if(!i.id||!document.querySelector('label[for="'+i.id+'"]'))senza.push(i.name||i.id);if(!i.getAttribute('aria-describedby'))senza.push('descr:'+(i.name||i.id));}
    return {sw:document.documentElement.scrollWidth,iw:window.innerWidth,small,chk,low,senza,theme:matchMedia('(prefers-color-scheme: dark)').matches};
  });
  t(tag+': nessuna barra di scorrimento orizzontale della pagina ('+m.sw+' <= '+m.iw+')',m.sw<=m.iw,JSON.stringify(m));
  t(tag+': tutti i bersagli di almeno 44 px',m.small.length===0&&m.chk.length===0,m.small.concat(m.chk).slice(0,8).join(', '));
  t(tag+': contrasto del testo di almeno 4.5:1',m.low.length===0,m.low.slice(0,8).join(' | '));
  t(tag+': ogni campo ha una vera <label for> e un aria-describedby',m.senza.length===0,m.senza.join(','));
  return m;
}
// stato per le misure: il risultato con «Registra entrambi», l'elenco aperto, «Cosa fare» a schermo
await tabTo('#n-registra-insieme');await page.keyboard.press('Enter');await until(()=>document.activeElement.id==='n-insieme-salva',5000);
await misure('largo chiaro, elenco di «Registra entrambi» aperto');
await page.setViewport({width:390,height:844,deviceScaleFactor:2});await wait(500);
await misure('390 px chiaro, elenco di «Registra entrambi» aperto');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);await wait(500);
const md=await misure('390 px scuro, elenco di «Registra entrambi» aperto');t('il tema scuro e\' attivo',md.theme);
await page.evaluate(()=>document.getElementById('n-insieme').scrollIntoView());await shot('14_registra_entrambi_390_scuro');
await page.evaluate(()=>window.PaginaComune.mostra('letture'));await wait(600);await page.evaluate(()=>window.scrollTo(0,0));await shot('15_adesso_390_scuro');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);
await page.setViewport({width:1100,height:900});await wait(300);
const testoPagina=await page.evaluate(()=>document.body.innerText);
t('sullo schermo non c\'e\' nessun «/api/», nessun «JSON» e nessun nome tecnico (INSTANT, CUMULATIVE, UNCONFIGURED, ORA_INCERTA, _utc)',!/\/api\/|JSON|INSTANT|CUMULATIVE|UNCONFIGURED|CONNECTED|ORA_INCERTA|_utc|valore_milli/.test(testoPagina),(testoPagina.match(/\/api\/|JSON|INSTANT|CUMULATIVE|UNCONFIGURED|CONNECTED|ORA_INCERTA|_utc|valore_milli/)||[]).join());

/* ===== 20.J · «Avvia con Windows»: qui NON e' Windows ===== */
await page.evaluate(()=>window.PaginaComune.mostra('impostazioni'));
const av=await until(()=>{const s=document.getElementById('av-stato');return s&&s.textContent?{interruttore:document.getElementById('av-interruttore').getClientRects().length,campo:document.getElementById('av-attivo').getClientRects().length,stato:s.textContent,cmd:document.getElementById('av-cmd').textContent}:null;},10000);
t('20.J su questo computer (Linux) l\'interruttore «Avvia con Windows» NON e\' mostrato; la sezione dice che c\'e\' solo su Windows e che restano i due file .cmd',!!av&&av.interruttore===0&&av.campo===0&&/c'è solo su Windows: su questo computer non è disponibile/.test(av.stato)&&/Avvio_automatico_SI\.cmd/.test(av.cmd)&&/Avvio_automatico_NO\.cmd/.test(av.cmd),JSON.stringify(av));
const cfgVera=await (await fetch(URL_+'pagina/configurazione')).json();
t('20.J la lettura della configurazione porta lo stato dell\'avvio automatico, senza nessun percorso: {disponibile:false, attivo:false, frase}',cfgVera.avvio_automatico&&cfgVera.avvio_automatico.disponibile===false&&cfgVera.avvio_automatico.attivo===false&&Object.keys(cfgVera.avvio_automatico).sort().join()==='attivo,disponibile,frase'&&!/[\\\/]/.test(cfgVera.avvio_automatico.frase),JSON.stringify(cfgVera.avvio_automatico));

/* ===== 20.J · la pagina dell'interruttore, con le risposte del programma SIMULATE (qui non c'e' Windows: si prova solo la pagina; le rotte vere sono provate da tools/test_uso_v0438.py) ===== */
{
  const p2=await nuovaPagina();const vecchia=page;page=p2;
  await p2.setViewport({width:390,height:844,deviceScaleFactor:2});
  await p2.setRequestInterception(true);
  let acceso=false,fallisci=false;const corpi=[];
  const FR={si:'Attivo: il Raccoglitore parte da solo, ridotto a icona, quando questo utente accede a Windows.',no:'Non attivo: il Raccoglitore parte solo quando lo si avvia a mano.'};
  p2.on('request',async rq=>{
    const u=new URL(rq.url());
    try{
      if(u.pathname==='/pagina/configurazione'&&rq.method()==='GET'){const r=await fetch(rq.url());const j=await r.json();j.avvio_automatico={disponibile:true,attivo:acceso,frase:acceso?FR.si:FR.no};await rq.respond({status:200,contentType:'application/json; charset=utf-8',body:JSON.stringify(j)});}
      else if(u.pathname==='/pagina/configurazione/avvio-automatico'&&rq.method()==='POST'){corpi.push({corpo:rq.postData(),gettone:rq.headers()['x-gettone'],tipo:rq.headers()['content-type']});
        if(fallisci)await rq.respond({status:409,contentType:'application/json; charset=utf-8',body:JSON.stringify({errore:'x',frase:'L\'avvio automatico non si è potuto attivare: Windows non lascia scrivere nella cartella «Esecuzione automatica» (permessi, oppure un programma di protezione). Si può usare il file «Avvio_automatico_SI.cmd».',avvio_automatico:{disponibile:true,attivo:acceso,frase:acceso?FR.si:FR.no}})});
        else{acceso=JSON.parse(rq.postData()).attivo===true;await rq.respond({status:200,contentType:'application/json; charset=utf-8',body:JSON.stringify({ok:true,avvio_automatico:{disponibile:true,attivo:acceso,frase:acceso?FR.si:FR.no}})});}}
      else await rq.continue();
    }catch(e){try{await rq.continue();}catch{}}
  });
  await p2.goto(URL_+'#impostazioni',{waitUntil:'load'});
  const sw0=await until(()=>{const i=document.getElementById('av-attivo');return i&&i.getClientRects().length>0?{ruolo:i.getAttribute('role'),tipo:i.type,on:i.checked,et:document.querySelector('label[for="av-attivo"]').textContent,alt:Math.round(document.querySelector('label[for="av-attivo"]').getBoundingClientRect().height),stato:document.getElementById('av-stato').textContent,live:document.getElementById('av-stato').getAttribute('aria-live'),forma:document.querySelector('#av-stato svg').getAttribute('data-forma'),desc:i.getAttribute('aria-describedby')}:null;},15000);
  t('20.J (simulato) dove il programma dice «disponibile» c\'e\' l\'interruttore: una casella con ruolo «switch», la sua etichetta (44 px), spento, e lo stato in parole con la forma («Non attivo: …»)',!!sw0&&sw0.ruolo==='switch'&&sw0.tipo==='checkbox'&&!sw0.on&&sw0.et==='Avviare il Raccoglitore quando si accede a Windows'&&sw0.alt>=44&&/^Non attivo: /.test(sw0.stato)&&sw0.live==='polite'&&sw0.forma==='da-fare'&&/av-attivo-err/.test(sw0.desc),JSON.stringify(sw0));
  await p2.evaluate(()=>document.getElementById('r-scarica').focus());
  await tabTo('#av-attivo');await p2.keyboard.press('Space');
  const sw1=await until(()=>/^Attivo: /.test(document.getElementById('av-stato').textContent)?{on:document.getElementById('av-attivo').checked,fuoco:document.activeElement.id,forma:document.querySelector('#av-stato svg').getAttribute('data-forma'),ann:document.getElementById('annuncio').textContent}:null,10000);
  t('20.J (simulato) con la tastiera (Tab, Spazio) si accende: lo stato diventa «Attivo: …» con il cerchio pieno, lo si annuncia, il fuoco resta sull\'interruttore',!!sw1&&sw1.on&&sw1.fuoco==='av-attivo'&&sw1.forma==='fatto'&&/Avvio con Windows attivato/.test(sw1.ann),JSON.stringify(sw1));
  t('20.J la richiesta della pagina porta SOLO acceso/spento: il corpo e\' esattamente {"attivo":true}, con il gettone e in JSON; nessun percorso, nessun nome',corpi.length===1&&corpi[0].corpo==='{"attivo":true}'&&!!corpi[0].gettone&&/application\/json/.test(corpi[0].tipo),JSON.stringify(corpi));
  await p2.evaluate(()=>document.getElementById('sez-avvio').scrollIntoView());await shot('16_avvia_con_windows_simulato_390');
  fallisci=true;await p2.keyboard.press('Space');
  const sw2=await until(()=>{const e=document.getElementById('av-errore');return e.getClientRects().length>0?{txt:e.textContent,ruolo:e.getAttribute('role'),on:document.getElementById('av-attivo').checked,stato:document.getElementById('av-stato').textContent}:null;},10000);
  t('20.J (simulato) se il programma non riesce: la frase in italiano con che cosa fare (role=alert) e l\'interruttore torna allo stato vero (ancora acceso)',!!sw2&&/^Attenzione: L'avvio automatico non si è potuto/.test(sw2.txt)&&sw2.ruolo==='alert'&&sw2.on&&/^Attivo: /.test(sw2.stato)&&corpi[1].corpo==='{"attivo":false}',JSON.stringify(sw2));
  fallisci=false;await p2.keyboard.press('Space');
  const sw3=await until(()=>/^Non attivo: /.test(document.getElementById('av-stato').textContent)&&!document.getElementById('av-attivo').checked&&document.getElementById('av-errore').getClientRects().length===0?1:null,10000);
  t('20.J (simulato) e si spegne: «Non attivo: …», l\'errore di prima sparisce',!!sw3&&corpi[2].corpo==='{"attivo":false}');
  exp4xx+=0;await p2.close();page=vecchia;
}

/* ===== 20.E · un guasto non e' mai nascosto: senza sensori, con il punto di raccolta impostato che non risponde ===== */
{const d=JSON.parse(readFileSync(CFG,'utf8'));d.sensori=[];d.stime_occupanti=[];d.punto_di_raccolta.porta=CHIUSA;writeFileSync(CFG,JSON.stringify(d,null,2));}
await page.evaluate(()=>window.PaginaComune.mostra('letture'));
const guasto=await until(()=>{const v=e=>!!e&&e.getClientRects().length>0;const c=document.getElementById('collegamento');return v(document.getElementById('sez-collegamento'))&&/non risponde/.test(c.textContent)&&!v(document.querySelector('nav.viste'))?{forma:c.querySelector('svg').getAttribute('data-forma'),riep:v(document.getElementById('riepilogo')),vista:!document.getElementById('vista-impostazioni').hidden,h2:document.getElementById('t-impostazioni').textContent,passo:document.getElementById('passo-2-t').textContent}:null;},60000);
t('20.E senza sensori ma con il punto di raccolta impostato che NON risponde: il riquadro «Collegamento» si vede, con il triangolo di avviso e «non risponde…» (il guasto non e\' nascosto)',!!guasto&&guasto.forma==='avviso',JSON.stringify(guasto)+' '+await page.evaluate(()=>document.getElementById('collegamento').textContent));
t('20.E riepilogo e riga delle viste non si vedono; la pagina, che era su «Adesso», e\' riportata su «Primi passi» (passo 2 in corso)',!!guasto&&!guasto.riep&&guasto.vista&&guasto.h2==='Primi passi'&&/^2 · Primo sensore: da fare$/.test(guasto.passo),JSON.stringify(guasto));
await shot('17_guasto_non_nascosto');
const stG=await (await fetch(URL_+'pagina/stato')).json();
t('20.E lo dice il programma: in_alto = {riepilogo:false, collegamento:true, viste:false}',stG.in_alto.riepilogo===false&&stG.in_alto.collegamento===true&&stG.in_alto.viste===false,JSON.stringify(stG.in_alto));

/* ===== la prima risposta del programma puo' arrivare prima che l'ultimo file della pagina sia caricato: la pagina si apre lo stesso su «Primi passi» =====
   (difetto trovato il 04.12.2026 con questa prova: lo stato arrivava prima di analisi.js, la pagina restava su «Adesso» e, senza la riga delle viste, non si poteva uscirne per 30 secondi) */
{
  const p3=await nuovaPagina();const vecchia=page;page=p3;
  await p3.setViewport({width:390,height:844,deviceScaleFactor:2});
  await p3.setRequestInterception(true);
  p3.on('request',async rq=>{try{if(new URL(rq.url()).pathname==='/assets/analisi.js'){await wait(2500);}await rq.continue();}catch{}});
  const t0=Date.now();
  await p3.goto(URL_,{waitUntil:'load'});
  const lento=await until(()=>!document.getElementById('vista-impostazioni').hidden&&document.getElementById('n-indirizzo')&&document.getElementById('n-indirizzo').getClientRects().length>0?1:null,8000);
  t('con l\'ultimo file della pagina caricato in ritardo (2,5 s dopo lo stato) la pagina si apre comunque su «Primi passi», senza aspettare il giro dei 30 secondi ('+((Date.now()-t0)/1000).toFixed(1)+' s)',!!lento&&Date.now()-t0<9000,await p3.evaluate(()=>document.body.innerText.slice(0,300)));
  await p3.close();page=vecchia;
}

/* ===== intestazioni e console del primo giro ===== */
const resp=await fetch(URL_);
t('la politica dei contenuti (CSP) e\' quella di sempre, carattere per carattere',resp.headers.get('content-security-policy')===CSP,resp.headers.get('content-security-policy'));
await page.close();   // closed BEFORE the program stops: an open page keeps asking for the state and its refused request is not a defect (seen as a false FAIL)
await stopProg();

/* ===================== SECONDO GIRO: da zero a 390 px (telefono emulato), solo tastiera ===================== */
page=await nuovaPagina();
const stretto=await primoAvvio(true);
const n390=await page.evaluate(()=>{const n=document.querySelector('nav.viste');return {alt:Math.round(n.getBoundingClientRect().height),sw:document.documentElement.scrollWidth,iw:innerWidth};});
t('[390 px] dopo il primo avvio: la riga delle viste e\' una riga sola ('+n390.alt+' px) e la pagina non scorre di lato',n390.alt<=64&&n390.sw<=n390.iw,JSON.stringify(n390));
await page.evaluate(()=>window.scrollTo(0,0));await shot('18_adesso_due_sensori_390');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);await wait(400);await shot('19_adesso_due_sensori_390_scuro');
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);

/* ===== console e richieste ===== */
t('nessuna richiesta fuori da questo computer',!reqsHost.some(h=>h!=='localhost:'+PORT),[...new Set(reqsHost)].join());
t('nessuna richiesta della pagina sotto /api',!reqs.some(x=>/ \/api\//.test(x)),reqs.filter(x=>/ \/api\//.test(x)).join());
t('nessun errore nella console, nessuna violazione della CSP (esclusi i '+exp4xx+' rifiuti 400/409 voluti e '+expGiu+' richieste cadute mentre il copione riavviava il programma)',consoleErr.length===0,consoleErr.join(' | '));
t('i rifiuti 400/409 voluti sono stati almeno 1 (la coppia gia\' configurata)',exp4xx>=1,exp4xx);

await browser.close();await stopProg();try{broker.kill('SIGKILL');}catch{}
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
console.log('AZIONI dal primo avvio a DUE sensori con la prima lettura visibile (solo tastiera): schermo largo '+largo.azioni+' (Invio '+largo.invii+' + campi '+largo.campi+'; Tab '+largo.tabs+'), 390 px '+stretto.azioni+' (Invio '+stretto.invii+' + campi '+stretto.campi+'; Tab '+stretto.tabs+'). Con la porta 1883: '+(largo.azioni-1)+'. Nella 0.4.37, misurate: '+AZIONI_PRIMA+' ('+(AZIONI_PRIMA-1)+' con la 1883).');
console.log('POSIZIONE Y del primo campo al primo avvio a 390 px: prima (0.4.37) '+Y_PRIMA+' px, dopo '+y390+' px.');
process.exit(fails?1:0);
