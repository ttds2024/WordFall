import { describe, expect, it, vi } from 'vitest';
import { GameFieldController } from './game-field-controller';
import type { Tile } from '../game/physics';

function tile(kind: string, overrides: Partial<Tile> = {}): Tile {
  return { kind, bot: false, selected: false, ...overrides } as Tile;
}

function setup(roundKind: 'solo' | 'bot' | 'pvp' | undefined = 'solo', pending = false) {
  const calls = {
    submit: vi.fn(),
    clear: vi.fn(),
    collect: vi.fn(),
    defuse: vi.fn(),
    add: vi.fn(),
    remove: vi.fn(),
    protect: vi.fn(() => [] as Tile[]),
    removeField: vi.fn(),
    click: vi.fn(),
    render: vi.fn(),
    invalidate: vi.fn(),
    spell: vi.fn(),
    advance: vi.fn(() => false),
    bot: vi.fn(),
    end: vi.fn(),
  };
  const controller = new GameFieldController({
    roundKind: () => roundKind,
    hasPendingWord: () => pending,
    isInWord: () => false,
    addToWord: calls.add,
    removeFromWord: calls.remove,
    protectFromExplosion: calls.protect,
    removeFromField: calls.removeField,
    submitWord: calls.submit,
    clearWord: calls.clear,
    collectJoker: calls.collect,
    defuseBomb: calls.defuse,
    playClick: calls.click,
    render: calls.render,
    invalidateBot: calls.invalidate,
    sendSpell: calls.spell,
    advanceRound: calls.advance,
    updateBot: calls.bot,
    endRound: calls.end,
  });
  return { controller, calls };
}

describe('GameFieldController', () => {
  it('routes special tiles and selects green tiles like normal letters', () => {
    const { controller, calls } = setup();
    const green = tile('green');
    controller.onTap(tile('bomb'));
    controller.onTap(tile('hat'));
    controller.onTap(green);
    controller.onTap(tile('joker'));
    controller.onTap(tile('pumpkin'));
    controller.onTap(tile('ghost'));
    expect(green.selected).toBe(true);
    expect(calls.collect).toHaveBeenCalledTimes(1);
    expect(calls.defuse).toHaveBeenCalledTimes(1);
    expect(calls.add).toHaveBeenCalledTimes(3);
    expect(calls.removeField).toHaveBeenCalledTimes(1);
    expect(calls.click).toHaveBeenCalledTimes(3);
    expect(calls.render).toHaveBeenCalledTimes(3);
  });

  it('blocks bot-picked tiles and pending claims', () => {
    const first = setup('solo');
    first.controller.onTap(tile('pumpkin', { bot: true }));
    expect(first.calls.add).not.toHaveBeenCalled();

    const pending = setup('pvp', true);
    pending.controller.onTap(tile('pumpkin'));
    pending.controller.onTap(tile('bomb'));
    expect(pending.calls.defuse).not.toHaveBeenCalled();
    expect(pending.calls.add).not.toHaveBeenCalled();
  });

  it('keeps shielded selected letters in the word after a bomb explosion', () => {
    const { controller, calls } = setup();
    const protectedLetter = tile('pumpkin');
    const destroyedLetter = tile('pumpkin');
    calls.protect.mockReturnValue([protectedLetter]);

    controller.onExplode([protectedLetter, destroyedLetter]);

    expect(calls.protect).toHaveBeenCalledWith([protectedLetter, destroyedLetter]);
    expect(calls.remove).toHaveBeenCalledWith([destroyedLetter]);
    expect(calls.render).toHaveBeenCalled();
  });

  it('sends spell updates only for online rounds', () => {
    const { controller, calls } = setup('pvp');
    const changed = [tile('pumpkin')];
    controller.onSpell(3, changed);
    expect(calls.invalidate).toHaveBeenCalledWith(changed);
    expect(calls.spell).toHaveBeenCalledWith(3, changed);
    expect(calls.render).toHaveBeenCalled();
  });

  it('ends a timed local round but not a shared-field online round', () => {
    const local = setup('bot');
    local.calls.advance.mockReturnValue(true);
    local.controller.onFrame(0, 100);
    expect(local.calls.end).toHaveBeenCalled();

    const online = setup('pvp');
    online.calls.advance.mockReturnValue(true);
    online.controller.onFrame(0, 100);
    expect(online.calls.end).not.toHaveBeenCalled();
  });
});
