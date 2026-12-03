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
  sound: true,
  theme: 'halloween',
  difficulty: 'medium',
};

describe('settings', () => {
  it('round-trips through storage', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    saveSettings({ lang: 'ru', sound: false, theme: '8bit', difficulty: 'hard' }, storage);
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      sound: false,
      theme: '8bit',
      difficulty: 'hard',
    });
  });

  it('ignores settings that no longer exist', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    storage.setItem('wordfall.settings', '{"mode":"auto","opponent":"bot","lang":"ru"}');
    expect(loadSettings(defaults, storage)).toEqual({
      lang: 'ru',
      sound: true,
      theme: 'halloween',
      difficulty: 'medium',
    });
  });

  it('reads the old name of the Halloween style', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    storage.setItem('wordfall.settings', '{"theme":"classic"}');
    expect(loadSettings(defaults, storage).theme).toBe('halloween');
    storage.setItem('wordfall.settings', '{"theme":"christmas"}');
    expect(loadSettings(defaults, storage).theme).toBe('christmas');
  });

  it('accepts only supported difficulty values', () => {
    const storage = new MemoryStorage() as unknown as Storage;
    for (const difficulty of ['easy', 'medium', 'hard']) {
      storage.setItem('wordfall.settings', JSON.stringify({ difficulty }));
      expect(loadSettings(defaults, storage).difficulty).toBe(difficulty);
    }
    storage.setItem('wordfall.settings', '{"difficulty":"expert"}');
    expect(loadSettings(defaults, storage).difficulty).toBe('medium');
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
