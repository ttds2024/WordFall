import { describe, expect, it } from 'vitest';
import { MatchResultController } from './match-result-controller';

describe('MatchResultController', () => {
  const controller = new MatchResultController();
  const build = (
    input: Partial<Parameters<MatchResultController['build']>[0]> = {},
  ) =>
    controller.build({
      kind: 'match',
      timeUp: true,
      playerScore: 200,
      rivalScore: 100,
      rivalCompletion: 'final',
      ...input,
    });

  it('selects the friend match waiting state until the rival completes', () => {
    expect(build({ rivalCompletion: undefined }).titleKey).toBe(
      'matchWaitingResult',
    );
  });

  it('reports a friend leaving', () => {
    expect(build({ rivalCompletion: 'left' }).titleKey).toBe('friendLeft');
  });

  it.each([
    [300, 100, 'youWin'],
    [100, 300, 'friendWins'],
    [200, 200, 'draw'],
  ] as const)('compares friend scores (%i vs %i)', (mine, theirs, expected) => {
    expect(build({ playerScore: mine, rivalScore: theirs }).titleKey).toBe(
      expected,
    );
  });

  it.each([
    [300, 100, 'youWin'],
    [100, 300, 'botWins'],
    [200, 200, 'draw'],
  ] as const)('compares bot scores (%i vs %i)', (mine, theirs, expected) => {
    expect(
      build({ kind: 'bot', playerScore: mine, rivalScore: theirs }).titleKey,
    ).toBe(expected);
  });

  it('keeps an authoritative server verdict verbatim', () => {
    const view = build({ kind: 'pvp', title: 'Opponent left' });
    expect(view.title).toBe('Opponent left');
    expect(view.titleKey).toBeUndefined();
  });

  it('shows time-up only for a timed-out solo round', () => {
    expect(build({ kind: 'solo', timeUp: true }).titleKey).toBe('timeUp');
    expect(build({ kind: 'solo', timeUp: false }).titleKey).toBeUndefined();
  });

  it('returns presentation metadata without performing presentation', () => {
    expect(build({ kind: 'solo' })).toMatchObject({
      playerScore: 200,
      rivalScore: 100,
      showOpponent: false,
      againKey: 'playAgain',
    });
    expect(build({ kind: 'match' })).toMatchObject({
      showOpponent: true,
      againKey: 'newMatch',
    });
  });
});
