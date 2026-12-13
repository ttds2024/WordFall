import { describe, expect, it } from 'vitest';
import { scoreWord, wordMultiplier } from './scoring';

describe('scoreWord', () => {
  it('scores 100 per letter, whatever the letters', () => {
    expect(scoreWord('QUIZ')).toBe(400);
    expect(scoreWord('cat')).toBe(300);
    expect(scoreWord('кот')).toBe(300);
    expect(scoreWord('ёжик')).toBe(400);
  });

  it('counts a joker as a letter', () => {
    expect(scoreWord('C★T')).toBe(300);
  });
});

describe('wordMultiplier', () => {
  const pumpkin = { kind: 'pumpkin' };
  const double = { kind: 'double' };
  const golden = { kind: 'golden' };

  it('is 1 for ordinary letters', () => {
    expect(wordMultiplier([pumpkin, pumpkin, pumpkin])).toBe(1);
    expect(wordMultiplier([])).toBe(1);
  });

  it('doubles the complete word score when a golden pumpkin is used', () => {
    expect(wordMultiplier([pumpkin, golden, pumpkin])).toBe(2);
    expect(wordMultiplier([golden])).toBe(2);
  });

  it('does not treat ordinary ×2 tiles as golden pumpkins', () => {
    expect(wordMultiplier([pumpkin, double, pumpkin])).toBe(1);
    expect(wordMultiplier([double, pumpkin, double])).toBe(1);
    expect(wordMultiplier([double, double, double])).toBe(1);
  });
});
