import { t, type Language } from '../i18n';
import { serverUrl } from '../net/match';
import { fetchLeaderboard } from '../net/leaderboard';

const LANGUAGE_TABS: readonly { language: Language; flag: string; label: string }[] = [
  { language: 'ru', flag: '🇷🇺', label: 'Русский' },
  { language: 'en', flag: '🇬🇧', label: 'English' },
];

/** Adds a language-specific leaderboard dialog to the start menu. */
export function setupLeaderboard(
  language: () => Language,
  accessToken: () => string | undefined,
  identityReady: () => Promise<void>,
): { render(): void } {
  const menuOptions = document.querySelector<HTMLElement>('.menu-options');
  if (!menuOptions || !serverUrl()) return { render() {} };

  const button = document.createElement('button');
  button.type = 'button';
  button.id = 'menu-leaderboard';
  button.className = 'menu-tile leaderboard-tile';
  button.innerHTML =
    '<svg class="menu-tile-icon" viewBox="0 0 24 24" aria-hidden="true"><path d="M8 4h8v4a4 4 0 0 1-8 0V4ZM8 6H4v2a4 4 0 0 0 4 4m8-6h4v2a4 4 0 0 1-4 4m-4 2v4m-4 4h8m-7-4h6v4H9z" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg><b></b>';

  const dialog = document.createElement('dialog');
  dialog.className = 'online leaderboard';

  const form = document.createElement('form');
  form.method = 'dialog';

  const heading = document.createElement('h2');
  const tabs = document.createElement('div');
  tabs.className = 'leaderboard-tabs';
  const status = document.createElement('p');
  status.className = 'online-status';

  const columns = document.createElement('div');
  columns.className = 'leaderboard-columns';
  const list = document.createElement('ol');
  const ownPosition = document.createElement('section');
  ownPosition.className = 'leaderboard-own-position';
  const ownHeading = document.createElement('h3');
  const ownRow = document.createElement('ol');
  ownRow.className = 'leaderboard-own-row';
  ownPosition.append(ownHeading, ownRow);
  const close = document.createElement('button');
  close.type = 'submit';
  close.value = 'close';

  form.append(heading, tabs, columns, status, list, ownPosition, close);
  dialog.append(form);
  const firstSecondaryTile = menuOptions.querySelector('#play-online, #play-daily');
  menuOptions.insertBefore(button, firstSecondaryTile);
  // Swap the leaderboard with the Play vs AI tile while keeping any online/daily tiles in between.
  const playBotTile = menuOptions.querySelector('#play-bot');
  if (playBotTile) {
    menuOptions.insertBefore(playBotTile, button);
    menuOptions.append(button);
  }
  document.querySelector('.menu-links')?.append(dialog);

  let selectedLanguage = language();
  let requestVersion = 0;
  const tabButtons = new Map<Language, HTMLButtonElement>();

  for (const tab of LANGUAGE_TABS) {
    const tabButton = document.createElement('button');
    tabButton.type = 'button';
    tabButton.className = 'leaderboard-tab';
    tabButton.textContent = tab.flag;
    tabButton.title = tab.label;
    tabButton.setAttribute('aria-label', tab.label);
    tabButton.addEventListener('click', () => {
      if (selectedLanguage === tab.language) return;
      selectedLanguage = tab.language;
      renderTabs();
      void loadLeaderboard();
    });
    tabButtons.set(tab.language, tabButton);
    tabs.append(tabButton);
  }

  function renderTabs(): void {
    ownHeading.textContent = selectedLanguage === 'ru' ? 'Ваше место' : 'Your position';
    for (const tab of LANGUAGE_TABS) {
      tabButtons.get(tab.language)?.setAttribute(
        'aria-pressed',
        String(selectedLanguage === tab.language),
      );
    }
  }

  function render(): void {
    const label = button.querySelector('b');
    if (label) label.textContent = t(language(), 'leaderboard');
    heading.textContent = t(language(), 'leaderboard');
    columns.replaceChildren();
    const rank = document.createElement('span');
    rank.textContent = '#';
    columns.append(rank);
    for (const key of ['player', 'games', 'rating'] as const) {
      const cell = document.createElement('span');
      cell.textContent = t(language(), key);
      columns.append(cell);
    }
    close.textContent = t(language(), 'done');
    renderTabs();
  }

  async function loadLeaderboard(): Promise<void> {
    const version = ++requestVersion;
    const requestedLanguage = selectedLanguage;
    list.replaceChildren();
    ownRow.replaceChildren();
    ownPosition.hidden = true;
    status.textContent = t(language(), 'loading');

    try {
      await identityReady();
      const result = await fetchLeaderboard(requestedLanguage, accessToken());
      if (version !== requestVersion) return;
      list.replaceChildren();

      if (result.entries.length === 0) {
        status.textContent = t(language(), 'leaderboardEmpty');
      } else {
        status.textContent = '';
      }
      for (const [index, entry] of result.entries.entries()) {
        const item = document.createElement('li');
        item.className = 'leaderboard-row';
        const rank = document.createElement('span');
        rank.className = 'leaderboard-rank';
        rank.textContent = String(index + 1);
        const name = document.createElement('span');
        name.className = 'leaderboard-name';
        name.textContent = entry.name;
        const games = document.createElement('span');
        games.className = 'leaderboard-games';
        games.textContent = String(entry.wins + entry.losses + entry.draws);
        const rating = document.createElement('span');
        rating.className = 'leaderboard-rating';
        rating.textContent = String(entry.rating);
        item.append(rank, name, games, rating);
        if (entry.isYou) item.classList.add('is-you');
        list.append(item);
      }

      if (result.player && result.player.rank > result.entries.length) {
        ownPosition.hidden = false;
        const entry = result.player;
        const item = document.createElement('li');
        item.className = 'leaderboard-row is-you';
        const rank = document.createElement('span');
        rank.className = 'leaderboard-rank';
        rank.textContent = String(entry.rank);
        const name = document.createElement('span');
        name.className = 'leaderboard-name';
        name.textContent = entry.name;
        const games = document.createElement('span');
        games.className = 'leaderboard-games';
        games.textContent = String(entry.wins + entry.losses + entry.draws);
        const rating = document.createElement('span');
        rating.className = 'leaderboard-rating';
        rating.textContent = String(entry.rating);
        item.append(rank, name, games, rating);
        ownRow.append(item);
      }
    } catch {
      if (version === requestVersion) status.textContent = t(language(), 'leaderboardFailed');
    }
  }

  button.addEventListener('click', () => {
    selectedLanguage = language();
    renderTabs();
    dialog.showModal();
    void loadLeaderboard();
  });

  render();
  return { render };
}
