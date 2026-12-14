/** Universal search (Ctrl/Cmd+K): portfolio buildings, interventions and commands in one field,
 *  with the public REA address search as the last entry. DOM API only, no inline styles (CSP). */
import {STATE_LABEL,matchCommands,searchBuildings,stateGlyph,type BuildingState,type MapBuilding,type PaletteCommand} from './map-status';
import {orderCode,statusLabel} from './maintenance-model';

export type PaletteHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  portfolio:()=>number|null;
  canWrite:()=>boolean;
  buildings:()=>readonly MapBuilding[];
  stateOf:(building:number)=>BuildingState|null;
  selectBuilding:(building:number)=>void;
  openOrder:(order:number,building:number|null)=>void;
  openWorkspace:(section:'today'|'orders'|'costs'|'energy'|'state')=>void;
  newOrder:()=>void;
  newInvoice:()=>void;
  searchRegistry:(query:string)=>void;
  toggleTheme:()=>void;
};
type Item={group:string;label:string;sub:string;state?:BuildingState|null;run:()=>void};
type OrderHit={id:number;title:string;status:string;building_id?:number|null;building_name?:string|null};
type Command=PaletteCommand&{needsLogin:boolean;needsWrite?:boolean;run:()=>void};

let h:PaletteHooks|null=null;
let items:Item[]=[];
let active=0;
let seq=0;
let timer:number|null=null;
let orders:OrderHit[]=[];

const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text=''){const n=document.createElement(tag);if(cls)n.className=cls;if(text)n.textContent=text;return n;}

function commands():Command[]{
  if(!h)return [];
  const hk=h;
  return [
    {id:'today',label:'Apri Oggi',keywords:'gestionale urgenze allarmi scadenze approvazioni',needsLogin:true,run:()=>hk.openWorkspace('today')},
    {id:'orders',label:'Apri Interventi',keywords:'gestionale manutenzione ordini lista bacheca',needsLogin:true,run:()=>hk.openWorkspace('orders')},
    {id:'costs',label:'Apri Costi',keywords:'gestionale budget fatture speso spesa csv esporta',needsLogin:true,run:()=>hk.openWorkspace('costs')},
    {id:'energy',label:'Apri Energia',keywords:'gestionale telemetria contatori consumi soglie allarmi letture',needsLogin:true,run:()=>hk.openWorkspace('energy')},
    {id:'state',label:'Apri Stato e investimenti',keywords:'gestionale immobiliare conservazione componenti vita utile piano fondo rinnovamento',needsLogin:true,run:()=>hk.openWorkspace('state')},
    {id:'new',label:'Nuovo intervento',keywords:'segnala guasto crea ordine',needsLogin:true,needsWrite:true,run:()=>hk.newOrder()},
    {id:'invoice',label:'Nuova fattura',keywords:'registra fattura costo spesa fornitore bolletta nota inserisci',needsLogin:true,needsWrite:true,run:()=>hk.newInvoice()},
    {id:'theme',label:'Cambia tema chiaro / scuro',keywords:'colori notte',needsLogin:false,run:()=>hk.toggleTheme()}];
}
function build(query:string){
  if(!h)return;
  const q=query.trim();const pid=h.portfolio();const out:Item[]=[];
  if(pid!==null){
    for(const b of searchBuildings(q,h.buildings(),5)){
      const state=h.stateOf(b.id);
      out.push({group:'Edifici del portafoglio',label:b.name||`EGID ${b.egid??'—'}`,state,
        sub:[b.municipality,b.egid!==null?`EGID ${b.egid}`:'',state?STATE_LABEL[state]:''].filter(Boolean).join(' · '),
        run:()=>h?.selectBuilding(b.id)});
    }
    for(const o of orders)out.push({group:'Interventi',label:`${orderCode(o.id)} · ${o.title}`,
      sub:[statusLabel(o.status),o.building_name??''].filter(Boolean).join(' · '),run:()=>h?.openOrder(o.id,o.building_id??null)});
  }
  for(const c of matchCommands(q,commands())){
    if((c.needsLogin&&pid===null)||(c.needsWrite&&!h.canWrite()))continue;
    out.push({group:'Comandi',label:c.label,sub:'',run:c.run});
  }
  if(q)out.push({group:'Registro federale REA',label:`Cerca «${q}» tra indirizzi ed EGID`,sub:'Tutti gli edifici del registro, anche fuori dal portafoglio',
    run:()=>h?.searchRegistry(q)});
  items=out;active=Math.min(active,Math.max(0,items.length-1));
  render(q);
}
function render(q:string){
  const list=$('sh-palette-list');list.replaceChildren();
  let group='';
  items.forEach((it,i)=>{
    if(it.group!==group){group=it.group;const g=el('li','sh-pal-group',group);g.setAttribute('role','presentation');list.append(g);}
    const li=el('li','sh-pal-item');li.id=`sh-pal-${i}`;li.setAttribute('role','option');li.setAttribute('aria-selected',String(i===active));
    if(it.state){const dot=el('span','sh-pal-state');dot.append(stateGlyph(it.state,16));li.append(dot);}
    const text=el('span','sh-pal-text');text.append(el('span','sh-pal-label',it.label));if(it.sub)text.append(el('span','sh-pal-sub',it.sub));
    li.append(text);
    li.addEventListener('click',()=>choose(i));
    li.addEventListener('mousemove',()=>{if(active!==i){active=i;mark();}});
    list.append(li);
  });
  if(!items.length)list.append(el('li','sh-pal-empty',q?'Nessun risultato.':'Scrivi per cercare edifici, interventi o comandi.'));
  mark();
}
function mark(){
  const input=$<HTMLInputElement>('sh-palette-input');
  document.querySelectorAll('#sh-palette-list .sh-pal-item').forEach((n,i)=>n.setAttribute('aria-selected',String(i===active)));
  if(items.length){input.setAttribute('aria-activedescendant',`sh-pal-${active}`);$(`sh-pal-${active}`)?.scrollIntoView({block:'nearest'});}
  else input.removeAttribute('aria-activedescendant');
}
function choose(i:number){
  const it=items[i];if(!it)return;
  $<HTMLDialogElement>('sh-palette').close();
  it.run();
}
async function searchOrders(query:string){
  const q=query.trim();const pid=h?.portfolio()??null;const my=++seq;
  if(!h||pid===null||q.length<2){orders=[];build(query);return;}
  try{
    const data=await h.request<{orders:OrderHit[]}>(`/api/fm/${pid}/orders?q=${encodeURIComponent(q)}&page=1&page_size=5`);
    if(my!==seq)return;
    orders=data.orders;
  }catch{if(my!==seq)return;orders=[];}
  build($<HTMLInputElement>('sh-palette-input').value);
}
export function openPalette(){
  if(!h)return;
  const dialog=$<HTMLDialogElement>('sh-palette');if(dialog.open)return;
  const input=$<HTMLInputElement>('sh-palette-input');input.value='';orders=[];active=0;++seq;
  build('');dialog.showModal();input.focus();
}
export function initPalette(hooks:PaletteHooks){
  h=hooks;
  const input=$<HTMLInputElement>('sh-palette-input');
  input.addEventListener('input',()=>{
    active=0;build(input.value);
    if(timer!==null)window.clearTimeout(timer);
    timer=window.setTimeout(()=>void searchOrders(input.value),180);
  });
  input.addEventListener('keydown',ev=>{
    if(ev.key==='ArrowDown'||ev.key==='ArrowUp'){
      ev.preventDefault();if(!items.length)return;
      active=(active+(ev.key==='ArrowDown'?1:items.length-1))%items.length;mark();
    }else if(ev.key==='Enter'){ev.preventDefault();choose(active);}
  });
  const dialog=$<HTMLDialogElement>('sh-palette');
  dialog.addEventListener('click',ev=>{if(ev.target===dialog)dialog.close();});
}
