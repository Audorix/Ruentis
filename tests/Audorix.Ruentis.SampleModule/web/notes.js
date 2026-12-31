// The page of the example module. A page may use any framework, as long as its files lie in this folder: the browser
// loads nothing from elsewhere.
const texts = {
  en: { title: 'Notes', count: (n) => `Notes on this server: ${n}`, again: 'Refresh', error: 'The number could not be loaded.' },
  es: { title: 'Notas', count: (n) => `Notas en este servidor: ${n}`, again: 'Actualizar', error: 'No se pudo cargar el número.' },
};

export function mount(element, context) {
  const t = texts[context.language] ?? texts.en;
  const title = Object.assign(document.createElement('h1'), { textContent: t.title });
  const count = Object.assign(document.createElement('p'), { className: 'notes-count', role: 'status' });
  const again = Object.assign(document.createElement('button'), { type: 'button', className: 'btn btn-sm btn-outline-secondary', textContent: t.again });
  const load = () => context.get('/count').then(
    (answer) => { count.textContent = t.count(answer.count); },
    () => { count.textContent = t.error; },
  );
  again.addEventListener('click', load);
  element.append(title, count, again);
  load();
  return () => element.replaceChildren();
}
