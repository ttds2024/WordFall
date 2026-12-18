import { ROUND_MS, RoundTimer, type RoundKind } from '../core/round';

export interface RoundStart {
  seed: number;
  delay: number;
  /** Server-authoritative duration for synchronized online matches. */
  durationMs?: number;
}

export type RoundState =
  | { phase: 'idle' }
  | { phase: 'scheduled'; kind: RoundKind; timer: RoundTimer }
  | { phase: 'running'; kind: RoundKind; timer: RoundTimer }
  | { phase: 'paused'; kind: RoundKind; timer: RoundTimer }
  | { phase: 'finished'; kind: RoundKind; timeUp: boolean; title?: string };

type ActiveRoundState = Extract<RoundState, { phase: 'scheduled' | 'running' | 'paused' }>;

/** Owns the round lifecycle; the discriminated union makes all lifecycle phases explicit. */
export class RoundController {
  private state: RoundState = { phase: 'idle' };
  private startTimeout: ReturnType<typeof setTimeout> | undefined;
  private _lastKind: RoundKind = 'solo';

  constructor(
    private readonly schedule: (
      callback: () => void,
      delay: number,
    ) => ReturnType<typeof setTimeout> = (callback, delay) => setTimeout(callback, delay),
    private readonly cancel: (id: ReturnType<typeof setTimeout>) => void = (id) => clearTimeout(id),
  ) {}

  get snapshot(): RoundState {
    return this.state;
  }

  get lastKind(): RoundKind {
    return this._lastKind;
  }

  get round(): RoundTimer | undefined {
    return this.isActive(this.state) ? this.state.timer : undefined;
  }

  start(
    kind: RoundKind,
    start: RoundStart | undefined,
    onStart: () => void,
    durationMs = ROUND_MS,
  ): void {
    this.clearScheduledStart();
    this._lastKind = kind;
    const timer = start
      ? new RoundTimer(kind, Date.now, start.delay, durationMs)
      : new RoundTimer(kind, undefined, 0, durationMs);

    if (start && start.delay > 0) {
      this.state = { phase: 'scheduled', kind, timer };
      this.startTimeout = this.schedule(() => {
        if (this.state.phase !== 'scheduled' || this.state.timer !== timer) return;
        this.startTimeout = undefined;
        this.state = { phase: 'running', kind, timer };
        onStart();
      }, start.delay);
      return;
    }

    this.state = { phase: 'running', kind, timer };
    onStart();
  }

  pause(): boolean {
    if (this.state.phase !== 'running') return false;
    this.state = { ...this.state, phase: 'paused' };
    return true;
  }

  resume(): boolean {
    if (this.state.phase !== 'paused') return false;
    this.state = { ...this.state, phase: 'running' };
    return true;
  }

  /** Advances play time, or checks the synchronized wall clock for an online round. */
  advance(elapsedMs: number): boolean {
    const state = this.state;
    return this.isActive(state) && state.phase !== 'paused' && state.timer.advance(elapsedMs);
  }

  finish(title?: string): Extract<RoundState, { phase: 'finished' }> | undefined {
    const state = this.state;
    if (!this.isActive(state)) return undefined;
    const finished: Extract<RoundState, { phase: 'finished' }> = {
      phase: 'finished',
      kind: state.kind,
      timeUp: state.timer.over,
      ...(title === undefined ? {} : { title }),
    };
    this.state = finished;
    this.clearScheduledStart();
    return finished;
  }

  drop(): void {
    this.clearScheduledStart();
    this.state = { phase: 'idle' };
  }

  clearFinished(): void {
    if (this.state.phase === 'finished') this.state = { phase: 'idle' };
  }

  private isActive(state: RoundState): state is ActiveRoundState {
    return state.phase === 'scheduled' || state.phase === 'running' || state.phase === 'paused';
  }

  private clearScheduledStart(): void {
    if (this.startTimeout === undefined) return;
    this.cancel(this.startTimeout);
    this.startTimeout = undefined;
  }
}
