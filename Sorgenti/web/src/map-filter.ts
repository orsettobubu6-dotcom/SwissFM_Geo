/** REA attributes are optional. A filtered null is excluded; an unfiltered null remains visible. */
export type MapFilters={yearMin:number;yearMax:number;supMin:number;supMax:number;category:number|null};
export const YEAR_MIN=1000,YEAR_MAX=2026,SUP_MAX=15000;
export const defaultFilters=():MapFilters=>({yearMin:YEAR_MIN,yearMax:YEAR_MAX,supMin:0,supMax:SUP_MAX,category:null});
export function validatedFilters(filters:MapFilters):MapFilters {
  const f={...filters};
  if(!Number.isInteger(f.yearMin)||!Number.isInteger(f.yearMax)||f.yearMin<YEAR_MIN||f.yearMax>YEAR_MAX||f.yearMin>f.yearMax||
     !Number.isFinite(f.supMin)||!Number.isFinite(f.supMax)||f.supMin<0||f.supMax>SUP_MAX||f.supMin>f.supMax||
     f.category!==null&&(!Number.isInteger(f.category)||f.category<1||f.category>9999))
    throw new Error('Filtri REA non validi');
  return f;
}
export function filtersActive(f:MapFilters):boolean {
  return f.yearMin!==YEAR_MIN||f.yearMax!==YEAR_MAX||f.supMin!==0||f.supMax!==SUP_MAX||f.category!==null;
}
export function mapFilterParams(f:MapFilters):string {
  validatedFilters(f);
  const args=new URLSearchParams();
  if(f.yearMin!==YEAR_MIN)args.set('year_min',String(f.yearMin));
  if(f.yearMax!==YEAR_MAX)args.set('year_max',String(f.yearMax));
  if(f.supMin!==0)args.set('sup_min',String(f.supMin));
  if(f.supMax!==SUP_MAX)args.set('sup_max',String(f.supMax));
  if(f.category!==null)args.set('category',String(f.category));
  return args.toString();
}
export type ReaPointAttributes={construction_year:number|null;area_sup_m2:number|null;category_code:number|null};
export function passesFilter(p:ReaPointAttributes,f:MapFilters):boolean {
  validatedFilters(f);
  if(f.category!==null&&p.category_code!==f.category)return false;
  if(f.yearMin!==YEAR_MIN||f.yearMax!==YEAR_MAX){
    if(p.construction_year===null||p.construction_year<f.yearMin||p.construction_year>f.yearMax)return false;
  }
  if(f.supMin!==0||f.supMax!==SUP_MAX){
    if(p.area_sup_m2===null||p.area_sup_m2<f.supMin||p.area_sup_m2>f.supMax)return false;
  }
  return true;
}
export function paintPreviewFilter(f:MapFilters):unknown {
  validatedFilters(f);
  const conditions:unknown[]=[['==',['get','kind'],'building']];
  if(f.category!==null) conditions.push(['==',['number',['get','category_code'],-1],f.category]);
  if(f.yearMin!==YEAR_MIN||f.yearMax!==YEAR_MAX)conditions.push(
    ['>=',['number',['get','construction_year'],-1],f.yearMin],
    ['<=',['number',['get','construction_year'],-1],f.yearMax]);
  if(f.supMin!==0||f.supMax!==SUP_MAX) conditions.push(
    ['>=',['number',['get','area_sup_m2'],-1],f.supMin],
    ['<=',['number',['get','area_sup_m2'],-1],f.supMax]);
  // Keep server-aggregated clusters visible while the authoritative filtered request is pending.
  return ['any',['==',['get','kind'],'cluster'],['all',...conditions]];
}
