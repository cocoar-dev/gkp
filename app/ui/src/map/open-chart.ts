import { AttributionControl, Map as Chart, type MapOptions, setWorkerUrl } from 'maplibre-gl';
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url';
import 'maplibre-gl/dist/maplibre-gl.css';
import type { useText } from '../i18n';

setWorkerUrl(workerUrl);

/** A flat map with the north on top. Without WebGL there is none, and what stands next to it has to be enough. */
export function openChart(t: ReturnType<typeof useText>['t'], options: MapOptions): Chart | undefined {
  let chart: Chart;
  try {
    chart = new Chart({
      minZoom: 1.5,
      maxZoom: 19,
      attributionControl: false,
      dragRotate: false,
      pitchWithRotate: false,
      touchPitch: false,
      fadeDuration: 150,
      locale: {
        'Map.Title': t('map.title'),
        'CooperativeGesturesHandler.WindowsHelpText': t('map.wheel', { key: t('map.ctrl') }),
        'CooperativeGesturesHandler.MacHelpText': t('map.wheel', { key: '⌘' }),
        'CooperativeGesturesHandler.MobileHelpText': t('map.fingers'),
      },
      ...options,
    });
  } catch {
    return undefined;
  }
  chart.touchZoomRotate.disableRotation();
  chart.keyboard.disableRotation();
  chart.addControl(new AttributionControl({ compact: false }), 'bottom-right');
  return chart;
}
