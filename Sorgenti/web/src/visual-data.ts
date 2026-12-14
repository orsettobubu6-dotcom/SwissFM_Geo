/** Pure validation of UI-only aggregates; never substitute these for server counts. */
export type Position = [number, number];
export type ClusterHalo = {position: Position; count: number};
export const validPosition = (candidate: unknown): candidate is Position =>
  Array.isArray(candidate) && candidate.length >= 2 &&
  typeof candidate[0] === 'number' && Number.isFinite(candidate[0]) &&
  typeof candidate[1] === 'number' && Number.isFinite(candidate[1]) &&
  candidate[0] >= -180 && candidate[0] <= 180 && candidate[1] >= -90 && candidate[1] <= 90;

export function extractClusterHalos(features: unknown): ClusterHalo[] {
  if (!Array.isArray(features)) return [];
  const result: ClusterHalo[] = [];
  for (const raw of features) {
    if (typeof raw !== 'object' || raw === null) continue;
    const f = raw as {geometry?: {type?: string; coordinates?: unknown}; properties?: Record<string, unknown>};
    if (f.geometry?.type !== 'Point' || !validPosition(f.geometry.coordinates)) continue;
    const count = f.properties?.count;
    if (f.properties?.kind !== 'cluster' || typeof count !== 'number' || !Number.isInteger(count) || count < 2) continue;
    result.push({position:[f.geometry.coordinates[0],f.geometry.coordinates[1]],count});
    if (result.length >= 500) break; // cap decorative GPU layer only; not an analytical count
  }
  return result;
}
