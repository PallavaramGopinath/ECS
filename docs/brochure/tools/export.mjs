// Exports docs/brochure/index.html to print-ready PDFs and checks them.
//
//   node docs/brochure/tools/export.mjs            -> ECS-Brochure-A5.pdf (trim size) and ECS-Brochure-A5-bleed.pdf
//   node docs/brochure/tools/export.mjs --no-bleed -> trim-size file only
//
// Uses a private headless Chrome (Node 22, no npm packages). Fails (exit 1) when a layout check fails:
//   page size, content outside the 8 mm safe area, overflowing or clipped text, images under 300 dpi,
//   fonts not loaded, page count, MediaBox, fonts not embedded. Placeholders are listed, not failed.

import { spawn } from 'node:child_process';
import { mkdtempSync, readFileSync, writeFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { fixPageBoxes } from './pdf-boxes.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, '..');
const CHROME = process.env.CHROME || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const PORT = 9400 + Math.floor(Math.random() * 400);
const PAGES = 20, TRIM_W = 148, TRIM_H = 210, BLEED = 3, SAFE_MIN = 8, MIN_DPI = 300;
const withBleed = !process.argv.includes('--no-bleed');

const profile = mkdtempSync(join(tmpdir(), 'ecs-brochure-chrome-'));
const chrome = spawn(CHROME, ['--headless=new', `--remote-debugging-port=${PORT}`, `--user-data-dir=${profile}`,
  '--no-first-run', '--no-default-browser-check', '--hide-scrollbars', '--allow-file-access-from-files', 'about:blank'],
  { stdio: 'ignore' });
const cleanup = () => { try { chrome.kill(); } catch {} try { rmSync(profile, { recursive: true, force: true }); } catch {} };
process.on('exit', cleanup);

async function connect() {
  for (let i = 0; i < 80; i++) {
    try {
      const list = await (await fetch(`http://127.0.0.1:${PORT}/json`)).json();
      const page = list.find(t => t.type === 'page');
      if (page) return page.webSocketDebuggerUrl;
    } catch {}
    await new Promise(r => setTimeout(r, 150));
  }
  throw new Error('headless Chrome did not start');
}

const ws = new WebSocket(await connect());
await new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
let seq = 0; const waiting = new Map(); const events = [];
ws.onmessage = e => {
  const m = JSON.parse(e.data);
  if (m.id && waiting.has(m.id)) { const { res, rej } = waiting.get(m.id); waiting.delete(m.id); m.error ? rej(new Error(m.error.message)) : res(m.result); }
  else if (m.method) events.push(m);
};
const send = (method, params = {}) => new Promise((res, rej) => { const id = ++seq; waiting.set(id, { res, rej }); ws.send(JSON.stringify({ id, method, params })); });
const evaluate = async expr => {
  const r = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true });
  if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r.result.value;
};

await send('Page.enable'); await send('Runtime.enable');
await send('Emulation.setEmulatedMedia', { media: 'print' });

const LAYOUT_CHECK = String.raw`(async (bleedMm) => {
  if (bleedMm) document.body.classList.add('bleed'); else document.body.classList.remove('bleed');
  let ps = document.getElementById('export-page-size');
  if (!ps) { ps = document.createElement('style'); ps.id = 'export-page-size'; document.head.appendChild(ps); }
  ps.textContent = '@page { size: ' + (${TRIM_W} + 2 * bleedMm) + 'mm ' + (${TRIM_H} + 2 * bleedMm) + 'mm; margin: 0; }';
  await document.fonts.ready;
  await Promise.all([...document.images].map(i => i.complete ? 0 : new Promise(r => { i.onload = i.onerror = r; })));
  if (window.fitPages) await window.fitPages();   // narrows figures on a page that would overflow
  await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
  const PX = 96 / 25.4, errors = [], notes = [];
  const pages = [...document.querySelectorAll('.page')];
  const wantW = (${TRIM_W} + 2 * bleedMm) * PX, wantH = (${TRIM_H} + 2 * bleedMm) * PX;
  pages.forEach((pg, i) => {
    const n = i + 1, r = pg.getBoundingClientRect();
    if (Math.abs(r.width - wantW) > 0.6 || Math.abs(r.height - wantH) > 0.6)
      errors.push('p' + n + ': page is ' + (r.width / PX).toFixed(2) + ' x ' + (r.height / PX).toFixed(2) + ' mm');
    // safe box: ${SAFE_MIN} mm inside the trim
    const s = { l: r.left + (bleedMm + ${SAFE_MIN}) * PX, t: r.top + (bleedMm + ${SAFE_MIN}) * PX,
                r: r.right - (bleedMm + ${SAFE_MIN}) * PX, b: r.bottom - (bleedMm + ${SAFE_MIN}) * PX };
    const safe = pg.querySelector('.safe');
    if (!safe) { errors.push('p' + n + ': no .safe'); return; }
    for (const el of safe.querySelectorAll('*')) {
      const cs = getComputedStyle(el);
      if (cs.display === 'none' || cs.visibility === 'hidden') continue;
      const e = el.getBoundingClientRect();
      if (e.width === 0 && e.height === 0) continue;
      if (el.closest('.collage')) continue;   // cover collage is clipped on purpose, checked separately
      const tol = 0.5;
      if (e.left < s.l - tol || e.top < s.t - tol || e.right > s.r + tol || e.bottom > s.b + tol) {
        errors.push('p' + n + ': outside safe area: <' + el.tagName.toLowerCase() + (el.className ? '.' + String(el.className).split(' ')[0] : '') + '> "' +
          (el.textContent || el.getAttribute('src') || '').trim().slice(0, 40) + '" ' +
          [e.left - s.l, e.top - s.t, s.r - e.right, s.b - e.bottom].map(v => (v / PX).toFixed(1)).join('/') + ' mm');
        break;
      }
      if ((el.scrollHeight > el.clientHeight + 1 || el.scrollWidth > el.clientWidth + 1) && cs.overflow !== 'visible' && el.clientHeight > 0)
        errors.push('p' + n + ': clipped content in <' + el.tagName.toLowerCase() + '.' + String(el.className).split(' ')[0] + '>');
    }
    // body column must not overflow the footer
    const body = pg.querySelector('.body'), foot = pg.querySelector('.foot');
    if (body && foot) {
      const last = [...body.children].filter(c => getComputedStyle(c).display !== 'none').pop();
      if (last && last.getBoundingClientRect().bottom > foot.getBoundingClientRect().top + 0.5)
        errors.push('p' + n + ': body runs into the footer by ' + ((last.getBoundingClientRect().bottom - foot.getBoundingClientRect().top) / PX).toFixed(1) + ' mm');
      if (body.scrollHeight > body.clientHeight + 1) errors.push('p' + n + ': body overflows (' + ((body.scrollHeight - body.clientHeight) / PX).toFixed(1) + ' mm)');
    }
    // images
    for (const img of pg.querySelectorAll('img')) {
      if (!img.complete || !img.naturalWidth) { errors.push('p' + n + ': image not loaded ' + img.getAttribute('src')); continue; }
      const w = img.getBoundingClientRect().width / PX / 25.4;
      const dpi = img.naturalWidth / w;
      if (dpi < ${MIN_DPI}) errors.push('p' + n + ': ' + img.getAttribute('src') + ' only ' + Math.round(dpi) + ' dpi');
      else notes.push('p' + n + ': ' + img.getAttribute('src').replace('img/', '') + ' ' + Math.round(dpi) + ' dpi, ' + (w * 25.4).toFixed(0) + ' mm wide');
    }
    // page number on inside pages
    if (n > 1 && n < pages.length) {
      const pn = pg.querySelector('.pn');
      if (!pn || pn.textContent.trim() !== String(n)) errors.push('p' + n + ': page number is "' + (pn ? pn.textContent.trim() : 'missing') + '"');
    }
  });
  const faces = [...document.fonts].map(f => f.family + ' ' + f.weight + ' ' + f.status);
  const used = new Set();
  for (const el of document.querySelectorAll('.page *')) { const cs = getComputedStyle(el); if (el.childNodes.length && [...el.childNodes].some(c => c.nodeType === 3 && c.nodeValue.trim())) used.add(cs.fontWeight); }
  for (const w of used) if (!document.fonts.check(w + ' 10px Jakarta')) errors.push('font weight ' + w + ' not loaded');
  const ph = [...document.querySelectorAll('.ph, .confirm')].map(e => 'p' + (pages.indexOf(e.closest('.page')) + 1) + ': ' + e.textContent.trim().replace(/\s+/g, ' ').slice(0, 60));
  return { pages: pages.length, errors, notes, faces: faces.filter(f => !f.endsWith('loaded')), placeholders: ph, weights: [...used] };
})`;

function pdfChecks(buf, wMm, hMm) {
  const s = buf.toString('latin1'), errors = [];
  const pages = (s.match(/\/Type\s*\/Page(?![s\w])/g) || []).length;
  if (pages !== PAGES) errors.push(`PDF has ${pages} pages, expected ${PAGES}`);
  const boxes = [...s.matchAll(/\/MediaBox\s*\[\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*\]/g)];
  const wPt = wMm / 25.4 * 72, hPt = hMm / 25.4 * 72;
  const bad = boxes.filter(b => Math.abs(b[3] - b[1] - wPt) > 0.6 || Math.abs(b[4] - b[2] - hPt) > 0.6);
  if (!boxes.length) errors.push('no MediaBox found');
  if (bad.length) errors.push(`${bad.length} MediaBox entries are not ${wPt.toFixed(2)} x ${hPt.toFixed(2)} pt`);
  const descriptors = (s.match(/\/Type\s*\/FontDescriptor/g) || []).length;
  const embedded = (s.match(/\/FontFile[23]?\s/g) || []).length;
  if (descriptors === 0) errors.push('no fonts found in PDF');
  if (embedded < descriptors) errors.push(`${descriptors - embedded} of ${descriptors} fonts are not embedded`);
  const names = [...new Set([...s.matchAll(/\/FontName\s*\/([A-Z]{6}\+)?([^\s/>]+)/g)].map(m => m[2]))];
  return { pages, mediaBox: boxes[0] ? `${(boxes[0][3] - boxes[0][1]).toFixed(2)} x ${(boxes[0][4] - boxes[0][2]).toFixed(2)} pt` : '?', fonts: names, embedded: `${embedded}/${descriptors}`, errors };
}

const url = pathToFileURL(join(root, 'index.html')).href;
await send('Page.navigate', { url });
for (let i = 0; i < 100 && !events.some(e => e.method === 'Page.loadEventFired'); i++) await new Promise(r => setTimeout(r, 100));

let failed = false;
const runs = [{ bleed: 0, file: 'ECS-Brochure-A5.pdf' }];
if (withBleed) runs.push({ bleed: BLEED, file: 'ECS-Brochure-A5-bleed.pdf' });
for (const run of runs) {
  const w = TRIM_W + 2 * run.bleed, h = TRIM_H + 2 * run.bleed;
  const res = await evaluate(`${LAYOUT_CHECK}(${run.bleed})`);
  console.log(`\n== ${run.file}  (${w} x ${h} mm)`);
  if (run.bleed === 0) {
    res.notes.forEach(n => console.log('  ' + n));
    if (res.placeholders.length) { console.log('  placeholders still to fill:'); res.placeholders.forEach(p => console.log('    - ' + p)); }
  }
  if (res.faces.length) res.errors.push('fonts not loaded: ' + res.faces.join(', '));
  const { data } = await send('Page.printToPDF', {
    printBackground: true, preferCSSPageSize: true, displayHeaderFooter: false,
    paperWidth: w / 25.4, paperHeight: h / 25.4, marginTop: 0, marginBottom: 0, marginLeft: 0, marginRight: 0,
    generateDocumentOutline: false, generateTaggedPDF: false,
  });
  const buf = fixPageBoxes(Buffer.from(data, 'base64'), { widthMm: w, heightMm: h, bleedMm: run.bleed }).buf;
  const out = join(root, run.file);
  writeFileSync(out, buf);
  const pc = pdfChecks(buf, w, h);
  console.log(`  pdf: ${pc.pages} pages, MediaBox ${pc.mediaBox}, fonts embedded ${pc.embedded} (${pc.fonts.join(', ')}), ${(buf.length / 1048576).toFixed(1)} MB`);
  const errs = [...res.errors, ...pc.errors];
  if (errs.length) { failed = true; console.log('  FAILED:'); errs.forEach(e => console.log('    x ' + e)); }
  else console.log('  all checks passed');
  console.log('  -> ' + out);
}
ws.close();
cleanup();
process.exit(failed ? 1 : 0);
