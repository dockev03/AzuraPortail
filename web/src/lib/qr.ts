import qrcode from 'qrcode-generator';

/** Marge blanche exigée par la norme, en modules. */
const margin = 4;

/** QR code en tracé SVG, calculé dans le navigateur : le secret ne part chez personne. */
export function qrPath(text: string): { size: number; path: string } {
  const qr = qrcode(0, 'M');
  qr.addData(text);
  qr.make();
  const count = qr.getModuleCount();
  let path = '';
  for (let row = 0; row < count; row++) {
    for (let column = 0; column < count; column++) {
      if (qr.isDark(row, column)) path += `M${column + margin} ${row + margin}h1v1h-1z`;
    }
  }
  return { size: count + 2 * margin, path };
}
