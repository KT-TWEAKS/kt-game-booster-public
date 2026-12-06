const finder = document.querySelector('[data-finder]');
if (finder) {
  const query = document.getElementById('query');
  const result = document.getElementById('result');
  const list = document.querySelector('.all-games');
  const rows = Array.from(document.querySelectorAll('[data-profile]'));
  const buttons = Array.from(finder.querySelectorAll('button[data-filter]'));
  let profile = 'all';
  const normalize = (s) => s.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().trim();
  const render = () => {
    const term = normalize(query.value);
    let count = 0;
    for (const row of rows) {
      row.hidden = (profile !== 'all' && row.dataset.profile !== profile) || !normalize(row.dataset.search).includes(term);
      if (!row.hidden) count++;
    }
    result.textContent = count === 0 ? 'Nenhum jogo encontrado. Tente outro nome ou perfil.' : String(count) + (count === 1 ? ' jogo encontrado.' : ' jogos encontrados.');
  };
  for (const button of buttons) button.addEventListener('click', () => {
    profile = button.dataset.filter;
    for (const candidate of buttons) candidate.setAttribute('aria-pressed', String(candidate === button));
    list.open = true;
    render();
  });
  query.addEventListener('input', () => { list.open = true; render(); });
  finder.hidden = false;
  render();
}
