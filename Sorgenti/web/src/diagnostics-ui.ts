/** v0.4.5 · two pages of the workspace: "Diagnostica" (explainable rules over the data already recorded) and
 *  "Registro REA" (differences between the stored building data and the federal register, with the choice to update).
 *  DOM API only (CSP). Every sentence and number shown comes from the server; this file only lays them out. */
import {swissMax} from './ui-format';
import {REA_LABELS} from './rea-codes';

export type DiagnosticsHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  post:<T>(url:string,body:unknown)=>Promise<T>;
  portfolio:()=>number|null;building:()=>number|null;
  chooseBuilding:(id:number|null)=>void;
  notice:(message:string,kind?:'error')=>void;fail:(error:unknown)=>void;errorText:(error:unknown)=>string;
  /** Opens another page of the workspace for a building (energy, costs, orders). */
  open:(section:'energy'|'costs'|'orders',building:number|null)=>void;
};
type Finding={rule:string;severity:'HIGH'|'MEDIUM'|'INFO';building_id:number|null;building:string;subject:string;what:string;value:string|null;reference:string|null;threshold:string|null;since:string|null;section:'energy'|'costs'|'orders';object_id:number|null};
type Rule={code:string;title:string;how:string;status:'ACTIVE'|'INSUFFICIENT_DATA';examined:number;findings:number;reason:string|null};
type Sla={priority:string;done:number;median_days:number|null;with_due_date:number;on_time:number;on_time_share:number|null;open:number};
type Board={buildings:number;generated_at:string;summary:{findings:number;high:number;medium:number;rules_active:number;rules_without_data:number;max_per_rule:number};rules:Rule[];sla_summary:Sla[];findings:Finding[];notice:string};
type Difference={field:string;label:string;stored:string|null;registry:string|null;kind:'NEW'|'CHANGED'|'MISSING_IN_REGISTRY'|'KEPT';applicable:boolean;selected:boolean;severity:string;note:string|null};
type RegItem={building_id:number;egid:number|null;name:string;municipality:string;state:'NEVER'|'OK'|'DIFFERENCES'|'NOT_FOUND'|'NO_EGID';checked_at_utc:string|null;checked_by:string|null;registry_date:string|null;
  last_attempt_utc:string|null;last_error:string|null;known:{field:string;label:string;value:string}[];differences:Difference[];open:number;severity:string};
type Registry={can_check:boolean;can_apply:boolean;batch_size:number;summary:{buildings:number;never:number;ok:number;with_differences:number;not_found:number;no_egid:number;unreachable:number};items:RegItem[];source:string;rule:string};

let h:DiagnosticsHooks|null=null;let seq=0;let ruleFilter='';let busy=false;
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;
}
function badge(text:string,tone:string){const b=el('span','mt-badge dg-badge',text);b.dataset.tone=tone;return b;}
const SEVERITY:{[k:string]:[string,string]}={HIGH:['Da vedere subito','bad'],MEDIUM:['Da controllare','warn'],INFO:['Informazione','info'],NONE:['In ordine','ok']};
const PRIORITY:{[k:string]:string}={URGENT:'Urgente',HIGH:'Alta',NORMAL:'Normale',LOW:'Bassa'};
const SECTION:{[k:string]:string}={energy:'Apri Energia',costs:'Apri Costi',orders:'Apri Interventi'};
function when(utc:string|null):string{
  if(!utc)return '—';const d=new Date(utc);return Number.isNaN(d.getTime())?utc:d.toLocaleString('it-CH',{day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit'});
}
function day(iso:string|null):string{if(!iso)return '—';const [y,m,d]=iso.slice(0,10).split('-');return `${d}.${m}.${y}`;}

export function initDiagnostics(hooks:DiagnosticsHooks){h=hooks;}
export function resetDiagnostics(){seq++;ruleFilter='';for(const id of ['dg-root','rg-root']){const n=document.getElementById(id);if(n)n.replaceChildren();}}

// ------------------------------------------------------------------ Diagnostica
export async function loadDiagnostics(){
  if(!h)return;const root=$('dg-root');const pid=h.portfolio();const mine=++seq;
  if(pid===null){root.replaceChildren(el('p','mt-card en-empty','Selezionare un portafoglio.'));return;}
  if(!root.childElementCount)root.replaceChildren(el('p','mt-muted dg-loading','Analisi in corso…'));
  try{
    const b=h.building();const board=await h.request<Board>(`/api/fm/${pid}/diagnostics${b!==null?`?building=${b}`:''}`);
    if(mine!==seq)return;renderDiagnostics(root,board);
  }catch(e){if(mine!==seq)return;h.fail(e);root.replaceChildren(el('p','mt-card en-empty',h.errorText(e)));}
}
function renderDiagnostics(root:HTMLElement,board:Board){
  root.replaceChildren();
  const top=el('section','mt-card dg-top');
  const s=board.summary;const scope=h!.building()!==null?'questo edificio':`${board.buildings} ${board.buildings===1?'edificio':'edifici'}`;
  top.append(el('h2','dg-h',s.findings===0?'Nessuna segnalazione':`${s.findings} ${s.findings===1?'segnalazione':'segnalazioni'}`));
  const line=el('p','dg-line');
  line.append(badge(`${s.high} da vedere subito`,s.high?'bad':'ok'),badge(`${s.medium} da controllare`,s.medium?'warn':'ok'),
    el('span','mt-muted',` · ${scope} · ${s.rules_active} regole attive${s.rules_without_data?`, ${s.rules_without_data} senza dati sufficienti`:''} · calcolato ${when(board.generated_at)}`));
  top.append(line,el('p','mt-muted dg-notice',board.notice));
  root.append(top);

  const rules=el('section','mt-card dg-rules');rules.setAttribute('aria-label','Regole');
  rules.append(el('h2','dg-h2','Regole'));
  const grid=el('div','dg-rule-grid');
  const all=el('button','dg-rule'+(ruleFilter===''?' is-on':''));all.type='button';all.append(el('strong','','Tutte'),el('span','dg-rule-n',String(s.findings)));
  all.addEventListener('click',()=>{ruleFilter='';renderDiagnostics(root,board);});grid.append(all);
  for(const r of board.rules){
    const b=el('button','dg-rule'+(ruleFilter===r.code?' is-on':''));b.type='button';b.title=r.how;
    b.append(el('strong','',r.title));
    if(r.status==='ACTIVE')b.append(el('span','dg-rule-n',String(r.findings)),el('span','mt-muted dg-rule-sub',`${r.examined} esaminati`));
    else{b.dataset.off='true';b.append(el('span','dg-rule-n','—'),el('span','mt-muted dg-rule-sub','dati insufficienti'));}
    b.addEventListener('click',()=>{ruleFilter=r.code;renderDiagnostics(root,board);});grid.append(b);
  }
  rules.append(grid);
  const picked=board.rules.find(r=>r.code===ruleFilter);
  if(picked){
    const how=el('div','dg-how');how.append(el('strong','','Come funziona · '),document.createTextNode(picked.how));
    if(picked.status!=='ACTIVE'&&picked.reason)how.append(el('p','dg-reason',picked.reason));
    rules.append(how);
  }
  root.append(rules);

  const list=el('section','mt-card dg-list');list.setAttribute('aria-label','Segnalazioni');
  const shown=board.findings.filter(f=>!ruleFilter||f.rule===ruleFilter);
  const total=picked?picked.findings:s.findings;
  list.append(el('h2','dg-h2',picked?picked.title:'Segnalazioni'));
  if(!shown.length)list.append(el('p','mt-muted dg-none',picked&&picked.status!=='ACTIVE'?'Questa regola non ha ancora dati sufficienti: non segnala nulla finché non li ha.':'Nessuna segnalazione.'));
  const titles=new Map(board.rules.map(r=>[r.code,r.title]));
  for(const f of shown){
    const item=el('article','dg-item');item.dataset.severity=f.severity;
    const head=el('div','dg-item-head');
    head.append(badge(SEVERITY[f.severity]?.[0]??f.severity,SEVERITY[f.severity]?.[1]??'info'),el('strong','dg-subject',f.subject));
    if(!ruleFilter)head.append(el('span','mt-muted dg-rule-tag',titles.get(f.rule)??f.rule));
    item.append(head);
    if(f.building)item.append(el('p','mt-muted dg-building',f.building));
    item.append(el('p','dg-what',f.what));
    const facts=el('dl','dg-facts');
    for(const [k,v] of [['Misurato',f.value],['Riferimento',f.reference],['Soglia',f.threshold]] as const)if(v){facts.append(el('dt','',k),el('dd','',v));}
    if(facts.childElementCount)item.append(facts);
    const go=el('button','mt-btn mt-small dg-go',SECTION[f.section]??'Apri');go.type='button';
    go.addEventListener('click',()=>h!.open(f.section,f.building_id));item.append(go);
    list.append(item);
  }
  if(total>shown.length&&shown.length>0)list.append(el('p','mt-muted dg-more',`Mostrate le prime ${shown.length} per gravità; altre ${total-shown.length} non sono elencate (al massimo ${s.max_per_rule} per regola). Scegliere un edificio per restringere.`));
  root.append(list);

  if(!ruleFilter||ruleFilter==='SLA'){
    const sla=el('section','mt-card dg-sla');sla.append(el('h2','dg-h2','Tempi di risoluzione · ultimi 180 giorni'));
    const table=el('table','dg-table');const head=el('tr');for(const t of ['Priorità','Eseguiti','Tempo mediano','Entro la scadenza','Ancora aperti'])head.append(el('th','',t));
    const thead=el('thead');thead.append(head);const body=el('tbody');
    for(const r of board.sla_summary){
      const tr=el('tr');tr.append(el('td','',PRIORITY[r.priority]??r.priority),el('td','',String(r.done)),
        el('td','',r.median_days===null?'—':`${swissMax(r.median_days,1)} giorni`),
        el('td','',r.on_time_share===null?'—':`${Math.round(r.on_time_share*100)}% (${r.on_time} su ${r.with_due_date})`),el('td','',String(r.open)));
      body.append(tr);
    }
    table.append(thead,body);sla.append(table,el('p','mt-muted dg-notice','Tempo dalla creazione dell’intervento al passaggio a «eseguito». La scadenza è quella scritta sull’intervento.'));
    root.append(sla);
  }
}

// ------------------------------------------------------------------ Registro REA
function codeText(field:string,value:string|null):string{
  if(value===null)return '—';
  if(field==='status'||field==='category'||field==='building_class'){const n=Number(value);const label=REA_LABELS[n];return label?`${label} (${value})`:value;}
  return value;
}
export async function loadRegistry(){
  if(!h)return;const root=$('rg-root');const pid=h.portfolio();const mine=++seq;
  if(pid===null){root.replaceChildren(el('p','mt-card en-empty','Selezionare un portafoglio.'));return;}
  if(!root.childElementCount)root.replaceChildren(el('p','mt-muted dg-loading','Caricamento…'));
  try{const data=await h.request<Registry>(`/api/portfolio/${pid}/registry-check`);if(mine!==seq)return;renderRegistry(root,data,pid);}
  catch(e){if(mine!==seq)return;h.fail(e);root.replaceChildren(el('p','mt-card en-empty',h.errorText(e)));}
}
async function runCheck(root:HTMLElement,pid:number,building:number|null){
  if(busy||!h)return;busy=true;
  root.querySelectorAll<HTMLButtonElement>('button').forEach(b=>{b.disabled=true;});
  try{
    const r=await h.post<{requested:number;asked:number;failed:number;stopped:string|null;overview:Registry}>('/api/buildings/registry-check',{portfolio_id:pid,building_id:building});
    busy=false;renderRegistry(root,r.overview,pid);
    h.notice(r.stopped?`Verificati ${r.asked} edifici. ${r.stopped}`:r.failed?`Verificati ${r.asked} edifici; ${r.failed} non raggiunti: il registro non ha risposto.`:`Verificati ${r.asked} ${r.asked===1?'edificio':'edifici'} nel registro federale.`);
  }catch(e){busy=false;h.fail(e);h.notice(h.errorText(e),'error');await loadRegistry();}
}
function renderRegistry(root:HTMLElement,data:Registry,pid:number){
  root.replaceChildren();const s=data.summary;const only=h!.building();
  const top=el('section','mt-card dg-top');
  top.append(el('h2','dg-h',s.buildings===0?'Nessun edificio nel portafoglio':s.never===s.buildings?'Edifici non ancora confrontati con il registro'
    :s.with_differences+s.not_found===0?'Nessuna differenza con il registro':`${s.with_differences+s.not_found} ${s.with_differences+s.not_found===1?'edificio con differenze':'edifici con differenze'}`));
  const line=el('p','dg-line');
  line.append(badge(`${s.ok} in ordine`,'ok'),badge(`${s.with_differences} con differenze`,s.with_differences?'warn':'ok'));
  if(s.not_found)line.append(badge(`${s.not_found} non più nel registro`,'bad'));
  if(s.never)line.append(badge(`${s.never} mai verificati`,'info'));
  if(s.no_egid)line.append(badge(`${s.no_egid} senza EGID`,'info'));
  if(s.unreachable)line.append(badge(`${s.unreachable} non raggiunti`,'warn'));
  top.append(line,el('p','mt-muted dg-notice',data.rule),el('p','mt-muted dg-notice','Fonte: '+data.source+'. Serve internet.'));
  if(data.can_check&&s.buildings>0){
    const go=el('button','mt-btn mt-primary',s.buildings<=data.batch_size?'Verifica ora nel registro':`Verifica i prossimi ${data.batch_size} edifici`);go.type='button';
    go.title=`Il programma interroga il registro per al massimo ${data.batch_size} edifici alla volta, a partire da quelli verificati da più tempo`;
    go.addEventListener('click',()=>void runCheck(root,pid,null));top.append(go);
  }else if(!data.can_check)top.append(el('p','mt-muted dg-notice','Il profilo di sola lettura vede l’ultimo confronto ma non può avviarne uno nuovo.'));
  root.append(top);

  const items=data.items.filter(i=>only===null||i.building_id===only);
  const rank=(i:RegItem)=>i.state==='NOT_FOUND'?0:i.severity==='HIGH'?1:i.state==='DIFFERENCES'?2:i.last_error?3:i.state==='NEVER'?4:5;
  for(const it of [...items].sort((a,b)=>rank(a)-rank(b)||a.name.localeCompare(b.name,'it'))){
    const card=el('section','mt-card dg-reg');card.dataset.state=it.state;
    const head=el('div','dg-item-head');
    const tone=it.state==='NOT_FOUND'?'bad':it.state==='DIFFERENCES'?(it.severity==='HIGH'?'bad':'warn'):it.state==='OK'?'ok':'info';
    const text=it.state==='NOT_FOUND'?'EGID non più nel registro':it.state==='DIFFERENCES'?`${it.open} ${it.open===1?'differenza':'differenze'}`:it.state==='OK'?'In ordine':it.state==='NO_EGID'?'Senza EGID':'Mai verificato';
    head.append(badge(text,tone),el('strong','dg-subject',it.name||`Edificio ${it.building_id}`),el('span','mt-muted dg-rule-tag',[it.municipality,it.egid?`EGID ${it.egid}`:''].filter(Boolean).join(' · ')));
    card.append(head);
    const meta=it.checked_at_utc?`Confrontato ${when(it.checked_at_utc)}${it.checked_by?` da ${it.checked_by}`:''}${it.registry_date?` · stato del registro: ${day(it.registry_date)}`:''}`:it.state==='NO_EGID'?'Senza EGID il confronto non è possibile.':'Non ancora confrontato.';
    card.append(el('p','mt-muted dg-building',meta));
    if(it.last_error)card.append(el('p','dg-reason',`Ultimo tentativo ${when(it.last_attempt_utc)} non riuscito: ${it.last_error}${it.checked_at_utc?' Qui sotto resta l’ultimo confronto riuscito.':''}`));
    if(it.state==='NOT_FOUND')card.append(el('p','dg-what','Il registro federale non restituisce più questo EGID: può essere stato soppresso o sostituito. Nulla è stato modificato; controllare l’edificio con la ricerca per indirizzo.'));
    if(it.known.length){
      const known=el('dl','dg-facts dg-known');
      for(const k of it.known){known.append(el('dt','',k.label),el('dd','',codeText(k.field,k.value)));}
      card.append(el('p','mt-muted dg-building','Dal registro, presi come riferimento:'),known);
    }
    if(it.differences.length){
      const table=el('table','dg-table dg-diff');const hr=el('tr');for(const t of [data.can_apply?'Aggiorna':'','Dato','Salvato','Registro','Nota'])hr.append(el('th','',t));
      const thead=el('thead');thead.append(hr);const body=el('tbody');const boxes:HTMLInputElement[]=[];
      for(const d of it.differences){
        const tr=el('tr');tr.dataset.kind=d.kind;const pick=el('td','dg-pick');
        if(data.can_apply&&d.applicable){const cb=el('input');cb.type='checkbox';cb.checked=d.selected;cb.value=d.field;cb.setAttribute('aria-label',`Aggiorna ${d.label}`);boxes.push(cb);pick.append(cb);}
        const kind=d.kind==='NEW'?'Non ancora registrato':d.kind==='KEPT'?'Valore proprio mantenuto':d.kind==='MISSING_IN_REGISTRY'?'Assente nel registro':'';
        const note=el('td','dg-note');if(kind)note.append(el('em','',kind));if(d.note)note.append(document.createTextNode((kind?'. ':'')+d.note));
        const reg=el('td','dg-new',codeText(d.field,d.registry));if(d.severity==='HIGH')reg.dataset.alert='true';
        tr.append(pick,el('td','dg-field',d.label),el('td','',codeText(d.field,d.stored)),reg,note);body.append(tr);
      }
      table.append(thead,body);card.append(table);
      if(data.can_apply&&boxes.length){
        const actions=el('div','dg-actions');
        const apply=el('button','mt-btn mt-primary','Aggiorna i dati selezionati');apply.type='button';
        const keep=el('button','mt-btn','Mantieni i miei per i selezionati');keep.type='button';keep.title='I valori salvati restano; il registro verrà riproposto solo se cambia';
        const send=async(mode:'fields'|'keep')=>{
          const chosen=boxes.filter(b=>b.checked).map(b=>b.value);if(!chosen.length){h!.notice('Selezionare almeno un dato.');return;}
          apply.disabled=keep.disabled=true;
          try{
            await h!.post('/api/buildings/registry-apply',{portfolio_id:pid,building_id:it.building_id,fields:mode==='fields'?chosen:[],keep:mode==='keep'?chosen:[],checked_at_utc:it.checked_at_utc});
            h!.notice(mode==='fields'?`Aggiornati ${chosen.length} ${chosen.length===1?'dato':'dati'} di «${it.name}» dal registro.`:`Mantenuti i valori propri per ${chosen.length} ${chosen.length===1?'dato':'dati'}.`);
          }catch(e){h!.fail(e);h!.notice(h!.errorText(e),'error');}
          await loadRegistry();
        };
        apply.addEventListener('click',()=>void send('fields'));keep.addEventListener('click',()=>void send('keep'));
        actions.append(apply,keep);card.append(actions);
      }else if(!data.can_apply&&it.open>0)card.append(el('p','mt-muted dg-notice','Solo l’amministratore può aggiornare i dati di un edificio.'));
    }
    const foot=el('div','dg-actions');
    if(data.can_check&&it.egid){const again=el('button','mt-btn mt-small','Verifica questo edificio');again.type='button';again.addEventListener('click',()=>void runCheck(root,pid,it.building_id));foot.append(again);}
    const hist=el('button','mt-btn mt-small','Modifiche applicate');hist.type='button';
    hist.addEventListener('click',async()=>{
      try{
        const r=await h!.request<{items:{label:string;old_value:string|null;new_value:string|null;applied_at_utc:string;applied_by:string|null;field:string}[]}>(`/api/portfolio/${pid}/building/${it.building_id}/registry-history`);
        const box=el('ul','dg-history');
        if(!r.items.length)box.append(el('li','mt-muted','Nessuna modifica applicata dal registro.'));
        for(const c of r.items)box.append(el('li','',`${when(c.applied_at_utc)} · ${c.applied_by??'—'} · ${c.label}: ${codeText(c.field,c.old_value)} → ${codeText(c.field,c.new_value)}`));
        card.querySelector('.dg-history')?.remove();card.append(box);
      }catch(e){h!.fail(e);h!.notice(h!.errorText(e),'error');}
    });
    foot.append(hist);card.append(foot);
    root.append(card);
  }
  if(only!==null&&!items.length)root.append(el('p','mt-card en-empty','Edificio non presente in questo portafoglio.'));
}
