import type { Language } from './i18n';

/** Internal visual theme used by the renderer; it is not a user setting. */
export type Theme = 'halloween' | '8bit';

/** How challenging a round should be. */
export type Difficulty = 'easy' | 'medium' | 'hard';

export interface Settings {
  lang: Language;
  /** Language used for online matches, independent of the interface language. */
  gameLanguage?: Language;
  /** Sound effects on or off. */
  sound: boolean;
}

const KEY = 'wordfall.settings';

/** Reads saved settings, falling back to the defaults for anything missing or invalid. */
export function loadSettings(defaults: Settings, storage: Storage | undefined): Settings {
  try {
    const saved = JSON.parse(storage?.getItem(KEY) ?? '{}') as Partial<Settings>;
    return {
      lang: saved.lang === 'en' || saved.lang === 'ru' ? saved.lang : defaults.lang,
      gameLanguage:
        saved.gameLanguage === 'en' || saved.gameLanguage === 'ru'
          ? saved.gameLanguage
          : (defaults.gameLanguage ?? 'ru'),
      sound: typeof saved.sound === 'boolean' ? saved.sound : defaults.sound,
    };
  } catch {
    return { ...defaults, gameLanguage: defaults.gameLanguage ?? 'ru' };
  }
}

export function saveSettings(settings: Settings, storage: Storage | undefined): void {
  try {
    storage?.setItem(KEY, JSON.stringify(settings));
  } catch {
    // Storage can be unavailable (private mode); settings then last for this visit only.
  }
}
