import type { Language } from '../i18n';
import { serverUrl } from '../net/match';
import { fetchVkLeaderboard } from '../net/leaderboard';

/** VK Games-only global PvP Elo table, independent from the all-platform leaderboard. */
export function setupVkLeaderboard(
  language: () => Language,
  sessionToken: () => string | undefined,
): void {
  const links = document.querySelector<HTMLElement>('.menu-links');
  if (!links || !serverUrl()) return;

  const button = document.createElement('button');
  button.type = 'button';
  button.id = 'menu-vk-leaderboard';
  button.className = 'vk-leaderboard-button';

  const dialog = document.createElement('dialog');
  dialog.className = 'online leaderboard vk-leaderboard';
  const form = document.createElement('form');
  form.method = 'dialog';

  const heading = document.createElement('h2');
  const subtitle = document.createElement('p');
  subtitle.className = 'vk-leaderboard-subtitle';
  const columns = document.createElement('div');
  columns.className = 'leaderboard-columns';
  const list = document.createElement('ol');
  const status = document.createElement('p');
  status.className = 'online-status';
  const ownPosition = document.createElement('section');
  ownPosition.className = 'leaderboard-own-position';
  const ownHeading = document.createElement('h3');
  const ownRow = document.createElement('ol');
  ownRow.className = 'leaderboard-own-row';
  ownPosition.append(ownHeading, ownRow);
  const close = document.createElement('button');
  close.type = 'submit';
  close.value = 'close';
  form.append(heading, subtitle, columns, status, list, ownPosition, close);
  dialog.append(form);
  links.append(button, dialog);

  let requestVersion = 0;

  function render(): void {
    const ru = language() === 'ru';
    button.textContent = ru ? 'Рейтинг VK' : 'VK leaderboard';
    heading.textContent = ru ? 'Глобальный рейтинг VK' : 'VK global leaderboard';
    subtitle.textContent = ru
      ? 'PvP · Только игроки VK Games'
      : 'PvP · VK Games players only';
    ownHeading.textContent = ru ? 'Ваше место' : 'Your position';
    columns.replaceChildren();
    for (const label of (ru ? ['Место', 'Игрок', 'Матчи', 'Рейтинг'] : ['Rank', 'Player', 'Matches', 'Rating'])) {
      const cell = document.createElement('span');
      cell.textContent = label;
      columns.append(cell);
    }
    close.textContent = ru ? 'Готово' : 'Done';
  }

  function makeRow(entry: {
    name: string;
    rating: number;
    wins: number;
    losses: number;
    draws: number;
    rank: number;
    isYou: boolean;
  }): HTMLLIElement {
    const item = document.createElement('li');
    item.className = 'leaderboard-row';
    if (entry.isYou) item.classList.add('is-you');
    const values = [
      String(entry.rank),
      entry.name,
      String(entry.wins + entry.losses + entry.draws),
      String(entry.rating),
    ];
    for (const [index, value] of values.entries()) {
      const cell = document.createElement('span');
      cell.className = ['leaderboard-rank', 'leaderboard-name', 'leaderboard-games', 'leaderboard-rating'][index];
      cell.textContent = value;
      item.append(cell);
    }
    return item;
  }

  async function load(): Promise<void> {
    const version = ++requestVersion;
    const ru = language() === 'ru';
    list.replaceChildren();
    ownRow.replaceChildren();
    ownPosition.hidden = true;
    status.textContent = ru ? 'Загрузка…' : 'Loading…';
    try {
      const result = await fetchVkLeaderboard(language(), sessionToken());
      if (version !== requestVersion) return;
      status.textContent = result.entries.length
        ? ''
        : ru ? 'Пока нет результатов PvP.' : 'No PvP results yet.';
      result.entries.forEach((entry, index) => {
        list.append(makeRow({ ...entry, rank: index + 1 }));
      });
      if (result.player && result.player.rank > result.entries.length) {
        ownPosition.hidden = false;
        ownRow.append(makeRow(result.player));
      }
    } catch {
      if (version === requestVersion) {
        status.textContent = ru
          ? 'Не удалось загрузить рейтинг. Попробуйте позже.'
          : 'Could not load the leaderboard. Try again later.';
      }
    }
  }

  button.addEventListener('click', () => {
    render();
    dialog.showModal();
    void load();
  });
  render();
}
