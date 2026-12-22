// Belege: the receipt page works without this file (PAGE-01). While a receipt is being read, it refreshes once when the reading is done, unless somebody has typed something.
import { subscribe } from '../c/stream.js';

const box = document.querySelector('[data-reading]');
if (box) {
  const id = box.dataset.reading;
  let typed = false, done = false;
  document.getElementById('receipt-form')?.addEventListener('input', () => { typed = true; });
  // the line editor's keys (add, move, remove) change the form without an input event
  document.getElementById('receipt-form')?.addEventListener('click', (e) => { if (e.target.closest('b-lines button')) typed = true; });
  const refresh = () => { if (!typed && !done) { done = true; location.reload(); } };
  subscribe('/api/live/receipts', 'read', (data) => { if (String(data).trim() === id) refresh(); });
  // the reading may have ended between the writing of the page and the start of the stream: ask once
  setTimeout(async () => {
    try {
      const answer = await fetch(location.href, { headers: { Accept: 'text/html' } });
      if (answer.ok && !(await answer.text()).includes(`data-reading="${id}"`)) refresh();
    } catch { /* the stream still tells */ }
  }, 3000);
}
