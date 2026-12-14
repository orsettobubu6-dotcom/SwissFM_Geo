/** Turf-generated visualization only; never an authoritative cadastral buffer. */
import {point} from '@turf/helpers';
import {buffer} from '@turf/buffer';
import {validPosition, type Position} from './visual-data';
export function proximityPolygon(position: Position | null, metres: number): unknown {
  if (!position || !validPosition(position) || ![100,250,500].includes(metres))
    return {type:'FeatureCollection',features:[]};
  return buffer(point(position), metres, {units:'meters',steps:64}) ??
    {type:'FeatureCollection',features:[]};
}
