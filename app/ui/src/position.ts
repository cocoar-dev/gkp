import type { Position } from './api/contracts';

/** The browser did not say where the user is. */
export class PositionError extends Error {
  constructor(readonly denied: boolean) {
    super(denied ? 'denied' : 'unknown');
  }
}

/** Where the user is, to about a hundred metres: nobody needs to know it better to find a place nearby. */
export function askPosition(): Promise<Position> {
  return new Promise((resolve, reject) => {
    if (!navigator.geolocation) return reject(new PositionError(false));
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => resolve({ lat: Number(coords.latitude.toFixed(3)), lon: Number(coords.longitude.toFixed(3)) }),
      (error) => reject(new PositionError(error.code === error.PERMISSION_DENIED)),
      { maximumAge: 60_000, timeout: 10_000 },
    );
  });
}

/** The same without asking for the permission. Null when the user did not give it before. */
export async function knownPosition(): Promise<Position | null> {
  try {
    const { state } = await navigator.permissions.query({ name: 'geolocation' });
    return state === 'granted' ? await askPosition() : null;
  } catch {
    return null;
  }
}
