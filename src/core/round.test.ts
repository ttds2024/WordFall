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

  it('ends Daily Challenge, bot and PvP rounds after 100 seconds, once', () => {
    for (const kind of ['daily', 'bot', 'pvp'] as const) {
      const timer = new RoundTimer(kind);
      expect(timer.remaining).toBe(ROUND_MS);
      expect(timer.advance(ROUND_MS - 1)).toBe(false);
      expect(timer.remaining).toBe(1);
      expect(timer.advance(10)).toBe(true);
      expect(timer.remaining).toBe(0);
      expect(timer.advance(10)).toBe(false);
    }
  });

  it('uses the fixed 100-second duration for Daily Challenge, bot and PvP', () => {
    const bot = new RoundTimer('bot');
    const pvp = new RoundTimer('pvp');
    const daily = new RoundTimer('daily');
    expect(bot.durationMs).toBe(100 * 1000);
    expect(pvp.durationMs).toBe(100 * 1000);
    expect(daily.durationMs).toBe(100 * 1000);
  });

  it('honours an authoritative duration supplied for an online round', () => {
    const pvp = new RoundTimer('pvp', undefined, 0, 90 * 1000);
    expect(pvp.durationMs).toBe(90 * 1000);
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
