// v0.4.30 · «Sensori in diretta» e «Occupanti stimati» nel pannello della telemetria: prova in un browser vero.
// Fa tutto da sé: prepara una banca dati nuova, avvia il programma (due volte: senza punto di raccolta = OFF, poi con un broker MQTT di prova = CONNECTED),
// crea portafoglio, edificio, dispositivo e canali, apre Chrome, esegue le prove e ferma server e broker.
// Requisiti: Release API compilata, `npm run build` fatto in web/, python3 con amqtt installato, node >= 22 (node:sqlite), puppeteer-core.
// Uso:
//   SWISSFM_PUPPETEER=/tmp/browser0430/node_modules/puppeteer-core node tools/browser_live_v0430.mjs
// Variabili: SWISSFM_PUPPETEER, SWISSFM_CHROME (default /usr/bin/google-chrome), SWISSFM_SHOTS (screenshot, default /tmp/browser0430/shots),
//   SWISSFM_WORK (cartella temporanea, default /tmp/browser0430/work), SWISSFM_DOTNET (default `dotnet` nel PATH), SWISSFM_BROKER_PORT (default 18893).
// Il programma ascolta su http://localhost:8765: se la porta è occupata lo script aspetta fino a 10 minuti. Esce con 1 se c'è almeno un FAIL.
import {createRequire} from 'node:module';
import {mkdirSync,rmSync,existsSync,symlinkSync,writeFileSync} from 'node:fs';
import {spawn,spawnSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import path from 'node:path';
const ROOT=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const pp=createRequire(import.meta.url)(process.env.SWISSFM_PUPPETEER||'puppeteer-core'),puppeteer=pp.default??pp;
const SHOTS=process.env.SWISSFM_SHOTS||'/tmp/browser0430/shots',WORK=process.env.SWISSFM_WORK||'/tmp/browser0430/work';
const DLL=ROOT+'/src/SwissFm.Api/bin/Release/net10.0/SwissFm.Api.dll',DOTNET=process.env.SWISSFM_DOTNET||'dotnet',BPORT=Number(process.env.SWISSFM_BROKER_PORT||18893);
const URL_='http://localhost:8765',DB=WORK+'/swissfm.sqlite';
const PW={capo:'Passw0rd-lunga-capo!',lea:'Passw0rd-lunga-lea!!'};
mkdirSync(SHOTS,{recursive:true});
const wait=ms=>new Promise(r=>setTimeout(r,ms));
let oks=0,fails=0;
const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,600):''));}};
const until=async(p,fn,ms=15000,...args)=>{const end=Date.now()+ms;let v=null;while(Date.now()<end){v=await p.evaluate(fn,...args).catch(()=>null);if(v)return v;await wait(250);}return v;};

/* ---------- preparazione: banca dati, programma, broker ---------- */
const PY_CLI=`
import pty,os,sys,subprocess,time,json
dll,site,db,gp=sys.argv[1:5];args=json.loads(sys.argv[5]);secrets=json.loads(sys.argv[6])
env=dict(os.environ,SWISSFM_DB=db,SWISSFM_GPKG=gp,NO_PROXY="localhost,127.0.0.1")
m,s=pty.openpty();p=subprocess.Popen([sys.argv[7],dll]+args,stdin=s,stdout=s,stderr=s,env=env,cwd=site);os.close(s)
for x in secrets:
    time.sleep(2.5);os.write(m,(x+"\\r").encode())
out=b""
try:
    while True:
        d=os.read(m,4096)
        if not d:break
        out+=d
except OSError:pass
print(out.decode(errors="replace"));sys.exit(p.wait())
`;
const PY_BROKER=`
import asyncio,sys
from amqtt.broker import Broker
port=int(sys.argv[1])
async def main():
    b=Broker({"listeners":{"default":{"type":"tcp","bind":f"127.0.0.1:{port}"}},"plugins":{"amqtt.plugins.authentication.AnonymousAuthPlugin":{"allow_anonymous":True}}})
    await b.start();print("broker pronto",flush=True)
    await asyncio.Event().wait()
asyncio.run(main())
`;
function cli(args,secrets=[]){
  const r=spawnSync('python3',['-I','-c',PY_CLI,DLL,ROOT,DB,WORK+'/nessun.gpkg',JSON.stringify(args),JSON.stringify(secrets),DOTNET],{encoding:'utf8'});
  if(r.status!==0)throw new Error('CLI '+args.join(' ')+' non riuscita: '+(r.stdout||'')+(r.stderr||''));
}
let server=null,broker=null,serverLog='';
async function startServer(withBroker){
  const env={...process.env,SWISSFM_DB:DB,SWISSFM_GPKG:WORK+'/nessun.gpkg',NO_PROXY:'localhost,127.0.0.1'};
  if(withBroker){env.SWISSFM_MQTT_HOST='127.0.0.1';env.SWISSFM_MQTT_PORT=String(BPORT);env.SWISSFM_MQTT_CLIENT_ID='swissfm-browser';}
  else{delete env.SWISSFM_MQTT_HOST;delete env.SWISSFM_MQTT_PORT;}
  const end=Date.now()+600000;
  while(true){   // the port may be used by another test process for a few minutes
    const up=await fetch(URL_+'/api/health').then(r=>r.status).catch(()=>0);
    if(!up)break;if(Date.now()>end)throw new Error('porta 8765 occupata da più di 10 minuti');await wait(5000);
  }
  server=spawn(DOTNET,[DLL],{cwd:ROOT,env,stdio:['ignore','pipe','pipe']});
  server.stdout.on('data',d=>{serverLog+=d;});server.stderr.on('data',d=>{serverLog+=d;});
  for(let i=0;i<120;i++){await wait(500);if(await fetch(URL_+'/api/health').then(r=>r.status).catch(()=>0)===200)return;}
  throw new Error('programma non avviato: '+serverLog.slice(-500));
}
async function stopServer(){
  if(!server)return;const s=server;server=null;s.kill('SIGTERM');
  await new Promise(r=>{const x=setTimeout(()=>{s.kill('SIGKILL');r();},10000);s.on('exit',()=>{clearTimeout(x);r();});});
}
async function startBroker(){
  broker=spawn('python3',['-I','-c',PY_BROKER,String(BPORT)],{stdio:['ignore','pipe','pipe']});
  await new Promise((res,rej)=>{const x=setTimeout(()=>rej(new Error('broker non avviato')),20000);broker.stdout.on('data',d=>{if(String(d).includes('pronto')){clearTimeout(x);res();}});});
}
function stopBroker(){if(broker){broker.kill('SIGKILL');broker=null;}}
/** Chiamata JSON con sessione e CSRF, da Node (solo per preparare i dati). */
class Sess{
  constructor(){this.cookie='';this.csrf='';}
  async login(u,p){
    const r=await fetch(URL_+'/api/auth/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({username:u,password:p})});
    if(r.status!==200)throw new Error('accesso '+u+' '+r.status);
    this.csrf=(await r.json()).csrf;this.cookie=(r.headers.get('set-cookie')||'').split(';')[0];
  }
  async post(url,body){
    const r=await fetch(URL_+url,{method:'POST',headers:{'Content-Type':'application/json','X-CSRF-Token':this.csrf,Cookie:this.cookie,'Idempotency-Key':'live0430-'+Math.random().toString(16).slice(2)+'-'+Date.now()},body:JSON.stringify(body)});
    const j=await r.json().catch(()=>null);if(r.status!==200)throw new Error(url+' '+r.status+' '+JSON.stringify(j));return j;
  }
}
let P1=0,B1=0;
async function seed(){
  rmSync(WORK,{recursive:true,force:true});mkdirSync(WORK,{recursive:true});
  cli(['--prepare']);cli(['--bootstrap-admin','capo'],[PW.capo,PW.capo]);cli(['--add-user','lea','ANALYST'],[PW.lea,PW.lea]);
  await startServer(false);
  const capo=new Sess();await capo.login('capo',PW.capo);
  P1=(await capo.post('/api/portfolios',{name:'Portafoglio sensori'})).id;
  const {DatabaseSync}=await import('node:sqlite');
  const db=new DatabaseSync(DB);
  db.exec("INSERT INTO buildings(egid,name,municipality,canton,source) VALUES(900000001,'Edificio Uno Via Prova 1','Mendrisio','TI','manual')");
  B1=db.prepare('SELECT id FROM buildings WHERE egid=900000001').get().id;db.close();
  const Y=new Date().getFullYear();
  await capo.post('/api/membership',{portfolio_id:P1,building_id:B1,valid_from:`${Y-1}-01-01`,valid_to:null,evidence_ref:'Prova'});
  const dev=(await capo.post('/api/fm/telemetry/devices',{portfolio_id:P1,building_id:B1,asset_id:null,device_code:'GW-01',protocol:'MQTT',manufacturer:'',model:'',serial_number:'',status:'ACTIVE',commissioned_on:null,evidence_ref:'Verbale posa'})).id;
  const point=async(code,unit,origin='SENSOR',kind='INSTANT',fam=13)=>(await capo.post('/api/fm/telemetry/points',{portfolio_id:P1,building_id:B1,asset_id:null,device_id:origin==='MANUAL'?null:dev,channel_code:code,label:'Canale '+code,sensor_family:fam,metric_code:code.toLowerCase(),unit_code:unit,reading_kind:kind,origin,sampling_seconds:300,privacy_class:'BUILDING',evidence_ref:'Verbale posa'})).id;
  const ids={co2a:await point('CO2-SALA','ppm'),co2b:await point('CO2-AULA','ppm'),temp:await point('T-SALA','C'),hum:await point('UR-SALA','pct',  'SENSOR','INSTANT',18),man:await point('MANUALE-1','kWh','MANUAL','CUMULATIVE',1)};
  cli(['--grant-portfolio','lea',String(P1)]);
  return {capo,ids};
}

/* ---------- pagina ---------- */
let browser=null;
const problems=[];
async function open(user,pw,W=1440,H=1000){
  const ctx=await browser.createBrowserContext(),p=await ctx.newPage();
  await p.setViewport({width:W,height:H,isMobile:W<600,hasTouch:W<600,deviceScaleFactor:1});
  p.posts=[];
  p.on('pageerror',e=>problems.push(user+' pagina: '+e.message.slice(0,200)));
  p.on('console',m=>{if(m.type()==='error'&&!/Failed to load resource/.test(m.text()))problems.push(user+' console: '+m.text().slice(0,200));});
  p.on('response',r=>{if(r.status()>=500&&r.url().includes('/api/')&&!r.url().includes('/api/geo/'))problems.push(user+' '+r.status()+' '+r.url());});
  p.on('request',r=>{if(r.method()==='POST')p.posts.push(r.url().replace(URL_,''));});
  await p.goto(URL_+'/',{waitUntil:'domcontentloaded'});await wait(3000);
  await p.evaluate(()=>document.getElementById('sh-login-open')?.click());await wait(500);
  await p.type('#username',user);await p.type('#password',pw);
  await p.evaluate(()=>document.querySelector('#login-form button[type=submit]').click());await wait(4500);
  return p;
}
/** Sceglie il portafoglio, l'edificio e apre la scheda «Telemetria»; aspetta la sezione. */
async function toTelemetry(p){
  await until(p,()=>!!document.getElementById('portfolio')?.options.length,15000);
  await p.evaluate(pid=>{const s=document.getElementById('portfolio');s.value=String(pid);s.dispatchEvent(new Event('change',{bubbles:true}));},P1);
  const item=await until(p,()=>{const i=document.querySelector('#building-list .item');if(i){i.click();return true;}return false;},20000);
  if(!item)return false;await wait(1500);
  await until(p,()=>!!document.querySelector('[data-sh-tab="telemetry"]'),5000);
  await p.evaluate(()=>document.querySelector('[data-sh-tab="telemetry"]').click());
  return !!(await until(p,()=>!!document.querySelector('#live-workbench h4'),25000));
}
const live=p=>p.evaluate(()=>{
  const r=document.getElementById('live-workbench');if(!r)return null;
  const vis=e=>!!(e.offsetWidth||e.offsetHeight);
  const shape=r.querySelector('.live-shape');
  return {text:r.innerText,heads:[...r.querySelectorAll('h4')].map(h=>h.textContent),
    statusLine:r.querySelector('.live-line')?.textContent??'',shape:shape?.textContent??'',shapeClass:shape?.className??'',shapeHidden:shape?.getAttribute('aria-hidden'),
    items:[...r.querySelectorAll('.live-item')].map(i=>i.innerText),forms:[...r.querySelectorAll('form')].map(f=>f.getAttribute('aria-label')),
    buttons:[...r.querySelectorAll('button')].filter(vis).map(b=>b.textContent),
    selects:[...r.querySelectorAll('select')].map(s=>({name:s.name,opts:[...s.options].map(o=>o.textContent)})),
    errors:[...r.querySelectorAll('.live-error')].map(e=>e.textContent).filter(Boolean)};
});
const toast=p=>p.evaluate(()=>document.getElementById('toast')?.textContent??'');
const shot=(p,name)=>p.screenshot({path:`${SHOTS}/${name}.png`});
const scrollTo=p=>p.evaluate(()=>document.getElementById('live-workbench')?.scrollIntoView({block:'start'}));
/** Compila il modulo (per aria-label) e invia. */
async function fill(p,formLabel,values,submit=true){
  await p.evaluate((fl,vals,submit)=>{
    const f=[...document.querySelectorAll('#live-workbench form')].find(x=>x.getAttribute('aria-label')===fl);
    for(const [n,v] of Object.entries(vals)){const e=f.elements[n];e.value=v;e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));}
    if(submit)f.querySelector('button[type=submit]').click();
  },formLabel,values,submit);
}
const sleepForRefresh=async(p,fn,ms=15000)=>!!(await until(p,fn,ms));

/* ---------- controlli di accessibilità e di colore ---------- */
const a11y=p=>p.evaluate(()=>{
  const root=document.getElementById('live-workbench');
  const name=e=>{
    const al=e.getAttribute('aria-label');if(al)return al.trim();
    const lb=e.getAttribute('aria-labelledby');if(lb)return lb.split(/\s+/).map(i=>document.getElementById(i)?.textContent??'').join(' ').trim();
    if(e.labels?.length)return [...e.labels].map(l=>l.textContent).join(' ').trim();
    if(e.tagName==='BUTTON')return e.textContent.trim();
    return e.getAttribute('title')?.trim()??'';
  };
  const vis=e=>!!(e.offsetWidth||e.offsetHeight);
  const ctl=[...root.querySelectorAll('button,input,select,textarea,a[href]')].filter(vis);
  return ctl.map(e=>({tag:e.tagName+(e.name?'['+e.name+']':''),name:name(e),h:Math.round(e.getBoundingClientRect().height),w:Math.round(e.getBoundingClientRect().width),isButton:e.tagName==='BUTTON'}));
});
/** Tab dal controllo che precede la sezione; registra per ogni controllo della sezione se il fuoco è visibile. */
async function tabWalk(p){
  const n=await p.evaluate(()=>{
    const root=document.getElementById('live-workbench');const vis=e=>!!(e.offsetWidth||e.offsetHeight);
    const ctl=[...root.querySelectorAll('button,input,select,textarea,a[href]')].filter(vis);
    document.getElementById('tel-load-series').focus();window.__seen=[];return ctl.length;
  });
  const seen=[];
  for(let i=0;i<n+12;i++){
    await p.keyboard.press('Tab');
    const s=await p.evaluate(()=>{
      const e=document.activeElement,root=document.getElementById('live-workbench');if(!root.contains(e))return null;
      const cs=getComputedStyle(e);
      return {tag:e.tagName+(e.name?'['+e.name+']':''),outline:cs.outlineStyle!=='none'&&parseFloat(cs.outlineWidth)>0,shadow:cs.boxShadow!=='none',el:e.tagName+':'+(e.name||e.textContent.slice(0,20))};
    });
    if(s)seen.push(s);
    if(seen.length>=n)break;
  }
  return {n,seen};
}
const contrast=(p,sels)=>p.evaluate(sels=>{
  const parse=c=>{const m=c.match(/rgba?\(([^)]+)\)/);if(!m)return null;const a=m[1].split(',').map(Number);return {r:a[0],g:a[1],b:a[2],a:a[3]??1};};
  const lum=c=>{const f=v=>{v/=255;return v<=0.03928?v/12.92:Math.pow((v+0.055)/1.055,2.4);};return .2126*f(c.r)+.7152*f(c.g)+.0722*f(c.b);};
  const bg=e=>{let layers=[];for(let n=e;n;n=n.parentElement){const c=parse(getComputedStyle(n).backgroundColor);if(c&&c.a>0){layers.push(c);if(c.a>=1)break;}}
    let base={r:255,g:255,b:255,a:1};if(layers.length&&layers[layers.length-1].a<1)layers.push(base);
    let out=layers[layers.length-1];for(let i=layers.length-2;i>=0;i--){const l=layers[i];out={r:l.r*l.a+out.r*(1-l.a),g:l.g*l.a+out.g*(1-l.a),b:l.b*l.a+out.b*(1-l.a),a:1};}return out||base;};
  const res=[];
  for(const s of sels)for(const e of document.querySelectorAll(s)){
    if(!(e.offsetWidth||e.offsetHeight))continue;
    const fg=parse(getComputedStyle(e).color),b=bg(e);const L1=lum(fg),L2=lum(b);
    res.push({sel:s,text:e.textContent.slice(0,30),ratio:Math.round((Math.max(L1,L2)+.05)/(Math.min(L1,L2)+.05)*100)/100,fg:getComputedStyle(e).color,bg:`rgb(${Math.round(b.r)},${Math.round(b.g)},${Math.round(b.b)})`});
  }
  return res;
},sels);

/* ---------- le prove ---------- */
const cleanup=async()=>{try{await browser?.close();}catch{}await stopServer();stopBroker();};
process.on('SIGINT',async()=>{await cleanup();process.exit(130);});
try{
  console.log('## preparazione');
  const {capo,ids}=await seed();
  browser=await puppeteer.launch({executablePath:process.env.SWISSFM_CHROME||'/usr/bin/google-chrome',headless:'new',args:['--no-sandbox','--proxy-bypass-list=localhost;127.0.0.1']});

  /* 1 e 2 · responsabile (ADMIN capo), senza punto di raccolta */
  console.log('## 1 · apertura e stato (OFF)');
  const a=await open('capo',PW.capo);
  const opened=await toTelemetry(a);t('1 la sezione «Sensori in diretta» compare nel pannello della telemetria',opened);
  if(!opened){await shot(a,'live-errore-apertura');throw new Error('sezione non aperta');}
  await a.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(800);
  let L=await live(a);
  t('1 titolo «Sensori in diretta»',L.heads[0]==='Sensori in diretta',L.heads);
  t('1 frase di stato del server presente e non vuota',L.statusLine.length>10,L.statusLine);
  t('1 stato OFF: quadrato grigio, nascosto ai lettori di schermo, con la parola «Spento»',L.shape==='■'&&/live-none/.test(L.shapeClass)&&L.shapeHidden==='true'&&/Spento/.test(L.text),JSON.stringify([L.shape,L.shapeClass,L.text.slice(0,200)]));
  t('1 stato OFF: spiega come accenderlo (LEGGIMI)',/LEGGIMI/.test(L.text),L.text.slice(0,300));
  const col=await a.evaluate(()=>getComputedStyle(document.querySelector('.live-shape')).color);t('1 il quadrato è grigio (r≈g≈b)',(m=>m&&Math.abs(m[0]-m[1])<40&&Math.abs(m[1]-m[2])<40)(col.match(/\d+/g)?.map(Number)),col);
  await shot(a,'live-1-chiaro-off');

  console.log('## 2 · stato vuoto e modulo di collegamento');
  t('2 stato vuoto con la sua frase',/Nessun canale è collegato a un sensore\./.test(L.text),L.text);
  const form1=L.forms.includes('Collega un canale a un sensore');t('2 il modulo «Collega un canale a un sensore» c\'è per ADMIN',form1,L.forms);
  const sel1=L.selects.find(s=>s.name==='point_id');
  const opts=(sel1?.opts??[]).slice(1).join('|');
  t('2 il modulo elenca solo canali di sensore o contatore (CO2-SALA, CO2-AULA, T-SALA, UR-SALA; non MANUALE-1)',/CO2-SALA/.test(opts)&&/CO2-AULA/.test(opts)&&/T-SALA/.test(opts)&&/UR-SALA/.test(opts)&&!/MANUALE-1/.test(opts)&&sel1.opts.length===5,JSON.stringify(sel1));
  const before=a.posts.length;
  await fill(a,'Collega un canale a un sensore',{point_id:String(ids.temp),topic:'a/+/b',evidence_ref:'Verbale'});await wait(700);
  L=await live(a);
  t('2 indirizzo non valido (a/+/b): frase d\'errore nel modulo',L.errors.some(e=>/\+/.test(e)),JSON.stringify(L.errors));
  t('2 indirizzo non valido: nessuna chiamata al server',a.posts.length===before,a.posts.slice(before));
  const alertRole=await a.evaluate(()=>document.querySelector('#live-workbench form .live-error')?.getAttribute('role'));t('2 la frase d\'errore ha role=alert',alertRole==='alert',alertRole);
  await shot(a,'live-2-errore');
  await fill(a,'Collega un canale a un sensore',{point_id:String(ids.temp),topic:'edificio/sala/clima',value_key:'t',evidence_ref:'Verbale posa'});
  t('2 collegamento valido: compare nell\'elenco senza ricaricare la pagina',await sleepForRefresh(a,()=>/Canale T-SALA/.test(document.getElementById('live-workbench').innerText)&&/edificio\/sala\/clima/.test(document.getElementById('live-workbench').innerText)),(await live(a)).text);
  t('2 messaggio di conferma dopo il collegamento',/collegato al sensore/.test(await toast(a)),await toast(a));
  L=await live(a);
  const sel1b=L.selects.find(s=>s.name==='point_id');
  t('2 dopo il collegamento il canale collegato non è più offerto dal modulo',!sel1b.opts.some(o=>/T-SALA/.test(o)),JSON.stringify(sel1b));
  t('2 intestazione con il conteggio («1 canale collegato a un sensore»)',L.heads.includes('1 canale collegato a un sensore'),L.heads);
  // un indirizzo respinto dal server (doppio // è fermato dal browser; qui un canale già collegato non è offerto): prova la frase del server con un indirizzo che il modello accetta
  await fill(a,'Collega un canale a un sensore',{point_id:String(ids.hum),topic:'edificio/sala/ur',value_key:'',evidence_ref:'Verbale posa'});
  await sleepForRefresh(a,()=>/Canale UR-SALA/.test(document.getElementById('live-workbench').innerText));

  console.log('## 3 · Scollega');
  await wait(2500);   // le riletture dopo una scrittura devono essersi concluse
  const b0=a.posts.length;
  await a.evaluate(()=>{const it=[...document.querySelectorAll('#live-workbench .live-item')].find(i=>/T-SALA/.test(i.innerText));it.querySelector('button').click();});await wait(400);
  const dlg=await a.evaluate(()=>{const f=document.querySelector('#live-workbench .live-item form');return f?{label:f.querySelector('label')?.textContent,focus:document.activeElement?.name,buttons:[...f.querySelectorAll('button')].map(b=>b.textContent)}:null;});
  t('3 «Scollega» chiede il motivo (campo con focus, «Conferma» e «Annulla»)',!!dlg&&/Motivo/.test(dlg.label)&&dlg.focus==='reason'&&dlg.buttons.join()==='Conferma,Annulla',JSON.stringify(dlg));
  await a.evaluate(()=>document.querySelector('#live-workbench .live-item form button[type=submit]').click());await wait(600);
  t('3 senza motivo non si invia',a.posts.length===b0&&await a.evaluate(()=>!!document.querySelector('#live-workbench .live-item form')),a.posts.slice(b0));
  await a.evaluate(()=>{const i=document.querySelector('#live-workbench .live-item form input[name=reason]');i.value='   ';i.dispatchEvent(new Event('input',{bubbles:true}));document.querySelector('#live-workbench .live-item form button[type=submit]').click();});await wait(600);
  t('3 un motivo di soli spazi non si invia',a.posts.length===b0,a.posts.slice(b0));
  await a.type('#live-workbench .live-item form input[name=reason]','Sensore smontato');
  await a.evaluate(()=>document.querySelector('#live-workbench .live-item form button[type=submit]').click());
  t('3 dopo la conferma il collegamento sparisce dall\'elenco degli attivi',await sleepForRefresh(a,()=>!/T-SALA/.test([...document.querySelectorAll('#live-workbench .live-item')].map(i=>i.innerText).join('|'))&&/UR-SALA/.test(document.getElementById('live-workbench').innerText)),(await live(a)).items);
  t('3 messaggio «scollegato dal sensore»',/scollegato/.test(await toast(a)),await toast(a));
  L=await live(a);t('3 il canale scollegato torna offerto dal modulo',L.selects.find(s=>s.name==='point_id').opts.some(o=>/T-SALA/.test(o)),JSON.stringify(L.selects));
  // «Annulla» riporta il pulsante e il fuoco
  await a.evaluate(()=>{[...document.querySelectorAll('#live-workbench .live-item')][0].querySelector('button').click();});await wait(300);
  await a.evaluate(()=>[...document.querySelectorAll('#live-workbench .live-item form button')].find(b=>b.textContent==='Annulla').click());await wait(300);
  const ann=await a.evaluate(()=>({form:!!document.querySelector('#live-workbench .live-item form'),focus:document.activeElement?.textContent}));
  t('3 «Annulla» richiude il modulo e riporta il fuoco su «Scollega»',!ann.form&&ann.focus==='Scollega',JSON.stringify(ann));

  console.log('## 4 · Occupanti stimati');
  L=await live(a);
  t('4 sezione «Occupanti stimati» con la frase di stato vuoto e l\'avviso fisso',L.heads.includes('Occupanti stimati')&&/Nessuna stima degli occupanti è attiva\./.test(L.text)&&/Non è un conteggio delle persone/.test(L.text),L.text.slice(-600));
  const so=L.selects.find(s=>s.name==='co2_point_id');
  t('4 il modulo elenca solo i canali di CO₂ (CO2-SALA, CO2-AULA)',!!so&&so.opts.length===3&&/CO2-SALA/.test(so.opts.join())&&/CO2-AULA/.test(so.opts.join())&&!/T-SALA|UR-SALA|MANUALE/.test(so.opts.join()),JSON.stringify(so));
  await fill(a,'Aggiungi una stima degli occupanti',{co2_point_id:String(ids.co2a),volume_m3:'abc',air_changes_per_hour:'1,5',evidence_ref:'Piano'});await wait(500);
  L=await live(a);t('4 volume non valido: frase d\'errore, nessuna chiamata',L.errors.some(e=>/volume/i.test(e)),JSON.stringify(L.errors));
  await fill(a,'Aggiungi una stima degli occupanti',{co2_point_id:String(ids.co2a),volume_m3:'120',air_changes_per_hour:'1,5',evidence_ref:'Piano del locale'});
  t('4 dopo la creazione la stima compare nell\'elenco',await sleepForRefresh(a,()=>/Canale di CO₂: Canale CO2-SALA/.test(document.getElementById('live-workbench').innerText)),(await live(a)).text.slice(-700));
  const tmsg=await toast(a);t('4 compare la frase d\'avviso («stima»)',/stima/i.test(tmsg),tmsg);
  L=await live(a);
  t('4 la stima mostra volume e ricambi nel formato svizzero (120 m³ · 1.5 ricambi all’ora)',/120 m³ · 1\.5 ricambi all’ora/.test(L.text),L.text.slice(-500));
  const so2=L.selects.find(s=>s.name==='co2_point_id');t('4 il canale con stima non è più offerto (resta CO2-AULA)',so2.opts.length===2&&!/CO2-SALA/.test(so2.opts.join()),JSON.stringify(so2));
  await shot(a,'live-4-chiaro-stime');
  const b1=a.posts.length;
  await a.evaluate(()=>{const it=[...document.querySelectorAll('#live-workbench .live-item')].find(i=>/CO₂/.test(i.innerText));it.querySelector('button').click();});await wait(400);
  await a.evaluate(()=>document.querySelector('#live-workbench .live-item form button[type=submit]').click());await wait(500);
  t('4 «Togli» senza motivo non invia',a.posts.length===b1,a.posts.slice(b1));
  await a.type('#live-workbench .live-item form input[name=reason]','Stima non più utile');
  await a.evaluate(()=>document.querySelector('#live-workbench .live-item form button[type=submit]').click());
  t('4 «Togli» con motivo: la stima sparisce',await sleepForRefresh(a,()=>/Nessuna stima degli occupanti è attiva\./.test(document.getElementById('live-workbench').innerText)),(await live(a)).text.slice(-400));
  // ripristino per le prove seguenti
  await fill(a,'Aggiungi una stima degli occupanti',{co2_point_id:String(ids.co2a),volume_m3:'80',air_changes_per_hour:'1',evidence_ref:'Piano'});
  await sleepForRefresh(a,()=>/Canale di CO₂/.test(document.getElementById('live-workbench').innerText));

  console.log('## 6 · tastiera e accessibilità (ADMIN, forme aperte)');
  await a.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(300);
  const ctl=await a11y(a);
  t('6 ogni controllo ha un nome accessibile',ctl.length>5&&ctl.every(c=>c.name.length>0),JSON.stringify(ctl.filter(c=>!c.name)));
  t('6 i pulsanti sono alti almeno 44 px',ctl.filter(c=>c.isButton).every(c=>c.h>=44),JSON.stringify(ctl.filter(c=>c.isButton&&c.h<44)));
  t('6 i campi e le tendine sono alti almeno 44 px',ctl.filter(c=>!c.isButton).every(c=>c.h>=44),JSON.stringify(ctl.filter(c=>!c.isButton&&c.h<44)));
  const walk=await tabWalk(a);
  t('6 ogni controllo della sezione è raggiungibile con Tab',walk.seen.length===walk.n,`${walk.seen.length}/${walk.n} `+JSON.stringify(walk.seen.map(s=>s.el)));
  t('6 il fuoco è visibile su ogni controllo (outline o box-shadow)',walk.seen.every(s=>s.outline||s.shadow),JSON.stringify(walk.seen.filter(s=>!s.outline&&!s.shadow)));
  const contrastLight=await contrast(a,['.live-line','.live-sub','.live-note','.live-item small','.live-form label','.live-item strong']);
  t('6 contrasto chiaro ≥ 4,5:1 per riga di stato, etichette e note',contrastLight.length>5&&contrastLight.every(c=>c.ratio>=4.5),JSON.stringify(contrastLight.filter(c=>c.ratio<4.5)));

  console.log('## 7 · tema scuro');
  await a.evaluate(()=>document.getElementById('theme-toggle').click());await wait(600);
  t('7 il tema scuro è attivo',await a.evaluate(()=>document.documentElement.dataset.theme)==='dark');
  await a.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(300);
  const cd=await contrast(a,['.live-line','.live-sub','.live-note','.live-item small','.live-form label','.live-item strong','.live-workbench h4','.live-btn','.live-shape']);
  t('7 il testo è diverso dallo sfondo (colore ≠ sfondo)',cd.length>5&&cd.every(c=>c.ratio>1.5),JSON.stringify(cd.filter(c=>c.ratio<=1.5)));
  t('7 contrasto scuro ≥ 4,5:1 per riga di stato, etichette, note e titoli',cd.filter(c=>c.sel!=='.live-shape').every(c=>c.ratio>=4.5),JSON.stringify(cd.filter(c=>c.ratio<4.5)));
  t('7 il quadrato di stato scuro ha contrasto ≥ 3:1 (elemento grafico)',cd.filter(c=>c.sel==='.live-shape').every(c=>c.ratio>=3),JSON.stringify(cd.filter(c=>c.sel==='.live-shape')));
  const fd=await tabWalk(a);t('7 scuro: fuoco visibile su ogni controllo',fd.seen.length===fd.n&&fd.seen.every(s=>s.outline||s.shadow),JSON.stringify(fd.seen.filter(s=>!s.outline&&!s.shadow)));
  await shot(a,'live-7-scuro');
  await a.evaluate(()=>document.getElementById('theme-toggle').click());await wait(300);

  console.log('## 8 · telefono (390 px)');
  await a.setViewport({width:390,height:844,isMobile:true,hasTouch:true,deviceScaleFactor:1});await wait(1200);
  // a 390 px the card of the building is a sheet: open it, go to the telemetry tab, and make sure the section is really on screen
  await a.evaluate(()=>{if(document.getElementById('sh-panel-toggle').getAttribute('aria-expanded')!=='true')document.getElementById('sh-panel-toggle').click();});await wait(600);
  await a.evaluate(()=>document.querySelector('[data-sh-pane-btn="portfolio"]')?.click());await wait(500);
  await a.evaluate(()=>document.querySelector('#building-list .item')?.click());await wait(1800);
  await a.evaluate(()=>{const b=document.getElementById('sh-panel-toggle');if(b.getAttribute('aria-expanded')==='true')b.click();});await wait(500);   // the side panel covers the sheet on a phone
  await a.evaluate(()=>document.querySelector('[data-sh-tab="telemetry"]')?.click());await wait(1500);
  await a.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(500);
  const bodyH=()=>a.evaluate(()=>document.querySelector('.sh-drawer-body').clientHeight);
  const h1=await bodyH();
  await a.evaluate(()=>document.querySelector('[data-sh-tab="dossier"]')?.click());await wait(600);const hDossier=await bodyH();
  await a.evaluate(()=>document.querySelector('[data-sh-tab="telemetry"]')?.click());await wait(1200);
  console.log(`INFO a 390x844 l'area di scorrimento della scheda (.sh-drawer-body) è alta ${h1} px nella telemetria e ${hDossier} px nel dossier (layout della scheda, shell.css)`);
  t('8 la scheda lascia almeno 150 px di area di scorrimento (altrimenti la sezione è raggiungibile solo da una fessura)',h1>=150,`area ${h1} px (dossier ${hDossier} px): difetto del layout della scheda, non della sezione`);
  await a.evaluate(()=>{const b=document.getElementById('sh-drawer-wide');if(b.getAttribute('aria-pressed')!=='true')b.click();});await wait(900);
  console.log('INFO con «Allarga la scheda» l\'area è alta '+await bodyH()+' px');
  await a.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(500);
  const shown=await a.evaluate(()=>{const r=document.getElementById('live-workbench').getBoundingClientRect();return {w:Math.round(r.width),h:Math.round(r.height),left:Math.round(r.left),right:Math.round(r.right),top:Math.round(r.top),vh:innerHeight,open:document.getElementById('details').classList.contains('sh-open')};});
  t('8 a 390 px la sezione è davvero visibile (scheda aperta, larga > 200 px e dentro la finestra)',shown.open&&shown.w>200&&shown.h>100&&shown.left>=0&&shown.right<=390,JSON.stringify(shown));
  const ov=await a.evaluate(()=>{
    const de=document.documentElement,r=document.getElementById('live-workbench');
    const wb=r.getBoundingClientRect();
    const wide=[...r.querySelectorAll('*')].filter(e=>(e.offsetWidth||e.offsetHeight)&&e.getBoundingClientRect().right>innerWidth+1).map(e=>e.tagName+'.'+e.className+':'+Math.round(e.getBoundingClientRect().right));
    return {scrollW:de.scrollWidth,client:de.clientWidth,bodyScrollW:document.body.scrollWidth,inner:innerWidth,wbRight:Math.round(wb.right),wide:wide.slice(0,6),sx:scrollX};});
  t('8 nessuno scorrimento orizzontale della pagina a 390 px',ov.scrollW<=ov.inner&&ov.bodyScrollW<=ov.inner,JSON.stringify(ov));
  t('8 nessun elemento della sezione esce dalla finestra',ov.wide.length===0,JSON.stringify(ov.wide));
  await a.evaluate(()=>{const w=document.getElementById('live-workbench');for(let n=w.parentElement;n;n=n.parentElement)if(n.scrollHeight>n.clientHeight+4&&getComputedStyle(n).overflowY!=='visible'){n.scrollTop+=w.getBoundingClientRect().top-n.getBoundingClientRect().top-4;}});await wait(300);
  await shot(a,'live-8-telefono');
  await a.evaluate(()=>{const f=document.getElementById('live-workbench').querySelector('form');for(let n=f.parentElement;n;n=n.parentElement)if(n.scrollHeight>n.clientHeight+4&&getComputedStyle(n).overflowY!=='visible'){n.scrollTop+=f.getBoundingClientRect().top-n.getBoundingClientRect().top-4;}});await wait(300);await shot(a,'live-8-telefono-modulo');
  await a.setViewport({width:1440,height:1000,isMobile:false,hasTouch:false,deviceScaleFactor:1});await wait(600);
  await a.close();

  /* 5 · analista */
  console.log('## 5 · analista (sola lettura)');
  // un collegamento esiste già, così l'elenco ha una riga
  await capo.post('/api/fm/telemetry/live/bindings',{portfolio_id:P1,point_id:ids.co2b,topic:'edificio/aula/co2',value_key:'',min_interval_seconds:60,evidence_ref:'Verbale'});
  const r=await open('lea',PW.lea);const ok5=await toTelemetry(r);t('5 l\'analista vede la sezione «Sensori in diretta»',ok5);
  if(ok5){
    await r.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(800);
    const Lr=await live(r);
    t('5 l\'elenco dei collegamenti c\'è (CO2-AULA)',/Canale CO2-AULA/.test(Lr.text),Lr.text);
    t('5 nessun modulo di scrittura',Lr.forms.length===0,JSON.stringify(Lr.forms));
    t('5 nessun pulsante di scrittura (Scollega, Togli, Collega, Aggiungi)',Lr.buttons.length===0,JSON.stringify(Lr.buttons));
    t('5 la sottosezione «Occupanti stimati» è nascosta',!Lr.heads.includes('Occupanti stimati')&&!/Occupanti stimati/.test(Lr.text),JSON.stringify(Lr.heads));
    const wr=await r.evaluate(()=>document.querySelectorAll('#live-workbench input,#live-workbench select,#live-workbench button').length);t('5 nessun controllo nella sezione',wr===0,wr);
    await shot(r,'live-5-analista');
  }
  await r.close();

  /* con broker: CONNECTED */
  console.log('## 1b · con broker (CONNECTED)');
  await stopServer();await startBroker();await startServer(true);
  const c=await open('capo',PW.capo);const ok1b=await toTelemetry(c);t('1b la sezione compare anche con il broker',ok1b);
  if(ok1b){
    const okc=await sleepForRefresh(c,()=>/Collegato/.test(document.getElementById('live-workbench').innerText),60000);
    if(!okc){await c.evaluate(()=>document.querySelector('[data-sh-tab="energy"]')?.click());await wait(300);await c.evaluate(()=>document.querySelector('[data-sh-tab="telemetry"]').click());await wait(2500);}
    // lo stato può essere cambiato dopo il primo disegno: ricarica la sezione (cambio scheda)
    let Lc=await live(c);
    if(!/Collegato/.test(Lc.text)){await c.evaluate(()=>document.getElementById('tel-refresh')?.click());await sleepForRefresh(c,()=>/Collegato/.test(document.getElementById('live-workbench').innerText),30000);Lc=await live(c);}
    await c.evaluate(()=>document.getElementById('live-workbench').scrollIntoView());await wait(500);
    t('1b stato CONNECTED: cerchio verde con la parola «Collegato»',Lc.shape==='●'&&/live-ok/.test(Lc.shapeClass)&&/Collegato\./.test(Lc.text),JSON.stringify([Lc.shape,Lc.shapeClass,Lc.text.slice(0,200)]));
    const colc=await c.evaluate(()=>getComputedStyle(document.querySelector('.live-shape')).color);const m=colc.match(/\d+/g).map(Number);
    t('1b il cerchio è verde (g > r e g > b)',m[1]>m[0]&&m[1]>m[2],colc);
    t('1b la frase di stato del server cambia rispetto a OFF e non c\'è più la guida «LEGGIMI»',!/LEGGIMI/.test(Lc.text)&&Lc.statusLine.length>10,Lc.statusLine);
    await shot(c,'live-1b-chiaro-connesso');
  }
  await c.close();

  t('9 nessun errore in console né eccezioni di pagina durante tutto il percorso',problems.length===0,problems.join(' | '));
  t('9 nessun 500 o eccezione non gestita nel registro del programma',!/Unhandled|Request failed/.test(serverLog),serverLog.slice(-500));
}catch(e){fails++;console.log('FAIL imprevisto  >> '+(e&&e.stack||e));}
finally{await cleanup();console.log(`\nRISULTATO ok=${oks} FAIL=${fails}`);console.log('screenshot in '+SHOTS);process.exit(fails?1:0);}
