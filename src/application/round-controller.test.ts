import { afterEach, describe, expect, it, vi } from 'vitest';
import { RoundController, type RoundState } from './round-controller';
import { ROUND_MS } from '../core/round';

describe('RoundController state machine', () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it('starts a bot round immediately and follows running -> paused -> running -> finished', () => {
    const onStart = vi.fn();
    const controller = new RoundController();
    controller.start('bot', undefined, onStart);
    expect(controller.snapshot.phase).toBe('running');
    expect(onStart).toHaveBeenCalledOnce();
    expect(controller.pause()).toBe(true);
    expect(controller.snapshot.phase).toBe('paused');
    expect(controller.advance(ROUND_MS)).toBe(false);
    expect(controller.resume()).toBe(true);
    expect(controller.snapshot.phase).toBe('running');
    expect(controller.advance(ROUND_MS)).toBe(true);
    expect(controller.finish()).toMatchObject({ phase: 'finished', kind: 'bot', timeUp: true });
    expect(controller.round).toBeUndefined();
  });

  it('keeps solo play active indefinitely', () => {
    const controller = new RoundController();
    controller.start('solo', undefined, vi.fn());
    expect(controller.round?.remaining).toBeUndefined();
    expect(controller.advance(ROUND_MS * 10)).toBe(false);
    expect(controller.snapshot.phase).toBe('running');
    expect(controller.finish()).toMatchObject({ phase: 'finished', kind: 'solo', timeUp: false });
  });

  it('rejects invalid transitions', () => {
    const controller = new RoundController();
    expect(controller.pause()).toBe(false);
    expect(controller.resume()).toBe(false);
    expect(controller.finish()).toBeUndefined();
    expect(controller.advance(1)).toBe(false);
    expect(controller.snapshot.phase).toBe('idle');
  });

  it('can drop a scheduled synchronized start before its callback fires', () => {
    vi.useFakeTimers();
    const onStart = vi.fn();
    const controller = new RoundController();
    controller.start('pvp', { seed: 42, delay: 500 }, onStart);
    expect(controller.snapshot.phase).toBe('scheduled');
    controller.drop();
    vi.advanceTimersByTime(500);
    expect(onStart).not.toHaveBeenCalled();
    expect(controller.snapshot.phase).toBe('idle');
  });

  it('transitions scheduled -> running exactly once when the delay expires', () => {
    vi.useFakeTimers();
    const onStart = vi.fn();
    const controller = new RoundController();
    controller.start('pvp', { seed: 42, delay: 500 }, onStart);
    vi.advanceTimersByTime(500);
    expect(controller.snapshot.phase).toBe('running');
    expect(onStart).toHaveBeenCalledOnce();
  });

  it('uses the server-provided PvP duration instead of the local default', () => {
    vi.useFakeTimers();
    vi.setSystemTime(0);
    const controller = new RoundController();
    controller.start('pvp', { seed: 42, delay: 0, durationMs: 100_000 }, vi.fn());
    expect(controller.round?.durationMs).toBe(100_000);
    vi.setSystemTime(100_000);
    expect(controller.advance(0)).toBe(true);
    expect(controller.snapshot.phase).toBe('running');
    expect(controller.finish('You win')).toEqual({
      phase: 'finished',
      kind: 'pvp',
      timeUp: true,
      title: 'You win',
    });
  });

  it('retains the last kind after the result is cleared', () => {
    const controller = new RoundController();
    controller.start('pvp', undefined, vi.fn());
    expect(controller.finish('You win')).toEqual({
      phase: 'finished',
      kind: 'pvp',
      timeUp: false,
      title: 'You win',
    });
    expect(controller.round).toBeUndefined();
    controller.clearFinished();
    expect((controller.snapshot as RoundState).phase).toBe('idle');
    expect(controller.lastKind).toBe('pvp');
  });
});
