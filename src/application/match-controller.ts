export interface MatchSession {
  sendScore(score: number): void;
  sendFinal(score: number): void;
  leave(): void;
  close(): void;
}

export type RivalCompletion = 'final' | 'left' | 'silent';

export interface MatchControllerOptions {
  /** Whether our own friend-match round is still active. */
  isRoundActive: () => boolean;
  onScore: (score: number) => void;
  onLeft: () => void;
  onSettled: (how: RivalCompletion) => void;
  waitMs?: number;
  schedule?: (
    callback: () => void,
    delay: number,
  ) => ReturnType<typeof setTimeout>;
  cancel?: (timer: ReturnType<typeof setTimeout>) => void;
}

/**
 * Owns the lifecycle of a Supabase friend match after matchmaking has completed.
 *
 * The matchmaking dialog still creates/joins a Match. This controller owns the active
 * connection, opponent identity, score notifications, final-score handshake and the bounded
 * wait for a remote final result. It deliberately knows nothing about DOM, game rendering,
 * WebSocket PvP, or round mechanics.
 */
export class MatchController {
  private match: MatchSession | undefined;
  private opponent = '';
  private done: RivalCompletion | undefined;
  private timer: ReturnType<typeof setTimeout> | undefined;

  private readonly waitMs: number;
  private readonly schedule: (
    callback: () => void,
    delay: number,
  ) => ReturnType<typeof setTimeout>;
  private readonly cancel: (timer: ReturnType<typeof setTimeout>) => void;

  constructor(private readonly options: MatchControllerOptions) {
    this.waitMs = options.waitMs ?? 10_000;
    this.schedule =
      options.schedule ?? ((callback, delay) => setTimeout(callback, delay));
    this.cancel = options.cancel ?? ((timer) => clearTimeout(timer));
  }

  get active(): boolean {
    return this.match !== undefined;
  }

  get opponentName(): string {
    return this.opponent;
  }

  get rivalDone(): RivalCompletion | undefined {
    return this.done;
  }

  attach(match: MatchSession, opponentName: string): void {
    this.close(true);
    this.match = match;
    this.opponent = opponentName;
    this.done = undefined;
  }

  resetRound(): void {
    this.clearTimer();
    this.done = undefined;
  }

  sendScore(score: number): void {
    this.match?.sendScore(score);
  }

  /** Sends our final score and waits briefly for the other player's final result. */
  finishLocal(score: number): void {
    if (!this.match) return;
    this.match.sendFinal(score);
    if (this.done) {
      this.close(false);
      return;
    }
    this.clearTimer();
    this.timer = this.schedule(() => this.settle('silent'), this.waitMs);
  }

  receiveScore(score: number): boolean {
    if (!this.match || this.done) return false;
    this.options.onScore(score);
    return true;
  }

  receiveFinal(score: number): boolean {
    if (!this.match || this.done) return false;
    this.options.onScore(score);
    this.settle('final');
    return true;
  }

  receiveLeft(): boolean {
    if (!this.match || this.done) return false;
    this.options.onLeft();
    this.settle('left');
    return true;
  }

  settle(how: RivalCompletion): boolean {
    if (!this.match || this.done) return false;
    this.done = how;
    this.clearTimer();
    if (!this.options.isRoundActive()) this.close(false);
    this.options.onSettled(how);
    return true;
  }

  /** Leaves with a notification, or closes quietly after a completed match. */
  close(leaving: boolean): void {
    this.clearTimer();
    const match = this.match;
    this.match = undefined;
    if (leaving) match?.leave();
    else match?.close();
  }

  private clearTimer(): void {
    if (this.timer === undefined) return;
    this.cancel(this.timer);
    this.timer = undefined;
  }
}
