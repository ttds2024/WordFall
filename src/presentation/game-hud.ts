import { ROUND_MS } from '../core/round';
import titlePumpkinUrl from '../images/pumpkin-big.svg';
import shieldIconUrl from '../images/shield.png';
import { JOKER } from '../core/word';
import type { WordStatus } from '../core/word-tracker';
import { t, type Language, type StringKey } from '../i18n';
import type { Theme } from '../settings';

export type DictionaryState = 'loading' | 'ready' | 'missing' | 'failed';

const STATUS_TEXT: Record<Exclude<WordStatus, 'empty'>, StringKey> = {
  short: 'statusShort',
  valid: 'statusValid',
  unknown: 'statusUnknown',
  used: 'statusUsed',
};

export function wordStatusKey(status: Exclude<WordStatus, 'empty'>): StringKey {
  return STATUS_TEXT[status];
}

const DICTIONARY_TEXT: Record<Exclude<DictionaryState, 'ready'>, StringKey> = {
  loading: 'loading',
  missing: 'noDictionary',
  failed: 'loadFailed',
};

const LOW_TIME_MS = 30_000;
const PIXEL_SEGMENTS = 16;

export interface GameHudElements {
  word: HTMLElement;
  multiplier: HTMLElement;
  status: HTMLElement;
  jokerCount: HTMLElement;
  jokerButton: HTMLButtonElement;
  shieldCount: HTMLElement;
  shieldCounter: HTMLElement;
  scannerButton: HTMLButtonElement;
  badDefuserCount: HTMLElement;
  vsYouScore: HTMLElement;
  vsBotScore: HTMLElement;
  vsSeconds: HTMLElement;
  vsRing: HTMLElement;
  vsRingFill: HTMLElement;
  menuButton: HTMLButtonElement;
  menuClose: HTMLButtonElement;
  onlineCode: HTMLInputElement;
  langRu: HTMLOptionElement;
  menuTitle: HTMLElement;
}

export interface WordDisplayState {
  word: string;
  multiplier: number;
  status: WordStatus;
  dictionaryState: DictionaryState;
  lang: Language;
  resolved?: string;
}

/** Owns DOM presentation for the word bar, joker stock, score bar and static translations. */
export class GameHud {
  private readonly jokerOwnedBadge: HTMLElement;
  private readonly shieldOwnedBadge: HTMLElement;

  constructor(private readonly elements: GameHudElements) {
    const shieldIcon = this.elements.shieldCounter.querySelector<HTMLImageElement>('.shield-icon');
    if (shieldIcon) shieldIcon.src = shieldIconUrl;

    this.jokerOwnedBadge = document.createElement('span');
    this.jokerOwnedBadge.className = 'owned-inventory-count joker-owned-count';
    this.jokerOwnedBadge.hidden = true;
    this.jokerOwnedBadge.setAttribute('aria-hidden', 'true');
    this.elements.jokerButton.append(this.jokerOwnedBadge);

    this.shieldOwnedBadge = document.createElement('span');
    this.shieldOwnedBadge.className = 'owned-inventory-count shield-owned-count';
    this.shieldOwnedBadge.hidden = true;
    this.shieldOwnedBadge.setAttribute('aria-hidden', 'true');
    this.elements.shieldCounter.append(this.shieldOwnedBadge);
  }

  /** Shows persistent Shop stock separately from the per-round power-up counters. */
  renderOwnedInventory(joker?: number, shield?: number): void {
    this.jokerOwnedBadge.hidden = joker === undefined;
    this.shieldOwnedBadge.hidden = shield === undefined;
    if (joker !== undefined) this.jokerOwnedBadge.textContent = String(joker);
    if (shield !== undefined) this.shieldOwnedBadge.textContent = String(shield);
  }

  renderWord(state: WordDisplayState): void {
    const { word, multiplier, status, dictionaryState, lang, resolved } = state;
    this.elements.word.textContent = word;
    this.elements.multiplier.textContent = `×${multiplier}`;
    this.elements.multiplier.hidden = multiplier === 1;

    let statusLabel: string;
    if (dictionaryState !== 'ready' && status !== 'short') {
      statusLabel = t(lang, DICTIONARY_TEXT[dictionaryState]);
    } else {
      statusLabel = t(lang, status === 'empty' ? 'statusEmpty' : STATUS_TEXT[status]);
      if (resolved && word.includes(JOKER)) statusLabel += `: ${resolved.toUpperCase()}`;
    }
    this.elements.status.textContent = statusLabel;
    this.elements.status.dataset.status = dictionaryState === 'ready' ? status : 'empty';
  }

  renderJokers(stock: number, inWord: boolean, lang: Language, unlimited = false): void {
    const left = stock - (inWord ? 1 : 0);
    this.elements.jokerCount.hidden = unlimited;
    this.elements.jokerCount.textContent = String(left);
    this.elements.jokerButton.classList.toggle('unlimited', unlimited);
    this.elements.jokerButton.classList.toggle('empty', !unlimited && left === 0);
    this.elements.jokerButton.setAttribute('aria-pressed', String(inWord));
    this.elements.jokerButton.setAttribute('aria-label', `${t(lang, 'useJoker')}: ${left}`);
  }

  renderShields(count: number, lang: Language, unlimited = false): void {
    this.elements.shieldCount.hidden = unlimited;
    this.elements.shieldCount.textContent = String(count);
    this.elements.shieldCounter.classList.toggle('unlimited', unlimited);
    this.elements.shieldCounter.classList.toggle('empty', !unlimited && count === 0);
    this.elements.shieldCounter.setAttribute(
      'aria-label',
      unlimited
        ? (lang === 'ru' ? 'Щит: бесконечный; защищает выбранные буквы от взрыва' : 'Shield: unlimited; protects selected letters from a bomb blast')
        : lang === 'ru'
          ? `Щит: ${count}; защищает выбранные буквы от взрыва`
          : `Shield: ${count}; protects selected letters from a bomb blast`,
    );
  }

  renderScanner(enabled: boolean, lang: Language): void {
    this.elements.scannerButton.disabled = !enabled;
    this.elements.scannerButton.setAttribute(
      'aria-label',
      lang === 'ru' ? 'Показать выбранные противником буквы' : "Reveal opponent's selected letters",
    );
    this.elements.scannerButton.title =
      lang === 'ru' ? 'Показать выбранные противником буквы' : "Reveal opponent's selected letters";
  }

  renderBombDefusers(count: number): void {
    this.elements.badDefuserCount.textContent = String(count);
    this.elements.badDefuserCount.classList.toggle('empty', count === 0);
    this.elements.badDefuserCount.parentElement?.setAttribute(
      'aria-label',
      `Anti bad pumpkin: ${count}`,
    );
  }

  renderBar(
    remaining: number,
    score: number,
    rivalScore: number,
    theme: Theme,
    lang: Language,
    showTimer = true,
    durationMs = ROUND_MS,
  ): void {
    this.elements.vsYouScore.textContent = score.toLocaleString();
    this.elements.vsBotScore.textContent = rivalScore.toLocaleString();
    this.elements.vsRing.hidden = !showTimer;
    if (!showTimer) return;
    const seconds = Math.ceil(remaining / 1000);
    this.elements.vsSeconds.textContent = String(seconds);
    const secondsDisplay = this.elements.vsSeconds.parentElement;
    if (secondsDisplay) secondsDisplay.hidden = false;
    this.elements.vsRingFill.style.strokeDasharray = ringDashes(remaining / durationMs, theme);
    this.elements.vsRing.classList.toggle('low', remaining <= LOW_TIME_MS);
    this.elements.vsRing.setAttribute('aria-label', `${seconds} ${t(lang, 'sec')}`);
  }

  translate(lang: Language, renderAuth: () => void): void {
    document.documentElement.lang = lang;
    document.title = t(lang, 'title');
    document.querySelectorAll<HTMLElement>('[data-i18n]').forEach((el) => {
      el.textContent = t(lang, el.dataset.i18n as StringKey);
    });
    this.renderGameTitle(lang);
    document.querySelectorAll<HTMLElement>('.powerup-label').forEach((el) => {
      el.textContent =
        lang === 'ru' ? (el.dataset.ru ?? el.textContent) : (el.dataset.en ?? el.textContent);
    });
    this.elements.menuButton.setAttribute('aria-label', t(lang, 'menu'));
    this.elements.menuClose.setAttribute('aria-label', t(lang, 'resume'));
    this.elements.onlineCode.placeholder = t(lang, 'roomCodePlaceholder');
    this.elements.langRu.textContent = __DICTIONARIES__.includes('ru')
      ? 'Русский'
      : `Русский (${t(lang, 'noDictionary')})`;
    renderAuth();
  }

  private renderGameTitle(lang: Language): void {
    const title = t(lang, 'title');
    const fragment = document.createDocumentFragment();
    for (const character of title) {
      if (character.toLowerCase() === 'o' || character.toLowerCase() === 'о') {
        const pumpkin = document.createElement('img');
        pumpkin.className = 'menu-title-pumpkin';
        pumpkin.src = titlePumpkinUrl;
        pumpkin.alt = '';
        pumpkin.setAttribute('aria-hidden', 'true');
        pumpkin.draggable = false;
        fragment.append(pumpkin);
      } else {
        fragment.append(document.createTextNode(character));
      }
    }
    this.elements.menuTitle.replaceChildren(fragment);
    this.elements.menuTitle.setAttribute('aria-label', title);
  }

  applyTheme(theme: Theme, applyGameTheme: (theme: Theme) => void): void {
    document.documentElement.dataset.theme = theme;
    applyGameTheme(theme);
  }
}

function ringDashes(left: number, theme: Theme): string {
  if (theme !== '8bit') return `${left * 100} 100`;
  const lit = Math.ceil(left * PIXEL_SEGMENTS);
  const step = 100 / PIXEL_SEGMENTS;
  return [...Array<string>(lit).fill(`${step - 2} 2`), '0 100'].join(' ');
}
