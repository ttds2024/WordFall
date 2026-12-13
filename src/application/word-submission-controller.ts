import { scoreWord, wordMultiplier } from '../core/scoring';
import { WordTracker, type WordStatus } from '../core/word-tracker';

export interface ScoredWord {
  word: string;
  multiplier: number;
}

export interface ServerWordClaim {
  by: 'you' | 'opponent';
  id?: number;
  word: string;
  tiles: number[];
  points: number;
  bonusPoints: number;
  you: number;
  opponent: number;
  stars: number;
}

export interface WordClaim {
  id: number;
  tiles: (number | null)[];
  word: string;
}

export type WordSubmissionOutcome<T> =
  | { type: 'ignored' }
  | { type: 'invalid'; reason: Exclude<WordStatus, 'empty' | 'valid'> }
  | { type: 'claim'; claim: WordClaim }
  | { type: 'scored'; word: string; items: T[]; basePoints: number; bonusPoints: number; points: number; multiplier: number; score: number };

export interface ClaimedWordResolution<T> {
  by: 'you' | 'opponent';
  items: T[];
  matchedPendingClaim: boolean;
  score: number;
  opponentScore: number;
  points: number;
  bonusPoints: number;
  stars: number;
}

export interface WordSubmissionOptions<
  T extends { readonly letter: string; readonly kind: string },
> {
  isOnline: () => boolean;
  sendClaim: (claim: WordClaim) => void;
  tileSequence: (item: T) => number | undefined;
}

/**
 * Coordinates a complete word-submission transaction around WordTracker.
 * WordTracker assembles letters and validates dictionary words; this controller owns local
 * scoring, round reporting, pending online claims, and authoritative server responses.
 */
export class WordSubmissionController<
  T extends { readonly letter: string; readonly kind: string },
> {
  private totalScore = 0;
  private readonly scoredWords: ScoredWord[] = [];
  private readonly bonusLengths = new Set<number>();
  private pendingClaimId: number | undefined;
  private nextClaimId = 0;

  constructor(
    readonly tracker: WordTracker<T>,
    private readonly options: WordSubmissionOptions<T>,
  ) {}

  get score(): number {
    return this.totalScore;
  }

  get foundWords(): readonly ScoredWord[] {
    return this.scoredWords;
  }

  get pending(): number | undefined {
    return this.pendingClaimId;
  }

  submit(): WordSubmissionOutcome<T> {
    const status = this.tracker.status();
    if (this.pendingClaimId !== undefined || status === 'empty') {
      return { type: 'ignored' };
    }

    if (this.options.isOnline()) {
      if (status !== 'valid') return { type: 'invalid', reason: status };
      const resolved = this.tracker.resolved;
      if (!resolved) return { type: 'invalid', reason: 'unknown' };

      const claim: WordClaim = {
        id: ++this.nextClaimId,
        tiles: this.tracker.items.map((item) => this.options.tileSequence(item) ?? null),
        word: resolved,
      };
      this.pendingClaimId = claim.id;
      this.options.sendClaim(claim);
      return { type: 'claim', claim };
    }

    const result = this.tracker.submit();
    if (!result.ok) return { type: 'invalid', reason: result.reason };

    const multiplier = wordMultiplier(result.items);
    const basePoints = scoreWord(result.word) * multiplier;
    const firstOfLength = !this.bonusLengths.has(result.word.length);
    const bonusPoints = (firstOfLength ? result.word.length * 100 : 0) * multiplier;
    if (firstOfLength) this.bonusLengths.add(result.word.length);
    const points = basePoints + bonusPoints;
    this.totalScore += points;
    this.scoredWords.push({ word: result.word, multiplier });

    return {
      type: 'scored',
      word: result.word,
      items: result.items,
      basePoints,
      bonusPoints,
      points,
      multiplier,
      score: this.totalScore,
    };
  }

  handleClaimed(message: ServerWordClaim): ClaimedWordResolution<T> {
    this.tracker.markUsed(message.word);
    const matchedPendingClaim =
      message.by === 'you' && message.id !== undefined && message.id === this.pendingClaimId;

    let items: T[];
    if (message.by === 'you') {
      items = [...this.tracker.items];
      this.tracker.clear();
      if (matchedPendingClaim) this.pendingClaimId = undefined;
    } else {
      items = this.tracker.items.filter((item) => {
        const sequence = this.options.tileSequence(item);
        return sequence !== undefined && message.tiles.includes(sequence);
      });
      this.tracker.remove(items);
    }

    this.totalScore = message.you;
    return {
      by: message.by,
      items,
      matchedPendingClaim,
      score: message.you,
      opponentScore: message.opponent,
      points: message.points,
      bonusPoints: message.bonusPoints,
      stars: message.stars,
    };
  }

  handleRejected(id?: number): boolean {
    if (id === undefined) return true;
    if (id !== this.pendingClaimId) return false;
    this.pendingClaimId = undefined;
    return true;
  }

  setAuthoritativeScore(score: number): void {
    this.totalScore = score;
  }

  cancelPending(): void {
    this.pendingClaimId = undefined;
  }

  reset(): void {
    this.totalScore = 0;
    this.scoredWords.length = 0;
    this.bonusLengths.clear();
    this.pendingClaimId = undefined;
    this.tracker.reset();
  }
}
