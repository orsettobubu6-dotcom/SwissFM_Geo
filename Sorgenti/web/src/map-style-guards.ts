/** Style-safe MapLibre expressions: never evaluate a numeric assertion on a null value. */
export function numberOrMissing(property:string,missing=-1):unknown[] {
  return ['case', ['==',['typeof',['get',property]],'number'], ['get',property], missing];
}
/** Reuse a font stack present in the current swisstopo style (if advertised). */
export function clusterLabelFont(style:unknown):string[] {
  if (style && typeof style==='object') {
    const layers=(style as {layers?:unknown}).layers;
    if (Array.isArray(layers)) {
      const candidates:string[][]=[];
      for (const layer of layers) {
        if (!layer || typeof layer!=='object') continue;
        const item=layer as {type?:unknown;layout?:Record<string,unknown>};
        if (item.type!=='symbol') continue;
        const fonts=item.layout?.['text-font'];
        if (Array.isArray(fonts) && fonts.length>0 && fonts.every(f=>typeof f==='string'))
          candidates.push(fonts as string[]);
      }
      // Prefer the exact font stack verified on swisstopo Light BaseMap.
      const frutiger=candidates.find(c=>c.includes('Frutiger Neue Condensed Bold'));
      if (frutiger) return [...frutiger];
      if (candidates.length) return [...candidates[0]];
    }
  }
  // Explicit default avoids MapLibre's Open Sans Regular fallback (404 on swisstopo).
  return ['Frutiger Neue Condensed Bold'];
}
