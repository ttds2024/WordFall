import { describe, expect, it } from 'vitest';
import { RoundResultController } from './round-result-controller';

describe('RoundResultController', () => {
  const controller = new RoundResultController();
  const build = (input: Partial<Parameters<RoundResultController['build']>[0]> = {}) =>
    controller.build({
      kind: 'bot',
      timeUp: true,
      playerScore: 200,
      rivalScore: 100,
      ...input,
    });

  it.each([
    [300, 100, 'youWin'],
    [100, 300, 'botWins'],
    [200, 200, 'draw'],
  ] as const)('compares bot scores (%i vs %i)', (mine, theirs, expected) => {
    expect(build({ playerScore: mine, rivalScore: theirs }).titleKey).toBe(expected);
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
    expect(build({ kind: 'pvp' })).toMatchObject({
      showOpponent: true,
      againKey: 'playAgain',
    });
  });
});
