// v0.4.29 · disdetta tardiva nel browser: la propone «collega» (MANAGER), la conferma «capo» (ADMIN); stato in attesa, pulsanti, segnalazione delle fatture.
// Prova storica. Richiede gli helper di test originali e un archivio sintetico isolato.
// Le variabili sono documentate in docs/REVISIONE_R0.md.
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, statSync } from 'node:fs';
import { resolve, join, sep } from 'node:path';
import { pathToFileURL } from 'node:url';
function requiredPath(key) {
  if (!process.env[key]) throw new Error('Impostare ' + key + ' per il banco di prova');
  return resolve(process.env[key]);
}
const helpers=requiredPath('SWISSFM_TEST_HELPERS');
const DB=requiredPath('SWISSFM_TEST_DB');
const SHOTS=requiredPath('SWISSFM_SHOTS')+sep;
for (const file of [DB,join(helpers,'common.mjs'),join(helpers,'api.py')]) {
  if (!existsSync(file) || !statSync(file).isFile()) throw new Error('File di prova assente: '+file);
}
const {launch,session,wait}=await import(pathToFileURL(join(helpers,'common.mjs')).href);
mkdirSync(SHOTS,{recursive:true});
const COLLEGA=['collega','Passw0rd-lunga-2!'],CAPO=['capo','Passw0rd-lunga-3!'],LETTORE=['lettore','Passw0rd-lunga-4!'];
let oks=0,fails=0;const t=(name,cond,detail='')=>{if(cond){oks++;console.log('ok   '+name);}else{fails++;console.log('FAIL '+name+(detail!==''?'  >> '+String(detail).slice(0,400):''));}};
/** Contract with a tacit renewal every 12 months, one month's notice, started so that the term before the running one ended about seven months ago. Returns {id,term,lastDay,runEnd}. */
function seed(ref,provider='Pulizie Ceresio SA'){
  const out=execFileSync('python3',['-',helpers,DB,ref,provider],{input:`
import sys,json,sqlite3,datetime,calendar
sys.path.insert(0,sys.argv[1])
from api import S
def addm(d,n):
    m=d.month-1+n;y=d.year+m//12;m=m%12+1;return datetime.date(y,m,min(d.day,calendar.monthrange(y,m)[1]))
today=datetime.date.today();first=addm(today.replace(day=1),-19)
s=S('capo','Passw0rd-lunga-3!')
db=sqlite3.connect(sys.argv[2],timeout=20)
b=db.execute("SELECT building_id FROM portfolio_buildings WHERE portfolio_id=1 ORDER BY building_id LIMIT 1").fetchone()[0]
svc=db.execute("SELECT code FROM services ORDER BY code LIMIT 1").fetchone()[0]
c,j=s.call('/api/contracts',{"portfolio_id":1,"building_id":b,"service_code":svc,"provider":sys.argv[4],"contract_ref":sys.argv[3],"valid_from":first.isoformat(),"valid_to":(addm(first,12)-datetime.timedelta(days=1)).isoformat(),"document_ref":"Contratto","notes":None})
cid=j.get('id') or j.get('contract_id')
s.call('/api/fm/contract-terms',{"portfolio_id":1,"contract_id":cid,"supplier_id":None,"recurring_chf":None,"billing_period":"YEAR","notice_days":None,"renewal_type":"AUTOMATIC","sla_ref":"","evidence_ref":"Contratto"})
s.call('/api/fm/contract-notice',{"portfolio_id":1,"contract_id":cid,"contract_type":"SERVICE","notice_months":1,"renewal_months":12,"termination_rule":"TERM_END","evidence_ref":"art. 8"})
c,l=s.call('/api/fm/1/contracts')
k=[x for g in ('dated','ended') for x in l[g] if x['id']==cid][0]
p=k['previous_term']
term=datetime.date.fromisoformat(p['ends_on'])
for i,(d,sup) in enumerate(((term+datetime.timedelta(days=12),sys.argv[4]),(term+datetime.timedelta(days=41),sys.argv[4]),(term-datetime.timedelta(days=30),sys.argv[4]),(term+datetime.timedelta(days=20),'Altro Fornitore SA'))):
    ref2='FT-%s-%d'%(sys.argv[3],i)
    did=db.execute("INSERT INTO fm_documents(supplier,document_ref,document_type,document_date,gross_rappen,verification_status,evidence_ref) VALUES(?,?,'INVOICE',?,?,'VERIFIED','prova')",(sup,ref2,d.isoformat(),125050+i)).lastrowid
    db.execute("INSERT INTO fm_resource_scopes(resource_type,resource_id,portfolio_id,created_by,assignment_evidence) VALUES('document',?,1,1,'prova')",(did,))
    lid=db.execute("INSERT INTO fm_document_lines(document_id,line_no,service_code,cost_type,gross_rappen,period_start,period_end) VALUES(?,1,?,'OPEX',?,?,?)",(did,svc,125050+i,d.isoformat(),d.isoformat())).lastrowid
    db.execute("INSERT INTO fm_cost_allocations(line_id,building_id,fiscal_year,allocated_rappen,allocation_method,approval_status,evidence_ref) VALUES(?,?,?,?,'DIRECT','APPROVED','prova')",(lid,b,d.year,125050+i))
db.commit()
print(json.dumps({"id":cid,"building":b,"term":p['ends_on'],"lastDay":p['notice_by'],"runEnd":k['ends_on']}))
`,encoding:'utf8'});
  return JSON.parse(out.trim().split('\n').pop());
}
const isoOf=s=>s;const it=iso=>`${iso.slice(8,10)}.${iso.slice(5,7)}.${iso.slice(0,4)}`;
const addDays=(iso,n)=>new Date(Date.parse(iso+'T00:00:00Z')+n*86400000).toISOString().slice(0,10);
const click=async(p,text,kd)=>{ // real click on the button data-kd inside the visible row that contains the text
  const pt=await p.evaluate((text,kd)=>{
    const rows=[...document.querySelectorAll('.mt-today-row,.lw-row,li,.fm-contract')].filter(r=>r.offsetParent!==null&&r.innerText.includes(text));
    for(const r of rows.reverse()){const b=r.querySelector(`button[data-kd="${kd}"]`);if(b&&b.offsetParent!==null){b.scrollIntoView({block:'center'});const q=b.getBoundingClientRect();return {x:q.left+q.width/2,y:q.top+q.height/2};}}
    return null;},text,kd);
  if(!pt)return false;await p.mouse.click(pt.x,pt.y);await wait(700);return true;};
const setDate=(p,id,v)=>p.evaluate((id,v)=>{const e=document.getElementById(id);e.value=v;e.dispatchEvent(new Event('input',{bubbles:true}));e.dispatchEvent(new Event('change',{bubbles:true}));},id,v);
const kd=p=>p.evaluate(()=>{const d=document.getElementById('kd-dialog');const vis=id=>{const e=document.getElementById(id);return !!e&&!e.hidden&&e.closest('[hidden]')===null;};
  return {open:d.open,title:document.getElementById('kd-title').textContent,sub:document.getElementById('kd-sub').textContent,late:document.getElementById('kd-late').hidden?'':document.getElementById('kd-late').textContent,
    msg:document.getElementById('kd-msg').textContent,ok:document.getElementById('kd-ok').textContent,receivedVisible:vis('kd-received-row'),sentVisible:vis('kd-sent-row'),
    noteLabel:document.getElementById('kd-note-row').firstChild.textContent,active:document.activeElement?.id,receivedRequired:document.getElementById('kd-received').required,
    receivedAria:document.getElementById('kd-received').getAttribute('aria-required'),noteMin:document.getElementById('kd-note').minLength};});
const shot=(p,name)=>p.screenshot({path:SHOTS+name});
const toast=p=>p.evaluate(()=>[...document.querySelectorAll('#toast,.toast,[role=status],[role=alert]')].filter(n=>n.getBoundingClientRect().width>0).map(n=>n.innerText.trim()).filter(Boolean).join(' | '));
const openSchedule=async p=>{
  await p.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(4500);
  const ok=await p.evaluate(()=>{const b=[...document.querySelectorAll('button')].find(b=>b.offsetParent!==null&&b.textContent.includes('Scadenzario dei contratti'));if(b){b.click();return true;}return false;});
  await wait(1800);await p.evaluate(()=>document.querySelector('#lw-chips [data-lw="RUNNING"]')?.click());await wait(900);return ok;};
const text=(p,sel)=>p.evaluate(sel=>[...document.querySelectorAll(sel)].filter(n=>n.offsetParent!==null).map(n=>n.innerText).join('\n'),sel);

const A=seed('T-TARDIVA-A');console.log('seed A',JSON.stringify(A));
const browser=await launch();
try{
  /* ---------- 1 · collega propone, 1440 ---------- */
  const p=await session(browser,...COLLEGA,1440,1000);
  t('1 collega: schedule aperto',await openSchedule(p));
  const rowTxt=await text(p,'#lw-list li');t('1 il contratto è nello scadenzario in corso',rowTxt.includes('T-TARDIVA-A'),rowTxt.slice(0,200));
  t('1 il pulsante «Disdetta tardiva» c\'è',await click(p,'T-TARDIVA-A','LATE'));
  let d=await kd(p);
  t('1 finestra aperta con titolo e spiegazione',d.open&&d.title.startsWith('Disdetta tardiva')&&d.sub.includes("Conta la data in cui l'altra parte ha ricevuto la disdetta, non quella di spedizione: verifichi il contratto")&&d.sub.includes('Non è consulenza giuridica')&&d.sub.includes(`l'ultimo giorno utile era il ${it(A.lastDay)}`),JSON.stringify(d));
  t('1 campi: ricezione visibile e obbligatoria (aria), spedizione facoltativa, prova obbligatoria, focus sulla ricezione',d.receivedVisible&&d.sentVisible&&d.receivedRequired&&d.receivedAria==='true'&&d.noteMin===10&&d.noteLabel.startsWith('Prova (obbligatoria)')&&d.active==='kd-received',JSON.stringify(d));
  await shot(p,'disdetta-1440-1-finestra.png');
  // received after the last day: the window says so before the server does
  await setDate(p,'kd-received',addDays(A.lastDay,1));await wait(300);d=await kd(p);
  t('1 ricezione dopo l\'ultimo giorno: la finestra dice «arrivata tardi» e la data che conta',d.late.includes('arrivata tardi')&&d.late.includes('Conta la data di ricezione, non quella di spedizione'),d.late);
  await shot(p,'disdetta-1440-2-arrivata-tardi.png');
  await p.type('#kd-note','Raccomandata n. 98.123');
  await p.evaluate(()=>document.getElementById('kd-ok').click());await wait(800);d=await kd(p);
  t('1 invio con ricezione tardiva: non parte, messaggio in italiano, focus sul campo',d.open&&d.msg.includes('arrivata tardi')&&d.active==='kd-received',JSON.stringify({msg:d.msg,active:d.active,open:d.open}));
  await setDate(p,'kd-received',A.lastDay);await setDate(p,'kd-sent',addDays(A.lastDay,-2));await wait(300);d=await kd(p);
  t('1 ricezione l\'ultimo giorno utile: nessun avviso',d.late==='',d.late);
  t('1 cambiata la data: il vecchio rifiuto non resta a schermo',(await kd(p)).msg==='');
  await shot(p,'disdetta-1440-3-compilata.png');
  await p.evaluate(()=>document.getElementById('kd-ok').click());await wait(2500);d=await kd(p);
  const tt=await toast(p);
  t('1 registrata: finestra chiusa, avviso «in attesa di conferma»',!d.open&&tt.includes('in attesa di conferma'),tt);
  // the schedule shows the state and the right buttons for the proposer
  await openSchedule(p);
  const st=await text(p,'#lw-list li');
  t('1 lo scadenzario dice «Disdetta tardiva in attesa di conferma»',st.includes('Disdetta tardiva in attesa di conferma'),st.slice(0,300));
  const btns=await p.evaluate(()=>[...document.querySelectorAll('#lw-list li')].filter(r=>r.innerText.includes('T-TARDIVA-A')).flatMap(r=>[...r.querySelectorAll('button[data-kd]')].map(b=>b.dataset.kd)));
  t('1 chi ha proposto: nessun «Conferma», sì «Rifiuta» e «Annulla la richiesta»',!btns.includes('LATE_CONFIRM')&&btns.includes('LATE_REJECT')&&btns.includes('REOPEN')&&!btns.includes('LATE'),btns.join());
  await shot(p,'disdetta-1440-4-in-attesa-collega.png');
  await p.keyboard.press('Escape');await wait(400);
  await p.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(4500);
  const oggi=await text(p,'#mt-today-contracts');
  t('1 Oggi: la richiesta in attesa è nel blocco dei contratti con «creato da te: serve un altro utente»',oggi.includes('T-TARDIVA-A')&&oggi.includes('Disdetta tardiva in attesa di conferma')&&oggi.includes('serve un altro utente'),oggi.slice(0,300));
  await shot(p,'disdetta-1440-5-oggi-collega.png');
  t('1 nessun errore di pagina (collega)',p.problems.length===0,p.problems.join(' | '));

  /* ---------- 2 · capo conferma ---------- */
  const q=await session(browser,...CAPO,1440,1000);
  await q.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(4500);
  const o2=await text(q,'#mt-today-contracts');
  t('2 capo: in Oggi vede la richiesta senza «creato da te»',o2.includes('T-TARDIVA-A')&&o2.includes('Disdetta tardiva in attesa di conferma')&&!o2.includes('creato da te'),o2.slice(0,300));
  t('2 capo: ha «Conferma la disdetta tardiva»',await click(q,'T-TARDIVA-A','LATE_CONFIRM'));
  d=await kd(q);
  t('2 finestra di conferma: chi ha proposto, la prova, «verifichi il contratto»; nessun campo data',d.open&&d.title.startsWith('Conferma la disdetta tardiva')&&d.sub.includes('proposta da collega')&&d.sub.includes('Raccomandata n. 98.123')&&d.sub.includes('Verifichi il contratto')&&!d.receivedVisible&&!d.sentVisible&&d.ok==='Conferma',JSON.stringify(d));
  await shot(q,'disdetta-1440-6-conferma-capo.png');
  await q.evaluate(()=>document.getElementById('kd-ok').click());await wait(2500);
  const t2=await toast(q);t('2 confermata: avviso con il termine',t2.includes('Disdetta tardiva confermata')&&t2.includes(it(A.term)),t2);
  await q.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(4500);
  const o3=await text(q,'#mt-today-contracts');
  t('2 Oggi: non più «in attesa»; segnala le fatture da contestare o stornare',!o3.includes('in attesa di conferma')&&o3.includes('2 fatture di Pulizie Ceresio SA')&&o3.includes('da contestare o stornare'),o3.slice(0,400));
  await shot(q,'disdetta-1440-7-oggi-capo-fatture.png');
  // the building sheet: state and invoices
  await q.evaluate(()=>{const r=[...document.querySelectorAll('#mt-today-contracts .mt-today-row')].find(r=>r.innerText.includes('da contestare o stornare'));(r.querySelector('button,a')||r).click();});await wait(4500);
  const sheet=await q.evaluate(()=>{const d=document.getElementById('fm-contract-details');const row=[...document.querySelectorAll('#fm-contract-list .fm-contract')].find(r=>r.innerText.includes('T-TARDIVA-A'));
    return {open:d?.open,late:row?.querySelector('.fm-contract-late')?.innerText??null,inv:row?.querySelector('.fm-contract-invoices')?.innerText??null,items:row?[...row.querySelectorAll('.fm-contract-invoices li')].length:0,
      role:row?.querySelector('.fm-contract-invoices')?.getAttribute('role'),labelled:row?.querySelector('.fm-contract-invoices')?.getAttribute('aria-labelledby'),sentence:row?.querySelector('.fm-contract-line')?.innerText};});
  t('2 scheda dell\'edificio: stato «confermata» e riquadro con 2 fatture da contestare',sheet.open&&sheet.late?.includes('Disdetta tardiva confermata da capo')&&sheet.items===2&&sheet.inv.includes('da contestare o stornare')&&sheet.role==='group'&&!!sheet.labelled&&sheet.sentence.includes('Terminato il'),JSON.stringify(sheet));
  await q.evaluate(()=>[...document.querySelectorAll('#fm-contract-list .fm-contract')].find(r=>r.innerText.includes('T-TARDIVA-A'))?.scrollIntoView({block:'center'}));await wait(500);await shot(q,'disdetta-1440-8-scheda-edificio.png');
  t('2 nessun errore di pagina (capo)',q.problems.length===0,q.problems.join(' | '));

  /* ---------- 3 · lettore: vede ma non agisce ---------- */
  const r=await session(browser,...LETTORE,1440,1000);
  await r.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(4500);
  const o4=await text(r,'#mt-today-contracts');
  t('3 lettore: vede la segnalazione, nessun pulsante di decisione',o4.includes('da contestare o stornare')&&(await r.evaluate(()=>document.querySelectorAll('#mt-today-contracts button[data-kd]').length))===0,o4.slice(0,200));

  /* ---------- 4 · il rifiuto e il ritiro, a 390 ---------- */
  const B=seed('T-TARDIVA-B');
  const m=await session(browser,...COLLEGA,390,844);
  t('4 390: scadenzario aperto',await openSchedule(m));
  t('4 390: «Disdetta tardiva» per il secondo contratto',await click(m,'T-TARDIVA-B','LATE'));
  d=await kd(m);t('4 390: finestra con ricezione e prova',d.open&&d.receivedVisible&&d.active==='kd-received',JSON.stringify(d));
  const fits=await m.evaluate(()=>{const dl=document.getElementById('kd-dialog').getBoundingClientRect();return {w:dl.width,vw:innerWidth,sw:document.documentElement.scrollWidth};});
  t('4 390: la finestra sta nello schermo, nessuno scorrimento laterale',fits.w<=fits.vw&&fits.sw<=fits.vw,JSON.stringify(fits));
  await shot(m,'disdetta-390-1-finestra.png');
  await setDate(m,'kd-received',B.lastDay);await m.type('#kd-note','Conferma scritta del 12.11');
  await shot(m,'disdetta-390-2-compilata.png');
  await m.evaluate(()=>document.getElementById('kd-ok').click());await wait(2500);
  await openSchedule(m);
  const rb=await text(m,'#lw-list li');t('4 390: in attesa',rb.includes('Disdetta tardiva in attesa di conferma'),rb.slice(0,200));
  await shot(m,'disdetta-390-3-in-attesa.png');
  t('4 390: «Annulla la richiesta» dal proponente',await click(m,'T-TARDIVA-B','REOPEN'));
  d=await kd(m);t('4 390: finestra di annullo',d.open&&d.title==='Annulla la richiesta'&&d.ok==='Annulla la richiesta',JSON.stringify(d));
  await m.evaluate(()=>document.getElementById('kd-ok').click());await wait(2500);
  await openSchedule(m);
  const rc=await text(m,'#lw-list li');t('4 390: ritirata, il contratto torna proponibile',!rc.includes('Disdetta tardiva in attesa di conferma'),rc.slice(0,200));
  const again=await m.evaluate(()=>[...document.querySelectorAll('#lw-list li')].filter(r=>r.innerText.includes('T-TARDIVA-B')).some(r=>r.querySelector('button[data-kd="LATE"]')));
  t('4 390: «Disdetta tardiva» di nuovo offerta',again);
  // reject by a second person: capo
  await click(m,'T-TARDIVA-B','LATE');await setDate(m,'kd-received',B.lastDay);await m.type('#kd-note','Raccomandata n. 55.001');await m.evaluate(()=>document.getElementById('kd-ok').click());await wait(2500);
  await q.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(4500);
  t('4 capo: «Rifiuta la disdetta tardiva»',await click(q,'T-TARDIVA-B','LATE_REJECT'));
  d=await kd(q);t('4 finestra di rifiuto: motivo obbligatorio',d.open&&d.title.startsWith('Rifiuta la disdetta tardiva')&&d.noteLabel.startsWith('Motivo del rifiuto (obbligatorio)'),JSON.stringify(d));
  await q.evaluate(()=>document.getElementById('kd-ok').click());await wait(600);d=await kd(q);
  t('4 senza motivo: non parte, frase in italiano',d.open&&d.msg.includes('Scrivere il motivo del rifiuto'),JSON.stringify(d));
  await q.type('#kd-note','Avviso di ritorno non trovato');await q.evaluate(()=>document.getElementById('kd-ok').click());await wait(2500);
  const t4=await toast(q);t('4 rifiutata: avviso',t4.includes('rifiutata'),t4);
  // focus returns: Esc closes the window and focus goes back to the button
  await m.evaluate(()=>{location.hash='#manutenzione/oggi?pf=1';});await wait(300);
  t('4 nessun errore di pagina (390)',m.problems.length===0,m.problems.join(' | '));
  /* ---------- 5 · tastiera: Esc e focus ---------- */
  await openSchedule(p);await click(p,'T-TARDIVA-B','LATE');d=await kd(p);
  await p.keyboard.press('Escape');await wait(500);
  const back=await p.evaluate(()=>({open:document.getElementById('kd-dialog').open,tag:document.activeElement?.tagName,kd:document.activeElement?.dataset?.kd}));
  t('5 Esc chiude la finestra e il focus torna sul pulsante «Disdetta tardiva»',!back.open&&back.tag==='BUTTON'&&back.kd==='LATE',JSON.stringify(back));
}finally{await browser.close();}
console.log(`\n${oks} ok, ${fails} FAIL`);process.exit(fails?1:0);
