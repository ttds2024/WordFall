import type { RoundKind } from '../core/round';
import type { Language } from '../i18n';
import type { RoundReport as SavedRoundReport, FoundWord } from '../backend/rounds';
import type { RoundController, RoundState } from './round-controller';

export interface RoundStart {
  seed: number;
  delay: number;
}

export interface RoundLifecycleOptions {
  rounds: RoundController;
  game: {
    start(): void;
    stop(): void;
    reset(language: Language, seed?: number): void;
  };
  bot: { start(enabled: boolean): void; stop(): void };
  words: { reset(): void; score: number };
  match: {
    active(): boolean;
    resetRound(): void;
    finishLocal(score: number): void;
    close(leaving: boolean): void;
  };
  language(): Language;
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
  reportRound(report: SavedRoundReport): void;
  reportContext(): { words: readonly FoundWord[]; botScore: number };
}

/** Coordinates the application-level side effects of starting, pausing and finishing a round. */
export class RoundLifecycleController {
  constructor(private readonly options: RoundLifecycleOptions) {}

  start(kind: RoundKind, start?: RoundStart): void {
    const o = this.options;
    if (kind !== 'pvp') o.leaveServer();
    if (kind !== 'match') o.match.close(true);
    o.match.resetRound();
    o.words.reset();
    o.setJokers(1);
    o.bot.stop();
    o.resetRivalScore();
    o.bot.start(kind === 'bot');

    const opponentName = o.opponentName(kind);
    o.setMode(kind, opponentName);
    o.game.stop();
    o.game.reset(o.language(), start?.seed);
    o.setMenu(false, false);
    o.rounds.start(kind, start, () => o.game.start());
  }

  checkMatchClock(): void {
    if (this.options.rounds.round?.kind === 'match' && this.options.rounds.advance(0)) {
      this.end();
    }
  }

  pause(): void {
    const o = this.options;
    if (!o.rounds.round) return;

    if (o.match.active()) {
      o.match.close(true);
      this.drop();
      o.game.stop();
      o.setMenu(true, false);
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
  }

  end(title?: string): void {
    const o = this.options;
    const finished = o.rounds.finish(title);
    if (!finished) return;

    o.game.stop();
    o.bot.stop();
    o.clearWord();
    if (o.match.active()) o.match.finishLocal(o.words.score);
    o.onFinished(finished, title);
    o.setMenu(true, false);
    o.showResult();

    if (finished.timeUp && finished.kind !== 'match' && finished.kind !== 'pvp') {
      const context = o.reportContext();
      o.reportRound({
        kind: finished.kind,
        lang: o.language(),
        words: context.words,
        botScore: context.botScore,
      });
    }
  }
}
