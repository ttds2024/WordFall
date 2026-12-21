import type { Language } from './i18n';

/** Internal visual theme used by the renderer; it is not a user setting. */
export type Theme = 'halloween' | '8bit';

/** Background artwork randomly selected for every new round. */
export const BACKGROUND_IMAGES = ['back_1', 'back_2', 'back_3', 'back_4', 'back_5'] as const;
export type BackgroundImage = (typeof BACKGROUND_IMAGES)[number];

/** Selects one of the bundled backgrounds; the random source is injectable for tests. */
export function randomBackgroundImage(random: () => number = Math.random): BackgroundImage {
  const value = random();
  const index = Math.min(BACKGROUND_IMAGES.length - 1, Math.max(0, Math.floor(value * BACKGROUND_IMAGES.length)));
  return BACKGROUND_IMAGES[index]!;
}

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
