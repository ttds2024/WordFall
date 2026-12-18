import type { Language } from '../i18n';
import { t } from '../i18n';
import { fetchDailyChallenge, fetchDailyLeaderboard } from '../net/daily-challenge';
import { serverUrl } from '../net/match';

export function setupDailyLeaderboard(
  language: () => Language,
  accessToken: () => string | undefined,
): { render(): void } {
  const links = document.querySelector<HTMLElement>('.menu-links');
  if (!links || !serverUrl()) return { render() {} };
  const button = document.createElement('button');
  button.type = 'button';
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
    button.textContent = t(language(), 'dailyLeaderboard');
    heading.textContent = t(language(), 'dailyLeaderboard');
    close.textContent = t(language(), 'done');
  }
  button.addEventListener('click', async () => {
    list.replaceChildren();
    status.textContent = t(language(), 'loading');
    dialog.showModal();
    try {
      const challenge = await fetchDailyChallenge(language());
      const result = await fetchDailyLeaderboard(challenge.date, language(), accessToken());
      const entries = result.entries;
      list.replaceChildren();
      if (entries.length === 0) {
        status.textContent = t(language(), 'dailyLeaderboardEmpty');
        return;
      }
      status.textContent = challenge.date;
      for (const [index, entry] of entries.entries()) {
        const item = document.createElement('li');
        item.textContent = `${index + 1}. ${entry.name} — ${entry.score.toLocaleString()}`;
        list.append(item);
      }
    } catch {
      status.textContent = t(language(), 'leaderboardFailed');
    }
  });
  render();
  return { render };
}
