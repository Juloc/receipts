// Belege: the receipt page works without this file (PAGE-01). With it the phone's tabs "Bon" and "Positionen" swap the two panes in place, so what is typed stays; and while a receipt is being read, the page refreshes once
// when the reading is done (it has no form then, so nothing typed can be lost).
import { subscribe } from '../c/stream.js';

const tabs = document.querySelector('.receipt-tabs');
tabs?.addEventListener('click', (e) => {
  const link = e.target.closest('a[href]');
  if (!link || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
  const tab = new URL(link.href).searchParams.get('tab');
  if (!document.querySelector(`[data-pane="${tab}"]`)) return;
  e.preventDefault();
  for (const pane of document.querySelectorAll('[data-pane]')) pane.classList.toggle('off', pane.dataset.pane !== tab);
  for (const other of tabs.querySelectorAll('a[href]')) {
    if (other === link) other.setAttribute('aria-current', 'page'); else other.removeAttribute('aria-current');
  }
  history.replaceState(history.state, '', link.href);
});

const box = document.querySelector('[data-reading]');
if (box) {
  const id = box.dataset.reading;
  let done = false;
  const refresh = () => { if (!done) { done = true; location.reload(); } };
  subscribe('/api/live/receipts', 'read', (data) => { if (String(data).trim() === id) refresh(); });
  // the reading may have ended between the writing of the page and the start of the stream: ask once
  setTimeout(async () => {
    try {
      const answer = await fetch(location.href, { headers: { Accept: 'text/html' } });
      if (answer.ok && !(await answer.text()).includes(`data-reading="${id}"`)) refresh();
    } catch { /* the stream still tells */ }
  }, 3000);
}
