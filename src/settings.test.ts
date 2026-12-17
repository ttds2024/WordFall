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
  botDurationMinutes: 3,
  theme: 'halloween',
};

describe('settings', () => {
  it('round-trips through storage', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    saveSettings(
      { lang: 'ru', sound: false, botDurationMinutes: 5, theme: '8bit' },
      storage,
    );
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      gameLanguage: 'ru',
      sound: false,
      botDurationMinutes: 5,
      theme: '8bit',
    });
  });

  it('persists the online game language independently from the interface language', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    saveSettings(
      { lang: 'ru', gameLanguage: 'en', sound: true, botDurationMinutes: 2, theme: 'halloween' },
      storage,
    );
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      gameLanguage: 'en',
      sound: true,
      botDurationMinutes: 2,
      theme: 'halloween',
    });
  });

  it('ignores removed and unknown settings', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    storage.setItem(
      'wordfall.settings',
      '{"mode":"auto","opponent":"bot","lang":"ru","difficulty":"hard"}',
    );
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      gameLanguage: 'ru',
      sound: true,
      botDurationMinutes: 3,
      theme: 'halloween',
    });
  });

  it('migrates the old style names to Halloween', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    storage.setItem('wordfall.settings', '{"theme":"classic"}');
    expect(loadSettings(defaults, storage).theme).toBe('halloween');
    storage.setItem('wordfall.settings', '{"theme":"christmas"}');
    expect(loadSettings(defaults, storage).theme).toBe('halloween');
  });

  it('falls back to the default bot duration for values outside 1–5', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    storage.setItem('wordfall.settings', '{"botDurationMinutes":6}');
    expect(loadSettings(defaults, storage).botDurationMinutes).toBe(3);
    storage.setItem('wordfall.settings', '{"botDurationMinutes":"2"}');
    expect(loadSettings(defaults, storage).botDurationMinutes).toBe(3);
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
