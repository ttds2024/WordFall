import { describe, expect, it, vi } from 'vitest';
import { RoundLifecycleController } from './round-lifecycle-controller';
import { RoundController } from './round-controller';

function setup() {
  const events: string[] = [];
  const rounds = new RoundController();
  const controller = new RoundLifecycleController({
    rounds,
    game: {
      start: () => events.push('game.start'),
      stop: () => events.push('game.stop'),
      reset: (lang, seed) => events.push(`game.reset:${lang}:${seed ?? 'random'}`),
    },
    bot: {
      start: (enabled) => events.push(`bot.start:${enabled}`),
      stop: () => events.push('bot.stop'),
    },
    words: { reset: () => events.push('words.reset') },
    language: () => 'en',
    opponentName: () => 'Rival',
    setMode: (kind) => events.push(`mode:${kind}`),
    leaveServer: () => events.push('server.leave'),
    clearWord: () => events.push('word.clear'),
    menuCloseVisible: () => true,
    setMenu: (visible) => events.push(visible ? 'menu.show' : 'menu.hide'),
    hideMenuClose: () => events.push('menu.close.hide'),
    hideMenu: () => events.push('menu.hide'),
    setJokers: (count) => events.push(`jokers:${count}`),
    resetRivalScore: () => events.push('rival.reset'),
    onFinished: (finished) => events.push(`finished:${finished.kind}`),
    showResult: () => events.push('result.show'),
  });
  return { controller, rounds, events };
}

describe('RoundLifecycleController', () => {
  it('starts a round and resets dependent systems in order', () => {
    const { controller, rounds, events } = setup();
    controller.start('bot', { seed: 42, delay: 0 });
    expect(rounds.round?.kind).toBe('bot');
    expect(rounds.round?.durationMs).toBe(100 * 1000);
    expect(events).toEqual([
      'server.leave',
      'words.reset',
      'jokers:0',
      'bot.stop',
      'rival.reset',
      'bot.start:true',
      'mode:bot',
      'game.stop',
      'game.reset:en:42',
      'menu.hide',
      'game.start',
    ]);
  });

  it("starts Daily Challenge with the Joker quantity from the player's inventory", () => {
    const { controller, rounds, events } = setup();
    controller.start('daily', { seed: 99, delay: 0, initialJokers: 7, initialShields: 3 });
    expect(rounds.round?.kind).toBe('daily');
    expect(events).toContain('jokers:7');
    expect(events).not.toContain('jokers:5');
  });

  it('uses the server-selected language for an online round', () => {
    const { controller, rounds, events } = setup();
    controller.start('pvp', { seed: 7, delay: 0, language: 'ru', durationMs: 100 * 1000 });
    expect(rounds.round?.kind).toBe('pvp');
    expect(rounds.round?.durationMs).toBe(100 * 1000);
    expect(events).toContain('game.reset:ru:7');
  });

  it('pauses solo play and resumes it', () => {
    const { controller, rounds, events } = setup();
    controller.start('solo');
    events.length = 0;
    controller.pause();
    expect(rounds.snapshot.phase).toBe('paused');
    controller.resume();
    expect(rounds.snapshot.phase).toBe('running');
    expect(events).toContain('game.stop');
    expect(events).toContain('game.start');
    expect(events).toContain('menu.hide');
  });

  it('finishes timed solo rounds exactly once', () => {
    const { controller, rounds, events } = setup();
    controller.start('solo');
    vi.spyOn(rounds, 'finish')
      .mockReturnValueOnce({
        phase: 'finished',
        kind: 'solo',
        timeUp: true,
      })
      .mockReturnValueOnce(undefined);
    controller.end();
    controller.end();
    expect(events.filter((event) => event === 'result.show')).toHaveLength(1);
  });

  it('does not pause a shared-field online round', () => {
    const { controller, rounds, events } = setup();
    controller.start('pvp');
    events.length = 0;
    controller.pause();
    expect(rounds.snapshot.phase).toBe('running');
    expect(events).toContain('menu.show');
    expect(events).not.toContain('game.stop');
  });
});
