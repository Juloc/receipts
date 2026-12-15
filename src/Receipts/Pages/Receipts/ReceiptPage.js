// Belege: the editor of a receipt works without this file (PAGE-01). With it, "Add line" shows the next spare line and a ticked line is struck through (also when the page comes back with it ticked).
(() => {
  const form = document.getElementById('receipt-form');
  if (!form) return;
  const add = form.querySelector('[data-add-line]');
  const spares = () => [...form.querySelectorAll('.rline.spare[hidden]')];
  const sync = () => { if (add) add.hidden = spares().length === 0; };
  if (add) {
    add.addEventListener('click', () => {
      const next = spares()[0];
      if (next) { next.hidden = false; const field = next.querySelector('input'); if (field) field.focus(); }
      sync();
    });
    sync();
  }
  const strike = (box) => { if (box instanceof HTMLInputElement && box.type === 'checkbox' && /^x\d+$/.test(box.name)) box.closest('.rline')?.classList.toggle('removed', box.checked); };
  form.addEventListener('change', (event) => strike(event.target));
  // the page comes back with ticked lines after a refused save: they are struck from the start (P17)
  form.querySelectorAll('input[type=checkbox]').forEach(strike);
})();
