import { describe, expect, it } from 'vitest';
import { ROUND_MS, RoundTimer } from './round';

describe('RoundTimer', () => {
  it('does not impose a time limit on solo play', () => {
    const timer = new RoundTimer('solo');
    expect(timer.remaining).toBeUndefined();
    expect(timer.over).toBe(false);
    expect(timer.advance(ROUND_MS * 10)).toBe(false);
    expect(timer.remaining).toBeUndefined();
  });

  it('ends bot and PvP rounds after 3 minutes, once', () => {
    for (const kind of ['bot', 'pvp'] as const) {
      const timer = new RoundTimer(kind);
      expect(timer.remaining).toBe(ROUND_MS);
      expect(timer.advance(ROUND_MS - 1)).toBe(false);
      expect(timer.remaining).toBe(1);
      expect(timer.advance(10)).toBe(true);
      expect(timer.remaining).toBe(0);
      expect(timer.advance(10)).toBe(false);
    }
  });

  it('uses the selected duration for bot rounds without changing PvP or Daily Challenge', () => {
    const bot = new RoundTimer('bot', undefined, 0, 5 * 60 * 1000);
    const pvp = new RoundTimer('pvp', undefined, 0, 5 * 60 * 1000);
    const daily = new RoundTimer('daily', undefined, 0, 5 * 60 * 1000);
    expect(bot.durationMs).toBe(5 * 60 * 1000);
    expect(pvp.durationMs).toBe(ROUND_MS);
    expect(daily.durationMs).toBe(60 * 1000);
  });

  it('follows its clock when given one, starting after the delay', () => {
    let now = 5000;
    const timer = new RoundTimer('pvp', () => now, 1000);
    // Play time does not count, and nothing runs before the start.
    expect(timer.advance(ROUND_MS)).toBe(false);
    expect(timer.remaining).toBe(ROUND_MS);
    now += 1000 + 30_000;
    expect(timer.advance(0)).toBe(false);
    expect(timer.remaining).toBe(ROUND_MS - 30_000);
    now += ROUND_MS;
    expect(timer.advance(0)).toBe(true);
    expect(timer.advance(0)).toBe(false);
  });
});
