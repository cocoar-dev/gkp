import type { Position } from '../api/contracts';

/** What the map shows. It is kept, so that the next page and the next visit go on there. */
export interface MapView {
  center: Position;
  zoom: number;
}

const STORED = 'gkp.map';

export function storedView(): MapView | null {
  try {
    const { lat, lon, zoom } = JSON.parse(localStorage.getItem(STORED)!);
    if ([lat, lon, zoom].every(Number.isFinite)) return { center: { lat, lon }, zoom };
  } catch {
    // The first visit, or something else wrote there.
  }
  return null;
}

export function storeView({ center, zoom }: MapView): void {
  localStorage.setItem(STORED, JSON.stringify({ ...center, zoom }));
}
