/**
 * Découpe une pré-écoute MP3 à la trame. Décoder un titre entier demanderait près de 100 Mo de mémoire :
 * seules les secondes entendues le sont.
 */

const bitrates = {
  1: [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
  2: [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160]
};
const rates = { 3: [44100, 48000, 32000], 2: [22050, 24000, 16000], 0: [11025, 12000, 8000] };

/** Retard de l'encodeur (576) et du décodeur (529), en échantillons. */
const delaySamples = 1105;

/** Trames relues avant l'extrait : une trame s'appuie sur les précédentes. */
const warmUpFrames = 3;

interface Frame {
  size: number;
  samples: number;
  rate: number;
}

function frameAt(bytes: Uint8Array, at: number): Frame | undefined {
  if (at + 4 > bytes.length || bytes[at] !== 0xff || (bytes[at + 1]! & 0xe0) !== 0xe0) return;
  const version = (bytes[at + 1]! >> 3) & 3;
  if (version === 1 || ((bytes[at + 1]! >> 1) & 3) !== 1) return; // Réservée, ou autre que Layer III.
  const kbps = bitrates[version === 3 ? 1 : 2][bytes[at + 2]! >> 4];
  const rate = rates[version as 0 | 2 | 3][(bytes[at + 2]! >> 2) & 3];
  if (!kbps || !rate) return;
  const samples = version === 3 ? 1152 : 576;
  const padding = (bytes[at + 2]! >> 1) & 1;
  return { size: Math.floor(((samples / 8) * kbps * 1000) / rate) + padding, samples, rate };
}

/** Début du son : après l'étiquette ID3, s'il y en a une. */
function audioStart(bytes: Uint8Array): number {
  if (bytes[0] !== 0x49 || bytes[1] !== 0x44 || bytes[2] !== 0x33) return 0;
  return 10 + ((bytes[6]! << 21) | (bytes[7]! << 14) | (bytes[8]! << 7) | bytes[9]!);
}

/** Première trame : elle peut décrire le fichier au lieu de porter du son. */
function isInfo(bytes: Uint8Array, at: number, size: number): boolean {
  const text = String.fromCharCode(...bytes.subarray(at + 4, at + Math.min(size, 48)));
  return text.includes('Info') || text.includes('Xing');
}

export interface Mp3Part {
  bytes: Uint8Array<ArrayBuffer>;
  /** Où commence l'extrait demandé dans le son décodé, en secondes. */
  offset: number;
}

/** Nul : ce n'est pas un MP3 lisible, ou l'extrait est hors du fichier. */
export function cutMp3(
  file: Uint8Array<ArrayBuffer>,
  fromMs: number,
  toMs: number
): Mp3Part | null {
  let at = audioStart(file);
  let first = frameAt(file, at);
  if (!first) return null;
  if (isInfo(file, at, first.size)) {
    at += first.size;
    first = frameAt(file, at);
    if (!first) return null;
  }

  const { rate, samples } = first;
  const wanted = (fromMs / 1000) * rate + delaySamples;
  const startFrame = Math.max(Math.floor(wanted / samples) - warmUpFrames, 0);
  const endFrame = Math.ceil(((toMs / 1000) * rate + delaySamples) / samples) + 1;
  let start: number | undefined;
  for (let index = 0; index < endFrame; index++) {
    if (index === startFrame) start = at;
    const frame = frameAt(file, at);
    if (!frame) break;
    at += frame.size;
  }
  if (start === undefined || start >= Math.min(at, file.length)) return null;
  return {
    bytes: file.slice(start, at),
    offset: (wanted - startFrame * samples) / rate
  };
}
