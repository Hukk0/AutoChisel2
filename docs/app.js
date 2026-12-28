(() => {
  const root = document.documentElement, $ = s => document.querySelector(s);
  const save = (k, v) => { try { localStorage.setItem(k, v); } catch { } };
  function lang(l) {
    root.lang = l; save('lang', l);
    document.title = document.body.dataset[l];
    document.querySelectorAll('.lang button').forEach(b => b.setAttribute('aria-pressed', b.dataset.l === l));
    const q = $('.search input'); q.placeholder = l === 'ru' ? 'Поиск по руководству' : 'Search the guide'; q.setAttribute('aria-label', q.placeholder);
  }
  lang(root.lang);
  document.querySelectorAll('.lang button').forEach(b => b.onclick = () => lang(b.dataset.l));
  $('.burger').onclick = e => e.currentTarget.setAttribute('aria-expanded', document.body.classList.toggle('menu'));
  document.querySelectorAll('nav.side a').forEach(a => a.addEventListener('click', () => document.body.classList.remove('menu')));

  // pictures open large
  const big = document.createElement('dialog'); big.className = 'big'; document.body.append(big);
  big.onclick = () => big.close();
  document.querySelectorAll('.shot').forEach(s => s.onclick = () => {
    const im = [...s.querySelectorAll('img')].find(i => i.offsetWidth) || s.querySelector('img');
    big.replaceChildren(Object.assign(new Image(), { src: im.src, alt: im.alt })); big.showModal();
  });

  // half real, half hologram
  const sp = $('.split');
  if (sp) {
    const r = sp.querySelector('input'), set = v => { v = Math.min(97, Math.max(3, v)); sp.style.setProperty('--x', v + '%'); r.value = v; };
    const at = e => { const b = sp.getBoundingClientRect(); set((e.clientX - b.left) / b.width * 100); };
    sp.addEventListener('pointermove', e => { if (e.pointerType === 'mouse' || e.buttons) at(e); });
    sp.addEventListener('pointerdown', at);
    r.oninput = () => set(+r.value);
  }

  // search
  const q = $('.search input'), hits = $('.hits'); let data, sel = -1;
  const esc = s => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
  async function find() {
    data = data || await (await fetch('search.json')).json();
    const l = root.lang, words = q.value.toLowerCase().trim().split(/\s+/).filter(Boolean);
    sel = -1;
    if (!words.length) return hits.classList.remove('on');
    const found = data.map(d => {
      const t = d.t[l].toLowerCase(), h = (d.h[l] || '').toLowerCase(), x = d.x[l].toLowerCase(); let n = 0;
      for (const w of words) { const a = (h.includes(w) ? 6 : 0) + (t.includes(w) ? 3 : 0) + (x.includes(w) ? 1 : 0); if (!a) return null; n += a; }
      return { d, n };
    }).filter(Boolean).sort((a, b) => b.n - a.n).slice(0, 9);
    hits.innerHTML = found.map(({ d }) => {
      const x = d.x[l], i = Math.max(0, x.toLowerCase().indexOf(words[0]) - 40);
      let bit = esc((i ? '…' : '') + x.slice(i, i + 120) + (x.length > i + 120 ? '…' : ''));
      for (const w of words) bit = bit.replace(new RegExp(esc(w).replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi'), m => '<mark>' + m + '</mark>');
      return `<a href="${d.u}">${esc(d.h[l] || d.t[l])}<small>${d.h[l] ? esc(d.t[l]) + ' · ' : ''}${bit}</small></a>`;
    }).join('') || `<p>${l === 'ru' ? 'Ничего не нашлось. Попробуйте другое слово.' : 'Nothing found. Try another word.'}</p>`;
    hits.classList.add('on');
  }
  q.oninput = find; q.onfocus = () => q.value && find();
  q.onkeydown = e => {
    const a = [...hits.querySelectorAll('a')];
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); sel = (sel + (e.key === 'ArrowDown' ? 1 : -1) + a.length) % Math.max(1, a.length); a.forEach((x, i) => x.classList.toggle('sel', i === sel)); a[sel]?.scrollIntoView({ block: 'nearest' }); }
    else if (e.key === 'Enter' && a.length) { location.href = a[Math.max(0, sel)].href; hits.classList.remove('on'); }
    else if (e.key === 'Escape') { hits.classList.remove('on'); q.blur(); }
  };
  hits.onclick = () => hits.classList.remove('on');
  document.addEventListener('click', e => { if (!e.target.closest('.search')) hits.classList.remove('on'); });
  document.addEventListener('keydown', e => { if ((e.ctrlKey || e.metaKey) && e.code === 'KeyK') { e.preventDefault(); q.focus(); q.select(); } });
})();
