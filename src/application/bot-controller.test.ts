import { beforeEach, describe, expect, it, vi } from 'vitest';
import { BotController } from './bot-controller';
import type { Dictionary } from '../core/dictionary';
import type { Game } from '../game/game';
import type { Tile } from '../game/physics';

function tile(letter: string, seq: number): Tile {
  return {
    letter,
    kind: 'pumpkin',
    seq,
    selected: false,
    bot: false,
    body: { position: { x: 0, y: 0 } },
  } as unknown as Tile;
}

describe('BotController', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('does not start when disabled', () => {
    const game = { tiles: vi.fn(() => []) } as unknown as Game;
    const controller = new BotController(
      game,
      () => undefined,
      {
        isUsed: () => false,
        markUsed: () => undefined,
        removeFromWord: () => undefined,
      },
      { onScore: vi.fn(), onMiss: vi.fn() },
    );
    controller.start(false);
    controller.update(10_000);
    expect(game.tiles).not.toHaveBeenCalled();
  });

  it('stops an active attempt when one of its tiles changes', () => {
    const first = tile('C', 0);
    const second = tile('A', 1);
    const third = tile('T', 2);
    const game = { tiles: vi.fn(() => [first, second, third]) } as unknown as Game;
    const dictionary = { all: ['cat'], has: () => true } as unknown as Dictionary;
    const controller = new BotController(
      game,
      () => dictionary,
      {
        isUsed: () => false,
        markUsed: () => undefined,
        removeFromWord: () => undefined,
      },
      { onScore: vi.fn(), onMiss: vi.fn() },
    );
    vi.spyOn(Math, 'random').mockReturnValue(0);
    controller.start(true);
    controller.update(6_000);
    controller.invalidate([first]);
    expect(first.bot).toBe(false);
    expect(second.bot).toBe(false);
    expect(third.bot).toBe(false);
  });
});
