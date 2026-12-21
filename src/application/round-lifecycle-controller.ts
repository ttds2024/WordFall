import { ROUND_MS, type RoundKind } from '../core/round';
import type { Language } from '../i18n';
import type { Difficulty } from '../settings';
import type { RoundController, RoundState } from './round-controller';

export interface RoundStart {
  seed: number;
  delay: number;
  /** Server-selected language for PvP, independent of the interface locale. */
  language?: Language;
  /** Server-authoritative PvP duration; keeps the HUD countdown aligned with match completion. */
  durationMs?: number;
  /** Daily Challenge starts with the player's currently owned Joker quantity. */
  initialJokers?: number;
  /** Daily Challenge starts with the player's currently owned Shield quantity. */
  initialShields?: number;
}

export interface RoundLifecycleOptions {
  rounds: RoundController;
  game: {
    start(): void;
    stop(): void;
    reset(language: Language, seed?: number, difficulty?: Difficulty, prefilled?: boolean): void;
  };
  bot: { start(enabled: boolean): void; stop(): void };
  words: { reset(): void };
  language(): Language;
  /** Optional for older callers; online rounds always use Medium to keep both fields in sync. */
  difficulty?(): Difficulty;
  opponentName(kind: RoundKind): string;
  setMode(kind: RoundKind, opponentName: string): void;
  leaveServer(): void;
  clearWord(): void;
  menuCloseVisible(): boolean;
  setMenu(visible: boolean, closeVisible: boolean): void;
  hideMenu(): void;
  hideMenuClose(): void;
  setJokers(count: number): void;
  resetRivalScore(): void;
  onFinished(finished: Extract<RoundState, { phase: 'finished' }>, title?: string): void;
  showResult(): void;
}

/** Coordinates the application-level side effects of starting, pausing and finishing a round. */
export class RoundLifecycleController {
  constructor(private readonly options: RoundLifecycleOptions) {}

  start(kind: RoundKind, start?: RoundStart): void {
    const o = this.options;
    if (kind !== 'pvp') o.leaveServer();
    o.words.reset();
    o.setJokers(kind === 'bot' ? 0 : kind === 'daily' ? (start?.initialJokers ?? 0) : 5);
    o.bot.stop();
    o.resetRivalScore();
    o.bot.start(kind === 'bot');

    const opponentName = o.opponentName(kind);
    o.setMode(kind, opponentName);
    o.game.stop();
    o.game.reset(
      start?.language ?? o.language(),
      start?.seed,
      kind === 'pvp' || kind === 'daily' ? 'medium' : (o.difficulty?.() ?? 'medium'),
      kind === 'daily',
    );
    o.setMenu(false, false);
    o.rounds.start(
      kind,
      start,
      () => o.game.start(),
      start?.durationMs ?? ROUND_MS,
    );
  }

  pause(): void {
    const o = this.options;
    if (!o.rounds.round) return;

    if (o.rounds.round.kind === 'daily') {
      // Daily Challenge is a real-time attempt: opening the menu must not pause its clock.
      o.setMenu(true, true);
      return;
    }
    if (o.rounds.round.kind !== 'pvp') {
      o.rounds.pause();
      o.game.stop();
    }
    o.setMenu(true, false);
  }

  resume(): void {
    const o = this.options;
    if (!o.rounds.round || !o.menuCloseVisible()) return;
    o.hideMenu();
    o.rounds.resume();
    o.game.start();
  }

  /** Drops a paused round without showing a result. */
  drop(): void {
    const o = this.options;
    o.leaveServer();
    o.rounds.drop();
    o.bot.stop();
    o.clearWord();
    o.hideMenuClose();
    o.setMenu(true, false);
  }

  end(title?: string): void {
    const o = this.options;
    const finished = o.rounds.finish(title);
    if (!finished) return;

    o.game.stop();
    o.bot.stop();
    o.clearWord();
    o.onFinished(finished, title);
    o.setMenu(true, false);
    o.showResult();
  }
}
