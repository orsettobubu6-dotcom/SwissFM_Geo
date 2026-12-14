/** v0.4.6 · "Nuova fattura" from anywhere, and one-click verification.
 *  The window opens above the page the user is on (workspace or map) and closes back onto it: nothing navigates.
 *  v0.4.7 · the building is found by typing (name, address, municipality, EGID) with the recent ones first; several
 *  buildings can be ticked and the amount is split in equal parts, by area or by hand; building and service are proposed
 *  from the supplier's last invoice; a possible duplicate is announced while typing.
 *  Everything proposed stays editable and the server applies its own rules at the save. DOM API only (CSP). */
import {chf,fromRappen,swissMax} from './ui-format';
import {listBuildings,rappenText,normalizeAmount,split,toRappen,type InvoiceBuilding,type SplitMode} from './invoice-model';
export type {InvoiceBuilding} from './invoice-model';
export type InvoiceHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  portfolio:()=>number|null;
  /** v0.4.11: its name, written at the top of every window so that the user sees where the action lands. */
  portfolioName:()=>string;
  buildings:()=>readonly InvoiceBuilding[];
  canWrite:()=>boolean;userName:()=>string;
  notice:(message:string,kind?:'error')=>void;
  /** Something changed: the page underneath reloads what it shows. */
  changed:()=>void;
};
type Supplier={name:string;last_date:string;last_building_id:number|null;last_service_code:string|null;last_cost_type:string|null};
type Context={suppliers:Supplier[];recent_buildings:number[];contracts:Array<{service_code:string|null;provider:string;contract_ref:string}>};
type Service={code:string;name:string};
type Twin={id:number;document_ref:string;document_date:string;gross_chf:string;status:string;building:string|null};

let h:InvoiceHooks|null=null;let services:Service[]|null=null;let ctx:Context|null=null;let ctxSeq=0;let autoSupplier='';
let returnFocus:HTMLElement|null=null;
let chosen:number[]=[];let mode:SplitMode='equal';let manual=new Map<number,string>();let fromContext:number|null=null;
let proposedBuilding=false;let proposedService=false;let dupSeq=0;let dupTimer:number|null=null;
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;
}
const todayIso=()=>{const d=new Date();return `${d.getFullYear()}-${String(d.getMonth()+1).padStart(2,'0')}-${String(d.getDate()).padStart(2,'0')}`;};
const itDate=(iso:string)=>{const [y,m,d]=iso.split('-');return `${d}.${m}.${y}`;};
const errorText=(e:unknown)=>e instanceof Error?e.message:String(e);
const key=()=>crypto.randomUUID()+':swissfm-inv';
const fold=(v:string)=>v.normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().trim();
function post<T>(url:string,body:unknown){return h!.request<T>(url,{method:'POST',headers:{'Idempotency-Key':key()},body:JSON.stringify(body)});}
export {normalizeAmount};
function field<T extends HTMLElement>(id:string){return $<T>(id);}
const byId=(id:number)=>h!.buildings().find(b=>b.id===id);
const STATUS:{[k:string]:string}={PENDING:'da verificare',VERIFIED:'verificata'};

export function initInvoice(hooks:InvoiceHooks){
  h=hooks;
  const dialog=$<HTMLDialogElement>('iv-dialog');const form=$<HTMLFormElement>('iv-form');
  $('iv-cancel').addEventListener('click',()=>dialog.close());
  dialog.addEventListener('close',()=>{returnFocus?.focus();returnFocus=null;});
  field<HTMLInputElement>('iv-bsearch').addEventListener('input',renderBuildingList);
  field<HTMLInputElement>('iv-bsearch').addEventListener('keydown',ev=>{
    // Enter in the search field ticks the first result instead of sending the form.
    if(ev.key!=='Enter')return;ev.preventDefault();
    const first=$('iv-blist').querySelector<HTMLInputElement>('input[type=checkbox]');if(first){first.click();field<HTMLInputElement>('iv-bsearch').value='';renderBuildingList();}
  });
  field<HTMLSelectElement>('iv-service').addEventListener('change',()=>{proposedService=false;proposeFromContract();});
  field<HTMLSelectElement>('iv-cost-type').addEventListener('change',syncServiceRequired);
  field<HTMLInputElement>('iv-date').addEventListener('change',()=>{syncYear();checkDuplicate();});
  field<HTMLInputElement>('iv-supplier').addEventListener('input',()=>{checkDuplicate();});
  field<HTMLInputElement>('iv-supplier').addEventListener('change',()=>{proposeFromSupplier();checkDuplicate();});
  field<HTMLInputElement>('iv-ref').addEventListener('input',checkDuplicate);
  field<HTMLInputElement>('iv-amount').addEventListener('input',()=>{renderShares();checkDuplicate();});
  for(const r of document.querySelectorAll<HTMLInputElement>('input[name="iv-mode"]'))r.addEventListener('change',()=>{if(r.checked){mode=r.value as SplitMode;if(mode==='manual')seedManual();renderShares();}});
  form.addEventListener('submit',ev=>{ev.preventDefault();void save();});
  const rj=$<HTMLDialogElement>('iv-reject-dialog');
  $('iv-reject-cancel').addEventListener('click',()=>rj.close());
}
function syncServiceRequired(){
  const capex=field<HTMLSelectElement>('iv-cost-type').value==='CAPEX';
  field<HTMLSelectElement>('iv-service').required=!capex;
  $('iv-service-label').textContent=capex?'Servizio (facoltativo per un investimento)':'Servizio';
}
function syncYear(){
  const date=field<HTMLInputElement>('iv-date').value;const sel=field<HTMLSelectElement>('iv-year');
  const y=/^\d{4}/.test(date)?Number(date.slice(0,4)):new Date().getFullYear();
  sel.replaceChildren(...[y-1,y,y+1].map(v=>new Option(String(v),String(v),false,v===y)));
}
// ------------------------------------------------------------------ buildings: search, tick, split
function label(b:InvoiceBuilding){return [b.name||`EGID ${b.egid??'—'}`,b.municipality,b.egid!==null?`EGID ${b.egid}`:''].filter(Boolean).join(' · ');}
function toggle(id:number,on:boolean){
  if(on&&!chosen.includes(id))chosen.push(id);
  if(!on){chosen=chosen.filter(x=>x!==id);manual.delete(id);}
  proposedBuilding=false;
  if(chosen.length<2)mode='equal';
  renderChosen();renderBuildingList();renderShares();void loadContext();
}
function renderBuildingList(){
  if(!h)return;const list=$('iv-blist');list.replaceChildren();
  const q=field<HTMLInputElement>('iv-bsearch').value;const all=h.buildings();
  const rows=listBuildings(q,all,ctx?.recent_buildings??[],8);
  for(const r of rows){
    const li=el('li');const lab=el('label','iv-bitem');const cb=el('input');cb.type='checkbox';cb.checked=chosen.includes(r.building.id);cb.value=String(r.building.id);
    cb.addEventListener('change',()=>toggle(r.building.id,cb.checked));
    const text=el('span','iv-bname');text.append(el('strong','',r.building.name||`EGID ${r.building.egid??'—'}`),
      el('span','iv-bsub',[r.building.municipality,r.building.egid!==null?`EGID ${r.building.egid}`:''].filter(Boolean).join(' · ')));
    lab.append(cb,text);if(r.recent&&q.trim()==='')lab.append(el('span','iv-tag','recente'));
    li.append(lab);list.append(li);
  }
  const more=$('iv-bmore');
  if(!rows.length){more.hidden=false;more.textContent=q.trim()?`Nessun edificio del portafoglio corrisponde a «${q.trim()}».`:'Nessun edificio.';}
  else if(q.trim()===''&&all.length>rows.length){more.hidden=false;more.textContent=`Altri ${all.length-rows.length} edifici: scrivere per cercare.`;}
  else more.hidden=true;
}
function renderChosen(){
  const box=$('iv-chosen');box.replaceChildren();
  for(const id of chosen){
    const b=byId(id);if(!b)continue;const chip=el('span','iv-chip');chip.append(el('span','',b.name||`EGID ${b.egid??'—'}`));
    const x=el('button','iv-chip-x','×');x.type='button';x.setAttribute('aria-label',`Togli ${b.name}`);x.addEventListener('click',()=>toggle(id,false));chip.append(x);box.append(chip);
  }
  if(!chosen.length)box.append(el('span','iv-none','Nessun edificio scelto'));
  const hint=$('iv-building-hint');
  if(chosen.length===1&&proposedBuilding){hint.hidden=false;hint.textContent='Edificio proposto dall’ultima fattura di questo fornitore. Si può cambiare.';}
  else if(chosen.length===1&&fromContext===chosen[0]){hint.hidden=false;hint.textContent='Proposto perché è l’edificio su cui si sta lavorando.';}
  else hint.hidden=true;
}
function seedManual(){
  // Typing by hand starts from the shares currently shown, so nothing has to be retyped.
  const total=toRappen(field<HTMLInputElement>('iv-amount').value);const areas=chosen.map(id=>byId(id)?.area_gf_m2??null);
  const base=split(total,'equal',areas,[]);chosen.forEach((id,i)=>{if(!manual.has(id))manual.set(id,total===null?'':rappenText(base.parts[i]??0));});
}
function currentSplit(){
  const total=toRappen(field<HTMLInputElement>('iv-amount').value);const areas=chosen.map(id=>byId(id)?.area_gf_m2??null);
  return {total,state:split(total,mode,areas,chosen.map(id=>toRappen(manual.get(id)??'')))};
}
function renderShares(){
  const box=$('iv-split');box.hidden=chosen.length<2;if(chosen.length<2)return;
  for(const r of document.querySelectorAll<HTMLInputElement>('input[name="iv-mode"]'))r.checked=r.value===mode;
  const missing=chosen.map(byId).filter(b=>b&&!(b.area_gf_m2&&b.area_gf_m2>0)).map(b=>b!.name);
  const area=document.querySelector<HTMLInputElement>('input[name="iv-mode"][value="area"]')!;area.disabled=missing.length>0;
  $('iv-area-note').textContent=missing.length?`Per superficie non disponibile: manca la superficie lorda di ${missing.join(', ')}.`:'';
  if(mode==='area'&&missing.length){mode='equal';for(const r of document.querySelectorAll<HTMLInputElement>('input[name="iv-mode"]'))r.checked=r.value===mode;}
  const {total,state}=currentSplit();const rows=$('iv-shares');
  // The rows are rebuilt only when the set of buildings changes, so that typing an amount never loses the focus.
  if(rows.dataset.ids!==chosen.join(',')){
    rows.replaceChildren();rows.dataset.ids=chosen.join(',');
    chosen.forEach(id=>{
      const b=byId(id)!;const row=el('div','iv-share');const name=el('span','iv-share-name');
      name.append(el('strong','',b.name),el('span','iv-bsub',b.area_gf_m2&&b.area_gf_m2>0?`${swissMax(b.area_gf_m2,1)} m²`:'superficie non registrata'));
      const input=el('input','iv-share-amount');input.inputMode='decimal';input.autocomplete='off';input.dataset.building=String(id);input.setAttribute('aria-label',`Importo per ${b.name}`);
      input.addEventListener('input',()=>{mode='manual';chosen.forEach(other=>{if(!manual.has(other))manual.set(other,(rows.querySelector<HTMLInputElement>(`input[data-building="${other}"]`)?.value)??'');});manual.set(id,input.value);renderShares();});
      row.append(name,input);rows.append(row);
    });
  }
  chosen.forEach((id,i)=>{
    const input=rows.querySelector<HTMLInputElement>(`input[data-building="${id}"]`);if(!input||document.activeElement===input)return;
    input.value=mode==='manual'?(manual.get(id)??''):total===null?'':rappenText(state.parts[i]??0);
  });
  const sum=$('iv-split-total');sum.textContent=state.message;sum.dataset.ok=String(state.ok);
}
// ------------------------------------------------------------------ proposals and warnings
function proposeFromContract(){
  const input=field<HTMLInputElement>('iv-supplier');const hint=$('iv-supplier-hint');const code=field<HTMLSelectElement>('iv-service').value;
  const match=chosen.length===1?(ctx?.contracts??[]).filter(c=>c.service_code===code):[];
  // Only when there is exactly one contract for this service, and only into an empty field (or one this window filled itself).
  if(match.length===1&&(input.value.trim()===''||input.value===autoSupplier)){
    input.value=autoSupplier=match[0].provider;hint.textContent=`Fornitore proposto dal contratto ${match[0].contract_ref} in vigore per questo edificio. Si può cambiare.`;hint.hidden=false;checkDuplicate();
  }else if(input.value===autoSupplier&&autoSupplier!==''){input.value='';autoSupplier='';hint.hidden=true;}
  else if(!proposedService)hint.hidden=true;
}
/** The supplier is known: its last invoice proposes the building and the service, only into fields still empty. */
function proposeFromSupplier(){
  const name=fold(field<HTMLInputElement>('iv-supplier').value);if(!name||!ctx)return;
  const known=ctx.suppliers.find(s=>fold(s.name)===name);if(!known)return;
  const said:string[]=[];
  if(chosen.length===0&&known.last_building_id!==null&&byId(known.last_building_id)){
    chosen=[known.last_building_id];proposedBuilding=true;renderChosen();renderBuildingList();renderShares();void loadContext();said.push('edificio');
  }
  const ssel=field<HTMLSelectElement>('iv-service');
  if(ssel.value===''&&known.last_service_code&&[...ssel.options].some(o=>o.value===known.last_service_code)){
    if(known.last_cost_type==='OPEX'||known.last_cost_type==='CAPEX'){field<HTMLSelectElement>('iv-cost-type').value=known.last_cost_type;syncServiceRequired();}
    ssel.value=known.last_service_code;proposedService=true;said.push('servizio');
  }
  if(said.length){const hint=$('iv-supplier-hint');hint.hidden=false;
    hint.textContent=`${said.join(' e ')[0].toUpperCase()}${said.join(' e ').slice(1)} ${said.length>1?'proposti':'proposto'} dall’ultima fattura di ${known.name} (${itDate(known.last_date)}). Si ${said.length>1?'possono':'può'} cambiare.`;}
}
function checkDuplicate(){
  if(dupTimer!==null)window.clearTimeout(dupTimer);
  dupTimer=window.setTimeout(()=>void runDuplicate(),350);
}
async function runDuplicate(){
  const pid=h?.portfolio();const box=$('iv-dup');const mine=++dupSeq;
  const supplier=field<HTMLInputElement>('iv-supplier').value.trim();const ref=field<HTMLInputElement>('iv-ref').value.trim();
  if(!h||pid==null||supplier.length<2){box.hidden=true;return;}
  const amount=normalizeAmount(field<HTMLInputElement>('iv-amount').value);const date=field<HTMLInputElement>('iv-date').value;
  const q=new URLSearchParams({supplier,ref});if(amount)q.set('amount',amount);if(date)q.set('date',date);
  try{
    const r=await h.request<{exact:Twin|null;similar:Twin[]}>(`/api/fm/${pid}/invoice-duplicates?${q}`);if(mine!==dupSeq)return;
    box.replaceChildren();
    const line=(t:Twin)=>`n. ${t.document_ref} del ${itDate(t.document_date)}, CHF ${t.gross_chf}${t.building?`, ${t.building}`:''} (${STATUS[t.status]??t.status})`;
    if(r.exact){box.dataset.level='exact';box.append(el('strong','','Questa fattura è già registrata: '),document.createTextNode(line(r.exact)+'. Non verrà salvata una seconda volta.'));}
    else if(r.similar.length){box.dataset.level='similar';box.append(el('strong','','Possibile doppione: '),
      document.createTextNode(`stesso fornitore e stesso importo a pochi giorni di distanza — ${r.similar.map(line).join('; ')}. Se è un’altra fattura si può proseguire.`));}
    box.hidden=!(r.exact||r.similar.length);
  }catch{box.hidden=true;/* a warning only: the save applies the real rule */}
}
async function loadContext(){
  const pid=h?.portfolio();const b=chosen.length===1?chosen[0]:null;const mine=++ctxSeq;
  if(!h||pid==null)return;
  try{
    const data=await h.request<Context>(`/api/fm/${pid}/invoice-context${b?`?building=${b}`:''}`);if(mine!==ctxSeq)return;
    const first=ctx===null;ctx=data;const list=$('iv-suppliers');list.replaceChildren();
    const names=[...new Set([...data.contracts.map(c=>c.provider),...data.suppliers.map(s=>s.name)])];
    for(const n of names){const o=el('option');o.value=n;list.append(o);}
    if(first)renderBuildingList();
    proposeFromContract();
  }catch{/* suggestions only: the form works without them */}
}
/** Opens the window above the current page. `building` is the one the user is on, if any; `supplier` a known supplier (a contract). */
export async function openInvoice(context:{building?:number|null;supplier?:string|null}={}){
  if(!h)return;const pid=h.portfolio();
  if(pid===null){h.notice('Scegliere prima un portafoglio.');return;}
  if(!h.canWrite()){h.notice('Il profilo di sola lettura non può registrare fatture.');return;}
  const buildings=h.buildings();
  if(!buildings.length){h.notice('Nel portafoglio non ci sono edifici: aggiungerne uno dalla ricerca.');return;}
  const dialog=$<HTMLDialogElement>('iv-dialog');if(dialog.open)return;
  $('iv-pf').textContent=`Portafoglio: ${h.portfolioName()}`;
  returnFocus=document.activeElement instanceof HTMLElement?document.activeElement:null;
  const wanted=context.building!=null&&buildings.some(b=>b.id===context.building)?context.building:null;
  fromContext=wanted;chosen=wanted!==null?[wanted]:buildings.length===1?[buildings[0].id]:[];
  mode='equal';manual=new Map();proposedBuilding=false;proposedService=false;autoSupplier='';ctx=null;
  if(services===null){
    try{services=await h.request<Service[]>('/api/fm/service-codes');}catch{services=[];}
  }
  const ssel=field<HTMLSelectElement>('iv-service');
  ssel.replaceChildren(new Option('Scegliere il servizio…',''),...services.map(s=>new Option(`${s.name} (${s.code})`,s.code)));
  for(const id of ['iv-supplier','iv-ref','iv-amount','iv-bsearch'])field<HTMLInputElement>(id).value='';
  if(context.supplier)field<HTMLInputElement>('iv-supplier').value=context.supplier;
  field<HTMLInputElement>('iv-date').value=todayIso();field<HTMLInputElement>('iv-date').max=todayIso();
  field<HTMLSelectElement>('iv-cost-type').value='OPEX';
  $('iv-supplier-hint').hidden=true;$('iv-dup').hidden=true;$('iv-msg').textContent='';$('iv-shares').dataset.ids='';syncServiceRequired();syncYear();
  renderChosen();renderBuildingList();renderShares();
  field<HTMLButtonElement>('iv-save').disabled=false;
  dialog.showModal();
  (chosen.length?field<HTMLInputElement>('iv-supplier'):field<HTMLInputElement>('iv-bsearch')).focus();
  void loadContext();
}
async function save(){
  if(!h)return;const pid=h.portfolio();if(pid===null)return;
  const msg=$('iv-msg');msg.textContent='';
  const form=$<HTMLFormElement>('iv-form');
  if(!chosen.length){msg.textContent='Scegliere almeno un edificio.';field('iv-bsearch').focus();return;}
  const amount=normalizeAmount(field<HTMLInputElement>('iv-amount').value);
  if(!form.reportValidity())return;
  if(amount===null||Number(amount)<=0){msg.textContent='Importo non valido: scrivere ad esempio 1250.50';field('iv-amount').focus();return;}
  const {state}=currentSplit();
  if(!state.ok){msg.textContent=state.message;return;}
  const date=field<HTMLInputElement>('iv-date').value;const year=Number(field<HTMLSelectElement>('iv-year').value);
  const supplier=field<HTMLInputElement>('iv-supplier').value.trim();const ref=field<HTMLInputElement>('iv-ref').value.trim();
  const evidence=`Fattura ${ref} di ${supplier}, registrata da ${h.userName()} il ${itDate(todayIso())}`;
  const method=chosen.length===1?'DIRECT_DOCUMENTED':mode==='equal'?'EQUAL_SHARES':mode==='area'?'BY_GROSS_FLOOR_AREA':'MANUAL_SPLIT';
  const btn=field<HTMLButtonElement>('iv-save');btn.disabled=true;
  try{
    await post('/api/documents',{portfolio_id:pid,document_type:'INVOICE',supplier,document_ref:ref,document_date:date,gross_chf:amount,evidence_ref:evidence,
      lines:[{line_no:1,cost_type:field<HTMLSelectElement>('iv-cost-type').value,service_code:field<HTMLSelectElement>('iv-service').value||null,gross_chf:amount,
        period_start:`${year}-01-01`,period_end:`${year}-12-31`,
        allocations:chosen.map((id,i)=>({building_id:id,fiscal_year:year,allocated_chf:rappenText(state.parts[i]),allocation_method:method,evidence_ref:evidence}))}]});
    $<HTMLDialogElement>('iv-dialog').close();
    h.notice(chosen.length>1?`Fattura ${ref} registrata su ${chosen.length} edifici (${chf(fromRappen(toRappen(amount)!),2)}). Entra nei costi quando un secondo utente la verifica.`
      :`Fattura ${ref} registrata. Entra nei costi quando un secondo utente la verifica.`);h.changed();
  }catch(e){
    const text=errorText(e);
    msg.textContent=text==='Documento già registrato'?`Il numero ${ref} è già registrato per questo fornitore: controllare che non sia la stessa fattura.`:text;btn.disabled=false;
  }
}

// ------------------------------------------------------------------ verify / reject in one click
export type PendingInvoice={id:number;label:string;created_by_you:boolean};
async function verify(doc:PendingInvoice,button:HTMLButtonElement){
  if(!h)return;const pid=h.portfolio();if(pid===null){h.notice('Scegliere prima un portafoglio.');return;}
  button.disabled=true;
  try{
    await post(`/api/documents/${doc.id}/verify`,{portfolio_id:pid,verification_ref:`Verifica di ${h.userName()} del ${itDate(todayIso())}`});
    h.notice(`${doc.label}: verificata. Ora è nei costi.`);h.changed();
  }catch(e){h.notice(errorText(e),'error');button.disabled=false;}
}
function askReject(doc:PendingInvoice){
  if(!h)return;const dialog=$<HTMLDialogElement>('iv-reject-dialog');const form=$<HTMLFormElement>('iv-reject-form');
  const own=doc.created_by_you;
  $('iv-reject-title').textContent=own?'Ritira la fattura':'Respingi la fattura';
  $('iv-reject-pf').textContent=`Portafoglio: ${h.portfolioName()}`;
  $('iv-reject-sub').textContent=`${doc.label}. Non entra nei costi e resta visibile tra le respinte; il numero torna libero per registrarla corretta.`;
  const reason=$<HTMLInputElement>('iv-reject-reason');reason.value='';$('iv-reject-msg').textContent='';
  const ok=$<HTMLButtonElement>('iv-reject-ok');ok.textContent=own?'Ritira':'Respingi';ok.disabled=false;
  form.onsubmit=async ev=>{
    ev.preventDefault();const pid=h!.portfolio();if(pid===null)return;ok.disabled=true;
    try{
      await post(`/api/documents/${doc.id}/reject`,{portfolio_id:pid,reason:reason.value.trim()});
      dialog.close();h!.notice(`${doc.label}: ${own?'ritirata':'respinta'}.`);h!.changed();
    }catch(e){$('iv-reject-msg').textContent=errorText(e);ok.disabled=false;}
  };
  dialog.showModal();reason.focus();
}
/** Buttons for one pending invoice. The author sees "Ritira" and why "Verifica" is not there; the server checks again anyway. */
export function invoiceActions(doc:PendingInvoice):HTMLElement{
  const box=el('span','iv-actions');
  if(!h||!h.canWrite())return box;
  if(doc.created_by_you){
    box.append(el('span','iv-own','registrata da te: la verifica spetta a un altro utente'));
    const w=el('button','mt-btn mt-small iv-reject','Ritira');w.type='button';w.addEventListener('click',()=>askReject(doc));box.append(w);
    return box;
  }
  const v=el('button','mt-btn mt-small mt-primary iv-verify','Verifica');v.type='button';v.setAttribute('aria-label',`Verifica ${doc.label}`);
  v.addEventListener('click',()=>void verify(doc,v));
  const r=el('button','mt-btn mt-small iv-reject','Respingi');r.type='button';r.setAttribute('aria-label',`Respingi ${doc.label}`);
  r.addEventListener('click',()=>askReject(doc));
  box.append(v,r);return box;
}
