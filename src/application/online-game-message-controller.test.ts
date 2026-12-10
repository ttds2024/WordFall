import { describe, expect, it, vi } from 'vitest';
import { OnlineGameMessageController } from './online-game-message-controller';

describe('OnlineGameMessageController', () => {
  it('routes each server message to its matching handler', () => {
    const handlers = {
      waiting: vi.fn(),
      room: vi.fn(),
      error: vi.fn(),
      start: vi.fn(),
      pick: vi.fn(),
      star: vi.fn(),
      hat: vi.fn(),
      claimed: vi.fn(),
      rejected: vi.fn(),
      end: vi.fn(),
    };
    const controller = new OnlineGameMessageController(handlers);

    controller.handle({ type: 'waiting' });
    controller.handle({ type: 'room', code: 'ABCD' });
    controller.handle({ type: 'error', reason: 'noRoom' });
    controller.handle({
      type: 'start',
      seed: 1,
      lang: 'en',
      durationMs: 120_000,
      opponent: 'Alex',
      stars: 1,
    });
    controller.handle({ type: 'pick', tiles: [1, 2] });
    controller.handle({ type: 'star', by: 'you', tile: 3, stars: 2 });
    controller.handle({ type: 'hat', tiles: [4, 5] });
    controller.handle({
      type: 'claimed',
      by: 'you',
      id: 1,
      word: 'CAT',
      tiles: [1, 2, 3],
      points: 10,
      bonusPoints: 0,
      you: 10,
      opponent: 0,
      stars: 1,
    });
    controller.handle({ type: 'rejected', id: 2, reason: 'taken' });
    controller.handle({
      type: 'end',
      you: 10,
      opponent: 0,
      reason: 'time',
      rating: 1016,
      ratingChange: 16,
    });

    expect(handlers.waiting).toHaveBeenCalledOnce();
    expect(handlers.room).toHaveBeenCalledWith('ABCD');
    expect(handlers.error).toHaveBeenCalledWith('noRoom');
    expect(handlers.start).toHaveBeenCalledOnce();
    expect(handlers.pick).toHaveBeenCalledWith([1, 2]);
    expect(handlers.star).toHaveBeenCalledOnce();
    expect(handlers.hat).toHaveBeenCalledWith([4, 5]);
    expect(handlers.claimed).toHaveBeenCalledOnce();
    expect(handlers.rejected).toHaveBeenCalledOnce();
    expect(handlers.end).toHaveBeenCalledOnce();
  });
});
