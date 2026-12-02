import { describe, expect, it, vi } from 'vitest';
import { RoundLifecycleController } from './round-lifecycle-controller';
import { RoundController } from './round-controller';

function setup(matchActive = false) {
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
    words: { reset: () => events.push('words.reset'), score: 17 },
    match: {
      active: () => matchActive,
      resetRound: () => events.push('match.reset'),
      finishLocal: (score) => events.push(`match.finish:${score}`),
      close: (leaving) => events.push(`match.close:${leaving}`),
    },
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
    reportRound: (report) => events.push(`report:${report.kind}`),
    reportContext: () => ({ words: [], botScore: 0 }),
  });
  return { controller, rounds, events };
}

describe('RoundLifecycleController', () => {
  it('starts a round and resets dependent systems in order', () => {
    const { controller, rounds, events } = setup();
    controller.start('bot', { seed: 42, delay: 0 });
    expect(rounds.round?.kind).toBe('bot');
    expect(events).toEqual([
      'server.leave',
      'match.close:true',
      'match.reset',
      'words.reset',
      'jokers:1',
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

  it('finishes and reports timed solo rounds exactly once', () => {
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
    expect(events).toContain('report:solo');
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
