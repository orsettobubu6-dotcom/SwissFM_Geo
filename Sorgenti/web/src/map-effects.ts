/** Optional GPU renderer: no private data is fetched by this module.
 * Portfolio relations are VISUAL hub spokes, never supplier or routing evidence.
 * Route layers require individually authorized, documented waypoints (none in v0.1.8).
 */
import {MapLibreOverlay} from '@deck.gl/maplibre';
import {ScatterplotLayer,ArcLayer,PathLayer} from '@deck.gl/layers';
import {DataFilterExtension} from '@deck.gl/extensions';
import {extractClusterHalos,validPosition,type Position,type ClusterHalo} from './visual-data';
import {defaultFilters,filtersActive,validatedFilters,type MapFilters} from './map-filter';
type Focus={position:Position;kind:'selected'|'hover'};
type ReaVisible={position:Position;year:number|null;sup:number|null;category:string};
export type ManagedPoint={id:number;position:Position;reconciled:boolean};
export type DocumentedRoute={id:string;points:Position[];evidence_ref:string};
type Relation={source:Position;target:Position};
export function safeManagedPoints(items:unknown):ManagedPoint[] {
  if(!Array.isArray(items))return [];
  return items.flatMap(v=>{
    if(typeof v!=='object'||v===null)return [];
    const x=v as {id?:unknown;position?:unknown;reconciled?:unknown};
    return typeof x.id==='number'&&Number.isSafeInteger(x.id)&&x.id>0&&validPosition(x.position)
      ? [{id:x.id,position:[x.position[0],x.position[1]] as Position,reconciled:x.reconciled===true}]:[];
  });
}
export function documentedRoutes(items:unknown):DocumentedRoute[] {
  if(!Array.isArray(items))return [];
  return items.flatMap(r=>{
    if(typeof r!=='object'||r===null)return [];
    const item=r as {id?:unknown;points?:unknown;evidence_ref?:unknown};
    if(typeof item.id!=='string'||item.id.length>100||typeof item.evidence_ref!=='string'||!item.evidence_ref.trim()||
       !Array.isArray(item.points)||item.points.length<2||item.points.length>10000||!item.points.every(validPosition))return [];
    return [{id:item.id,evidence_ref:item.evidence_ref,points:item.points as Position[]}];
  });
}
export class ReaDeckEffects {
  private overlay:MapLibreOverlay|null=null;
  private focus:Focus[]=[];
  private clusters:ClusterHalo[]=[];
  private buildings:ReaVisible[]=[];
  private filters:MapFilters=defaultFilters();
  private managed:ManagedPoint[]=[];
  private routes:DocumentedRoute[]=[];
  private showLedger=false;
  private showRelations=false;
  private enabled=true;
  private attached=false;
  constructor(private readonly map:any,private readonly onUnavailable:(message:string)=>void){}
  attach():void{
    if(this.attached)return;
    try{
      this.overlay=new MapLibreOverlay({interleaved:false,layers:[]});
      this.map.addControl(this.overlay);this.attached=true;this.render();
    }catch(err){this.overlay=null;this.attached=false;this.onUnavailable(String(err));}
  }
  setEnabled(v:boolean):void{this.enabled=v;this.render();}
  setFilters(f:MapFilters):void{this.filters=validatedFilters(f);this.render();}
  setManagedBuildings(points:ManagedPoint[]):void{this.managed=safeManagedPoints(points);this.render();}
  setPortfolioLayers(ledger:boolean,relations:boolean):void{this.showLedger=ledger;this.showRelations=relations;this.render();}
  setRoutes(routes:DocumentedRoute[]):void{this.routes=documentedRoutes(routes);this.render();}
  clearPrivate():void{this.managed=[];this.routes=[];this.showLedger=false;this.showRelations=false;this.render();}
  setFocus(selected:Position|null,hover:Position|null):void{
    this.focus=[];
    if(selected&&validPosition(selected))this.focus.push({position:selected,kind:'selected'});
    if(hover&&validPosition(hover))this.focus.push({position:hover,kind:'hover'});
    this.render();
  }
  setViewport(features:unknown):void{
    this.clusters=extractClusterHalos(features);
    this.buildings=[];
    if(Array.isArray(features))for(const raw of features){
      if(typeof raw!=='object'||raw===null)continue;
      const f=raw as {geometry?:{type?:string;coordinates?:unknown};properties?:Record<string,unknown>};
      if(f.properties?.kind!=='building'||f.geometry?.type!=='Point'||!validPosition(f.geometry.coordinates))continue;
      const year=f.properties.construction_year,sup=f.properties.area_sup_m2,cat=f.properties.category_code;
      this.buildings.push({position:[f.geometry.coordinates[0],f.geometry.coordinates[1]],
        year:typeof year==='number'&&Number.isFinite(year)?year:null,
        sup:typeof sup==='number'&&Number.isFinite(sup)?sup:null,
        category:typeof cat==='number'?String(cat):'missing'});
      if(this.buildings.length>=900)break; // viewport API max 900 individual points
    }
    this.render();
  }
  private render():void{
    if(!this.overlay)return;
    const layers:any[]=[];
    if(this.enabled){
      layers.push(new ScatterplotLayer<ClusterHalo>({id:'swissfm-cluster-aura',data:this.clusters,pickable:false,
        getPosition:(d:ClusterHalo)=>d.position,radiusUnits:'pixels',getRadius:(d:ClusterHalo)=>Math.min(26,7+Math.sqrt(d.count)*.22),
        filled:true,stroked:false,getFillColor:[14,132,140,10],
        parameters:{depthCompare:'always',depthWriteEnabled:false}}));
      layers.push(new ScatterplotLayer<Focus>({id:'swissfm-focus-aura',data:this.focus,pickable:false,
        getPosition:(d:Focus)=>d.position,radiusUnits:'pixels',getRadius:(d:Focus)=>d.kind==='selected'?32:22,
        filled:true,stroked:true,lineWidthUnits:'pixels',getLineWidth:2,
        getFillColor:(d:Focus)=>d.kind==='selected'?[6,178,166,32]:[21,182,211,22],
        getLineColor:(d:Focus)=>d.kind==='selected'?[5,153,143,190]:[9,159,192,180],
        parameters:{depthCompare:'always',depthWriteEnabled:false}}));
    }
    if(filtersActive(this.filters)&&this.buildings.length){
      const f=this.filters;
      const activeYear=f.yearMin>1000||f.yearMax<2026;
      const activeSup=f.supMin>0||f.supMax<15000;
      layers.push(new ScatterplotLayer<ReaVisible>({
        id:'swissfm-gpu-filter-preview',data:this.buildings,pickable:false,
        getPosition:(d:ReaVisible)=>d.position,radiusUnits:'pixels',getRadius:9,filled:false,stroked:true,
        lineWidthUnits:'pixels',getLineWidth:3,getLineColor:[12,166,149,180],
        // Missing attributes use a sentinel outside active ranges. No null gets reclassified as zero.
        getFilterValue:(d:ReaVisible)=>[d.year??-9999,d.sup??-9999],
        filterRange:[activeYear?[f.yearMin,f.yearMax]:[-10000,2200],
          activeSup?[f.supMin,f.supMax]:[-10000,1e8]],
        getFilterCategory:(d:ReaVisible)=>d.category,
        filterCategories:f.category!==null?[String(f.category)]:['1020','1030','1040','1060','1080','missing'],
        extensions:[new DataFilterExtension({filterSize:2,categorySize:1})],
        parameters:{depthCompare:'always',depthWriteEnabled:false}
      } as any));
    }
    if(this.showLedger&&this.managed.length){
      layers.push(new ScatterplotLayer<ManagedPoint>({id:'swissfm-private-ledger-state',data:this.managed,pickable:false,
        getPosition:(d:ManagedPoint)=>d.position,radiusUnits:'pixels',getRadius:9,stroked:true,filled:true,
        getFillColor:(d:ManagedPoint)=>d.reconciled?[20,138,105,170]:[201,126,37,170],
        lineWidthUnits:'pixels',getLineWidth:2,getLineColor:[255,255,255,230],
        parameters:{depthCompare:'always',depthWriteEnabled:false}}));
    }
    // Never infer a real travel/supplier link. These arcs depict only membership in a selected portfolio.
    if(this.showRelations&&this.managed.length>=2&&this.managed.length<=250){
      const center:Position=[this.managed.reduce((a,d)=>a+d.position[0],0)/this.managed.length,
        this.managed.reduce((a,d)=>a+d.position[1],0)/this.managed.length];
      const relations:Relation[]=this.managed.map(d=>({source:center,target:d.position}));
      layers.push(new ArcLayer<Relation>({id:'swissfm-private-portfolio-hub',data:relations,pickable:false,
        getSourcePosition:(d:Relation)=>d.source,getTargetPosition:(d:Relation)=>d.target,
        getSourceColor:[29,105,116,95],getTargetColor:[56,155,143,150],getWidth:1.6,
        parameters:{depthCompare:'always',depthWriteEnabled:false}}));
    }
    if(this.routes.length){
      layers.push(new PathLayer<DocumentedRoute>({id:'swissfm-documented-technician-routes',data:this.routes,
        pickable:false,getPath:(d:DocumentedRoute)=>d.points,getColor:[158,76,179,200],getWidth:3,widthUnits:'pixels',
        parameters:{depthCompare:'always',depthWriteEnabled:false}}));
    }
    try{this.overlay.setProps({layers});}catch(err){
      const old=this.overlay;this.overlay=null;
      try{if(this.attached)this.map.removeControl(old);}catch{/* GPU fallback */}
      this.attached=false;this.onUnavailable(String(err));
    }
  }
  destroy():void{if(this.overlay&&this.attached)this.map.removeControl(this.overlay);this.overlay=null;this.attached=false;}
}
