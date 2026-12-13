import { normalizeWord } from './word';

/** Points for each letter of a word, whatever the letter. */
export const POINTS_PER_LETTER = 100;

/** A word scores 100 per letter; a joker counts as the letter it stands for. */
export function scoreWord(word: string): number {
  return [...normalizeWord(word)].length * POINTS_PER_LETTER;
}

/** A golden pumpkin doubles the complete score of any word that contains it. */
export function wordMultiplier(tiles: readonly { readonly kind: string }[]): number {
  return tiles.some((tile) => tile.kind === 'golden') ? 2 : 1;
}
