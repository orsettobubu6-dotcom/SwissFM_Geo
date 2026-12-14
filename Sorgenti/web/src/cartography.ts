/** Cartographic-only coordinate operations; never a replacement for swisstopo REFRAME/PROJ. */
import {swissMax} from './ui-format.ts';
export type WgsPoint=[longitude:number,latitude:number];
export function approxLv95(lon:number,lat:number):[east:number,north:number]{
  const phi=(lat*3600-169028.66)/10000;
  const lam=(lon*3600-26782.5)/10000;
  const east=2600072.37+211455.93*lam-10938.51*lam*phi-0.36*lam*phi*phi-44.54*lam**3;
  const north=1200147.07+308807.95*phi+3745.25*lam*lam+76.63*phi*phi-194.56*lam*lam*phi+119.79*phi**3;
  return [east,north];
}
export function sphericalDistanceMeters(a:WgsPoint,b:WgsPoint):number{
  // Haversine on mean Earth radius; for sketch measurements only, not survey control.
  const rad=Math.PI/180;
  const dLat=(b[1]-a[1])*rad, dLon=(b[0]-a[0])*rad;
  const h=Math.sin(dLat/2)**2+Math.cos(a[1]*rad)*Math.cos(b[1]*rad)*Math.sin(dLon/2)**2;
  return 2*6371008.8*Math.asin(Math.min(1,Math.sqrt(Math.max(0,h))));
}
export function readableLength(metres:number):string{
  if(!Number.isFinite(metres) || metres<0) throw new Error('Distanza non valida');
  return metres<1000?`${swissMax(metres,1)} m`:
    `${swissMax(metres/1000,3)} km`;
}
