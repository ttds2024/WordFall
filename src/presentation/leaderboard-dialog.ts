import { t, type Language } from '../i18n';
import { serverUrl } from '../net/match';
import { fetchLeaderboard } from '../net/leaderboard';

/** Adds a leaderboard dialog to the start menu without coupling it to game rendering. */
export function setupLeaderboard(
  language: () => Language,
  playerId: () => string,
  sessionToken: () => string | undefined,
): { render(): void } {
  const links = document.querySelector<HTMLElement>('.menu-links');
  if (!links || !serverUrl()) return { render() {} };

  const button = document.createElement('button');
  button.type = 'button';
  button.id = 'menu-leaderboard';

  const dialog = document.createElement('dialog');
  dialog.className = 'online leaderboard';

  const form = document.createElement('form');
  form.method = 'dialog';

  const heading = document.createElement('h2');
  const status = document.createElement('p');
  status.className = 'online-status';

  const list = document.createElement('ol');
  const close = document.createElement('button');
  close.value = 'close';

  form.append(heading, status, list, close);
  dialog.append(form);
  links.append(button, dialog);

  function render(): void {
    button.textContent = t(language(), 'leaderboard');
    heading.textContent = t(language(), 'leaderboard');
    close.textContent = t(language(), 'done');
  }

  button.addEventListener('click', async () => {
    list.replaceChildren();
    status.textContent = t(language(), 'loading');
    dialog.showModal();

    try {
      const entries = await fetchLeaderboard(playerId(), sessionToken());
      list.replaceChildren();

      if (entries.length === 0) {
        status.textContent = t(language(), 'leaderboardEmpty');
        return;
      }

      status.textContent = '';
      for (const [index, entry] of entries.entries()) {
        const item = document.createElement('li');
        item.textContent = `${index + 1}. ${entry.name} — ${entry.rating} · ${entry.wins} ${t(
          language(),
          'wins',
        )} / ${entry.losses} ${t(language(), 'losses')}`;
        if (entry.isYou) item.style.fontWeight = 'bold';
        list.append(item);
      }
    } catch {
      status.textContent = t(language(), 'leaderboardFailed');
    }
  });

  render();
  return { render };
}
