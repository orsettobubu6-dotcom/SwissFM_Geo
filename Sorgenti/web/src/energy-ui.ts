/** "Energia" page of the workspace (v0.3.14): measuring points, today's profile next to its historical
 *  reference, alarm rules, data quality and the path from a reading to the verified return.
 *  DOM API only (CSP: no inline markup or styles); every number comes from /energy/board, nothing is estimated here. */
import {keepRows,mapScope,markRow,reportTally} from './page-map';
import {mapLink} from './map-link';
import {chartTable,nameScroller} from './a11y-ui';
import {dayRows,hourRows} from './a11y-model';
import {swissInt} from './ui-format';
import {clearEnergyReport,energyReportContext,initEnergyReport} from './energy-report-ui';
import {CHART_BOX,POINT_STATE_LABEL,boardBanner,boardKpis,dayChart,flowSteps,formatNumber,localDay,localTime,nowPosition,ruleSentence,ruleState,
  severityLabel,sparkPoints,unitLabel,weekChart,type Banner,type BannerAction,type Board,type BoardFlow,type BoardPoint,type BoardSelected} from './energy-model';

type EnergyOverview={
  year:number;partial:boolean;
  electricity_current_milli:number|null;electricity_previous_milli:number|null;electricity_tone:string;
  heat_current_milli?:number|null;buildings?:Array<{id:number;name:string;municipality?:string;
    electricity_current_milli?:number|null;electricity_tone?:string}>;
  note?:string;baseline:null;target:null;
};
export type EnergyHooks={
  request:<T>(path:string,init?:RequestInit)=>Promise<T>;
  post:<T>(url:string,body:unknown)=>Promise<T>;
  portfolio:()=>number|null;
  building:()=>number|null;
  year:()=>number;
  buildings:()=>ReadonlyArray<{id:number;name:string;municipality:string}>;
  chooseBuilding:(id:number)=>void;
  canAct:()=>boolean;
  evidence:()=>string;
  openOrder:(id:number)=>void;
  notice:(message:string,kind?:'error')=>void;
  fail:(error:unknown,where:string)=>void;
  /** Opens one form of the building drawer on the map (points, readings and rules are created there). */
  openPanel:(building:number,anchor:string)=>void;
  errorText:(error:unknown)=>string;
  /** Closes the workspace and opens this building on the map. */
  showOnMap:(building:number)=>void;
};
let h:EnergyHooks|null=null;
let board:Board|null=null;
let point:number|null=null;
let range:'day'|'week'=loadRange();
let seq=0;
let pending:{action:BannerAction;caseId:number}|null=null;
/** Which of the open alarms of the point the page is showing. */
let flowIndex=0;
function chosenFlow(s:BoardSelected):BoardFlow|null{const list=s.flows??[];return list.length?list[Math.min(flowIndex,list.length-1)]:s.flow;}

const SVG='http://www.w3.org/2000/svg';
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,cls='',text?:string):HTMLElementTagNameMap[K]{
  const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n;
}
function svg(tag:string,attrs:Record<string,string|number>,cls='',text?:string){
  const n=document.createElementNS(SVG,tag);
  for(const [k,v] of Object.entries(attrs))n.setAttribute(k,String(v));
  if(cls)n.setAttribute('class',cls);if(text!==undefined)n.textContent=text;return n;
}
function loadRange():'day'|'week'{try{return localStorage.getItem('swissfm.en.range')==='week'?'week':'day';}catch{return 'day';}}
function glyph(state:BoardPoint['state']){const g=el('span','en-glyph');g.dataset.state=state;g.setAttribute('aria-hidden','true');return g;}

export function resetEnergy(){clearEnergyReport();board=null;point=null;flowIndex=0;++seq;ovData=null;ovPid=null;}
export function snapshotEnergy(){return {energySelected:point};}
export function applyEnergySnapshot(s:{energySelected:number|null}){point=s.energySelected;}


/** v0.4.20: the overview is drawn from what was read, so that it can be drawn again when the map moves (no new request). */
let ovData:EnergyOverview|null=null,ovPid:number|null=null;
function paintOverview(box:HTMLElement,data:EnergyOverview){
  if(!h)return;
  const head=el('div','en-top');
  head.append(el('p','mt-muted','Consumi confermati dell’esercizio, su tutto il portafoglio. Seleziona un edificio per il profilo di oggi, le soglie e gli allarmi.'));
  const kpis=el('div','en-kpis en-overview-kpis');
  const kwh=(milli:number|null)=>{
    if(milli===null||!Number.isFinite(milli))return '—';
    const v=milli/1000;
    return `${swissInt(v)} kWh`;
  };
  const card=(caption:string,value:string,tone?:string)=>{
    const n=el('div','mt-kpi'+(tone==='alert'?' mt-ops-alert':tone==='soon'?' mt-ops-soon':tone==='ok'?' mt-ops-ok':''));
    n.append(el('span','',caption),el('strong','',value));return n;
  };
  kpis.append(
    card('Elettricità (esercizio)',kwh(data.electricity_current_milli),data.electricity_tone),
    card('Elettricità (anno precedente)',kwh(data.electricity_previous_milli)),
    card('Copertura',data.partial?'Parziale':'Completa',data.partial?'soon':'ok'));
  box.replaceChildren(head,kpis);
  if(data.note)box.append(el('p','en-note',data.note));
  const all=h?.buildings()??[];
  const kept=keepRows(all,b=>b.id,mapScope());reportTally(kept.tally); // v0.4.20: only the buildings inside the map, when asked
  const list=kept.rows;
  if(all.length){
    const wrap=el('section','mt-card en-card');
    wrap.append(el('h2','en-h2','Apri il profilo di un edificio'));
    const ul=el('ul','en-overview-list');
    for(const b of list){
      const li=el('li');markRow(li,b.id);
      const btn=el('button','mt-link',b.name+(b.municipality?` · ${b.municipality}`:''));btn.type='button';
      btn.addEventListener('click',()=>h?.chooseBuilding?.(b.id));
      li.append(btn);ul.append(li);
    }
    if(!list.length)wrap.append(el('p','mt-muted','Nessun edificio visibile sulla mappa.'));
    wrap.append(ul);box.append(wrap);
  }
}
export function redrawEnergyForMap(){
  const box=document.getElementById('en-overview');
  if(h&&ovData&&box&&!box.hidden&&ovPid===h.portfolio()&&h.building()===null)paintOverview(box,ovData);
}
async function renderOverview(pid:number){
  if(!h)return;
  const empty=$('en-empty'),body=$('en-body');
  const box=document.getElementById('en-overview')??(()=>{const d=el('div','en-overview');d.id='en-overview';$('mt-panel-energy').prepend(d);return d;})();
  body.hidden=true;empty.hidden=true;box.hidden=false;box.replaceChildren(el('p','mt-muted','Caricamento panoramica del portafoglio…'));
  const my=++seq;
  try{
    const year=h.year();
    const data=await h.request<EnergyOverview>(`/api/fm/${pid}/energy/overview?year=${year}`);
    if(my!==seq)return;
    ovData=data;ovPid=pid;paintOverview(box,data);
  }catch(e){
    if(my!==seq)return;
    const retry=el('button','mt-btn','Riprova');retry.type='button';retry.addEventListener('click',()=>void loadEnergy());
    box.replaceChildren(el('h2','en-empty-title','Panoramica energetica non disponibile'),el('p','mt-muted',String(e instanceof Error?e.message:e)),retry);
  }
}

export async function loadEnergy(){
  if(!h)return;
  const pid=h.portfolio(),bid=h.building();
  energyReportContext(pid,bid);
  const empty=$('en-empty'),body=$('en-body');
  if(pid===null){empty.hidden=true;body.hidden=true;const ov=document.getElementById('en-overview');if(ov)ov.hidden=true;return;}
  if(bid===null){await renderOverview(pid);return;}
  const ov=document.getElementById('en-overview');if(ov)ov.hidden=true;
  const my=++seq;
  if(!board||board.building_id!==bid){point=null;body.hidden=true;empty.hidden=false;empty.replaceChildren(...skeleton());}
  try{
    const data=await h.request<Board>(`/api/fm/${pid}/energy/board?building=${bid}${point!==null?`&point=${point}`:''}`);
    if(my!==seq)return;
    board=data;point=data.selected?.point_id??null;
    render();
  }catch(e){
    if(my!==seq)return;
    board=null;body.hidden=true;empty.hidden=false;
    const retry=el('button','mt-btn','Riprova');retry.type='button';retry.addEventListener('click',()=>void loadEnergy());
    empty.replaceChildren(el('h2','en-empty-title','Dati energetici non disponibili'),el('p','mt-muted',h.errorText(e)),retry);
    h.fail(e,'');
  }
}
function skeleton(){return [0,1,2,0].map(w=>{const d=el('div','mt-skel');d.dataset.w=String(w);d.setAttribute('aria-hidden','true');return d;});}
function renderChooser(){
  if(!h)return;
  const empty=$('en-empty');$('en-body').hidden=true;empty.hidden=false;
  const list=h.buildings();
  const box=el('div','en-choose');
  for(const b of list.slice(0,12)){
    const btn=el('button','mt-btn en-choose-btn');btn.type='button';
    btn.append(el('strong','',b.name),el('span','mt-muted',b.municipality));
    btn.addEventListener('click',()=>h?.chooseBuilding(b.id));box.append(btn);
  }
  empty.replaceChildren(el('h2','en-empty-title','Scegli un edificio'),
    el('p','mt-muted',list.length?'La telemetria si legge un edificio alla volta: scegline uno qui o dal selettore in alto.'
      :'Nessun edificio in questo portafoglio per l’esercizio selezionato.'),box);
}

function render(){
  const ov=document.getElementById('en-overview');if(ov)ov.hidden=true;

  if(!h||!board)return;
  const empty=$('en-empty'),body=$('en-body');
  if(!board.points.length){
    body.hidden=true;empty.hidden=false;
    const setup=el('button','mt-btn mt-primary','Configura il primo punto di misura');setup.type='button';setup.hidden=!h.canAct();
    setup.addEventListener('click',()=>{const b=h?.building();if(b!==null&&b!==undefined)h?.openPanel(b,'tel-device-form');});
    empty.replaceChildren(el('h2','en-empty-title','Nessun punto di misura'),
      el('p','mt-muted','Questo edificio non ha ancora contatori o sensori registrati. Si configurano nella scheda dell’edificio: dispositivo, punto di misura, poi le letture.'),setup);
    return;
  }
  empty.hidden=true;body.hidden=false;
  const selected=board.selected;
  const current=board.points.find(p=>p.id===selected?.point_id)??board.points[0];
  $('en-sub').textContent=`Aggiornato ${localDay(board.as_of_utc,board.local_date)} · ${board.points.length===1?'1 punto di misura':`${board.points.length} punti di misura`}`;
  $('en-range-day').setAttribute('aria-pressed',String(range==='day'));$('en-range-week').setAttribute('aria-pressed',String(range==='week'));
  $<HTMLButtonElement>('en-map').hidden=!(h.building()!==null);
  $<HTMLButtonElement>('en-evaluate').hidden=!h.canAct();$<HTMLButtonElement>('en-setup').hidden=!h.canAct();$<HTMLButtonElement>('en-rules-setup').hidden=!h.canAct();
  renderPoints(current);
  if(!selected){$('en-banner').hidden=true;return;}
  renderBanner(boardBanner(current,selected,board.local_date,{flow:chosenFlow(selected),worker:board.evaluation_worker===true}),selected);
  renderChart(current,selected);
  renderRules(selected);renderQuality(selected);renderFlow(selected);
}
function renderPoints(current:BoardPoint){
  const box=$('en-points');box.replaceChildren();
  for(const p of board?.points??[]){
    const b=el('button','en-point');b.type='button';b.setAttribute('aria-pressed',String(p.id===current.id));b.dataset.state=p.state;
    const text=el('span','en-point-text');
    const name=el('span','en-point-name');name.append(glyph(p.state),el('span','',p.label));
    const value=p.data_state==='UNAVAILABLE'||p.latest_value===null?'Nessun dato'
      :p.reading_kind==='CUMULATIVE'?`${formatNumber(p.spark?lastOf(p.spark):null)} ${unitLabel(p.rate_unit)}`.replace('— ','—')
      :`${formatNumber(p.latest_value)} ${unitLabel(p.unit_code)}`;
    text.append(name,el('span','en-point-value',value.startsWith('—')?'Nessun dato oggi':value),
      el('span','en-point-state',p.open_cases>0?(p.open_cases===1?'1 allarme aperto':`${p.open_cases} allarmi aperti`):POINT_STATE_LABEL[p.state]));
    b.append(text);
    const pts=sparkPoints(p.spark);
    if(pts){const s=svg('svg',{viewBox:'0 0 100 36',preserveAspectRatio:'none','aria-hidden':'true'},'en-spark');
      s.append(svg('polyline',{points:pts,'vector-effect':'non-scaling-stroke'},'en-spark-line'));b.append(s);}
    b.addEventListener('click',()=>{if(point===p.id)return;point=p.id;flowIndex=0;void loadEnergy();});
    box.append(b);
  }
}
const lastOf=(a:ReadonlyArray<number|null>)=>{for(let i=a.length-1;i>=0;i--){const v=a[i];if(v!==null)return v;}return null;};
function renderBanner(b:Banner,s:BoardSelected){
  const box=$('en-banner');box.hidden=false;box.dataset.tone=b.tone;box.replaceChildren();
  const mark=el('span','en-banner-mark');mark.setAttribute('aria-hidden','true');
  const icon=svg('svg',{viewBox:'0 0 24 24',width:18,height:18,fill:'none',stroke:'currentColor','stroke-width':2.5,'stroke-linecap':'round','stroke-linejoin':'round'});
  icon.append(svg('path',{d:b.tone==='ok'?'M20 6 9 17l-5-5':'M12 7v6M12 16.5v.5'}));mark.append(icon);
  const text=el('div','en-banner-text');text.append(el('strong','',b.title),el('span','',b.text));
  box.append(mark,text);
  const open=(s.flows??[]).filter(f=>f.status==='RAISED'||f.status==='ACKNOWLEDGED');
  if(open.length>1){
    // More than one alarm open on the same point: each one can be reached and handled.
    const at=Math.min(flowIndex,open.length-1);const nav=el('div','en-banner-nav');nav.setAttribute('role','group');nav.setAttribute('aria-label','Allarmi aperti su questo punto');
    const step=(delta:number,label:string,d:string)=>{const btn=el('button','en-banner-step');btn.type='button';btn.setAttribute('aria-label',label);
      const i=svg('svg',{viewBox:'0 0 24 24',width:16,height:16,fill:'none',stroke:'currentColor','stroke-width':2.5,'stroke-linecap':'round','stroke-linejoin':'round','aria-hidden':'true'});
      i.append(svg('path',{d}));btn.append(i);btn.addEventListener('click',()=>{flowIndex=(at+delta+open.length)%open.length;render();});return btn;};
    nav.append(step(-1,'Allarme precedente','M15 18l-6-6 6-6'),el('span','',`${at+1} di ${open.length}`),step(1,'Allarme successivo','M9 18l6-6-6-6'));text.append(nav);
  }
  if(!h?.canAct()&&b.primary?.action!=='OPEN_ORDER')return;
  const actions=el('div','en-banner-actions');
  for(const [a,cls] of [[b.primary,'mt-btn mt-primary'],[h?.canAct()?b.secondary:null,'mt-btn']] as const){
    if(!a)continue;
    const btn=el('button',cls,a.label);btn.type='button';btn.addEventListener('click',()=>act(a.action,s));actions.append(btn);
  }
  if(actions.childElementCount)box.append(actions);
}
function renderChart(current:BoardPoint,s:BoardSelected){
  const host=$('en-chart'),kpis=$('en-kpis'),legend=$('en-legend'),note=$('en-note');
  host.replaceChildren();kpis.replaceChildren();legend.replaceChildren();
  $('en-chart-sub').textContent=current.label;
  if(!s.analysable||!s.hours||!s.days){
    $('en-chart-title').textContent='Profilo non disponibile';
    host.append(el('p','en-chart-empty',s.reason??'Profilo non disponibile per questo punto.'));note.textContent='';return;
  }
  for(const k of boardKpis(s)){
    const d=el('div','en-kpi');d.dataset.tone=k.tone;d.append(el('span','en-kpi-label',k.label),el('strong','',k.value),el('span','en-kpi-note',k.note));kpis.append(d);
  }
  const rate=unitLabel(s.rate_unit);const B=CHART_BOX;let table:HTMLElement|null=null;
  const root=svg('svg',{viewBox:'0 0 760 256',role:'img'},'en-svg');
  const defs=svg('defs',{});const pat=svg('pattern',{id:'en-hatch',width:8,height:8,patternUnits:'userSpaceOnUse',patternTransform:'rotate(45)'});
  pat.append(svg('rect',{width:8,height:8},'en-hatch-bg'),svg('line',{x1:0,y1:0,x2:0,y2:8},'en-hatch-line'));defs.append(pat);root.append(defs);
  const axis=(ticks:number[],unit:string)=>ticks.forEach((t,i)=>{
    const y=Math.round((B.y0-(B.y0-B.y1)*i/(ticks.length-1))*10)/10;
    root.append(svg('line',{x1:B.x0,y1:y,x2:B.x1,y2:y},i===0?'en-axis':'en-grid-line'),
      svg('text',{x:B.x0-8,y:y+4,'text-anchor':'end'},'en-tick',i===ticks.length-1?`${formatNumber(t)} ${unit}`:formatNumber(t)));});
  if(range==='day'){
    $('en-chart-title').textContent='Profilo di oggi';
    const c=dayChart(s.hours,s.thresholds,nowPosition(board!.as_of_utc,board!.local_hour),s.rate_unit??'');
    root.setAttribute('aria-label',`Profilo orario di oggi di ${current.label}: picco ${formatNumber(s.peak_rate??null)} ${rate}`+
      (c.thresholds.length?`, soglia ${c.thresholds.find(t=>t.primary)?.label??''}`:''));
    axis(c.ticks,rate);
    table=chartTable(`Profilo orario di oggi di ${current.label}`,['Ora','Misurato','Fascia abituale'],hourRows(s.hours,rate));
    for(const g of c.gaps)root.append(svg('rect',{x:g.x,y:B.y1,width:g.width,height:B.y0-B.y1,fill:'url(#en-hatch)'}));
    if(c.band)root.append(svg('polygon',{points:c.band},'en-band'));
    if(c.reference)root.append(svg('polyline',{points:c.reference},'en-reference'));
    for(const o of c.over)root.append(svg('polygon',{points:o},'en-over'));
    for(const t of c.thresholds){
      root.append(svg('line',{x1:B.x0,y1:t.y,x2:B.x1,y2:t.y},t.primary?'en-threshold en-threshold-primary':'en-threshold'),
        svg('text',{x:B.x1,y:t.y-6,'text-anchor':'end'},t.primary?'en-threshold-label en-threshold-label-primary':'en-threshold-label',t.label));
    }
    for(const seg of c.segments)root.append(seg.includes(' ')?svg('polyline',{points:seg},'en-line'):svg('circle',{cx:seg.split(',')[0],cy:seg.split(',')[1],r:3},'en-dot-solid'));
    root.append(svg('line',{x1:c.nowX,y1:B.y1,x2:c.nowX,y2:B.y0},'en-now'),
      svg('text',{x:Math.min(c.nowX,B.x1-34),y:B.y1-8,'text-anchor':'middle'},'en-now-label',`ora ${localTime(board!.as_of_utc)}`));
    if(c.last)root.append(svg('circle',{cx:c.last.x,cy:c.last.y,r:4.5},'en-dot'));
    const primary=c.thresholds.find(t=>t.primary);
    if(c.peak&&primary&&s.thresholds&&c.peak.y<primary.y){
      const left=c.peak.x-178>=B.x0+4;const x=left?c.peak.x-178:Math.min(c.peak.x+14,B.x1-164),y=Math.max(c.peak.y-34,B.y1-4);
      const top=s.peak_rate??c.peak.value;
      const th=s.thresholds.reduce((a,t)=>t.rule_code&&primary.label.startsWith(t.rule_code)?t.value:a,0);
      root.append(svg('circle',{cx:c.peak.x,cy:c.peak.y,r:7},'en-peak'),svg('rect',{x,y,width:164,height:40,rx:8},'en-callout'),
        svg('text',{x:x+10,y:y+17},'en-callout-title',`Picco ${s.peak_at_utc?localTime(s.peak_at_utc):String(c.peak.hour).padStart(2,'0')+':00'} · ${formatNumber(top)} ${rate}`),
        svg('text',{x:x+10,y:y+32},'en-callout-text',th>0?`+${formatNumber((top/th-1)*100,0)}% sulla soglia`:'oltre la soglia'));
    }
    for(const hour of [0,3,6,9,12,15,18,21])
      root.append(svg('text',{x:Math.round((B.x0+hour*(B.x1-B.x0)/23)*10)/10,y:B.y0+18,'text-anchor':'middle'},'en-tick',`${String(hour).padStart(2,'0')}:00`));
    const basis=s.reference_basis;
    for(const [cls,label] of [['en-key-line','Misurato'],...(c.band?[['en-key-band','Fascia abituale']]:[]),
      ...(c.thresholds.length?[['en-key-threshold','Soglia di allarme']]:[]),...(c.over.length?[['en-key-over','Sopra soglia']]:[]),
      ...(c.gaps.length?[['en-key-gap','Senza dati']]:[])] as Array<[string,string]>){
      const item=el('span','en-key');item.append(el('span',cls),el('span','',label));legend.append(item);}
    note.textContent=`Letture ogni 15 minuti, raggruppate per ora. `+(c.band&&basis
      ?`La fascia abituale copre l’80% dei valori delle ultime 4 settimane alla stessa ora, nei ${basis.same_day_kind==='WORKING_DAY'?'giorni feriali':'fine settimana e nei festivi ticinesi'}.${basis.holiday_today?' Oggi è festivo.':''} Le vacanze scolastiche non sono distinte.`
      :'Fascia abituale non disponibile: servono almeno 3 giorni di storico dello stesso tipo.')+' Nessun valore è stimato.';
  }else{
    const cumulative=!!s.consumption_unit;const unit=cumulative?unitLabel(s.consumption_unit):rate;
    $('en-chart-title').textContent=cumulative?'Consumo degli ultimi 7 giorni':'Potenza media degli ultimi 7 giorni';
    const w=weekChart(s.days,cumulative,board!.local_date);
    root.setAttribute('aria-label',`${cumulative?'Consumo giornaliero':'Potenza media giornaliera'} degli ultimi 7 giorni di ${current.label}`);
    axis(w.ticks,unit);
    table=chartTable(`${cumulative?'Consumo giornaliero':'Potenza media giornaliera'} degli ultimi 7 giorni di ${current.label}`,['Giorno',cumulative?'Consumo':'Potenza media'],dayRows(w.bars,unit));
    for(const b of w.bars){
      const cx=b.x+b.width/2;
      if(b.value!==null)root.append(svg('rect',{x:b.x,y:b.y,width:b.width,height:Math.max(b.height,1),rx:4},b.partial?'en-bar en-bar-partial':'en-bar'),
        svg('text',{x:cx,y:b.y-6,'text-anchor':'middle'},'en-bar-value',formatNumber(b.value)));
      else root.append(svg('text',{x:cx,y:B.y0-8,'text-anchor':'middle'},'en-tick','nessun dato'));
      root.append(svg('text',{x:cx,y:B.y0+18,'text-anchor':'middle'},b.today?'en-tick en-tick-strong':'en-tick',b.label));
    }
    for(const [cls,label] of [['en-key-bar','Giornata completa'],['en-key-bar-partial','Giornata con letture mancanti o in corso']] as Array<[string,string]>){
      const item=el('span','en-key');item.append(el('span',cls),el('span','',label));legend.append(item);}
    note.textContent=cumulative?'Somma delle sole letture valide: una giornata incompleta mostra un consumo parziale, non una stima.'
      :'Media delle potenze lette: una potenza puntuale non viene trasformata in energia.';
  }
  host.append(root);
  if(table){nameScroller(host,range==='day'?'Profilo orario di oggi':'Ultimi 7 giorni');host.append(table);}
}
function renderRules(s:BoardSelected){
  const list=$('en-rules');list.replaceChildren();
  if(!s.rules.length){list.append(el('li','en-rule-empty','Nessuna regola su questo punto: senza regole non scattano allarmi.'));return;}
  for(const r of s.rules){
    const st=ruleState(r);const li=el('li','en-rule');
    const text=el('span','en-rule-text');text.append(el('strong','',r.rule_code),el('span','',`${ruleSentence(r)} · ${severityLabel(r.severity).toLowerCase()}`));
    const badge=el('span','mt-badge en-badge',st.label);badge.dataset.tone=st.tone;
    li.append(text,badge);list.append(li);
  }
  const checked=s.rules.map(r=>r.evaluated_at_utc).filter((v):v is string=>!!v).sort().pop();
  list.append(el('li','en-rule-foot',checked?`Ultima verifica delle soglie: ${localDay(checked,board!.local_date)}.`:'Soglie mai verificate: usa «Verifica soglie ora».'));
}
function renderQuality(s:BoardSelected){
  const box=$('en-quality');box.replaceChildren();
  const q=s.quality;
  if(!q){box.append(el('p','mt-muted','Disponibile solo per i punti con profilo a 15 minuti.'));return;}
  const head=el('div','en-quality-head');head.append(el('strong','',`${q.valid_intervals} su ${q.expected_intervals} letture`),el('span','mt-muted',`${formatNumber(q.coverage_percent,1)}% ricevute`));
  const bar=el('progress','en-progress');bar.max=Math.max(1,q.expected_intervals);bar.value=Math.min(q.valid_intervals,q.expected_intervals);
  bar.dataset.tone=q.coverage_percent>=95?'ok':q.coverage_percent>=90?'warn':'crit';bar.setAttribute('aria-label','Letture ricevute oggi');
  const dl=el('dl','en-facts');
  const fact=(k:string,v:string)=>{const d=el('div');d.append(el('dt','',k),el('dd','',v));dl.append(d);};
  fact('Ultima lettura',localDay(q.last_sample_utc,board!.local_date));fact('Intervallo',`${Math.round(q.interval_seconds/60)} minuti`);
  if(q.suspect||q.rejected)fact('Scartate o sospette',String(q.suspect+q.rejected));
  box.append(head,bar,dl);
}
function renderFlow(s:BoardSelected){
  const list=$('en-flow');list.replaceChildren();
  const flow=chosenFlow(s);
  flowSteps(flow,board!.local_date).forEach((step,i,all)=>{
    const li=el('li','en-step');li.dataset.state=step.state;
    const rail=el('div','en-step-rail');rail.setAttribute('aria-hidden','true');
    const mark=el('span','en-step-mark',step.state==='done'?'':String(i+1));
    if(step.state==='done'){const t=svg('svg',{viewBox:'0 0 24 24',width:15,height:15,fill:'none',stroke:'currentColor','stroke-width':3,'stroke-linecap':'round','stroke-linejoin':'round'});
      t.append(svg('path',{d:'M20 6 9 17l-5-5'}));mark.append(t);}
    rail.append(mark);if(i<all.length-1)rail.append(el('span','en-step-line'));
    const text=el('div','en-step-text');
    text.append(el('span','en-step-state',step.state==='done'?'Fatto':step.state==='now'?'In corso':'Da fare'),el('strong','',step.title),el('span','en-step-meta',step.meta));
    if(step.link==='ORDER'&&flow?.work_order){const id=flow.work_order.id;
      const b=el('button','mt-link en-step-link','Apri intervento');b.type='button';b.addEventListener('click',()=>h?.openOrder(id));text.append(b);}
    li.append(rail,text);list.append(li);
  });
}

/* ---------- actions: every change is confirmed with a note and a reference, as everywhere else ---------- */
function act(action:BannerAction,s:BoardSelected){
  if(!h)return;
  if(action==='EVALUATE'){void evaluate();return;}
  const flow=chosenFlow(s);if(!flow)return;
  if(action==='OPEN_ORDER'){if(flow.work_order)h.openOrder(flow.work_order.id);return;}
  pending={action,caseId:flow.case_id};
  const copy={ACKNOWLEDGE:['Prendi in carico l’allarme','Preso in carico dalla pagina Energia','Prendi in carico'],
    RESOLVE:['Chiudi l’allarme','Valore rientrato, verificato sul profilo di oggi','Chiudi allarme'],
    CREATE_ORDER:['Crea un intervento dall’allarme','Verificare la causa dell’allarme','Crea intervento']}[action];
  $('en-dialog-title').textContent=copy[0];
  $('en-dialog-sub').textContent=`${flow.rule_code} · ${severityLabel(flow.severity)}`+(action==='CREATE_ORDER'?'. L’intervento nasce in bozza, già collegato all’allarme.':'');
  $<HTMLInputElement>('en-dialog-note').value=copy[1];$<HTMLInputElement>('en-dialog-evidence').value=h.evidence();
  $('en-dialog-confirm').textContent=copy[2];$('en-dialog-msg').textContent='';
  $<HTMLDialogElement>('en-dialog').showModal();
}
async function confirmAction(ev:Event){
  ev.preventDefault();
  if(!h||!pending)return;
  const pid=h.portfolio();if(pid===null)return;
  const note=$<HTMLInputElement>('en-dialog-note').value.trim(),evidence=$<HTMLInputElement>('en-dialog-evidence').value.trim();
  if(!note||!evidence)return;
  const button=$<HTMLButtonElement>('en-dialog-confirm');button.disabled=true;
  try{
    if(pending.action==='CREATE_ORDER'){
      const r=await h.post<{work_order_id:number;created:boolean}>('/api/fm/alarms/cases/work-order',{portfolio_id:pid,case_id:pending.caseId,note,evidence_ref:evidence});
      h.notice(r.created?`Intervento OL-${String(r.work_order_id).padStart(4,'0')} creato in bozza dall’allarme`:'L’allarme aveva già un intervento collegato');
    }else{
      await h.post('/api/fm/alarms/cases/action',{portfolio_id:pid,case_id:pending.caseId,action:pending.action,note,evidence_ref:evidence});
      h.notice(pending.action==='RESOLVE'?'Allarme chiuso':'Allarme preso in carico');
    }
    pending=null;$<HTMLDialogElement>('en-dialog').close();mapLink.refresh();await loadEnergy();
  }catch(e){$('en-dialog-msg').textContent='Rifiutato: '+h.errorText(e);}
  finally{button.disabled=false;}
}
async function evaluate(){
  if(!h)return;const pid=h.portfolio(),bid=h.building();if(pid===null||bid===null)return;
  const button=$<HTMLButtonElement>('en-evaluate');button.disabled=true;
  try{
    const r=await h.post<{evaluated_count:number;results:Array<{raised:boolean}>}>('/api/fm/alarms/evaluate',{portfolio_id:pid,building_id:bid});
    const raised=r.results.filter(x=>x.raised).length;
    h.notice(raised?(raised===1?'1 nuovo allarme':`${raised} nuovi allarmi`):`${r.evaluated_count} regole verificate: nessun nuovo allarme`);
    mapLink.refresh();await loadEnergy();
  }catch(e){h.notice('Verifica non riuscita: '+h.errorText(e),'error');}
  finally{button.disabled=false;}
}
export function initEnergy(hooks:EnergyHooks){
  h=hooks;initEnergyReport();
  const setRange=(r:'day'|'week')=>{range=r;try{localStorage.setItem('swissfm.en.range',r);}catch{/* not kept */}render();};
  $('en-range-day').addEventListener('click',()=>setRange('day'));
  $('en-range-week').addEventListener('click',()=>setRange('week'));
  $('en-evaluate').addEventListener('click',()=>void evaluate());
  $('en-map').addEventListener('click',()=>{const b=h?.building();if(b!==null&&b!==undefined)h?.showOnMap(b);});
  const panel=(anchor:string)=>()=>{const b=h?.building();if(b!==null&&b!==undefined)h?.openPanel(b,anchor);};
  $('en-setup').addEventListener('click',panel('tel-device-form'));$('en-rules-setup').addEventListener('click',panel('ae-rule-form'));
  $('en-dialog-cancel').addEventListener('click',()=>{pending=null;$<HTMLDialogElement>('en-dialog').close();});
  $('en-dialog-form').addEventListener('submit',ev=>void confirmAction(ev));
}
