import { t, type Language } from '../i18n';
import { serverUrl } from '../net/match';
import { fetchLeaderboard } from '../net/leaderboard';
import { fetchDailyChallenge, fetchDailyLeaderboard } from '../net/daily-challenge';
import trophyIconUrl from '../images/trophy.png';

type LeaderboardMode = 'pvp' | 'daily';

/** Adds a switchable PvP / Daily Challenge leaderboard to the start menu. */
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
  const trophyIcon = document.createElement('img');
  trophyIcon.className = 'menu-tile-icon';
  trophyIcon.src = trophyIconUrl;
  trophyIcon.alt = '';
  trophyIcon.setAttribute('aria-hidden', 'true');
  const buttonLabel = document.createElement('b');
  button.append(trophyIcon, buttonLabel);

  const dialog = document.createElement('dialog');
  dialog.className = 'online leaderboard';
  const form = document.createElement('form');
  form.method = 'dialog';
  const heading = document.createElement('h2');
  const tabs = document.createElement('div');
  tabs.className = 'leaderboard-switch';
  tabs.setAttribute('role', 'slider');
  tabs.setAttribute('tabindex', '0');
  tabs.setAttribute('aria-orientation', 'horizontal');
  tabs.setAttribute('aria-valuemin', '0');
  tabs.setAttribute('aria-valuemax', '1');
  tabs.setAttribute('aria-valuestep', '1');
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
  close.type = 'button';
  close.className = 'icon-button settings-close';
  close.setAttribute('aria-label', 'Close leaderboard');
  close.title = 'Close';
  close.innerHTML = '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.8" stroke-linecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6 6 18" /></svg>';
  close.addEventListener('click', () => dialog.close());
  form.append(heading, close, tabs, status, columns, list, ownPosition);
  dialog.append(form);

  const firstSecondaryTile = menuOptions.querySelector('#play-online, #play-daily');
  menuOptions.insertBefore(button, firstSecondaryTile);
  const playBotTile = menuOptions.querySelector('#play-bot');
  if (playBotTile) {
    menuOptions.insertBefore(playBotTile, button);
    menuOptions.append(button);
  }
  document.querySelector('.menu-links')?.append(dialog);

  let mode: LeaderboardMode = 'pvp';
  let requestVersion = 0;
  const pvpLabel = document.createElement('span');
  const dailyLabel = document.createElement('span');
  pvpLabel.className = 'leaderboard-switch-label';
  dailyLabel.className = 'leaderboard-switch-label';
  tabs.append(pvpLabel, dailyLabel);

  const labels = (): { pvp: string; daily: string } => language() === 'ru'
    ? { pvp: 'PvP', daily: 'Испытание' }
    : { pvp: 'PvP', daily: 'Challenge' };

  function renderTabs(): void {
    const text = labels();
    pvpLabel.textContent = text.pvp;
    dailyLabel.textContent = text.daily;
    tabs.dataset.value = mode;
    tabs.setAttribute('aria-valuenow', mode === 'pvp' ? '0' : '1');
    tabs.setAttribute('aria-valuetext', mode === 'pvp' ? text.pvp : text.daily);
    tabs.setAttribute('aria-label', language() === 'ru' ? 'Тип рейтинга' : 'Leaderboard type');
    ownHeading.textContent = language() === 'ru' ? 'Ваше место' : 'Your position';
  }

  function setMode(next: LeaderboardMode): void {
    if (mode === next) return;
    mode = next;
    renderTabs();
    void loadLeaderboard();
  }

  function selectModeAt(clientX: number): void {
    const bounds = tabs.getBoundingClientRect();
    if (bounds.width <= 0) return;
    setMode(clientX >= bounds.left + bounds.width / 2 ? 'daily' : 'pvp');
  }

  tabs.addEventListener('pointerdown', (event: PointerEvent) => {
    event.preventDefault();
    tabs.setPointerCapture(event.pointerId);
    selectModeAt(event.clientX);
  });
  tabs.addEventListener('pointermove', (event: PointerEvent) => {
    if (event.buttons !== 0) selectModeAt(event.clientX);
  });
  tabs.addEventListener('keydown', (event: KeyboardEvent) => {
    const next = event.key === 'ArrowRight' || event.key === 'End'
      ? 'daily'
      : event.key === 'ArrowLeft' || event.key === 'Home'
        ? 'pvp'
        : undefined;
    if (!next) return;
    event.preventDefault();
    setMode(next);
  });

  function renderColumns(): void {
    columns.replaceChildren();
    const headers = mode === 'pvp'
      ? ['#', t(language(), 'player'), t(language(), 'games'), t(language(), 'rating')]
      : ['#', t(language(), 'player'), language() === 'ru' ? 'Очки' : 'Score'];
    columns.style.gridTemplateColumns = mode === 'pvp'
      ? '28px minmax(0, 1fr) 54px 68px'
      : '32px minmax(0, 1fr) 76px';
    for (const label of headers) {
      const cell = document.createElement('span');
      cell.textContent = label;
      columns.append(cell);
    }
  }

  function makeRow(
    rankValue: number,
    nameValue: string,
    scoreValue: number,
    gamesValue?: number,
    isYou = false,
    avatarUrl?: string | null,
  ): HTMLLIElement {
    const item = document.createElement('li');
    item.className = `leaderboard-row${isYou ? ' is-you' : ''}`;
    item.style.gridTemplateColumns = mode === 'pvp'
      ? '28px minmax(0, 1fr) 54px 68px'
      : '32px minmax(0, 1fr) 76px';
    const rank = document.createElement('span');
    rank.className = 'leaderboard-rank';
    rank.textContent = String(rankValue);
    const name = document.createElement('span');
    name.className = 'leaderboard-name';
    if (avatarUrl) {
      const avatar = document.createElement('img');
      avatar.className = 'leaderboard-avatar';
      avatar.alt = '';
      avatar.setAttribute('aria-hidden', 'true');
      avatar.decoding = 'async';
      avatar.loading = 'lazy';
      avatar.referrerPolicy = 'no-referrer';
      avatar.addEventListener('error', () => avatar.remove(), { once: true });
      avatar.src = avatarUrl;
      name.append(avatar);
    }
    const nameText = document.createElement('span');
    nameText.className = 'leaderboard-name-text';
    nameText.textContent = nameValue;
    name.append(nameText);
    item.append(rank, name);
    if (mode === 'pvp') {
      const games = document.createElement('span');
      games.className = 'leaderboard-games';
      games.textContent = String(gamesValue ?? 0);
      item.append(games);
    }
    const score = document.createElement('span');
    score.className = 'leaderboard-rating';
    score.textContent = scoreValue.toLocaleString();
    item.append(score);
    return item;
  }

  function render(): void {
    const label = button.querySelector('b');
    if (label) label.textContent = t(language(), 'rating');
    heading.textContent = t(language(), 'leaderboard');
    renderTabs();
    renderColumns();
  }

  async function loadLeaderboard(): Promise<void> {
    const version = ++requestVersion;
    const requestedLanguage = language();
    list.replaceChildren();
    ownRow.replaceChildren();
    ownPosition.hidden = true;
    status.textContent = t(language(), 'loading');
    renderColumns();

    try {
      await identityReady();
      if (mode === 'pvp') {
        const result = await fetchLeaderboard(requestedLanguage, accessToken());
        if (version !== requestVersion) return;
        status.textContent = result.entries.length ? '' : t(language(), 'leaderboardEmpty');
        for (const [index, entry] of result.entries.slice(0, 10).entries()) {
          list.append(makeRow(index + 1, entry.name, entry.rating,
            entry.wins + entry.losses + entry.draws, entry.isYou, entry.avatarUrl));
        }
        if (result.player && result.player.rank > 10) {
          ownPosition.hidden = false;
          ownRow.append(makeRow(result.player.rank, result.player.name, result.player.rating,
            result.player.wins + result.player.losses + result.player.draws, true, result.player.avatarUrl));
        }
      } else {
        const challenge = await fetchDailyChallenge(requestedLanguage);
        const result = await fetchDailyLeaderboard(challenge.date, requestedLanguage, accessToken());
        if (version !== requestVersion) return;
        status.textContent = result.entries.length ? challenge.date : t(requestedLanguage, 'dailyLeaderboardEmpty');
        for (const [index, entry] of result.entries.slice(0, 10).entries()) {
          list.append(makeRow(index + 1, entry.name, entry.score, undefined,
            result.player?.playerId === entry.playerId, entry.avatarUrl));
        }
        const playerIsDisplayed = result.player
          ? result.entries.slice(0, 10).some(entry => entry.playerId === result.player!.playerId)
          : false;
        if (result.player && !playerIsDisplayed) {
          ownPosition.hidden = false;
          ownRow.append(makeRow(result.player.rank, result.player.name, result.player.score, undefined, true, result.player.avatarUrl));
        }
      }
    } catch {
      if (version === requestVersion) status.textContent = t(language(), 'leaderboardFailed');
    }
  }

  button.addEventListener('click', () => {
    mode = 'pvp';
    renderTabs();
    dialog.showModal();
    void loadLeaderboard();
  });

  render();
  return { render };
}
