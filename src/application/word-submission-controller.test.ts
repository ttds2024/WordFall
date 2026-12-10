import { describe, expect, it, vi } from 'vitest';
import { Dictionary } from '../core/dictionary';
import { WordTracker } from '../core/word-tracker';
import { WordSubmissionController, type WordClaim } from './word-submission-controller';
import type { ServerMessage } from '../net/protocol';

interface Item {
  letter: string;
  seq?: number;
  kind: string;
}

const dictionary = new Dictionary(['cat', 'dog', 'zoo']);
const makeController = (online = false) => {
  const tracker = new WordTracker<Item>(dictionary);
  const sendClaim = vi.fn<(claim: WordClaim) => void>();
  const controller = new WordSubmissionController(tracker, {
    isOnline: () => online,
    sendClaim,
    tileSequence: (item) => item.seq,
  });
  return { controller, tracker, sendClaim };
};
const addWord = (tracker: WordTracker<Item>, word: string) => {
  for (const [index, letter] of [...word].entries()) {
    tracker.add({ letter, seq: index + 1, kind: 'letter' });
  }
};

describe('WordSubmissionController', () => {
  it('scores a locally submitted word and records it for the round report', () => {
    const { controller, tracker } = makeController();
    addWord(tracker, 'cat');

    expect(controller.submit()).toMatchObject({
      type: 'scored',
      word: 'CAT',
      basePoints: 300,
      bonusPoints: 300,
      points: 600,
      multiplier: 1,
      score: 600,
    });
    expect(controller.foundWords).toEqual([{ word: 'CAT', multiplier: 1 }]);
    expect(controller.score).toBe(600);
    expect(tracker.word).toBe('');

    addWord(tracker, 'cat');
    expect(controller.submit()).toMatchObject({ type: 'scored', points: 300, score: 900 });
    expect(controller.score).toBe(900);
  });

  it('adds the first-word-of-length bonus with double tiles temporarily inactive', () => {
    const { controller, tracker } = makeController();
    tracker.add({ letter: 'C', seq: 1, kind: 'double' });
    tracker.add({ letter: 'A', seq: 2, kind: 'letter' });
    tracker.add({ letter: 'T', seq: 3, kind: 'letter' });

    expect(controller.submit()).toMatchObject({ type: 'scored', points: 600, multiplier: 1 });
    addWord(tracker, 'xyz');
    expect(controller.submit()).toEqual({ type: 'invalid', reason: 'unknown' });
    expect(controller.score).toBe(600);
    expect(controller.foundWords).toHaveLength(1);
  });

  it('sends an online claim without scoring locally and blocks duplicate submissions', () => {
    const { controller, tracker, sendClaim } = makeController(true);
    addWord(tracker, 'cat');

    expect(controller.submit()).toEqual({
      type: 'claim',
      claim: { id: 1, tiles: [1, 2, 3], word: 'cat' },
    });
    expect(sendClaim).toHaveBeenCalledWith({ id: 1, tiles: [1, 2, 3], word: 'cat' });
    expect(controller.score).toBe(0);
    expect(controller.pending).toBe(1);
    expect(controller.submit()).toEqual({ type: 'ignored' });
  });

  it('ignores a stale rejection and releases the pending claim on a matching rejection', () => {
    const { controller, tracker } = makeController(true);
    addWord(tracker, 'cat');
    controller.submit();

    expect(controller.handleRejected(99)).toBe(false);
    expect(controller.pending).toBe(1);
    expect(controller.handleRejected(1)).toBe(true);
    expect(controller.pending).toBeUndefined();
  });

  it('applies a server claim by the player and accepts authoritative scores', () => {
    const { controller, tracker } = makeController(true);
    addWord(tracker, 'cat');
    controller.submit();

    const message = {
      type: 'claimed',
      by: 'you',
      id: 1,
      word: 'CAT',
      tiles: [1, 2, 3],
      points: 600,
      bonusPoints: 300,
      you: 600,
      opponent: 100,
      stars: 2,
    } satisfies Extract<ServerMessage, { type: 'claimed' }>;

    expect(controller.handleClaimed(message)).toMatchObject({
      by: 'you',
      matchedPendingClaim: true,
      score: 600,
      opponentScore: 100,
      bonusPoints: 300,
      stars: 2,
    });
    expect(tracker.word).toBe('');
    expect(controller.pending).toBeUndefined();
    expect(controller.score).toBe(600);
  });

  it('removes only the opponent claimed tiles from the word being built', () => {
    const { controller, tracker } = makeController(true);
    addWord(tracker, 'cat');

    const message = {
      type: 'claimed',
      by: 'opponent',
      word: 'DOG',
      tiles: [2],
      points: 300,
      bonusPoints: 0,
      you: 50,
      opponent: 300,
      stars: 1,
    } satisfies Extract<ServerMessage, { type: 'claimed' }>;

    const result = controller.handleClaimed(message);
    expect(result.items.map((item) => item.seq)).toEqual([2]);
    expect(result.bonusPoints).toBe(0);
    expect(tracker.word).toBe('ct');
    expect(controller.score).toBe(50);
  });

  it('cancels pending work and resets round scoring without reusing claim IDs', () => {
    const { controller, tracker } = makeController(true);
    addWord(tracker, 'cat');
    controller.submit();
    controller.cancelPending();
    controller.reset();
    expect(controller.pending).toBeUndefined();
    expect(controller.score).toBe(0);
    expect(controller.foundWords).toEqual([]);
    expect(tracker.word).toBe('');

    addWord(tracker, 'dog');
    expect(controller.submit()).toMatchObject({ type: 'claim', claim: { id: 2 } });
  });
});
