/**
 * A round on your own, against the bot, or online against another player on one shared field.
 */
export type RoundKind = 'solo' | 'bot' | 'pvp' | 'daily';

/** All competitive rounds last 100 seconds; Daily Challenge has its own 60-second limit. Solo play has no time limit. */
export const ROUND_MS = 100 * 1000;
export const DAILY_ROUND_MS = 100 * 1000;

/** Counts a competitive round down; solo rounds run until the player leaves. */
export class RoundTimer {
  private elapsed = 0;
  private readonly startAt: number;

  /**
   * Without a clock the round lasts its durationMs of play time, as given to advance(), so it can be
   * paused. With one (an online round) it starts `delay` ms from now and ends after the configured duration by
   * that clock whatever happens to the game meanwhile, so both players' rounds end together.
   */
  constructor(
    readonly kind: RoundKind,
    private readonly clock?: () => number,
    delay = 0,
    private readonly roundDurationMs = ROUND_MS,
  ) {
    this.startAt = clock ? clock() + delay : 0;
  }

  /** Milliseconds left; undefined means an unlimited solo round. */
  get durationMs(): number {
    if (this.kind === 'daily') return DAILY_ROUND_MS;
    return this.roundDurationMs;
  }

  get remaining(): number | undefined {
    if (this.kind === 'solo') return undefined;
    return Math.max(0, this.durationMs - this.elapsed);
  }

  get over(): boolean {
    return this.kind !== 'solo' && this.remaining === 0;
  }

  /** Advances play time (or reads the clock); returns true on the call that ends the round. */
  advance(ms: number): boolean {
    if (this.kind === 'solo' || this.over) return false;
    this.elapsed = this.clock ? Math.max(0, this.clock() - this.startAt) : this.elapsed + ms;
    return this.over;
  }
}
