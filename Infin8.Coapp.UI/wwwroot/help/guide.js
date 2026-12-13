// Print every collapsed "deep dive" too.
window.addEventListener('beforeprint', () => document.querySelectorAll('details:not([open])').forEach(d => { d.dataset.printOpened = '1'; d.open = true; }));
window.addEventListener('afterprint', () => document.querySelectorAll('details[data-print-opened]').forEach(d => { delete d.dataset.printOpened; d.open = false; }));

(() => {
  const input = document.getElementById('guide-search');
  const results = document.getElementById('search-results');
  if (!input || !results) return;
  let pages;
  let pending;
  const load = async () => pages ??= await (await fetch('search-index.json')).json();
  const clear = () => { results.hidden = true; results.replaceChildren(); };
  const search = async () => {
    const terms = input.value.trim().toLocaleLowerCase().split(/\s+/).filter(Boolean);
    if (!terms.length) { clear(); return; }
    try {
      const data = await load();
      if (!input.value.trim()) return clear();
      const matches = data.map(page => {
        const haystack = `${page.title} ${page.text}`.toLocaleLowerCase();
        return { page, score: terms.every(term => haystack.includes(term)) ? terms.reduce((score, term) => score + (page.title.toLocaleLowerCase().includes(term) ? 3 : 1), 0) : 0 };
      }).filter(item => item.score).sort((a, b) => b.score - a.score).slice(0, 8);
      results.replaceChildren();
      if (!matches.length) { const p = document.createElement('p'); p.textContent = 'No matching guide pages.'; results.append(p); }
      for (const { page } of matches) {
        const a = document.createElement('a'); a.href = page.url;
        const title = document.createElement('strong'); title.textContent = page.title;
        const snippet = document.createElement('span');
        const at = Math.max(0, page.text.toLocaleLowerCase().indexOf(terms[0]) - 65);
        snippet.textContent = `${at ? '…' : ''}${page.text.slice(at, at + 150)}…`;
        a.append(title, snippet); results.append(a);
      }
      results.hidden = false;
    } catch { clear(); }
  };
  input.addEventListener('input', () => { clearTimeout(pending); pending = setTimeout(search, 120); });
  input.addEventListener('keydown', event => { if (event.key === 'Escape') { input.value = ''; clear(); } });
  document.addEventListener('click', event => { if (!event.target.closest('.search-bar')) clear(); });
})();
