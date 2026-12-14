// v0.4.39 · «Contatori, totali, freschezza, soglie con durata, grafici» (docs/designs/analisi-telemetria.md, sezione 21) in un browser vero (Chrome senza schermo, puppeteer-core).
// Che cosa guarda:
//   21.4  «Adesso»: lo stato di freschezza di ogni sensore con FORMA e PAROLA (aggiornato, in ritardo, molto in ritardo, fermo, ora nel futuro, mai trasmesso), d'accordo con la riga di sintesi;
//   21.6  il grafico di una serie lunga (700 letture in due tratti): «Grafico ridotto a 499 punti su 700», la linea interrotta al buco; una serie corta non dice «ridotto»;
//   21.3  «Qualita' dei dati»: «Totali per giorno e per mese» aperto da tastiera: contatore con un totale «non calcolabile (parziale: …)», contatore calcolabile con l'aumento a cavallo,
//         minimo, media e massimo; le tre famiglie con la loro etichetta; i numeri con il separatore svizzero;
//   21.5  eventi e silenzi sotto il sensore;
//   21.7  il modulo del sensore («Altre impostazioni», soglie): i campi nuovi, raggiunti e riempiti SOLO da tastiera, l'errore del programma accanto al campo, il salvataggio nel file;
//   390 px e schema scuro; nessun errore nella console; nessuna richiesta fuori da questo computer; la politica dei contenuti di sempre.
// Fa tutto da sola: cartella nuova, broker MQTT vero (amqtt, porta 18885) e un processo che pubblica le letture con l'ora del sensore, il Raccoglitore sulla porta 18766 con
// RACCOGLITORE_SENZA_BROWSER=1, Chrome. Non avvia SwissFM Geo e non usa le porte vietate.
// Scritta per una macchina lenta: nessun controllo dipende da una finestra di pochi secondi. Gli stati di freschezza hanno margini di ore (intervallo atteso di un'ora); i due sensori che
// devono restare «aggiornato» e «ora nel futuro» ricevono una lettura nuova ogni 15 secondi finche' la prova dura; la pagina viene ricaricata invece di aspettare il giro dei 30 secondi;
// le pagine vengono chiuse PRIMA di fermare il programma.
// Uso:  SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_analisi_v0439.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (default /tmp/racc0439), SWISSFM_WORK (default /tmp/racc0439_work). Esce con 1 se c'e' un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,readFileSync,writeFileSync} from 'node:fs';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'/tmp/browser0430/node_modules/puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/racc0439',WORK=process.env.SWISSFM_WORK||'/tmp/racc0439_work';
const DLL=ROOT+'/src/SwissFm.Collector/bin/Release/net10.0/SwissFm.Raccoglitore.dll';
const PORT=18766,MQTT=18885,URL_='http://localhost:'+PORT+'/';
const CSP="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; object-src 'none'";
mkdirSync(SHOTS,{recursive:true});
rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK+'/data',{recursive:true});
const CFG=WORK+'/data/sensori.json',DB=WORK+'/data/sensori.sqlite',VAI=WORK+'/vai',FATTO=WORK+'/fatto';
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,1200):''));}};
const info=s=>console.log('     '+s);

/* ---------- la configurazione: scritta prima dell'avvio, con i campi nuovi (limite orario, pausa) ---------- */
const fr=n=>({codice:'F'+n,nome:'Freschezza '+n,indirizzo:'edificio/f'+n,valore:'v',unita:'C',tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:3600});
const config={punto_di_raccolta:{indirizzo:'localhost',porta:MQTT},ascolto:{indirizzo:'localhost',porta:PORT,chiave:''},sensori:[
  {codice:'CNT',nome:'Contatore di energia',indirizzo:'edificio/cnt',valore:'v',unita:'kWh',tipo:'CUMULATIVE',intervallo_minimo_secondi:1,intervallo_atteso_secondi:3600,limite_orario_max:20},
  {codice:'ACQUA',nome:'Contatore d\'acqua',indirizzo:'edificio/acqua',valore:'v',unita:'m3',tipo:'CUMULATIVE',intervallo_minimo_secondi:1,intervallo_atteso_secondi:3600},
  {codice:'CO2',nome:'CO₂ sala',indirizzo:'edificio/co2',valore:'v',unita:'ppm',tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:300,
    soglie:[{codice:'CO2-1000',nome:'CO₂ sopra 1000 ppm',confronto:'sopra',valore:1000,durata_minima_minuti:10,pausa_minuti:30}]},
  {codice:'TEMP',nome:'Temperatura sala',indirizzo:'edificio/temp',valore:'v',unita:'C',tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:3600},
  {codice:'SERIE',nome:'Serie lunga',indirizzo:'edificio/serie',valore:'v',unita:'W',tipo:'INSTANT',intervallo_minimo_secondi:1,intervallo_atteso_secondi:60},
  fr(1),fr(2),fr(3),fr(4),fr(5),fr(6)]};
writeFileSync(CFG,JSON.stringify(config,null,2));

/* ---------- il broker vero e le letture (un solo processo python). Le letture partono quando compare il file «vai» (il programma e' collegato e abbonato), e alla fine il processo
   scrive nel file «fatto» i giorni usati. Gli stessi dati di tools/test_analisi_v0439.py (esempi A e F del disegno), dove i numeri attesi sono spiegati a mano. ---------- */
const PY=`
import asyncio,threading,time,json,sys,os,datetime
from zoneinfo import ZoneInfo
from amqtt.broker import Broker
import paho.mqtt.client as mqtt
UTC=datetime.timezone.utc;ZH=ZoneInfo("Europe/Zurich")
def iso(dt):return dt.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")
H=lambda n:datetime.timedelta(hours=n)
M=lambda n:datetime.timedelta(minutes=n)
def midnight(day):return datetime.datetime(day.year,day.month,day.day,tzinfo=ZH).astimezone(UTC)
def msg(topic,dt,v):return (topic,json.dumps({"v":v,"ts":iso(dt)}))
def data():
    now=datetime.datetime.now(UTC).replace(microsecond=0);today=now.astimezone(ZH).date();back=3
    d=lambda n:today-datetime.timedelta(days=n)
    while midnight(d(back-1))-midnight(d(back))!=H(24) or midnight(d(back-2))-midnight(d(back-1))!=H(24):back+=1
    MA=midnight(d(back));MB=midnight(d(back-1))
    cnt=[(0,1000.0),(1,1002.0),(2,1004.5),(3,1006.0),(6,1012.0),(7,1013.0),(8,1113.0),(9,1114.0)]+[(k,5.0+2.0*(k-10)) for k in range(10,25)]
    m=[msg("edificio/cnt",MA+H(k),v) for k,v in cnt]+[msg("edificio/cnt",MB+H(10),1115.0)]
    m+=[msg("edificio/acqua",MA+H(k),100.0+0.5*k) for k in range(0,23)]
    m+=[msg("edificio/acqua",MB+H(3),113.5)]+[msg("edificio/acqua",MB+H(k),113.5+0.5*(k-3)) for k in range(4,25)]
    over={}
    for mi in (0,5,10,15):over[MB+H(8)+M(mi)]=1100
    for mi in (35,40,45):over[MB+H(8)+M(mi)]=1300
    for mi in (0,5,10):over[MB+H(10)+M(mi)]=1100
    co2=[];t=MB+H(7)
    while t<MB+H(12):co2.append((t,over.get(t,900)));t+=M(5)
    co2+=[(MB+H(10)+M(12),900),(MB+H(14),900),(MB+H(14)+M(5),900)];co2.sort()
    m+=[msg("edificio/co2",t,v) for t,v in co2]
    m+=[msg("edificio/temp",MB+H(k),20.0 if k<20 else 22.0 if k<23 else 26.0) for k in range(24)]
    # freshness, expected interval ONE HOUR: F2 three hours ago (in ritardo, up to 6 h), F3 eight hours ago (molto in ritardo, up to 12 h), F4 twenty hours ago (fermo); F6 never
    m+=[msg("edificio/f2",now-H(3),21.0),msg("edificio/f3",now-H(8),21.0),msg("edificio/f4",now-H(20),21.0)]
    # a long series: 400 readings one minute apart from 13 hours ago, a hole of one hour, 300 more; one spike
    S0=now-H(13);serie=[(S0+M(i),5000 if i==123 else 100+(i*37)%50) for i in range(400)]
    S1=serie[-1][0]+H(1);serie+=[(S1+M(i),100+(i*13)%50) for i in range(300)]
    m+=[msg("edificio/serie",t,v) for t,v in serie]
    return m,MA,MB
async def main():
    b=Broker({"listeners":{"default":{"type":"tcp","bind":"127.0.0.1:${MQTT}"}},"plugins":{"amqtt.plugins.authentication.AnonymousAuthPlugin":{"allow_anonymous":True}}})
    await b.start()
    def pub():
        while not os.path.exists(${JSON.stringify(VAI)}):time.sleep(0.3)
        p=mqtt.Client(mqtt.CallbackAPIVersion.VERSION2);p.connect("127.0.0.1",${MQTT});p.loop_start()
        m,MA,MB=data()
        for topic,payload in m:p.publish(topic,payload,qos=1).wait_for_publish(30)
        def fresh():
            now=datetime.datetime.now(UTC).replace(microsecond=0)
            # F1 one minute ago (aggiornato), F5 five minutes AHEAD (ora nel futuro): sent again every 15 seconds, so that they stay so however long the test takes
            for topic,payload in (msg("edificio/f1",now-M(1),21.0),msg("edificio/f5",now+M(5),21.0)):p.publish(topic,payload,qos=1).wait_for_publish(30)
        fresh()
        open(${JSON.stringify(FATTO)},"w").write(json.dumps({"n":len(m)+2,"A":MA.astimezone(ZH).strftime("%d.%m.%Y"),"B":MB.astimezone(ZH).strftime("%d.%m.%Y"),"mese":MA.astimezone(ZH).strftime("%m.%Y")}))
        while True:
            time.sleep(15)
            try:fresh()
            except Exception:pass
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
const stato=async()=>{try{const r=await fetch(URL_+'pagina/stato');return r.status===200?await r.json():null;}catch{return null;}};
const startProg=async()=>{prog=spawn('dotnet',[DLL],{env,cwd:WORK,stdio:['ignore',1,2]});let ok=false;for(let i=0;i<200&&!ok;i++){ok=!!(await stato());if(!ok)await wait(300);}return ok;};
const stopProg=()=>new Promise(res=>{if(!prog||prog.exitCode!==null){res();return;}const k=setTimeout(()=>prog.kill('SIGKILL'),20000);prog.once('exit',()=>{clearTimeout(k);res();});prog.kill('SIGTERM');});
const aspetta=async(fn,ms,passo=500)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await fn();if(v)return v;await wait(passo);}return v;};
await wait(3000);

t('il programma si avvia con la configurazione che ha i campi nuovi (limite orario, pausa)',await startProg());
t('collegato al punto di raccolta',!!await aspetta(async()=>{const s=await stato();return s&&s.collegamento.stato==='CONNECTED';},60000));
await wait(2500);   // every subscription is in place
writeFileSync(VAI,'1');
t('le letture sono state pubblicate',!!await aspetta(async()=>existsSync(FATTO),180000));
const G=JSON.parse(readFileSync(FATTO,'utf8'));
info('giorno A = '+G.A+', giorno B = '+G.B+'; letture pubblicate: '+G.n);
// every sensor that must have readings has them, and the last message of the long series (the last one published before the fresh ones) is in the archive
const arrivate=await aspetta(async()=>{const s=await stato();if(!s)return null;const m=Object.fromEntries(s.sensori.map(x=>[x.codice,x]));
  return ['CNT','ACQUA','CO2','TEMP','SERIE','F1','F2','F3','F4','F5'].every(c=>m[c].ultima)&&m.F6.ultima===null?s:null;},120000);
t('ogni sensore ha la sua ultima lettura (F6 nessuna)',!!arrivate);
const serieTutta=await aspetta(async()=>{try{const r=await fetch(URL_+'pagina/serie?ore=24&codice=SERIE');const j=await r.json();return j.punti.length===700?j:null;}catch{return null;}},120000);
t('la serie lunga e\' tutta nell\'archivio: 700 letture',!!serieTutta);

browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:true,args:['--no-sandbox','--lang=it-CH','--font-render-hinting=none']});
const consoleErr=[];let exp4xx=0;const reqs=[],reqsHost=[];
async function nuovaPagina(){
  const p=await browser.newPage();
  await p.emulateTimezone('Europe/Zurich');
  p.on('console',m=>{if(m.type()==='error'){const x=m.text();if(/Failed to load resource: the server responded with a status of 400/.test(x))exp4xx++;else consoleErr.push(x);}});
  p.on('pageerror',e=>consoleErr.push('pageerror: '+e.message));
  p.on('response',r=>{if(r.status()>=400&&r.status()!==400)consoleErr.push('risposta '+r.status()+' '+new URL(r.url()).pathname+new URL(r.url()).search);});
  p.on('request',r=>{const u=new URL(r.url());reqs.push(r.method()+' '+u.pathname);if(u.protocol!=='data:')reqsHost.push(u.host);});
  return p;
}
let page=await nuovaPagina();
const shot=async n=>{await page.screenshot({path:SHOTS+'/'+n+'.png',fullPage:true});};
const until=async(fn,ms=60000,...a)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await page.evaluate(fn,...a).catch(()=>null);if(v)return v;await wait(250);}return v;};
const activeIs=sel=>page.evaluate(s=>{const a=document.activeElement;return !!a&&a.matches(s);},sel);
async function tabTo(sel,max=500){for(let i=0;i<max;i++){if(await activeIs(sel))return true;await page.keyboard.press('Tab');}return await activeIs(sel);}
const selTutto=async()=>{await page.keyboard.down('Control');await page.keyboard.press('a');await page.keyboard.up('Control');};
const senzaScorrimento=()=>page.evaluate(()=>({sw:document.documentElement.scrollWidth,iw:innerWidth}));
// what the cell «Stato» of a sensor shows: the shape (which SVG element), the word, the sentence
const cellaStato=nome=>page.evaluate(n=>{
  const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>x.querySelector('button.sensore')&&x.querySelector('button.sensore').textContent===n);if(!r)return null;
  const td=r.querySelector('td[data-label="Stato"]'),e=td.querySelector('.freschezza'),svg=td.querySelector('svg'),f=svg&&svg.firstElementChild,w=td.querySelector('.freschezza-parola'),s=td.querySelector('.freschezza-frase');
  const cs=f?getComputedStyle(f).fill:'';
  return {stato:e&&e.getAttribute('data-freschezza'),forma:e&&e.getAttribute('data-forma'),tag:f&&f.tagName,punti:f&&f.getAttribute('points'),colore:cs,nascosta:svg&&svg.getAttribute('aria-hidden'),parola:w&&w.textContent,frase:s&&s.textContent,
    visibile:!!w&&w.getClientRects().length>0&&svg.getClientRects().length>0};
},nome);
const ROMBO='11,1 21,11 11,21 1,11',TRIANGOLO='11,2 21,20 1,20';

/* ===================================================== 21.4 · «Adesso»: la freschezza ===================================================== */
await page.setViewport({width:1200,height:1000});
await page.goto(URL_,{waitUntil:'load'});
t('«Adesso»: la tabella ha gli 11 sensori',!!await until(()=>document.querySelectorAll('#tabella tbody tr').length===11?1:null));
const attesi=[['Freschezza 1','AGGIORNATO','Aggiornato','cerchio','circle',null,/^Trasmette · Ultima lettura (meno di un minuto|\d+ minut[oi]) fa\.$/],
  ['Freschezza 2','IN_RITARDO','In ritardo','triangolo','polygon',TRIANGOLO,/^Muto da \d\d\.\d\d\.\d{4} \d\d:\d\d · Ultima lettura 3 ore fa\.$/],
  ['Freschezza 3','MOLTO_IN_RITARDO','Molto in ritardo','triangolo','polygon',TRIANGOLO,/^Muto da .* · Ultima lettura 8 ore fa\.$/],
  ['Freschezza 4','FERMO','Fermo','rombo','polygon',ROMBO,/^Muto da .* · Ultima lettura 20 ore fa\.$/],
  ['Freschezza 5','ORA_NEL_FUTURO','Ora nel futuro','triangolo','polygon',TRIANGOLO,/^Trasmette · L'ultima lettura ha un'ora più avanti di adesso di \d minuti: controllare l'orologio del sensore\.$/],
  ['Freschezza 6','MAI','Mai trasmesso','rombo','polygon',ROMBO,/^Non ha ancora mai trasmesso: /]];
const colori={};
for(const [nome,codice,parola,forma,tag,punti,frase] of attesi){
  const c=await cellaStato(nome);
  t('21.4 «'+nome+'»: «'+parola+'» con la forma ('+forma+') E la parola, e la frase del programma',!!c&&c.stato===codice&&c.parola===parola&&c.forma===forma&&c.tag===tag&&(punti===null||c.punti===punti)&&c.nascosta==='true'&&c.visibile&&frase.test(c.frase),JSON.stringify(c));
  if(c)colori[codice]=c.colore;
}
t('21.4 mai solo il colore: «in ritardo» e «molto in ritardo» hanno la stessa forma e lo stesso colore e si distinguono dalla PAROLA; «fermo» ha un\'altra forma (rombo) e un altro colore; «aggiornato» il cerchio',
  colori.IN_RITARDO===colori.MOLTO_IN_RITARDO&&colori.FERMO!==colori.IN_RITARDO&&colori.AGGIORNATO!==colori.IN_RITARDO&&colori.AGGIORNATO!==colori.FERMO,JSON.stringify(colori));
const sintesi=await page.evaluate(()=>{const righe=[...document.querySelectorAll('#tabella tbody tr')];const st=x=>x.querySelector('.freschezza').getAttribute('data-freschezza');
  return {testo:document.getElementById('riepilogo').textContent.trim(),tras:righe.filter(x=>['AGGIORNATO','ORA_NEL_FUTURO'].includes(st(x))).length,mai:righe.filter(x=>st(x)==='MAI').length,
    muti:righe.filter(x=>!['AGGIORNATO','ORA_NEL_FUTURO','MAI'].includes(st(x))).length,primaParola:righe.map(x=>x.querySelector('.freschezza-frase').textContent.split(' ')[0])};});
// F1 and F5 transmit; F6 never; the other eight (the counters, CO2, TEMP, the long series, F2, F3, F4: their last reading is hours or days old) are mute
t('21.4 una sola fonte: la riga di sintesi dice gli stessi numeri della tabella (2 trasmettono, 8 muti, 1 mai)',sintesi.tras===2&&sintesi.muti===8&&sintesi.mai===1&&/^2 sensori trasmettono · 8 sensori sono muti \(il primo da .*\) · 1 sensore non ha mai trasmesso \(controllare l'indirizzo\)$/.test(sintesi.testo),JSON.stringify(sintesi));
await shot('01_adesso_freschezza');

/* ===================================================== 21.6 · il grafico ridotto ===================================================== */
t('con la tastiera si arriva al nome del sensore «Serie lunga»',await tabTo('button.sensore[data-codice="SERIE"]'));
await page.keyboard.press('Enter');
const gr=await until(()=>{const p=document.getElementById('grafico-ridotto'),s=document.querySelector('#grafico svg.grafico');if(!p||!s||!/Serie lunga/.test(document.getElementById('titolo-grafico').textContent))return null;
  const d=s.querySelector('path.serie').getAttribute('d');return {frase:p.textContent,visibile:p.getClientRects().length>0,m:(d.match(/M/g)||[]).length,l:(d.match(/L/g)||[]).length,aria:s.getAttribute('aria-label'),nota:document.querySelector('#grafico p.piccolo').textContent,fuoco:document.activeElement.getAttribute('data-codice')};});
// 700 readings in two stretches of 400 and 300: 2 + 283 and 2 + 212 points = 499 (see tools/test_analisi_v0439.py); two stretches = two «M» in the line, 497 «L»
t('21.6 serie di 700 letture: il grafico dice «Grafico ridotto a 499 punti su 700: …» (frase del programma, a schermo)',!!gr&&gr.visibile&&gr.frase.startsWith('Grafico ridotto a 499 punti su 700: restano il primo, l\'ultimo e i picchi'),JSON.stringify(gr));
t('21.6 il buco resta un buco: la linea ha due tratti (2 «M», 497 «L») e la nota lo dice',!!gr&&gr.m===2&&gr.l===497&&/La linea si interrompe dove mancano le letture \(1 buco\)\./.test(gr.nota),JSON.stringify(gr));
t('21.6 il nome accessibile del grafico dice che e\' ridotto e il fuoco e\' rimasto sul pulsante premuto',!!gr&&/^Grafico di Serie lunga: 499 valori \(ridotto: 499 punti su 700\), da /.test(gr.aria)&&gr.fuoco==='SERIE',gr&&gr.aria);
await shot('02_grafico_ridotto');
t('con la tastiera si arriva al nome del sensore «Temperatura sala»',await tabTo('button.sensore[data-codice="TEMP"]'));
await page.keyboard.press('Enter');
const corto=await until(()=>{const s=document.querySelector('#grafico svg.grafico');return s&&/Temperatura sala/.test(document.getElementById('titolo-grafico').textContent)?{ridotto:!!document.getElementById('grafico-ridotto'),aria:s.getAttribute('aria-label')}:null;});
// TEMP has 24 readings on day B, two days ago: none in the last 24 hours → the sentence of before. A short series never says «ridotto».
const cortoVuoto=corto?null:await page.evaluate(()=>({testo:document.getElementById('grafico').textContent,ridotto:!!document.getElementById('grafico-ridotto')}));
t('21.6 una serie corta (o vuota nelle ultime 24 ore) non dice «ridotto»',corto?!corto.ridotto&&!/ridotto/.test(corto.aria):!!cortoVuoto&&!cortoVuoto.ridotto,JSON.stringify(corto||cortoVuoto));
await tabTo('button.sensore[data-codice="F1"]');await page.keyboard.press('Enter');
const f1=await until(()=>{const s=document.querySelector('#grafico svg.grafico');return s&&/Freschezza 1/.test(document.getElementById('titolo-grafico').textContent)?{ridotto:!!document.getElementById('grafico-ridotto'),m:(s.querySelector('path.serie').getAttribute('d').match(/M/g)||[]).length}:null;});
t('21.6 «Freschezza 1» (poche letture vicine): il grafico c\'e\', un tratto solo, nessuna frase «ridotto»',!!f1&&!f1.ridotto&&f1.m===1,JSON.stringify(f1));

/* ===================================================== 21.3, 21.5 · «Qualita' dei dati» ===================================================== */
t('con la tastiera si arriva alla vista «Qualità dei dati»',await tabTo('#b-analisi'));
await page.keyboard.press('Enter');
t('la vista si carica: un blocco per ognuno degli 11 sensori',!!await until(()=>document.querySelectorAll('#analisi-corpo article.blocco').length===11?1:null,90000));
t('le viste di prima ci sono tutte (cinque nella 0.4.39; dalla 0.4.40 sono sei, con «Grafici»; dalla 0.4.42 sette, con «Misure contro modello»)',await page.evaluate(()=>document.querySelectorAll('nav.viste button.vista').length)===7&&await page.evaluate(()=>['b-letture','b-analisi','b-escluse','b-confronto','b-impostazioni'].every(i=>!!document.getElementById(i))));
// the totals of a sensor are opened with the keyboard: Tab to the <summary>, Enter
const apriTotali=async nome=>{
  const i=await page.evaluate(n=>[...document.querySelectorAll('#analisi-corpo article.blocco')].findIndex(a=>a.querySelector('h3').firstChild.textContent===n),nome);
  const sel='#analisi-corpo article.blocco:nth-of-type('+(i+1)+') details.totali > summary';
  const ok=await tabTo(sel);await page.keyboard.press('Enter');
  const testo=await until(k=>{const a=document.querySelectorAll('#analisi-corpo article.blocco')[k],b=a.querySelector('.totali-corpo');return b&&b.querySelectorAll('section.totali-passo').length===2?b.innerText:null;},90000,i);
  return {ok,i,testo:testo||''};
};
const riga=(i,passo,primo)=>page.evaluate((k,p,g)=>{const s=document.querySelectorAll('#analisi-corpo article.blocco')[k].querySelectorAll('section.totali-passo')[p];
  const tr=[...s.querySelector('table').querySelectorAll('tbody tr')].find(r=>r.cells[0].textContent===g);return tr?[...tr.cells].map(c=>c.textContent):null;},i,passo,primo);
const rigaRaffronto=(i,primo)=>page.evaluate((k,g)=>{const s=document.querySelectorAll('#analisi-corpo article.blocco')[k].querySelector('section.totali-passo .totali-raffronto');
  const tr=[...s.querySelectorAll('tbody tr')].find(r=>r.cells[0].textContent===g);return tr?[...tr.cells].map(c=>c.textContent):null;},i,primo);

const cnt=await apriTotali('Contatore di energia');
t('21.3 contatore: «Totali per giorno e per mese» si apre da tastiera e dice che i totali sono calcolati adesso, mai conservati',cnt.ok&&/Calcolati adesso dalle letture, mai conservati\./.test(cnt.testo)&&/23 o 25 ore/.test(cnt.testo),cnt.testo.slice(0,300));
const cA=await riga(cnt.i,0,G.A);
// day A of CNT (example A of the design): valid readings only → 14 kWh found in 8 hours of 24 = 33.3 % → «non calcolabile», partial
t('21.3 contatore, giorno A: «non calcolabile (parziale: 14 kWh)», copertura 33.3 %, 24 h, con il motivo; mai uno zero',!!cA&&cA[1]==='24 h'&&cA[2]==='non calcolabile (parziale: 14 kWh)'&&cA[3]==='33.3 %'&&/meno del 50 %/.test(cA[4]),JSON.stringify(cA));
const cB=await riga(cnt.i,0,G.B);
t('21.3 contatore, giorno B: «non calcolabile» in parole (nulla di certo: nessun «parziale»)',!!cB&&cB[2]==='non calcolabile',JSON.stringify(cB));
t('21.3 le tre famiglie hanno la loro etichetta dentro i totali: dati certi, letture escluse, raffronto',await page.evaluate(k=>{const s=document.querySelectorAll('#analisi-corpo article.blocco')[k].querySelector('section.totali-passo');
  return ['fam-certi','fam-escluse','fam-raffronto'].every(c=>s.querySelector('.famiglia.'+c))&&s.querySelector('.aumenti-esclusi .famiglia').textContent==='Famiglia: letture escluse'&&s.querySelector('.totali-raffronto .famiglia').textContent==='Famiglia: raffronto';},cnt.i));
t('21.2 aumenti esclusi in parole: 1 fuori dal limite orario (100 kWh), 1 con il contatore sceso nel mezzo (1 kWh)',/Aumenti esclusi dal consumo certo: 1 fuori dal limite orario \(100 kWh\), 1 con il contatore sceso nel mezzo \(1 kWh\), 0 cali\./.test(cnt.testo),cnt.testo.slice(0,900));
const rA=await rigaRaffronto(cnt.i,G.A);
// all the readings: 42 kWh, one decrease; the effect is not computable because the valid side is not
t('21.3 raffronto, giorno A: solo valide «non calcolabile», tutte le letture «42 kWh», effetto «non calcolabile», 1 calo',!!rA&&rA[1]==='non calcolabile'&&rA[2]==='42 kWh'&&rA[3]==='non calcolabile'&&rA[4]==='1',JSON.stringify(rA));
t('21.1 il calo e\' riferito in parole, con il separatore svizzero nei numeri (da 1’114 kWh a 5 kWh)',/contatore che torna indietro \(azzeramento o sostituzione\): dal \d\d\.\d\d\.\d{4} \d\d:\d\d \(1’114 kWh\) al \d\d\.\d\d\.\d{4} \d\d:\d\d \(5 kWh\), differenza −1’109 kWh/.test(await page.evaluate(k=>document.querySelectorAll('#analisi-corpo article.blocco')[k].querySelector('.totali-raffronto').textContent,cnt.i)));
t('21.3 la base dice metodo e limite: «metodo totali v1 (aumenti: contatore v1) · limite orario fino a 20 kWh»',/Base: \d+ letture valide · metodo totali v1 \(aumenti: contatore v1\) · limite orario fino a 20 kWh · sotto il 50 % di copertura il totale è «non calcolabile»/.test(cnt.testo),cnt.testo.slice(-400));
await page.evaluate(k=>document.querySelectorAll('#analisi-corpo article.blocco')[k].scrollIntoView(),cnt.i);await shot('03_totali_contatore');

const acq=await apriTotali('Contatore d\'acqua');
const aA=await riga(acq.i,0,G.A),aB=await riga(acq.i,0,G.B);
// ACQUA: day A 11 m³ in 22 h of 24 (91.6 %), day B 10.5 m³ in 21 h (87.5 %); the increment of 2.5 m³ across the midnight is apart for both days
t('21.3 contatore d\'acqua: giorno A «11 m³» (91.6 %), giorno B «10.5 m³» (87.5 %), e in tutti e due la nota dell\'aumento a cavallo (2.5 m³): a parte, non nel totale',!!aA&&!!aB&&aA[2]==='11 m³'&&aA[3]==='91.6 %'&&aB[2]==='10.5 m³'&&aB[3]==='87.5 %'&&/1 aumento a cavallo di un buco e del confine \(2\.5 m³\): a parte, non nel totale/.test(aA[4])&&/1 aumento a cavallo/.test(aB[4]),JSON.stringify([aA,aB]));
t('21.3 contatore d\'acqua: «Aumenti esclusi: nessuno (è un risultato certo).»',/Aumenti esclusi: nessuno \(è un risultato certo\)\./.test(acq.testo));
const aM=await riga(acq.i,1,G.mese);
t('21.3 per mese: il mese intero, dove l\'aumento a cavallo della mezzanotte conta (24 m³, totale o parziale)',!!aM&&/(^|: )24 m³\)?$/.test(aM[2]),JSON.stringify(aM));

const tmp=await apriTotali('Temperatura sala');
const tB=await riga(tmp.i,0,G.B);
t('21.3 valore del momento: la sezione si chiama «Minimo, media e massimo per giorno e per mese»; giorno B: 24 letture, 20 °C, 20.5 °C, 26 °C, copertura 100.0 %',
  await page.evaluate(k=>document.querySelectorAll('#analisi-corpo article.blocco')[k].querySelector('details.totali > summary').textContent,tmp.i)==='Minimo, media e massimo per giorno e per mese'
  &&!!tB&&tB[1]==='24'&&tB[2]==='20 °C'&&tB[3]==='20.5 °C'&&tB[4]==='26 °C'&&tB[5]==='100.0 %',JSON.stringify(tB));

const co2=await page.evaluate(()=>{const a=[...document.querySelectorAll('#analisi-corpo article.blocco')].find(x=>x.querySelector('h3').firstChild.textContent==='CO₂ sala');
  const s=a.querySelector('.silenzio'),e=a.querySelector('p.eventi'),sg=a.querySelector('section.soglia p.piccolo');return {silenzio:s?(s.tagName==='DETAILS'?s.querySelector('summary').textContent:s.textContent):null,eventi:e&&e.textContent,soglia:sg&&sg.textContent};});
// in the last 7 days CO2 has readings only for five hours: silences are found (their number depends on the day of the run), the events are partial
t('21.5 sotto il sensore: «Silenzi (nessuna lettura valida per più di 1 h): N, … in tutto»',!!co2.silenzio&&/^Silenzi \(nessuna lettura valida per più di 1 h\): \d+, .+ in tutto$/.test(co2.silenzio),co2.silenzio);
t('21.5 sotto la soglia: la pausa in parole e «Eventi: non calcolabile (trovati, parziali: 2) · metodo superamenti v2» (sette giorni: copertura sotto il 50 %)',
  !!co2.soglia&&/per almeno 10 min; i superamenti a meno di 30 min dal precedente sono lo stesso evento\.$/.test(co2.soglia)&&co2.eventi==='Eventi: non calcolabile (trovati, parziali: 2) · metodo superamenti v2',JSON.stringify(co2));
await shot('04_qualita_dei_dati');

/* ===================================================== 21.7 · i campi nuovi nel modulo, solo tastiera ===================================================== */
t('con la tastiera si arriva alla vista «Impostazioni»',await tabTo('#b-impostazioni'));
await page.keyboard.press('Enter');
t('«Impostazioni»: l\'elenco dei sensori con «Modifica»',!!await until(()=>document.getElementById('mod-0')&&document.getElementById('mod-2')?1:null));
t('con la tastiera si arriva a «Modifica Contatore di energia»',await tabTo('#mod-0'));
await page.keyboard.press('Enter');
await until(()=>document.getElementById('m0-indirizzo')?1:null);
t('con la tastiera si apre «Altre impostazioni» del contatore',await tabTo('#m0-altre > summary'));
await page.keyboard.press('Enter');
const campi0=await page.evaluate(()=>['silenzio_minuti','limite_orario_min','limite_orario_max'].map(n=>{const i=document.getElementById('m0-'+n),l=document.querySelector('label[for="m0-'+n+'"]');
  return {n,vis:!!i&&i.getClientRects().length>0,valore:i&&i.value,etichetta:l&&l.textContent,desc:i&&i.getAttribute('aria-describedby'),aiuto:i&&document.getElementById('m0-'+n+'-aiuto')&&document.getElementById('m0-'+n+'-aiuto').textContent,alt:i&&Math.round(i.getBoundingClientRect().height)};}));
t('21.7 contatore: i tre campi nuovi ci sono, con etichetta, aiuto legato al campo, alti almeno 44 px; il limite massimo del file (20) e\' gia\' scritto',
  campi0.every(c=>c.vis&&c.etichetta&&c.desc==='m0-'+c.n+'-aiuto m0-'+c.n+'-err'&&c.aiuto&&c.alt>=44)&&campi0[2].valore==='20'&&campi0[0].valore===''&&campi0[1].valore===''
  &&campi0[0].etichetta==='Dopo quanti minuti senza letture segnalare un silenzio'&&campi0[1].etichetta==='Consumo minimo plausibile in un\'ora'&&campi0[2].etichetta==='Consumo massimo plausibile in un\'ora',JSON.stringify(campi0));
// wrong on purpose: 5 minutes of silence with an expected interval of one hour (at least 120). The limit is changed too: nothing must be saved.
t('con la tastiera si arriva al campo del silenzio',await tabTo('#m0-silenzio_minuti'));
await page.keyboard.type('5');
t('con la tastiera si arriva al campo del limite massimo',await tabTo('#m0-limite_orario_max'));
await selTutto();await page.keyboard.type('25');await page.keyboard.press('Enter');
const err=await until(()=>{const e=document.getElementById('m0-silenzio_minuti-err');return e&&e.textContent?{testo:e.textContent,ruolo:e.getAttribute('role'),invalido:document.getElementById('m0-silenzio_minuti').getAttribute('aria-invalid'),fuoco:document.activeElement.id}:null;},30000);
t('21.7 un valore non ammesso: la frase del programma accanto al campo (role=alert), il campo segnato e con il fuoco; nulla salvato',!!err&&/^Attenzione: Deve essere almeno il doppio dell'intervallo atteso del sensore \(3600 secondi\), cioè almeno 120 minuti\.$/.test(err.testo)&&err.ruolo==='alert'&&err.invalido==='true'&&err.fuoco==='m0-silenzio_minuti'
  &&JSON.parse(readFileSync(CFG,'utf8')).sensori[0].limite_orario_max===20,JSON.stringify(err));
await shot('05_modulo_errore_campo');
await selTutto();await page.keyboard.type('180');await page.keyboard.press('Enter');
const salvato=await aspetta(async()=>{const s=JSON.parse(readFileSync(CFG,'utf8')).sensori[0];return s.silenzio_minuti===180&&s.limite_orario_max===25?s:null;},30000);
t('21.7 corretto e salvato da tastiera: nel file «silenzio_minuti»: 180 e «limite_orario_max»: 25',!!salvato,JSON.stringify(JSON.parse(readFileSync(CFG,'utf8')).sensori[0]));
t('dopo il salvataggio il fuoco non e\' sul corpo della pagina',await until(()=>document.activeElement&&document.activeElement!==document.body?1:null,10000)===1);
const vale=await aspetta(async()=>{try{const now=new Date(),da=new Date(now.getTime()-6*86400000).toISOString().replace(/\.\d{3}Z$/,'Z'),a=now.toISOString().replace(/\.\d{3}Z$/,'Z');
  const j=await (await fetch(URL_+'pagina/analisi/totali?codice=CNT&da='+da+'&a='+a)).json();return j.base.limite_orario_max==='25'?j:null;}catch{return null;}},20000);
t('21.7 vale subito, senza riavvio: i totali del contatore usano il limite nuovo (25)',!!vale);
// CO2 is not a counter: no hourly limits in its form; the pause of its threshold is there
await until(()=>document.getElementById('mod-2')?1:null);
t('con la tastiera si arriva a «Modifica CO₂ sala»',await tabTo('#mod-2'));
await page.keyboard.press('Enter');
await until(()=>document.getElementById('m2-indirizzo')?1:null);
await tabTo('#m2-altre > summary');await page.keyboard.press('Enter');
const campi2=await page.evaluate(()=>({sil:document.getElementById('m2-silenzio_minuti').getClientRects().length>0,min:document.getElementById('m2-limite_orario_min').getClientRects().length>0,max:document.getElementById('m2-limite_orario_max').getClientRects().length>0}));
t('21.7 un sensore che non e\' un contatore: il campo del silenzio c\'e\', i limiti orari non sono mostrati',campi2.sil&&!campi2.min&&!campi2.max,JSON.stringify(campi2));
t('con la tastiera si aprono le soglie',await tabTo('#m2-soglie-sez > summary'));
await page.keyboard.press('Enter');
t('con la tastiera si arriva al campo della pausa della soglia',await tabTo('#m2-soglie-0-pausa_minuti'));
const pausa=await page.evaluate(()=>{const i=document.getElementById('m2-soglie-0-pausa_minuti');return {valore:i.value,etichetta:document.querySelector('label[for="m2-soglie-0-pausa_minuti"]').textContent,modo:i.getAttribute('inputmode')};});
t('21.7 la soglia ha «Pausa fra due eventi, in minuti», con il valore del file (30)',pausa.valore==='30'&&pausa.etichetta==='Pausa fra due eventi, in minuti'&&pausa.modo==='numeric',JSON.stringify(pausa));
await selTutto();await page.keyboard.type('0');await page.keyboard.press('Enter');
const senzaPausa=await aspetta(async()=>{const s=JSON.parse(readFileSync(CFG,'utf8')).sensori[2];return !('pausa_minuti' in s.soglie[0])?s:null;},30000);
t('21.7 pausa portata a 0 da tastiera e salvata: nel file il campo non c\'e\' piu\' (0 = ogni superamento e\' un evento), la durata minima e\' rimasta 10',!!senzaPausa&&senzaPausa.soglie[0].durata_minima_minuti===10,JSON.stringify(JSON.parse(readFileSync(CFG,'utf8')).sensori[2]));

/* ===================================================== 390 px e schema scuro ===================================================== */
await page.close();
page=await nuovaPagina();
await page.setViewport({width:390,height:844,isMobile:true,deviceScaleFactor:2});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'dark'}]);
await page.goto(URL_,{waitUntil:'load'});
await until(()=>document.querySelectorAll('#tabella tbody tr').length===11&&document.querySelector('#tabella .freschezza')?1:null);
const s390=await senzaScorrimento();
t('[390 px, scuro] «Adesso»: la pagina non scorre di lato',s390.sw<=s390.iw,JSON.stringify(s390));
const scheda=await page.evaluate(()=>{const r=[...document.querySelectorAll('#tabella tbody tr')].find(x=>x.querySelector('button.sensore').textContent==='Freschezza 3');const td=r.querySelector('td[data-label="Stato"]');
  const e=td.querySelector('.freschezza').getBoundingClientRect(),f=td.querySelector('.freschezza-frase').getBoundingClientRect(),c=r.getBoundingClientRect();
  return {parola:td.querySelector('.freschezza-parola').textContent,forma:td.querySelector('svg polygon')!==null,sotto:f.top>=e.bottom-1,dentro:f.left>=c.left&&f.right<=c.right+1&&e.right<=c.right+1,sfondo:getComputedStyle(document.body).backgroundColor,testo:getComputedStyle(td.querySelector('.freschezza-parola')).color};});
t('[390 px, scuro] la scheda del sensore mostra forma e parola («Molto in ritardo») e la frase su una riga sua, dentro la scheda',scheda.parola==='Molto in ritardo'&&scheda.forma&&scheda.sotto&&scheda.dentro,JSON.stringify(scheda));
// contrast of the word on the dark background (WCAG): at least 4.5:1
const contrasto=(a,b)=>{const L=c=>{const v=c.match(/\d+(\.\d+)?/g).slice(0,3).map(Number).map(x=>{x/=255;return x<=0.03928?x/12.92:Math.pow((x+0.055)/1.055,2.4);});return 0.2126*v[0]+0.7152*v[1]+0.0722*v[2];};const x=L(a),y=L(b);return (Math.max(x,y)+0.05)/(Math.min(x,y)+0.05);};
t('[390 px, scuro] contrasto della parola sullo sfondo scuro almeno 4.5:1 ('+contrasto(scheda.testo,scheda.sfondo).toFixed(1)+':1)',contrasto(scheda.testo,scheda.sfondo)>=4.5,scheda.testo+' su '+scheda.sfondo);
await shot('06_adesso_390_scuro');
// the chart of the long series on the narrow screen
await page.evaluate(()=>{[...document.querySelectorAll('button.sensore')].find(b=>b.getAttribute('data-codice')==='SERIE').click();});
const gr390=await until(()=>{const p=document.getElementById('grafico-ridotto');return p&&/Serie lunga/.test(document.getElementById('titolo-grafico').textContent)?{frase:p.textContent,larg:Math.round(p.getBoundingClientRect().right),iw:innerWidth}:null;});
t('[390 px, scuro] il grafico ridotto dice «Grafico ridotto a 499 punti su 700» e la frase sta nello schermo',!!gr390&&gr390.frase.startsWith('Grafico ridotto a 499 punti su 700')&&gr390.larg<=gr390.iw,JSON.stringify(gr390));
await page.evaluate(()=>document.getElementById('t-grafico').scrollIntoView());await page.screenshot({path:SHOTS+'/07_grafico_ridotto_390_scuro.png'});
// «Qualità dei dati» and the totals of the water counter
await page.evaluate(()=>document.getElementById('b-analisi').click());
await until(()=>document.querySelectorAll('#analisi-corpo article.blocco').length===11?1:null,90000);
const k=await page.evaluate(()=>{const a=[...document.querySelectorAll('#analisi-corpo article.blocco')];const i=a.findIndex(x=>x.querySelector('h3').firstChild.textContent==='Contatore d\'acqua');const s=a[i].querySelector('details.totali > summary');s.scrollIntoView();s.click();
  return {i,alt:Math.round(s.getBoundingClientRect().height)};});
const tot390=await until(i=>{const b=document.querySelectorAll('#analisi-corpo article.blocco')[i].querySelector('.totali-corpo');return b&&b.querySelectorAll('section.totali-passo').length===2?b.innerText:null;},90000,k.i);
const s390b=await senzaScorrimento();
t('[390 px, scuro] i totali del contatore d\'acqua si aprono (bersaglio alto '+k.alt+' px, almeno 44), mostrano «11 m³» e la pagina non scorre di lato (le tabelle scorrono nella loro zona)',!!tot390&&/11 m³/.test(tot390)&&k.alt>=44&&s390b.sw<=s390b.iw,JSON.stringify(s390b));
t('[390 px, scuro] le tabelle dei totali sono zone con un nome che si possono scorrere da tastiera',await page.evaluate(i=>{const z=[...document.querySelectorAll('#analisi-corpo article.blocco')[i].querySelectorAll('.totali-corpo .scorri')];return z.length>=4&&z.every(x=>x.getAttribute('role')==='region'&&x.getAttribute('aria-label')&&x.getAttribute('tabindex')==='0');},k.i));
await page.evaluate(i=>document.querySelectorAll('#analisi-corpo article.blocco')[i].querySelector('details.totali').scrollIntoView(),k.i);await page.screenshot({path:SHOTS+'/08_totali_390_scuro.png'});
await page.emulateMediaFeatures([{name:'prefers-color-scheme',value:'light'}]);await wait(300);await page.screenshot({path:SHOTS+'/09_totali_390_chiaro.png'});

/* ===================================================== intestazioni, console, richieste ===================================================== */
const resp=await fetch(URL_);
t('la politica dei contenuti (CSP) e\' quella di sempre, carattere per carattere',resp.headers.get('content-security-policy')===CSP,resp.headers.get('content-security-policy'));
t('nessuna richiesta fuori da questo computer',!reqsHost.some(h=>h!=='localhost:'+PORT),[...new Set(reqsHost)].join());
t('nessuna richiesta della pagina sotto /api',!reqs.some(x=>/ \/api\//.test(x)),reqs.filter(x=>/ \/api\//.test(x)).join());
t('la pagina ha chiesto la serie con «punti» e le rotte nuove dei totali',reqs.includes('GET /pagina/serie')&&reqs.includes('GET /pagina/analisi/totali'));
t('nessun errore nella console, nessuna violazione della CSP (escluso il rifiuto 400 voluto: '+exp4xx+')',consoleErr.length===0,consoleErr.join(' | '));
t('il rifiuto 400 voluto (silenzio troppo corto) c\'e\' stato',exp4xx>=1,exp4xx);

await page.close();   // closed BEFORE the program stops: an open page keeps asking for the state, and its refused request would not be a defect
await browser.close();await stopProg();try{broker.kill('SIGKILL');}catch{}
console.log('\nTOTALE ok='+oks+' FAIL='+fails);
process.exit(fails?1:0);
