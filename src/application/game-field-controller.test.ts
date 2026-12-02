import { describe, expect, it, vi } from 'vitest';
import { GameFieldController } from './game-field-controller';
import type { Tile } from '../game/physics';

function tile(kind: string, overrides: Partial<Tile> = {}): Tile {
  return { kind, bot: false, selected: false, ...overrides } as Tile;
}

function setup(roundKind: 'solo' | 'pvp' | undefined = 'solo') {
  const calls = {
    submit: vi.fn(), clear: vi.fn(), explode: vi.fn(), collect: vi.fn(), add: vi.fn(),
    remove: vi.fn(), removeField: vi.fn(), click: vi.fn(), render: vi.fn(), invalidate: vi.fn(), spell: vi.fn(),
    advance: vi.fn(() => false), bot: vi.fn(), end: vi.fn(),
  };
  const controller = new GameFieldController({
    roundKind: () => roundKind,
    hasPendingWord: () => false,
    isInWord: () => false,
    addToWord: calls.add,
    removeFromWord: calls.remove,
    removeFromField: calls.removeField,
    submitWord: calls.submit,
    clearWord: calls.clear,
    explode: calls.explode,
    collectJoker: calls.collect,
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
  it('routes special tiles and normal letter selection', () => {
    const { controller, calls } = setup();
    controller.onTap(tile('bomb'));
    controller.onTap(tile('hat'));
    controller.onTap(tile('green'));
    controller.onTap(tile('joker'));
    controller.onTap(tile('pumpkin'));
    controller.onTap(tile('ghost'));
    expect(calls.explode).toHaveBeenCalledTimes(1);
    expect(calls.collect).toHaveBeenCalledTimes(1);
    expect(calls.add).toHaveBeenCalledTimes(2);
    expect(calls.removeField).toHaveBeenCalledTimes(1);
    expect(calls.click).toHaveBeenCalledTimes(1);
    expect(calls.render).toHaveBeenCalledTimes(1);
  });

  it('blocks bot-picked tiles and pending claims', () => {
    const first = setup('solo');
    first.controller.onTap(tile('pumpkin', { bot: true }));
    expect(first.calls.add).not.toHaveBeenCalled();

    const pending = new GameFieldController({
      ...({
        roundKind: () => 'pvp', hasPendingWord: () => true, isInWord: () => false,
        addToWord: vi.fn(), removeFromWord: vi.fn(), removeFromField: vi.fn(), submitWord: vi.fn(), clearWord: vi.fn(),
        explode: vi.fn(), collectJoker: vi.fn(), playClick: vi.fn(), render: vi.fn(),
        invalidateBot: vi.fn(), sendSpell: vi.fn(), advanceRound: vi.fn(() => false),
        updateBot: vi.fn(), endRound: vi.fn(),
      }),
    });
    pending.onTap(tile('pumpkin'));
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
