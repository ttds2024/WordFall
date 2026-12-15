import type { Language } from './i18n';

/** The game's look: Halloween pumpkins (the original), pixel art, or Christmas baubles. */
export type Theme = 'halloween' | '8bit' | 'christmas';
/** How challenging a round should be. */
export type Difficulty = 'easy' | 'medium' | 'hard';

const THEMES: readonly Theme[] = ['halloween', '8bit', 'christmas'];

/** A saved look, if it is one; 'classic' is what Halloween was called before. */
function readTheme(value: unknown): Theme | undefined {
  if (value === 'classic') return 'halloween';
  return THEMES.find((theme) => theme === value);
}

export interface Settings {
  lang: Language;
  /** Language used for online matches, independent of the interface language. */
  gameLanguage?: Language;
  /** Sound effects on or off. */
  sound: boolean;
  /** Duration of a round against the bot, in minutes. */
  botDurationMinutes: number;
  theme: Theme;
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
      botDurationMinutes:
        saved.botDurationMinutes === 1 ||
        saved.botDurationMinutes === 2 ||
        saved.botDurationMinutes === 3 ||
        saved.botDurationMinutes === 4 ||
        saved.botDurationMinutes === 5
          ? saved.botDurationMinutes
          : defaults.botDurationMinutes,
      theme: readTheme(saved.theme) ?? defaults.theme,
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
