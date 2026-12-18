import { describe, expect, it } from 'vitest';
import { loadSettings, saveSettings, type Settings } from './settings';

class MemoryStorage {
  data = new Map<string, string>();
  getItem(key: string) {
    return this.data.get(key) ?? null;
  }
  setItem(key: string, value: string) {
    this.data.set(key, value);
  }
}

const defaults: Settings = {
  lang: 'en',
  gameLanguage: 'ru',
  sound: true,
};

describe('settings', () => {
  it('round-trips through storage', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    saveSettings(
      { lang: 'ru', sound: false },
      storage,
    );
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      gameLanguage: 'ru',
      sound: false,
    });
  });

  it('persists the online game language independently from the interface language', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    saveSettings(
      { lang: 'ru', gameLanguage: 'en', sound: true },
      storage,
    );
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      gameLanguage: 'en',
      sound: true,
    });
  });

  it('ignores removed and unknown settings', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    storage.setItem(
      'wordfall.settings',
      '{"mode":"auto","opponent":"bot","lang":"ru","difficulty":"hard","botDurationMinutes":5}',
    );
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      gameLanguage: 'ru',
      sound: true,
    });
  });

  it('falls back to defaults for missing, invalid or unreadable data', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    expect(loadSettings(defaults, storage)).toEqual(defaults);
    storage.setItem('wordfall.settings', '{"lang":"de","theme":"neon"}');
    expect(loadSettings(defaults, storage)).toEqual(defaults);
    storage.setItem('wordfall.settings', 'not json');
    expect(loadSettings(defaults, storage)).toEqual(defaults);
    expect(loadSettings(defaults, undefined)).toEqual(defaults);
  });
});
