import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import type { Difficulty } from '../settings';
import type { Language } from '../i18n';
import { changedLetter, isVowel, mulberry32, tileSpec, type TileSpec } from './tiles';

/** Tiles the multiplayer server must agree on; its tests read the same file. */
const fixture = JSON.parse(readFileSync('server/fixtures/tiles.json', 'utf8')) as (TileSpec & {
  lang: Language;
  seed: number;
  index: number;
  /** The letters magic hats turn it into, one change after another. */
  changed: string[];
})[];

function measuredVowelShare(difficulty: Difficulty): number {
  let vowels = 0;
  let letters = 0;
  for (let index = 0; index < 12000; index++) {
    const letter = tileSpec(12345, index, 'en', difficulty).letter;
    if (!letter) continue;
    letters++;
    if (isVowel(letter, 'en')) vowels++;
  }
  return vowels / letters;
}

describe('mulberry32', () => {
  it('gives numbers in [0, 1) and repeats for the same seed', () => {
    const a = mulberry32(42);
    const b = mulberry32(42);
    for (let i = 0; i < 100; i++) {
      const n = a();
      expect(n).toBeGreaterThanOrEqual(0);
      expect(n).toBeLessThan(1);
      expect(b()).toBe(n);
    }
  });
});

describe('tileSpec', () => {
  it('matches the tiles shared with the server', () => {
    for (const { lang, seed, index, changed, ...spec } of fixture.filter(
      (tile) => !['ghost', 'hat', 'joker'].includes(tile.kind),
    )) {
      expect(tileSpec(seed, index, lang)).toEqual(spec);
      expect(changed.map((_, n) => changedLetter(seed, index, lang, n + 1))).toEqual(changed);
    }
  });

  it('covers every kind of tile', () => {
    const kinds = new Set(
      fixture
        .filter((tile) => !['ghost', 'hat', 'joker'].includes(tile.kind))
        .map((tile) => tile.kind),
    );
    expect([...kinds].sort()).toEqual(['bomb', 'double', 'golden', 'green', 'pumpkin']);
  });

  it('spawns golden pumpkins occasionally and deterministically', () => {
    let golden = 0;
    for (let index = 0; index < 12000; index++) {
      if (tileSpec(12345, index, 'en').kind === 'golden') golden++;
    }
    expect(golden).toBeGreaterThan(100);
    expect(golden).toBeLessThan(400);
    expect(tileSpec(12345, 49, 'en').kind).toBe(tileSpec(12345, 49, 'en').kind);
  });

  it('does not spawn ghosts', () => {
    for (let seed = 0; seed < 100; seed++) {
      for (let index = 0; index < 1000; index++) {
        expect(tileSpec(seed, index, 'en').kind).not.toBe('ghost');
        expect(tileSpec(seed, index, 'ru').kind).not.toBe('ghost');
      }
    }
  });

  it('does not spawn magic hats', () => {
    for (let seed = 0; seed < 100; seed++) {
      for (let index = 0; index < 1000; index++) {
        expect(tileSpec(seed, index, 'en').kind).not.toBe('hat');
        expect(tileSpec(seed, index, 'ru').kind).not.toBe('hat');
      }
    }
  });

  it('never spawns field jokers; they are provided in the starting stock', () => {
    for (const lang of ['en', 'ru'] as const) {
      for (let seed = 0; seed < 100; seed++) {
        for (let index = 0; index < 1000; index++) {
          expect(tileSpec(seed, index, lang).kind).not.toBe('joker');
        }
      }
    }
  });

  it('gives a tile a new letter at every change by a magic hat', () => {
    for (let index = 0; index < 200; index++) {
      if (tileSpec(7, index, 'en').letter === '') continue;
      for (let n = 1; n <= 5; n++) {
        const letter = changedLetter(7, index, 'en', n);
        expect(letter).toMatch(/^[A-Z]$/);
        expect(letter).not.toBe(changedLetter(7, index, 'en', n - 1));
      }
    }
    expect(changedLetter(7, 3, 'en', 0)).toBe(tileSpec(7, 3, 'en').letter);
  });

  it('increases the vowel share on Easy', () => {
    expect(measuredVowelShare('easy')).toBeCloseTo(0.45, 1);
  });

  it('reduces the vowel share on Hard', () => {
    expect(measuredVowelShare('hard')).toBeCloseTo(0.25, 1);
  });

  it('preserves the original letter sequence on Medium', () => {
    for (let index = 0; index < 12000; index++) {
      expect(tileSpec(12345, index, 'en', 'medium')).toEqual(tileSpec(12345, index, 'en'));
    }
  });

  it('recognizes vowels in English and Russian', () => {
    expect(isVowel('A', 'en')).toBe(true);
    expect(isVowel('Y', 'en')).toBe(false);
    expect(isVowel('Ё', 'ru')).toBe(true);
    expect(isVowel('Ь', 'ru')).toBe(false);
  });

  it('differs between seeds', () => {
    const letters = (seed: number) =>
      Array.from({ length: 20 }, (_, i) => tileSpec(seed, i, 'en').letter).join('');
    expect(letters(1)).not.toBe(letters(2));
  });
});
