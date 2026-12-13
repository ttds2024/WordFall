import type { Language } from '../i18n';
import { LETTER_WEIGHTS, pickLetter } from './letters';
import type { Difficulty } from '../settings';
import { JOKER } from './word';

/**
 * A pumpkin is an ordinary letter; a double is a letter that doubles the score of a word using
 * it; a bomb (a bad pumpkin) has no letter and explodes when it hits something; a green pumpkin
 * shows a letter and can be selected like any other letter; a ghost is a letter that drifts straight down through
 * the other tiles and out of the field, and is used up by a tap (it vanishes, its letter joins the
 * word); a hat (a magic hat) has no letter and, when it touches a tile, gives the letters around
 * it new ones; a joker (a star, letter JOKER) stands for any one letter.
 */
export type TileKind =
  | 'pumpkin'
  | 'double'
  | 'golden'
  | 'bomb'
  | 'green'
  | 'ghost'
  | 'hat'
  | 'joker';

/** Jokers are supplied from the player's starting stock, never spawned on the field. */
export const JOKER_CHANCE = 0;
/** Share of falling tiles that are bombs (no letter; they explode when they hit something). */
export const BOMB_CHANCE = 0.1;
/** Share of falling tiles that are ×2 letters. */
export const DOUBLE_CHANCE = 0.08;
/** Share of falling tiles that double all points for a word containing them. */
export const GOLDEN_CHANCE = 0.02;
/** Share of falling tiles that are green pumpkins (ordinary selectable letters). */
export const GREEN_CHANCE = 0.05;
/** Share of falling tiles that are ghost pumpkins (a letter; they pass through everything). */
/** Ghost spawning is temporarily disabled. */
export const GHOST_CHANCE = 0;
/** Magic-hat spawning is temporarily disabled. */
export const HAT_CHANCE = 0;

/** Whether a letter belongs to the vowel group for the selected language. */
export function isVowel(letter: string, lang: Language): boolean {
  return (lang === 'ru' ? 'АЕЁИОУЫЭЮЯ' : 'AEIOU').includes(letter.toUpperCase());
}

/**
 * Easy gives vowels a 45% share and Hard 25%; Medium keeps the original frequency table exactly.
 * Weights within each group still follow the language's letter frequencies.
 */
export function pickLetterForDifficulty(
  lang: Language,
  difficulty: Difficulty,
  random: () => number = Math.random,
): string {
  if (difficulty === 'medium') return pickLetter(lang, random);
  const vowelShare = difficulty === 'easy' ? 0.45 : 0.25;
  const vowels = Object.entries(LETTER_WEIGHTS[lang]).filter(([letter]) => isVowel(letter, lang));
  const consonants = Object.entries(LETTER_WEIGHTS[lang]).filter(
    ([letter]) => !isVowel(letter, lang),
  );
  const entries = random() < vowelShare ? vowels : consonants;
  const total = entries.reduce((sum, [, weight]) => sum + weight, 0);
  let value = random() * total;
  for (const [letter, weight] of entries) {
    value -= weight;
    if (value < 0) return letter;
  }
  return entries[entries.length - 1]![0];
}

/** What the n-th tile of a round is, and where it enters: `x` is a share of the field's width. */
export interface TileSpec {
  kind: TileKind;
  letter: string;
  x: number;
}

/**
 * Mulberry32: a small 32-bit generator. The multiplayer server (server/WordFall.Server/Tiles.cs)
 * runs the same arithmetic, so both sides agree on every tile; keep the two in step.
 */
export function mulberry32(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** A random 32-bit round seed. */
export function randomSeed(): number {
  return Math.floor(Math.random() * 4294967296) >>> 0;
}

/**
 * The tile number `index` (from 0) of the round with this seed. Each tile has its own generator,
 * so a tile does not depend on when, or whether, the ones before it were spawned.
 */
export function tileSpec(
  seed: number,
  index: number,
  lang: Language,
  difficulty: Difficulty = 'medium',
): TileSpec {
  const random = mulberry32((seed ^ Math.imul(index + 1, 0x9e3779b1)) >>> 0);
  const x = random();
  const roll = random();
  if (roll < JOKER_CHANCE) return { kind: 'joker', letter: JOKER, x };
  if (roll < JOKER_CHANCE + BOMB_CHANCE) return { kind: 'bomb', letter: '', x };
  if (roll < JOKER_CHANCE + BOMB_CHANCE + DOUBLE_CHANCE) {
    return { kind: 'double', letter: pickLetterForDifficulty(lang, difficulty, random), x };
  }
  if (roll < JOKER_CHANCE + BOMB_CHANCE + DOUBLE_CHANCE + GREEN_CHANCE) {
    return { kind: 'green', letter: pickLetterForDifficulty(lang, difficulty, random), x };
  }
  if (roll < JOKER_CHANCE + BOMB_CHANCE + DOUBLE_CHANCE + GREEN_CHANCE + GHOST_CHANCE) {
    return { kind: 'ghost', letter: pickLetterForDifficulty(lang, difficulty, random), x };
  }
  if (
    roll <
    JOKER_CHANCE + BOMB_CHANCE + DOUBLE_CHANCE + GREEN_CHANCE + GHOST_CHANCE + HAT_CHANCE
  ) {
    return { kind: 'hat', letter: '', x };
  }
  if (roll >= 1 - GOLDEN_CHANCE) {
    return { kind: 'golden', letter: pickLetterForDifficulty(lang, difficulty, random), x };
  }
  return { kind: 'pumpkin', letter: pickLetterForDifficulty(lang, difficulty, random), x };
}

/**
 * The letter of tile number `index` once magic hats have changed it `changes` times. Each change
 * gives a letter other than the one before, and follows from the seed like the tile itself, so
 * both players and the server (Tiles.Letter) agree on it.
 */
export function changedLetter(
  seed: number,
  index: number,
  lang: Language,
  changes: number,
  difficulty: Difficulty = 'medium',
): string {
  let letter = tileSpec(seed, index, lang, difficulty).letter;
  for (let n = 1; n <= changes; n++) {
    const random = mulberry32(
      (seed ^ Math.imul(index + 1, 0x9e3779b1) ^ Math.imul(n, 0x85ebca6b)) >>> 0,
    );
    let next = pickLetterForDifficulty(lang, difficulty, random);
    while (next === letter) next = pickLetterForDifficulty(lang, difficulty, random);
    letter = next;
  }
  return letter;
}
