import { describe, expect, it } from 'vitest';
import { shouldPlayBackgroundMusic } from './music-policy';

describe('shouldPlayBackgroundMusic', () => {
  it.each(['daily', 'bot', 'pvp'] as const)('plays during active %s rounds', (kind) => {
    expect(shouldPlayBackgroundMusic(kind, false, true)).toBe(true);
  });

  it('does not play in solo mode', () => {
    expect(shouldPlayBackgroundMusic('solo', false, true)).toBe(false);
  });

  it('does not play in the menu', () => {
    expect(shouldPlayBackgroundMusic('bot', true, true)).toBe(false);
  });

  it('respects the sound setting', () => {
    expect(shouldPlayBackgroundMusic('pvp', false, false)).toBe(false);
  });

  it('does not play without a round', () => {
    expect(shouldPlayBackgroundMusic(undefined, false, true)).toBe(false);
  });
});
