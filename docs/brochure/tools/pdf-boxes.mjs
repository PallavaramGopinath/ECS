// Chrome snaps PDF page sizes to its own grid (A5 comes out as 420 x 594.96 pt instead of 419.53 x 595.28).
// This rewrites each page's MediaBox to the exact size and re-anchors the page content to the new top edge
// (Chrome draws every page from the top, at 300 dpi), then rebuilds the cross-reference table.
// For the bleed file it also writes TrimBox (the A5 trim) and BleedBox, which presses use for imposition.

import { inflateSync, deflateSync } from 'node:zlib';

const MM = 72 / 25.4;
const fmt = v => (Math.round(v * 1000) / 1000).toString();

export function fixPageBoxes(buf, { widthMm, heightMm, bleedMm = 0 }) {
  const s = buf.toString('latin1');
  const W = widthMm * MM, H = heightMm * MM, b = bleedMm * MM;

  // classic xref table written by Skia: "xref\n0 N\n" then N 20-byte entries
  const xi = s.lastIndexOf('\nxref\n');
  const head = s.slice(xi + 6).match(/^0 (\d+)\r?\n/);
  if (xi < 0 || !head) throw new Error('pdf-boxes: no classic xref table');
  const n = Number(head[1]);
  const entries = [];
  let p = xi + 6 + head[0].length;
  for (let i = 0; i < n; i++, p += 20) {
    const e = s.slice(p, p + 20);
    entries.push({ off: Number(e.slice(0, 10)), used: e[17] === 'n' });
  }
  const trailer = s.slice(s.indexOf('trailer', p));
  const objs = entries.map((e, i) => ({ i, ...e })).filter(e => e.used).sort((a, z) => a.off - z.off);
  for (let k = 0; k < objs.length; k++) objs[k].end = k + 1 < objs.length ? objs[k + 1].off : xi + 1;

  const text = new Map(objs.map(o => [o.i, s.slice(o.off, o.end)]));
  const contents = new Set();
  let pages = 0;
  for (const o of objs) {
    let t = text.get(o.i);
    if (!/\/Type\s*\/Page(?![s\w])/.test(t)) continue;
    pages++;
    const box = `/MediaBox [0 0 ${fmt(W)} ${fmt(H)}]` + (b ? `\n/BleedBox [0 0 ${fmt(W)} ${fmt(H)}]\n/TrimBox [${fmt(b)} ${fmt(b)} ${fmt(W - b)} ${fmt(H - b)}]` : '');
    t = t.replace(/\/MediaBox\s*\[[^\]]*\]/, box);
    text.set(o.i, t);
    const c = t.match(/\/Contents\s+(\d+)\s+0\s+R/);
    if (!c) throw new Error('pdf-boxes: page without a single content stream');
    contents.add(Number(c[1]));
  }
  for (const id of contents) {
    const t = text.get(id);
    const m = t.match(/^(\d+ 0 obj\s*<<)([^]*?)(>>\s*stream\r?\n)/);
    const len = Number(m[2].match(/\/Length\s+(\d+)/)[1]);
    const start = m[0].length;
    const raw = Buffer.from(t.slice(start, start + len), 'latin1');
    let body = inflateSync(raw).toString('latin1');
    const first = body.match(/^\s*([-\d.]+) 0 0 (-[\d.]+) 0 ([\d.]+) cm/);
    if (!first) throw new Error('pdf-boxes: unexpected first operator in content stream ' + id);
    body = body.replace(first[0], `.24 0 0 -.24 0 ${fmt(H)} cm`);
    const z = deflateSync(Buffer.from(body, 'latin1'));
    const dict = m[2].replace(/\/Length\s+\d+/, '/Length ' + z.length);
    const tail = t.slice(start + len);
    text.set(id, m[1] + dict + m[3] + z.toString('latin1') + tail);
  }

  let out = s.slice(0, objs[0].off);
  const offs = new Array(n).fill(null);
  for (const o of objs) { offs[o.i] = out.length; out += text.get(o.i); }
  const xref = out.length + (out.endsWith('\n') ? 0 : 1);
  if (!out.endsWith('\n')) out += '\n';
  out += `xref\n0 ${n}\n`;
  for (let i = 0; i < n; i++) out += offs[i] === null ? '0000000000 65535 f \n' : String(offs[i]).padStart(10, '0') + ' 00000 n \n';
  out += trailer.replace(/startxref\s+\d+/, 'startxref\n' + xref);
  return { buf: Buffer.from(out, 'latin1'), pages };
}
