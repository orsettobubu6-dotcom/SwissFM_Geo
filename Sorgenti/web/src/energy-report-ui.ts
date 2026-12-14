/** v0.4.44.14: local-only reader, isolated from operational KPI and alarm state. */
import {MAX_REPORT_BYTES,parseEnergyReport,type ImportedEnergyReport} from './energy-report-model';
import {chf,swissMax} from './ui-format';
let serial=0;
let context:string|null=null;
const $=<T extends HTMLElement>(id:string)=>document.getElementById(id) as T|null;
function el<K extends keyof HTMLElementTagNameMap>(tag:K,text?:string):HTMLElementTagNameMap[K]{
  const e=document.createElement(tag);if(text!==undefined)e.textContent=text;return e;
}
export function clearEnergyReport(){
  serial++;
  const input=$<HTMLInputElement>('en-report-file');if(input)input.value='';
  $('en-report-output')?.replaceChildren();
  const status=$('en-report-status');if(status)status.textContent='Nessun rapporto aperto.';
}
export function energyReportContext(pid:number|null,bid:number|null){
  const key=pid===null?null:`${pid}/${bid??'all'}`;
  if(key!==context){context=key;clearEnergyReport();}
  const panel=$('en-report');if(panel)panel.hidden=key===null;
}
function paint(r:ImportedEnergyReport){
  const box=$('en-report-output');if(!box)return;
  const description=el('p',`${r.site} · ${r.boundary} · ${r.sensor}`);
  const period=el('p',`${r.start} – ${r.end} (UTC)`);
  const warning=el('p','Rapporto locale non autenticato, non associato automaticamente all’edificio selezionato. Non è una fattura, un inventario certificato o un allarme.');
  const unit=(v:number|null,u:string)=>v===null?'Non disponibile':v>0&&v<0.001?`Inferiore a 0.001 ${u}`:`${swissMax(v,3)} ${u}`;
  const lines=el('dl');lines.className='en-facts';
  const basis:Record<string,string>={GRID_CONSUMPTION_OPERATIONAL:'Mix di consumo, operativo',GRID_CONSUMPTION_LIFECYCLE:'Mix di consumo, ciclo di vita',SUPPLIER_OPERATIONAL:'Fornitore, operativo'};
  const labels:Record<string,string>={COMPLETE:'Completo',ESTIMATE_COMPLETE:'Stima completa',INCOMPLETE:'Incompleto',NOT_REQUESTED:'Non richiesto',VALIDATED_DEV:'Verifica sperimentale superata',NOT_VALIDATED:'Verifica non superata'};
  const values:[string,string][]=[['Consumo misurato dichiarato',unit(r.energy,'kWh')],['Costo stimato',r.cost===null?'Non disponibile':chf(r.cost,2)],['Emissioni stimate',unit(r.carbon,'kg CO₂e')],['Metodo ambientale',basis[r.basis]],['Fattori',r.evidence==='SYNTHETIC'?'Sintetici — non ufficiali':'Documentali dichiarati — non verificati'],['Meteo',r.weather===null?'Non richiesto':r.weather==='SYNTHETIC'?'Sintetico':r.weather==='HTTPS_FETCHED'?'Scaricamento HTTPS dichiarato':'File locale non verificato'],['Baseline simulata CEA',unit(r.cea,'kWh')],['RMSE di validazione',unit(r.rmse,'kWh')],['Contatore',labels[r.statuses.meter]],['Costi',labels[r.statuses.cost]],['Emissioni',labels[r.statuses.carbon]],['CEA',labels[r.statuses.cea]],['Regressione',labels[r.statuses.regression]]];
  for(const [k,v] of values){const row=el('div');row.append(el('dt',k),el('dd',v));lines.append(row);}
  const hash=el('p',`SHA-256: ${r.sha256}`);hash.className='en-note';
  box.replaceChildren(warning,description,period,lines,hash);
}
export function initEnergyReport(){
  const input=$<HTMLInputElement>('en-report-file'),status=$('en-report-status');
  if(!input||!status)return;
  $('en-report-clear')?.addEventListener('click',clearEnergyReport);
  input.addEventListener('change',async()=>{
    const file=input.files?.[0];const my=++serial;
    $('en-report-output')?.replaceChildren();
    if(!file){status.textContent='Nessun rapporto aperto.';return;}
    status.textContent='Verifica del file in corso…';
    try{
      if(file.size>MAX_REPORT_BYTES)throw new Error('File troppo grande.');
      const text=new TextDecoder('utf-8',{fatal:true}).decode(await file.arrayBuffer());
      const r=await parseEnergyReport(text);
      if(my!==serial)return;
      paint(r);status.textContent=r.complete?'Integrità del file verificata. Elaborazione DEV completa.':'Integrità del file verificata. Elaborazione DEV incompleta.';
    }catch(e){if(my===serial){status.textContent='Rapporto rifiutato: '+(e instanceof Error?e.message:'errore di lettura.');}}
  });
}
