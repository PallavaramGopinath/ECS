#!/usr/bin/env node
// Brochure screenshot tool. Drives the Chrome window that was opened with
//   open -na "Google Chrome" --args --user-data-dir=<tmp> --remote-debugging-port=9333 http://localhost:5291/login
// after a person has signed in there. No npm packages: Node 22's global WebSocket talks DevTools.
//
//   node capture.mjs nav <path>                     open a page of the app (http://localhost:5291<path>)
//   node capture.mjs eval '<js>'                    run JS in the page (await allowed), print the result
//   node capture.mjs peek [out.png]                 1x screenshot of the viewport, for review
//   node capture.mjs rect '<css selector>'          bounding boxes (document coordinates)
//   node capture.mjs shot <name> <selector|x,y,w,h> [--pad 6] [--keep-amounts] [--in-view] [--extra '<css>,<css>']
//                                                  3x screenshot to docs/brochure/img/src/shot-<name>.png
//
// Before every `shot` the page is made safe for print:
//   * the signed-in user's name in the top bar is replaced with "admin";
//   * unless --keep-amounts, every money figure (n.nn) is multiplied by one random factor per page
//     (0.55 to 1.45, never recorded), whole rupees stay whole, and table total rows are recomputed
//     from the rewritten rows. Rates, percentages, periods, ids and dates are left alone.
import { writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const BASE = process.env.APP_BASE || 'http://localhost:5291';
const PORT = process.env.CDP_PORT || '9333';
const WIDTH = Number(process.env.SHOT_WIDTH || 1280);
const HEIGHT = Number(process.env.SHOT_HEIGHT || 900);
const DSF = 3;
const here = dirname(fileURLToPath(import.meta.url));
const IMG = resolve(here, '..', 'img', 'src');

async function connect() {
  const list = await (await fetch(`http://127.0.0.1:${PORT}/json`)).json();
  const page = list.find(t => t.type === 'page' && t.url.startsWith(BASE)) || list.find(t => t.type === 'page');
  if (!page) throw new Error('No Chrome page found on port ' + PORT);
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((ok, bad) => { ws.onopen = ok; ws.onerror = bad; });
  let id = 0; const pending = new Map(); const listeners = [];
  ws.onmessage = ev => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { const p = pending.get(m.id); pending.delete(m.id); m.error ? p.bad(new Error(m.error.message)) : p.ok(m.result); }
    else if (m.method) listeners.forEach(l => l(m));
  };
  const send = (method, params = {}) => new Promise((ok, bad) => { const i = ++id; pending.set(i, { ok, bad }); ws.send(JSON.stringify({ id: i, method, params })); });
  const once = (method, ms = 30000) => new Promise((ok, bad) => {
    const t = setTimeout(() => bad(new Error('timeout ' + method)), ms);
    listeners.push(function l(m) { if (m.method === method) { clearTimeout(t); listeners.splice(listeners.indexOf(l), 1); ok(m.params); } });
  });
  return { send, once, close: () => ws.close() };
}

async function evaluate(c, expr) {
  const r = await c.send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true, replMode: true });
  if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r.result.value;
}

const sleep = ms => new Promise(r => setTimeout(r, ms));

// Waits until Blazor has no pending fetches for a moment.
async function settle(c, ms = 900) {
  await evaluate(c, `new Promise(r => { let n = 0; const t = setInterval(() => {
      const busy = document.querySelector('.spinner-border, .loading, [aria-busy="true"]');
      n = busy ? 0 : n + 1; if (n >= ${Math.ceil(ms / 150)}) { clearInterval(t); r(true); } }, 150);
      setTimeout(() => { clearInterval(t); r(false); }, 15000); })`);
}

const SAFE_PAGE = String.raw`(() => {
  const RATE = /(rate|roi|%|percent|per\s*cent|period|month|days|year|no\.?$|number|\bid$|instal?ment\s*no|age|ratio|times)/i;
  // top bar: signed-in user
  document.querySelectorAll('.ts-value[title]').forEach(el => {
    const t = el.getAttribute('title') || '';
    if (t.includes('@') || el.closest('.topbar') && /user|login/i.test(el.parentElement?.textContent || '')) {
      el.textContent = 'admin'; el.setAttribute('title', 'admin');
    }
  });
  // any e-mail address anywhere (user names are e-mails in some societies)
  const EMAIL = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
  const ew = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n; (n = ew.nextNode());) if (EMAIL.test(n.nodeValue)) { EMAIL.lastIndex = 0; n.nodeValue = n.nodeValue.replace(EMAIL, 'admin'); }
  document.querySelectorAll('input, textarea').forEach(i => { if (EMAIL.test(i.value)) { EMAIL.lastIndex = 0; i.value = i.value.replace(EMAIL, 'user@example.com'); } EMAIL.lastIndex = 0; });
  document.querySelectorAll('[title]').forEach(e => { const t = e.getAttribute('title'); if (EMAIL.test(t)) e.setAttribute('title', t.replace(EMAIL, 'admin')); EMAIL.lastIndex = 0; });
  if (window.__keepAmounts) return { factor: null };
  if (!window.__fx) window.__fx = Math.round((0.55 + Math.random() * 0.9) * 100) / 100;
  const f = window.__fx;
  const MONEY = /^(-?)(₹\s?|Rs\.?\s?)?(\d{1,3}(?:,\d{2})*,\d{3}|\d{1,3}(?:,\d{3})+|\d+)\.(\d{2})(\s*(?:Dr|Cr))?$/;
  const parse = s => { const m = s.trim().match(MONEY); if (!m) return null;
    return { neg: m[1], cur: m[2] || '', v: Number(m[3].replace(/,/g, '') + '.' + m[4]), grouped: m[3].includes(','),
             indian: /\d,\d{2},\d{3}/.test(m[3]) || /^\d{1,2},\d{3}$/.test(m[3]) && false, sfx: m[5] || '' }; };
  const fmt = (v, p) => {
    const s = Math.abs(v).toFixed(2); let [i, d] = s.split('.');
    if (p.grouped) {
      const indian = window.__indian ?? true;
      if (indian && i.length > 3) { const last3 = i.slice(-3); let rest = i.slice(0, -3); rest = rest.replace(/\B(?=(\d{2})+(?!\d))/g, ','); i = rest + ',' + last3; }
      else i = i.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    }
    return p.neg + p.cur + i + '.' + d + p.sfx;
  };
  const scale = v => { const x = v * f; return Math.abs(v - Math.round(v)) < 1e-9 ? Math.round(x) : Math.round(x * 100) / 100; };
  const headerOf = td => {
    const table = td.closest('table'); if (!table) return '';
    const row = td.parentElement; let idx = 0;
    for (const c of row.children) { if (c === td) break; idx += c.colSpan || 1; }
    const heads = table.querySelectorAll('thead tr');
    let txt = '';
    heads.forEach(tr => { let k = 0; for (const th of tr.children) { const span = th.colSpan || 1; if (idx >= k && idx < k + span) txt += ' ' + th.textContent; k += span; } });
    return txt;
  };
  const labelOf = el => {
    if (el.id) { const l = document.querySelector('label[for="' + CSS.escape(el.id) + '"]'); if (l) return l.textContent; }
    let l = null, a = el.parentElement;
    for (let i = 0; i < 4 && a && !l; i++, a = a.parentElement) l = a.querySelector(':scope > label, :scope > .form-label');
    // an input in a table row is labelled by its column header, or else by the row's first cell
    const td = !l && el.closest('td');
    const rowLab = td ? (headerOf(td) || '') + ' ' + (td.parentElement.cells[0] !== td ? td.parentElement.cells[0].textContent : '') : '';
    return (l ? l.textContent : rowLab) + ' ' + (el.getAttribute('aria-label') || '') + ' ' + (el.placeholder || '');
  };
  let changed = 0;
  // table cells and loose text
  const walker = document.createTreeWalker(document.querySelector('main, article, .content, body') || document.body, NodeFilter.SHOW_TEXT);
  const nodes = []; while (walker.nextNode()) nodes.push(walker.currentNode);
  for (const n of nodes) {
    const p = parse(n.nodeValue); if (!p) continue;
    const host = n.parentElement; if (!host || host.closest('[data-fx]') || host.closest('.topbar, nav, .sidebar')) continue;
    const td = host.closest('td, th');
    const ctx = td ? headerOf(td) : (host.previousElementSibling?.textContent || host.parentElement?.firstElementChild?.textContent || '');
    if (RATE.test(ctx) && !/amount|amt|balance|total|principal|interest\s*(amt|amount|due|paid)|demand|salary|pay\b/i.test(ctx)) continue;
    n.nodeValue = n.nodeValue.replace(n.nodeValue.trim(), fmt(scale(p.v), p)); host.setAttribute('data-fx', '1'); changed++;
  }
  // inputs
  document.querySelectorAll('input').forEach(el => {
    if (el.dataset.fx || el.type === 'date' || el.type === 'checkbox' || el.type === 'radio') return;
    const raw = el.value; if (!raw) return;
    const p = parse(raw) || (/^\d+$/.test(raw) && el.type === 'number' ? { neg: '', cur: '', v: Number(raw), grouped: false, sfx: '', whole: true } : null);
    if (!p) return;
    const lab = labelOf(el);
    if (RATE.test(lab) && !/amount|amt|balance|total|principal|demand|salary|pay\b/i.test(lab)) return;
    if (/period|months?\b|days?\b|tenure/i.test(lab)) return;  // "Principal Period" is a count, not money
    if (p.whole && !/amount|amt|balance|total|principal|demand|salary|pay|share|deposit|loan|limit|fee/i.test(lab)) return;
    const v = scale(p.v);
    el.value = p.whole ? String(Math.round(v)) : fmt(v, p);
    el.setAttribute('value', el.value); el.dataset.fx = '1'; changed++;
  });
  // recompute total rows from the rewritten body rows
  document.querySelectorAll('table').forEach(table => {
    const rows = [...table.querySelectorAll('tr')];
    const TOT = /^\s*(grand\s+)?total\b[^a-z]*$/i;  // "Total", "Grand Total:", not "Total Required Share Capital"
    const isTotal = tr => tr.closest('tfoot') || TOT.test(tr.cells[0]?.textContent || '') || TOT.test(tr.cells[1]?.textContent || '');
    const body = rows.filter(tr => tr.closest('tbody') && !isTotal(tr));
    rows.filter(isTotal).forEach(tr => {
      [...tr.cells].forEach((cell, ci) => {
        const p = parse(cell.textContent); if (!p) return;
        let sum = 0, any = false;
        body.forEach(b => { if (b.cells.length !== tr.cells.length) return; const q = parse(b.cells[ci]?.textContent || ''); if (q) { sum += (q.neg ? -1 : 1) * q.v; any = true; } });
        if (!any) return;
        const tn = [...cell.querySelectorAll('*')].concat([cell]).flatMap(e => [...e.childNodes]).find(x => x.nodeType === 3 && parse(x.nodeValue));
        if (tn) tn.nodeValue = tn.nodeValue.replace(tn.nodeValue.trim(), fmt(Math.round(sum * 100) / 100, { ...p, neg: sum < 0 ? '-' : '' }));
      });
    });
  });
  return { changed };
})()`;

async function main() {
  const [cmd, ...args] = process.argv.slice(2);
  const c = await connect();
  try {
    await c.send('Page.enable'); await c.send('Runtime.enable');
    await c.send('Emulation.setDeviceMetricsOverride', { width: WIDTH, height: HEIGHT, deviceScaleFactor: DSF, mobile: false });
    if (cmd === 'nav') {
      const url = args[0].startsWith('http') ? args[0] : BASE + args[0];
      // the access token lives 15 minutes; renew it first with the app's own silent refresh (as its pages do on a 401)
      await evaluate(c, `fetch('/api/Auth/refresh', { method: 'POST', credentials: 'include' }).then(r => r.status).catch(() => 0)`);
      const loaded = c.once('Page.loadEventFired', 45000);
      await c.send('Page.navigate', { url }); await loaded; await sleep(1500); await settle(c);
      console.log(await evaluate(c, 'location.href'));
    } else if (cmd === 'eval') {
      const v = await evaluate(c, args.join(' '));
      console.log(typeof v === 'string' ? v : JSON.stringify(v, null, 1));
    } else if (cmd === 'peek') {
      const out = args[0] || join(process.env.PEEK_DIR || '/tmp', 'peek.png');
      const r = await c.send('Page.captureScreenshot', { format: 'png', clip: { x: 0, y: await evaluate(c, 'scrollY'), width: WIDTH, height: HEIGHT, scale: 1 / DSF }, captureBeyondViewport: true });
      writeFileSync(out, Buffer.from(r.data, 'base64')); console.log(out);
    } else if (cmd === 'rect') {
      console.log(JSON.stringify(await evaluate(c, `[...document.querySelectorAll(${JSON.stringify(args[0])})].slice(0, 12).map(e => { const r = e.getBoundingClientRect(); return [Math.round(r.left + scrollX), Math.round(r.top + scrollY), Math.round(r.width), Math.round(r.height), (e.className || '').toString().slice(0, 40)]; })`)));
    } else if (cmd === 'shot') {
      const name = args[0], target = args[1];
      const opt = k => { const i = args.indexOf(k); return i > 0 ? args[i + 1] : undefined; };
      const pad = Number(opt('--pad') ?? 6);
      await evaluate(c, `window.__keepAmounts = ${args.includes('--keep-amounts')}`);
      const res = await evaluate(c, SAFE_PAGE);
      let box;
      if (/^\d+,\d+,\d+,\d+$/.test(target)) { const [x, y, w, h] = target.split(',').map(Number); box = { x, y, w, h }; }
      else box = await evaluate(c, `(() => { const els = [${[target, ...(opt('--extra') ? opt('--extra').split(',') : [])].map(s => JSON.stringify(s)).join(',')}].flatMap(s => [...document.querySelectorAll(s)].slice(0,1));
          if (!els.length) return null; let x1 = 1e9, y1 = 1e9, x2 = 0, y2 = 0;
          els.forEach(e => { const r = e.getBoundingClientRect(); x1 = Math.min(x1, r.left + scrollX); y1 = Math.min(y1, r.top + scrollY); x2 = Math.max(x2, r.right + scrollX); y2 = Math.max(y2, r.bottom + scrollY); });
          return { x: x1, y: y1, w: x2 - x1, h: y2 - y1 }; })()`);
      if (!box) throw new Error('selector not found: ' + target);
      await sleep(250);
      const clip = { x: Math.max(0, box.x - pad), y: Math.max(0, box.y - pad), width: box.w + 2 * pad, height: box.h + 2 * pad, scale: 1 };
      // --in-view: for dialogs (position: fixed). Capturing beyond the viewport resizes it to the page, which moves a centred dialog.
      const r = await c.send('Page.captureScreenshot', { format: 'png', clip, captureBeyondViewport: !args.includes('--in-view') });
      mkdirSync(IMG, { recursive: true });
      const out = join(IMG, `shot-${name}.png`);
      writeFileSync(out, Buffer.from(r.data, 'base64'));
      console.log(JSON.stringify({ out, cssWidth: Math.round(clip.width), cssHeight: Math.round(clip.height), px: [Math.round(clip.width * DSF), Math.round(clip.height * DSF)], amountsRewritten: res.changed ?? 0 }));
    } else {
      console.log('commands: nav <path> | eval <js> | peek [file] | rect <selector> | shot <name> <selector|x,y,w,h> [--pad n] [--keep-amounts] [--extra sel,sel]');
    }
  } finally { c.close(); }
}

setTimeout(() => { console.error("capture.mjs: timed out"); process.exit(2); }, Number(process.env.CAPTURE_TIMEOUT || 60000)).unref();
main().catch(e => { console.error(e.message); process.exit(1); });
