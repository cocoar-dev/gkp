import type { Position } from '../api/contracts';

export function metresBetween(a: Position, b: Position): number {
  const x = (b.lon - a.lon) * Math.cos(((a.lat + b.lat) / 2) * (Math.PI / 180));
  return Math.hypot(x, b.lat - a.lat) * 111_195;
}

/** Minutes on foot. Streets are longer than the straight line, and 80 metres a minute is a calm walk. */
export const walkMinutes = (metres: number): number => Math.max(1, Math.round((metres * 1.3) / 80));
