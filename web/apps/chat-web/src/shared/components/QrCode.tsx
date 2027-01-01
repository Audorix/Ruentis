import { useMemo } from 'react';
import { renderSVG } from 'uqr';

/** Drawn here in the browser: the text goes to no other service. Always dark on white, so every camera reads it. */
export function QrCode({ text, label, size = 200 }: { text: string; label: string; size?: number }) {
  const source = useMemo(() => `data:image/svg+xml,${encodeURIComponent(renderSVG(text, { border: 3 }))}`, [text]);
  return <img className="cx-qr" src={source} alt={label} width={size} height={size} />;
}
