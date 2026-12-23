import { signSvg } from '../icons';
import type { Tone } from './tones';

/** Filled is open. Hollow is closed or not known. A faded place is closed for good or may be somewhere else. */
export type MarkState = 'open' | 'quiet' | 'faded';

export const RATIO = 2;
const FACE = '570 13.5px "Besley Variable"';
const SIGN = 24;

/** The name of an image of the chart says all that is on it. Without a sign it is a dot. */
export const markName = (state: MarkState, sign = '', name = ''): string => JSON.stringify([state, sign, name]);

export async function drawMark(image: string, tone: Tone): Promise<ImageData> {
  const [state, sign, name] = JSON.parse(image) as [MarkState, string, string];
  return sign ? plate(state, sign, name, tone) : dot(state, tone);
}

function canvas(width: number, height: number) {
  const element = document.createElement('canvas');
  [element.width, element.height] = [width * RATIO, height * RATIO];
  const pen = element.getContext('2d')!;
  pen.scale(RATIO, RATIO);
  return { pen, image: () => pen.getImageData(0, 0, element.width, element.height) };
}

function disc(pen: CanvasRenderingContext2D, x: number, y: number, radius: number, border: number, state: MarkState, tone: Tone): void {
  pen.beginPath();
  pen.arc(x, y, radius, 0, Math.PI * 2);
  pen.fillStyle = tone(state === 'open' ? 'ink' : 'paper');
  pen.fill();
  pen.lineWidth = border;
  pen.strokeStyle = tone(state === 'open' ? 'paper' : state === 'faded' ? 'rail' : 'ink');
  pen.stroke();
}

function dot(state: MarkState, tone: Tone): ImageData {
  const { pen, image } = canvas(10, 10);
  disc(pen, 5, 5, 3.5, 1.3, state, tone);
  return image();
}

/** The sign and the name of a place in the typeface of the names, drawn as one so that the chart keeps them apart from others. */
async function plate(state: MarkState, sign: string, name: string, tone: Tone): Promise<ImageData> {
  const words = name.length > 26 ? `${name.slice(0, 24).trimEnd()}…` : name;
  await document.fonts.load(FACE, words).catch(() => []);
  const measure = canvas(1, 1).pen;
  measure.font = FACE;
  const { pen, image } = canvas(Math.ceil(measure.measureText(words).width) + SIGN + 12, SIGN + 4);
  disc(pen, SIGN / 2 + 1, SIGN / 2 + 2, SIGN / 2 - 1.5, 1.5, state, tone);
  const ink = tone(state === 'faded' ? 'text' : 'ink');
  const picture = new Image();
  picture.src = `data:image/svg+xml,${encodeURIComponent(signSvg(sign).replaceAll('currentColor', state === 'open' ? tone('paper') : ink))}`;
  await picture.decode();
  pen.drawImage(picture, 6, 7, 14, 14);
  pen.font = FACE;
  pen.textBaseline = 'middle';
  pen.lineJoin = 'round';
  pen.lineWidth = 4;
  pen.strokeStyle = tone('halo');
  pen.strokeText(words, SIGN + 6, SIGN / 2 + 2.5);
  pen.fillStyle = ink;
  pen.fillText(words, SIGN + 6, SIGN / 2 + 2.5);
  return image();
}
