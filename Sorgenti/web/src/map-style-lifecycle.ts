/** Robust restoration of application overlays after map.setStyle() or WebGL recovery.
 * MapLibre replaces the style tree, including custom sources and layers. The public
 * style.load/styledata events may fire more than once, so restoration is idempotent.
 */
export type StyleObservableMap = {
  isStyleLoaded(): boolean;
  getSource(id:string):unknown;
  getLayer(id:string):unknown;
  on(event:'style.load'|'styledata'|'idle', callback:()=>void): unknown;
};

export function installOverlayRecovery(
  map:StyleObservableMap,
  restore:()=>void,
  report:(error:unknown)=>void,
):()=>void {
  let restoring=false;
  const ensure=()=>{
    if(restoring || !map.isStyleLoaded())return;
    if(map.getSource('rea') && map.getSource('rea-highlight') &&
       map.getSource('rea-measure') && map.getSource('rea-hover') && map.getLayer('rea-points') &&
       map.getLayer('rea-cluster-count') && map.getLayer('rea-highlight') && map.getLayer('rea-hover'))return;
    restoring=true;
    try {restore();}
    catch(error) {report(error);}
    finally {restoring=false;}
  };
  map.on('style.load',ensure);
  // Defensive fallback for incomplete style transitions, including a context restore.
  map.on('styledata',ensure);
  // 'idle' also covers providers that are not fully ready when style.load fires.
  map.on('idle',ensure);
  return ensure;
}
