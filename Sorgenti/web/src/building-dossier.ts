import {swissMax} from './ui-format';
import {categoryShort,reaText,reaWithCode} from './rea-codes';
/** Public REA building dossier. No private portfolio data is fetched or rendered here. */
export type Code = {code:number;label:string|null}|null;
export type Area = {code:string;name:string;definition:string|null;normative_reference:string|null;
  value_m2:number|null;origin:string|null;method:string|null;reference_date:string|null;
  source_code:string|null;source_name:string|null;evidence_class:'ESTIMATED'|'REGISTERED'|'UNAVAILABLE';
  certified_sia416:boolean};
export type Entrance = {edid:number|null;egaid:number|null;esid:number|null;
  street:string|null;house_number:string|null;postcode:number|null;locality:string|null;
  official:boolean;east_lv95:number|null;north_lv95:number|null;reference_date:string|null};
export type Thermal = {generator:Code;energy_carrier:Code;origin?:Code;reference_date?:string|null};
export type Issue = {code:string;severity:'WARNING'|'NOTICE';title:string;detail:string};
export type Dossier = {
  schema_version:number;
  building:{egid:number;municipality:string|null;municipality_code:string|null;
    official_number:string|null;designation:string|null;status:Code;category:Code;building_class:Code;
    construction_year:number|null;construction_period:Code;demolition_year:number|null;floors:number|null;
    dwellings_declared:number|null;volume_m3:number|null;volume_norm:Code;
    coord_e:number|null;coord_n:number|null;longitude:number|null;latitude:number|null;
    coord_origin:Code;reference_date:string|null};
  addresses:Entrance[];areas:Area[];
  energy:{heating_primary:Thermal;heating_secondary:Thermal;hot_water:Thermal;
    measured_consumption_available:boolean;notice:string};
  dwellings:{detail_available?:boolean;all_registry_rows:number;existing_count:number;existing_with_area:number;
    existing_area_sum_m2:number|null;existing_with_rooms:number;
    rooms_distribution:Array<{rooms:number|null;count:number}>;note:string};
  geography:{source_crs:string;display_crs:string;point_type:string;footprint_count:number;
    has_outline_in_archive:boolean;has_cadastral_geometry:boolean;map_swiss_coordinate_precision:string;
    geo_admin_url:string|null;note:string};
  provenance:{source_code:string|null;source_name:string|null;source_institution:string|null;
    source_url:string|null;snapshot_reference_date:string|null;live_federal_lookup:boolean;
    estimated_costs_included:boolean;private_fm_data_included:boolean;note:string};
  quality:{issues:Issue[];certified_sia416_areas:boolean;source_measurement_verified:boolean;comment:string};
};

/** v0.4.20: the position block of the portfolio (position-ui.ts) draws itself in `host`; false = not a building of the portfolio. */
export type PositionSlot=(host:HTMLElement,registry:{egid:number;e:number|null;n:number|null})=>boolean;
let positionSlot:PositionSlot|null=null;
export function setPositionSlot(slot:PositionSlot|null){positionSlot=slot;}
const value = (input:unknown):string => input===null || input===undefined || input===''?'Non disponibile':String(input);
const numeral=(input:number|null,unit=''):string => input===null || !Number.isFinite(input)
  ?'Non disponibile':swissMax(input,2)+(unit?' '+unit:'');
const label=(c:Code):string=>c===null?'Non disponibile':reaWithCode(c.code,c.label);
const plain=(c:Code):string|null=>c===null?null:c.label?.trim()||reaText(c.code);
function element<K extends keyof HTMLElementTagNameMap>(tag:K, cls='',contents=''):HTMLElementTagNameMap[K]{
  const node=document.createElement(tag);if(cls)node.className=cls;if(contents)node.textContent=contents;return node;
}
function sectionHeading(text:string,description?:string):HTMLElement{
  const wrapper=element('div','dossier-section-head');wrapper.append(element('h3','',text));
  if(description)wrapper.append(element('p','dossier-muted',description));return wrapper;
}
function keyValue(name:string,raw:unknown,help?:string):HTMLElement{
  const wrapper=element('div','dossier-field');wrapper.append(element('dt','',name));
  wrapper.append(element('dd','',value(raw)));if(help)wrapper.append(element('small','dossier-muted',help));return wrapper;
}
function recordGrid(items:Array<[string,unknown,string?]>):HTMLElement{
  const grid=element('dl','dossier-facts');items.forEach(([key,val,help])=>grid.append(keyValue(key,val,help)));return grid;
}
function badge(name:string,kind:'registered'|'estimated'|'missing'|'neutral'='neutral'):HTMLElement{
  return element('span',`dossier-badge dossier-${kind}`,name);
}
function infobox(title:string,message:string,variant:'note'|'warn'='note'):HTMLElement{
  const box=element('div',`dossier-notice dossier-${variant}`);box.append(element('strong','',title),element('p','',message));return box;
}
function stat(title:string,body:unknown,foot?:string):HTMLElement{
  const node=element('div','dossier-stat');node.append(element('small','',title));
  node.append(element('strong','',value(body)));if(foot)node.append(element('span','dossier-muted',foot));return node;
}
function dateText(date:string|null):string{return date||'Non disponibile';}

function overview(data:Dossier):HTMLElement{
  const root=element('div','dossier-tab-content');const b=data.building;
  const headline=element('div','dossier-stat-grid');
  headline.append(
    stat('Stato REA',plain(b.status)??'Non disponibile',b.status?`GSTAT ${b.status.code}`:undefined),
    stat('Anno di costruzione',b.construction_year??'n.d.',b.construction_year===null?plain(b.construction_period)??'Periodo ignoto':undefined),
    stat('Piani',b.floors??'n.d.'),
    stat('Abitazioni dichiarate',b.dwellings_declared??'n.d.'),
    stat('Categoria',b.category?categoryShort(b.category.code):'n.d.',b.category?`GKAT ${b.category.code}`:undefined),
    stat('Volume registrato',numeral(b.volume_m3,'m³')));
  root.append(headline);
  root.append(sectionHeading('Identità e classificazione','Valori riportati nel registro REA, senza attribuzioni di proprietà.'));
  root.append(recordGrid([
    ['EGID',b.egid],['Numero ufficiale edificio',b.official_number],
    ['Denominazione',b.designation],['Comune',b.municipality],
    ['Codice Comune',b.municipality_code],['Categoria',label(b.category)],
    ['Classe',label(b.building_class)],['Periodo edificazione',label(b.construction_period)],
    ['Anno demolizione',b.demolition_year],['Norma del volume',label(b.volume_norm)]
  ]));
  root.append(sectionHeading('Posizionamento geografico'));
  // v0.4.20: for a building of the portfolio the position block replaces the register's E/N rows (one clear line, with the gap between the two)
  const posHost=element('div','pos-host');
  const ownPosition=positionSlot?.(posHost,{egid:b.egid,e:b.coord_e,n:b.coord_n})===true;
  if(ownPosition)root.append(posHost);
  root.append(recordGrid([
    ...(ownPosition?[]:[['E — LV95',numeral(b.coord_e,'m')],['N — LV95',numeral(b.coord_n,'m')]] as Array<[string,unknown,string?]>),
    [ownPosition?'Origine coordinate del registro':'Origine coordinate',label(b.coord_origin)],['Tipologia geometria','Punto REA edificio'],
    ['Contorno catastale',data.geography.has_outline_in_archive?'Impronta presente, da verificare':'Non disponibile']
  ]));
  root.append(infobox('Coordinate per visualizzazione',data.geography.note));
  return root;
}
function addresses(data:Dossier):HTMLElement{
  const root=element('div','dossier-tab-content');
  root.append(sectionHeading(`Ingressi e indirizzi (${data.addresses.length})`,
    'Un edificio può avere più ingressi. EGID identifica l’edificio, EDID identifica un ingresso.'));
  if(!data.addresses.length){root.append(infobox('Indirizzi non disponibili','Nessuna riga di ingresso collegata allo stesso edificio nel dataset.','warn'));return root;}
  const list=element('div','dossier-list');
  data.addresses.forEach((a,index)=>{
    const item=element('article','dossier-address');const title=element('div','dossier-address-title');
    title.append(element('strong','',`${a.street||'Via non indicata'} ${a.house_number||''}`.trim()));
    if(a.official)title.append(badge('Ufficiale','registered'));
    item.append(title,element('p','',`${a.postcode??''} ${a.locality||''}`.trim()||'Località non disponibile'));
    item.append(recordGrid([
      ['Ingresso',String(index+1)],['EDID',a.edid],['EGAID',a.egaid],
      ['E — ingresso',numeral(a.east_lv95,'m')],['N — ingresso',numeral(a.north_lv95,'m')],
      ['Data fonte',dateText(a.reference_date)]]));list.append(item);
  });root.append(list);root.append(infobox('Punti differenti','La coordinata dell’ingresso può differire da quella del punto REA dell’edificio. Non confondere le due geometrie.'));
  return root;
}
function areas(data:Dossier):HTMLElement{
  const root=element('div','dossier-tab-content');
  root.append(sectionHeading('Superfici e metodi','SUP, SP e SRE hanno significati diversi. Non sono denominatori intercambiabili.'));
  const vals=data.areas.map(a=>a.value_m2).filter((v):v is number=>v!==null&&Number.isFinite(v)&&v>=0);
  const max=Math.max(1,...vals);
  const cards=element('div','dossier-area-list');
  for(const a of data.areas){
    const card=element('article','dossier-area-card');
    const head=element('div','dossier-area-head');
    const description=element('div');description.append(element('strong','',`${a.code} — ${a.name}`));
    const cardValue=element('div','dossier-area-value',numeral(a.value_m2,'m²'));
    head.append(description,cardValue);
    head.append(badge(a.evidence_class==='ESTIMATED'?'Stima':a.evidence_class==='REGISTERED'?'Registro REA':'Non disponibile',
      a.evidence_class==='ESTIMATED'?'estimated':a.evidence_class==='REGISTERED'?'registered':'missing'));
    card.append(head);
    if(a.value_m2!==null && a.value_m2>=0){
      const bar=element('div','dossier-area-track');const fill=element('div','dossier-area-fill');
      if(a.evidence_class==='ESTIMATED')fill.classList.add('estimated');
      fill.style.width=`${Math.max(0,Math.min(100,(a.value_m2/max)*100))}%`;bar.append(fill);card.append(bar);
    }
    if(a.definition)card.append(element('p','dossier-muted',a.definition));
    card.append(recordGrid([
      ['Metodo',a.method],['Origine',a.origin],['Norma/definizione',a.normative_reference],
      ['Fonte',a.source_name],['Data riferimento',dateText(a.reference_date)]]));cards.append(card);
  }
  root.append(cards);
  root.append(infobox('Limite di utilizzo','Una superficie indicata come “registro” è registrata nella fonte, ma non è automaticamente una superficie misurata e certificata secondo SIA 416. I valori “stima” sono derivati e non sostituiscono un rilievo.','warn'));
  return root;
}
function energy(data:Dossier):HTMLElement{
  const root=element('div','dossier-tab-content');root.append(sectionHeading('Impianti termici registrati',
    'Informazioni descrittive REA: non sono schede di manutenzione, certificati energetici o consumi misurati.'));
  function energyBlock(name:string,item:Thermal):HTMLElement{
    const block=element('article','dossier-thermal');block.append(element('h4','',name));
    block.append(recordGrid([['Generatore',label(item.generator)],['Vettore energetico',label(item.energy_carrier)],
      ['Origine dato',label(item.origin??null)],['Data indicazione',dateText(item.reference_date??null)]]));return block;
  }
  root.append(energyBlock('Riscaldamento principale',data.energy.heating_primary));
  root.append(energyBlock('Riscaldamento secondario',data.energy.heating_secondary));
  root.append(energyBlock('Acqua calda sanitaria',data.energy.hot_water));
  root.append(infobox('Consumi energetici',data.energy.notice));return root;
}
function housing(data:Dossier):HTMLElement{
  const root=element('div','dossier-tab-content');const d=data.dwellings;
  // v0.4.4.2: when the detail of the dwellings was not requested (online register) only the declared number is shown; a zero here would be an invention.
  if(d.detail_available===false){
    root.append(sectionHeading('Abitazioni','Numero dichiarato per l’edificio nel registro.'));
    const only=element('div','dossier-stat-grid');only.append(stat('Dichiarate nell’edificio',data.building.dwellings_declared??'non indicato'));
    root.append(only,infobox('Dettaglio non richiesto',d.note));return root;
  }
  root.append(sectionHeading('Abitazioni — aggregati REA','Dati aggregati, senza dettagli individuali o informazioni sugli occupanti.'));
  const metrics=element('div','dossier-stat-grid');
  metrics.append(stat('Dichiarate nell’edificio',data.building.dwellings_declared??'n.d.'),
    stat('Esistenti nel registro',d.existing_count),stat('Con superficie valorizzata',d.existing_with_area),
    stat('Superficie totale abitazioni',numeral(d.existing_area_sum_m2,'m²')));
  root.append(metrics);root.append(sectionHeading('Distribuzione per numero di locali'));
  const chart=element('div','dossier-rooms');
  if(!d.rooms_distribution.length)chart.append(element('p','dossier-muted','Nessuna abitazione esistente associata.'));
  const highest=Math.max(1,...d.rooms_distribution.map(r=>r.count));
  d.rooms_distribution.forEach(r=>{
    const item=element('div','dossier-rooms-row');const heading=element('span','',r.rooms===null?'Locali non indicati':`${r.rooms} locali`);
    const track=element('div','dossier-rooms-track');const fill=element('div','dossier-rooms-fill');
    fill.style.width=`${100*r.count/highest}%`;track.append(fill);
    item.append(heading,track,element('strong','',String(r.count)));chart.append(item);
  });root.append(chart);root.append(infobox('Perimetro di conteggio',d.note));return root;
}
function quality(data:Dossier):HTMLElement{
  const root=element('div','dossier-tab-content');
  root.append(sectionHeading('Provenienza e qualità informativa',
    'Le segnalazioni descrivono disponibilità e metodo dei dati, non lo stato manutentivo dell’edificio.'));
  const q=data.quality.issues;
  root.append(recordGrid([
    ['Archivio',data.provenance.source_name],['Ente',data.provenance.source_institution],
    ['Codice fonte',data.provenance.source_code],['Data snapshot edificio',data.provenance.snapshot_reference_date],
    ['Verifica federale in tempo reale',data.provenance.live_federal_lookup?'Sì':'No — snapshot locale'],
    ['Superfici certificate SIA 416',data.quality.certified_sia416_areas?'Sì':'Non attestate'],
    ['Costi FM effettivi inclusi','No — dati gestionali separati per portafoglio']
  ]));
  root.append(sectionHeading(`Segnalazioni (${q.length})`));
  if(q.length===0)root.append(infobox('Nessuna anomalia segnalata','Questo non costituisce un’attestazione della qualità edilizia.'));
  else q.forEach(i=>root.append(infobox(i.title,i.detail,i.severity==='WARNING'?'warn':'note')));
  root.append(infobox('Stato di verifica',data.provenance.note));return root;
}

/** Interactive tabs are created with textContent (never HTML from the database). */
export function renderBuildingDossier(target:HTMLElement,data:Dossier):void{
  if(data.schema_version!==1)throw new Error('Versione della scheda edificio non compatibile');
  target.replaceChildren();
  const root=element('div','dossier-root');const header=element('div','dossier-header');
  const kicker=element('div','dossier-kicker','FASCICOLO TECNICO · REGISTRO EDIFICI');
  const title=element('h3','dossier-title',data.building.designation||`EGID ${data.building.egid}`);
  const address=data.addresses.find(a=>a.official)||data.addresses[0];
  const street=address ? `${address.street||''} ${address.house_number||''}, ${address.postcode||''} ${address.locality||data.building.municipality||''}`.replace(/\s+,/g,',').trim() : (data.building.municipality||'Indirizzo non disponibile');
  const subtitle=element('p','dossier-subtitle',street);
  const tags=element('div','dossier-tags');tags.append(badge(`EGID ${data.building.egid}`));
  if(data.building.status)tags.append(badge(data.building.status.label||`GSTAT ${data.building.status.code}`,'registered'));
  if(data.areas.some(a=>a.evidence_class==='ESTIMATED'))tags.append(badge('Contiene stime','estimated'));
  header.append(kicker,title,subtitle,tags);
  const actions=element('div','dossier-actions');
  const copy=element('button','dossier-action','Copia EGID');copy.type='button';
  copy.addEventListener('click',()=>{
    // Clipboard is permitted only in secure contexts. Provide manual fallback.
    if(navigator.clipboard?.writeText)void navigator.clipboard.writeText(String(data.building.egid))
      .then(()=>{copy.textContent='EGID copiato';}).catch(()=>{copy.textContent=`EGID: ${data.building.egid}`;});
    else copy.textContent=`EGID: ${data.building.egid}`;
  });actions.append(copy);
  if(data.geography.geo_admin_url){
    const url=new URL(data.geography.geo_admin_url);
    if(url.protocol==='https:'&&url.hostname==='map.geo.admin.ch'){
      const link=element('a','dossier-action dossier-link','Apri geo.admin.ch');
      link.href=url.toString();link.target='_blank';link.rel='noopener noreferrer';actions.append(link);
    }
  }
  const expand=element('button','dossier-action','Espandi scheda');expand.type='button';
  expand.addEventListener('click',()=>{
    const parent=document.getElementById('details');const expanded=parent?.classList.toggle('dossier-expanded')??false;
    expand.textContent=expanded?'Riduci scheda':'Espandi scheda';
    window.dispatchEvent(new Event('resize'));
  });
  actions.append(expand);
  const print=element('button','dossier-action','Stampa / PDF');print.type='button';
  print.addEventListener('click',()=>window.print());actions.append(print);
  const tabs:[string,string,(data:Dossier)=>HTMLElement][]=[
    ['overview','Panoramica',overview],['addresses','Indirizzi',addresses],
    ['areas','Superfici',areas],['energy','Energia',energy],
    ['housing','Abitazioni',housing],['quality','Fonti e qualità',quality]
  ];
  const tabbar=element('div','dossier-tabs');tabbar.setAttribute('role','tablist');
  tabbar.setAttribute('aria-label','Sezioni della scheda edificio');
  const panel=element('div','dossier-content');panel.setAttribute('role','tabpanel');
  const panelId=`dossier-panel-${data.building.egid}`;panel.id=panelId;
  let current=0;
  const buttons:HTMLButtonElement[]=[];
  function select(index:number,focus=false){
    current=index;buttons.forEach((button,i)=>{
      button.setAttribute('aria-selected',String(i===index));button.tabIndex=i===index?0:-1;
      button.classList.toggle('active',i===index);
    });
    panel.setAttribute('aria-labelledby',buttons[index].id);
    panel.replaceChildren(tabs[index][2](data));if(focus)buttons[index].focus();
  }
  tabs.forEach(([id,name],i)=>{
    const button=element('button','dossier-tab',name);button.type='button';button.id=`dossier-tab-${data.building.egid}-${id}`;
    button.setAttribute('role','tab');button.setAttribute('aria-controls',panelId);
    button.addEventListener('click',()=>select(i));
    button.addEventListener('keydown',ev=>{
      const key=ev.key;if(!['ArrowRight','ArrowLeft','Home','End'].includes(key))return;
      ev.preventDefault();const next=key==='Home'?0:key==='End'?buttons.length-1:
        (current+(key==='ArrowRight'?1:-1)+buttons.length)%buttons.length;
      select(next,true);
    });
    buttons.push(button);tabbar.append(button);
  });
  const footer=element('div','dossier-footer');
  footer.append(element('span','',`Fonte ${data.provenance.source_code||'REA'} · Riferimento ${data.provenance.snapshot_reference_date||'non indicato'}`));
  footer.append(element('span','',`EPSG:2056 · Scheda pubblica · Nessuna spesa effettiva inclusa`));
  const printAll=element('div','dossier-print');
  tabs.forEach(([,name,view])=>{
    const printed=element('section','dossier-print-section');
    printed.append(element('h3','',name),view(data));printAll.append(printed);
  });
  root.append(header,actions,tabbar,panel,footer,printAll);target.append(root);select(0);
}
